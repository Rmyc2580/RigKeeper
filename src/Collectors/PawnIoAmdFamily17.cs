using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace PulseGuard
{
    /// <summary>
    /// Read-only AMD Family 17h/19h/1Ah (Zen .. Zen 5) SMN thermal reader via signed PawnIO AMDFamily17.bin.
    /// Strict safety gates:
    /// 1) Only activates on confirmed AuthenticAMD Family 0x17, 0x19, or 0x1A desktop/mobile processors;
    /// 2) Verifies exact byte length and SHA-256 digest of external AMDFamily17.bin before loading;
    /// 3) Pure read-only ioctl_read_smn under Global\Access_PCI with bounded non-blocking timeout (zero MSR/SMU writes!).
    /// </summary>
    internal sealed class PawnIoAmdFamily17 : IDisposable
    {
        private const uint DEVICE_TYPE_PIO = 41394u << 16;
        private const uint IOCTL_PIO_LOAD_BINARY = DEVICE_TYPE_PIO | (0x821u << 2);
        private const uint IOCTL_PIO_EXECUTE_FN = DEVICE_TYPE_PIO | (0x841u << 2);
        private const int FN_NAME_LENGTH = 32;
        private const int IN_BYTE_LEN = FN_NAME_LENGTH + sizeof(long);
        private const int OUT_BYTE_LEN = sizeof(long);

        private const uint SMN_THM_TCON_CUR_TMP = 0x00059800u;
        private const uint SMN_F17H_M70H_CCD1_TEMP = 0x00059954u;
        private const uint SMN_F17H_M61H_CCD1_TEMP = 0x00059B08u;
        private const uint SMN_F1AH_M00H_CCD1_TEMP = 0x000599F0u;
        private const uint TEMP_RANGE_SEL_MASK = 0x80000u;
        private const uint TEMP_TJ_SEL_MASK = 0x30000u;
        private const uint CCD_TEMP_VALID_BIT = 0x800u;

        private const int ExpectedBinLength = 10652;
        private const string ExpectedBinSha256 = "dae74615761b78bdf064dfb3e136252ddcc6fc727d88f14738d0e5800d427a91";

        private static byte[] _verifiedModule;
        private static bool _moduleVerifyFailed;

        private readonly bool _supportedCpu;
        private readonly int _cpuFamily;
        private readonly int _cpuModel;
        private readonly float _legacyTdieOffsetC;

        private IntPtr _hDevice = NativeInterop.INVALID_HANDLE_VALUE;
        private IntPtr _pIn = IntPtr.Zero;
        private IntPtr _pOut = IntPtr.Zero;
        private Mutex _pciMutex;
        private bool _moduleLoaded;
        private int _consecutiveErrors;
        private ulong _backoffUntilTick64;
        private string _lastDiagnostic = "未初始化";

        public PawnIoAmdFamily17()
        {
            DiscoverCpuFamilyModel(out _supportedCpu, out _cpuFamily, out _cpuModel, out _legacyTdieOffsetC);
        }

        public bool IsSupportedCpu
        {
            get { return _supportedCpu; }
        }

        public string LastDiagnostic
        {
            get { return _lastDiagnostic; }
        }

        private static void DiscoverCpuFamilyModel(out bool supported, out int family, out int model, out float legacyOffset)
        {
            supported = false;
            family = 0;
            model = 0;
            legacyOffset = 0f;

            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (rk == null) return;
                    string vendor = rk.GetValue("VendorIdentifier") as string;
                    if (string.IsNullOrEmpty(vendor) || vendor.IndexOf("AuthenticAMD", StringComparison.OrdinalIgnoreCase) < 0)
                        return;

                    string ident = rk.GetValue("Identifier") as string;
                    string name = rk.GetValue("ProcessorNameString") as string;
                    if (!string.IsNullOrEmpty(ident))
                    {
                        // Format: "AMD64 Family 26 Model 68 Stepping 0"
                        string[] toks = ident.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int i = 0; i + 1 < toks.Length; i++)
                        {
                            int parsed;
                            if (string.Equals(toks[i], "Family", StringComparison.OrdinalIgnoreCase) && int.TryParse(toks[i + 1], out parsed))
                                family = parsed;
                            else if (string.Equals(toks[i], "Model", StringComparison.OrdinalIgnoreCase) && int.TryParse(toks[i + 1], out parsed))
                                model = parsed;
                        }
                    }

                    if (family == 0x17 || family == 0x19 || family == 0x1A)
                    {
                        supported = true;
                    }

                    if (!string.IsNullOrEmpty(name))
                    {
                        if (name.IndexOf("1600X", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.IndexOf("1700X", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.IndexOf("1800X", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            legacyOffset = -20.0f;
                        }
                        else if (name.IndexOf("Threadripper 19", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.IndexOf("Threadripper 29", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            legacyOffset = -27.0f;
                        }
                        else if (name.IndexOf("2700X", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            legacyOffset = -10.0f;
                        }
                    }
                }
            }
            catch { }
        }

        private static byte[] LoadAndVerifyModule(out string err)
        {
            err = "";
            if (_verifiedModule != null) return _verifiedModule;
            if (_moduleVerifyFailed)
            {
                err = "AMDFamily17.bin 校验未通过";
                return null;
            }

            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates = new string[]
                {
                    Path.Combine(baseDir, "AMDFamily17.bin"),
                    Path.Combine(baseDir, @"Resources\AMDFamily17.bin")
                };

                for (int i = 0; i < candidates.Length; i++)
                {
                    string full = Path.GetFullPath(candidates[i]);
                    if (!File.Exists(full)) continue;

                    FileInfo fi = new FileInfo(full);
                    if (fi.Length != ExpectedBinLength)
                    {
                        err = "AMDFamily17.bin 长度不匹配";
                        _moduleVerifyFailed = true;
                        return null;
                    }

                    byte[] raw = File.ReadAllBytes(full);
                    if (raw.Length != ExpectedBinLength)
                    {
                        err = "AMDFamily17.bin 读取长度异常";
                        _moduleVerifyFailed = true;
                        return null;
                    }

                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] digest = sha.ComputeHash(raw);
                        StringBuilder hex = new StringBuilder(64);
                        for (int b = 0; b < digest.Length; b++) hex.Append(digest[b].ToString("x2"));
                        if (!string.Equals(hex.ToString(), ExpectedBinSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            err = "AMDFamily17.bin SHA-256 不匹配";
                            _moduleVerifyFailed = true;
                            return null;
                        }
                    }

                    _verifiedModule = raw;
                    return _verifiedModule;
                }
            }
            catch
            {
                err = "AMDFamily17.bin 读取失败";
                return null;
            }

            err = "未找到同目录 AMDFamily17.bin";
            return null;
        }

        private bool EnsureLoadedUnderLock()
        {
            if (_moduleLoaded && _hDevice != IntPtr.Zero && _hDevice != NativeInterop.INVALID_HANDLE_VALUE)
                return true;

            ulong now = NativeInterop.GetTickCount64();
            if (now < _backoffUntilTick64) return false;

            Close(true);

            string verifyErr;
            byte[] moduleBytes = LoadAndVerifyModule(out verifyErr);
            if (moduleBytes == null)
            {
                _lastDiagnostic = verifyErr;
                _backoffUntilTick64 = now + 15000UL;
                return false;
            }

            string[] devPaths = new string[] { @"\\?\GLOBALROOT\Device\PawnIO", @"\\.\PawnIO" };
            IntPtr h = NativeInterop.INVALID_HANDLE_VALUE;
            int lastErr = 0;
            for (int i = 0; i < devPaths.Length; i++)
            {
                h = NativeInterop.CreateFile(
                    devPaths[i],
                    NativeInterop.GENERIC_READ | NativeInterop.GENERIC_WRITE,
                    NativeInterop.FILE_SHARE_READ | NativeInterop.FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    NativeInterop.OPEN_EXISTING,
                    0,
                    IntPtr.Zero);
                if (h != IntPtr.Zero && h != NativeInterop.INVALID_HANDLE_VALUE) break;
                lastErr = Marshal.GetLastWin32Error();
            }

            if (h == IntPtr.Zero || h == NativeInterop.INVALID_HANDLE_VALUE)
            {
                _lastDiagnostic = (lastErr == 5) ? "需管理员权限读取 SMN" : ("PawnIO 未就绪 (Err " + lastErr + ")");
                _backoffUntilTick64 = now + 10000UL;
                return false;
            }

            try
            {
                IntPtr pBin = Marshal.AllocHGlobal(moduleBytes.Length);
                try
                {
                    Marshal.Copy(moduleBytes, 0, pBin, moduleBytes.Length);
                    uint retBytes;
                    if (NativeInterop.DeviceIoControl(h, IOCTL_PIO_LOAD_BINARY, pBin, (uint)moduleBytes.Length, IntPtr.Zero, 0u, out retBytes, IntPtr.Zero))
                    {
                        _pIn = Marshal.AllocHGlobal(IN_BYTE_LEN);
                        _pOut = Marshal.AllocHGlobal(OUT_BYTE_LEN);
                        for (int z = 0; z < IN_BYTE_LEN; z++) Marshal.WriteByte(_pIn, z, 0);
                        byte[] fnAscii = Encoding.ASCII.GetBytes("ioctl_read_smn");
                        Marshal.Copy(fnAscii, 0, _pIn, Math.Min(FN_NAME_LENGTH - 1, fnAscii.Length));
                        _hDevice = h;
                        _moduleLoaded = true;
                        _consecutiveErrors = 0;
                        _lastDiagnostic = "AMD SMN 热敏直读就绪";
                        return true;
                    }
                    _lastDiagnostic = "加载 AMDFamily17.bin 失败";
                }
                finally
                {
                    Marshal.FreeHGlobal(pBin);
                }
            }
            catch (Exception ex)
            {
                _lastDiagnostic = "SMN 初始化异常: " + ex.GetType().Name;
            }

            if (_pIn != IntPtr.Zero) { Marshal.FreeHGlobal(_pIn); _pIn = IntPtr.Zero; }
            if (_pOut != IntPtr.Zero) { Marshal.FreeHGlobal(_pOut); _pOut = IntPtr.Zero; }
            NativeInterop.CloseHandle(h);
            _backoffUntilTick64 = now + 12000UL;
            return false;
        }

        private bool ReadSmnDwordUnderLock(uint smnOffset, out uint value)
        {
            value = 0u;
            Marshal.WriteInt64(_pIn, FN_NAME_LENGTH, (long)smnOffset);
            Marshal.WriteInt64(_pOut, 0, 0L);

            uint bytesRet = 0;
            if (!NativeInterop.DeviceIoControl(
                _hDevice, IOCTL_PIO_EXECUTE_FN,
                _pIn, (uint)IN_BYTE_LEN,
                _pOut, (uint)OUT_BYTE_LEN,
                out bytesRet, IntPtr.Zero) || bytesRet < OUT_BYTE_LEN)
            {
                return false;
            }

            value = unchecked((uint)Marshal.ReadInt64(_pOut, 0));
            return true;
        }

        public bool TryReadThermal(out double tdieTempC, out bool hasCcdTemp, out double ccd1TempC, out double ccd2TempC, out double ccdMaxTempC)
        {
            tdieTempC = 0.0;
            hasCcdTemp = false;
            ccd1TempC = 0.0;
            ccd2TempC = 0.0;
            ccdMaxTempC = 0.0;

            if (!_supportedCpu || !PawnIoNvidiaHotSpot.IsPawnIoDriverInstalled())
                return false;

            ulong now = NativeInterop.GetTickCount64();
            if (now < _backoffUntilTick64) return false;

            if (_pciMutex == null)
            {
                _pciMutex = PawnIoNvidiaHotSpot.OpenOrCreateHardwareMutex("Global\\Access_PCI");
            }
            if (_pciMutex == null) return false;

            bool locked = false;
            try
            {
                try { locked = _pciMutex.WaitOne(120); } catch (AbandonedMutexException) { locked = true; }
                if (!locked) return false;

                if (!EnsureLoadedUnderLock()) return false;

                uint rawCur;
                if (!ReadSmnDwordUnderLock(SMN_THM_TCON_CUR_TMP, out rawCur) || rawCur == 0u || rawCur == 0xFFFFFFFFu)
                {
                    _consecutiveErrors++;
                    if (_consecutiveErrors >= 3)
                    {
                        Close(false);
                        _backoffUntilTick64 = now + 10000UL;
                    }
                    return false;
                }

                _consecutiveErrors = 0;
                bool rangeAdjust = ((rawCur & TEMP_RANGE_SEL_MASK) != 0u)
                                || ((rawCur & TEMP_TJ_SEL_MASK) == TEMP_TJ_SEL_MASK);
                double t = ((rawCur >> 21) * 125u) * 0.001;
                if (rangeAdjust) t -= 49.0;
                if (_legacyTdieOffsetC < 0f) t += _legacyTdieOffsetC;

                if (t <= 5.0 || t >= 130.0) return false;
                tdieTempC = Math.Round(t, 1);

                // Read per-CCD Tdie on desktop Zen 2 / 3 / 4 / 5
                bool isZen5Turin = (_cpuFamily == 0x1A && _cpuModel <= 0x2F);
                uint ccdBase = 0u;
                int maxCcds = 0;
                if (isZen5Turin)
                {
                    ccdBase = SMN_F1AH_M00H_CCD1_TEMP;
                    maxCcds = 8;
                }
                else if ((_cpuFamily == 0x19 && _cpuModel == 0x61) || (_cpuFamily == 0x1A && _cpuModel == 0x44))
                {
                    ccdBase = SMN_F17H_M61H_CCD1_TEMP;
                    maxCcds = 2;
                }
                else if ((_cpuFamily == 0x17 && (_cpuModel == 0x71 || _cpuModel == 0x31)) || (_cpuFamily == 0x19 && _cpuModel == 0x21))
                {
                    ccdBase = SMN_F17H_M70H_CCD1_TEMP;
                    maxCcds = 2;
                }

                if (ccdBase != 0u)
                {
                    for (int i = 0; i < maxCcds; i++)
                    {
                        uint rawCcd;
                        if (!ReadSmnDwordUnderLock(ccdBase + (uint)(i * 4), out rawCcd)) continue;
                        if (rawCcd == 0u || rawCcd == 0xFFFFFFFFu) continue;

                        // Require valid bit (0x800) or non-zero 11-bit sensor code within physical silicon bounds
                        bool validFlag = (rawCcd & CCD_TEMP_VALID_BIT) != 0u;
                        if (!validFlag) continue;

                        uint code = rawCcd & 0x7FFu; // 11-bit temperature value below valid bit 11!
                        // Note: LHM masks 0xFFF when bit 11 (0x800 = 2048) is part of the biased formula: (2048+x)*0.125 - 305 = x*0.125 - 49!
                        uint raw12 = rawCcd & 0xFFFu;
                        double ccdC = ((double)(raw12 * 125u) - 305000.0) * 0.001;
                        if (ccdC > 10.0 && ccdC < 125.0)
                        {
                            double rounded = Math.Round(ccdC, 1);
                            if (i == 0) ccd1TempC = rounded;
                            else if (i == 1) ccd2TempC = rounded;
                            if (!hasCcdTemp || rounded > ccdMaxTempC) ccdMaxTempC = rounded;
                            hasCcdTemp = true;
                        }
                    }
                }

                _lastDiagnostic = "AMD SMN 直读正常";
                return true;
            }
            catch
            {
                _backoffUntilTick64 = now + 10000UL;
                return false;
            }
            finally
            {
                if (locked && _pciMutex != null)
                {
                    try { _pciMutex.ReleaseMutex(); } catch { }
                }
            }
        }

        public void ResetBackoff()
        {
            _backoffUntilTick64 = 0UL;
            _consecutiveErrors = 0;
        }

        public void Close(bool freeBuffers)
        {
            _moduleLoaded = false;
            _consecutiveErrors = 0;
            if (freeBuffers)
            {
                if (_pIn != IntPtr.Zero) { Marshal.FreeHGlobal(_pIn); _pIn = IntPtr.Zero; }
                if (_pOut != IntPtr.Zero) { Marshal.FreeHGlobal(_pOut); _pOut = IntPtr.Zero; }
            }
            if (_hDevice != IntPtr.Zero && _hDevice != NativeInterop.INVALID_HANDLE_VALUE)
            {
                NativeInterop.CloseHandle(_hDevice);
                _hDevice = NativeInterop.INVALID_HANDLE_VALUE;
            }
        }

        public void Dispose()
        {
            Close(true);
            if (_pciMutex != null)
            {
                try { _pciMutex.Dispose(); } catch { }
                _pciMutex = null;
            }
        }
    }
}
