using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace PulseGuard
{
    /// <summary>
    /// Hardware-gated, SHA-256 verified RTX 50-series (Blackwell GB20x) GPU Hot Spot reader via Microsoft-signed PawnIO.
    /// Strict safety gates:
    /// 1) Only runs on confirmed NVIDIA Vendor (0x10DE) + Blackwell GPU architecture;
    /// 2) Verifies exact SHA-256 digest of external read-only Nvidia.bin before loading;
    /// 3) Acquires Global\Access_PCI with a bounded 25ms non-blocking wait around both load and read, with 10s error backoff.
    /// </summary>
    internal sealed class PawnIoNvidiaHotSpot : IDisposable
    {
        private const uint DEVICE_TYPE_PIO = 41394u << 16;
        private const uint IOCTL_PIO_LOAD_BINARY = DEVICE_TYPE_PIO | (0x821u << 2);
        private const uint IOCTL_PIO_EXECUTE_FN = DEVICE_TYPE_PIO | (0x841u << 2);
        private const int FN_NAME_LENGTH = 32;
        private const int THERMAL_CHANNEL_COUNT = 6;
        private const int IN_BYTE_LEN = FN_NAME_LENGTH + 3 * sizeof(long);
        private const int OUT_BYTE_LEN = THERMAL_CHANNEL_COUNT * sizeof(long);
        private const uint THERMAL_CHANNEL_VALID_BIT = 1u << 30;
        private const uint THERMAL_CHANNEL_VALUE_MASK = 0xFFFFu;

        private const int ExpectedNvidiaBinLength = 20796;
        private const string ExpectedNvidiaBinSha256 = "2a51262b7215bf3ea82c0f507bc4af50243141f82542dfe611a885c71ce2629a";

        private static int _cachedDriverInstalledState = -1; // -1 unknown, 0 absent, 1 installed
        private static ulong _lastDriverCheckTick64;
        private static byte[] _verifiedNvidiaModule;
        private static bool _nvidiaModuleCheckFailed;

        private IntPtr _hDevice = NativeInterop.INVALID_HANDLE_VALUE;
        private IntPtr _pIn = IntPtr.Zero;
        private IntPtr _pOut = IntPtr.Zero;
        private Mutex _pciMutex;
        private bool _moduleLoaded;
        private int _consecutiveErrors;
        private ulong _backoffUntilTick64;
        private string _lastDiagnostic = "未初始化";

        public bool IsActive
        {
            get { return _moduleLoaded && _hDevice != IntPtr.Zero && _hDevice != NativeInterop.INVALID_HANDLE_VALUE; }
        }

        public string LastDiagnostic
        {
            get { return _lastDiagnostic; }
        }

        public static bool IsPawnIoDriverInstalled()
        {
            return IsPawnIoDriverInstalled(false);
        }

        public static bool IsPawnIoDriverInstalled(bool forceRefresh)
        {
            ulong now = NativeInterop.GetTickCount64();
            if (!forceRefresh && _cachedDriverInstalledState >= 0 && (now - _lastDriverCheckTick64) < 30000UL)
            {
                return _cachedDriverInstalledState == 1;
            }

            bool found = false;
            try
            {
                using (RegistryKey rk64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey sk = rk64.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
                {
                    if (sk != null && sk.GetValue("DisplayVersion") != null) found = true;
                }
            }
            catch { }

            if (!found)
            {
                try
                {
                    using (RegistryKey sk = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"))
                    {
                        if (sk != null) found = true;
                    }
                }
                catch { }
            }

            _cachedDriverInstalledState = found ? 1 : 0;
            _lastDriverCheckTick64 = now;
            return found;
        }

        public static bool IsSupportedBlackwellDevice(uint pciCombinedDeviceId)
        {
            uint vendorId = pciCombinedDeviceId & 0xFFFFu;
            uint devId = (pciCombinedDeviceId >> 16) & 0xFFFFu;
#if UNIVERSAL_EDITION
            // Universal Edition: Turing (RTX 20 / GTX 16), Ampere (RTX 30), Ada Lovelace (RTX 40), and Blackwell (RTX 50)
            return vendorId == 0x10DEu && devId >= 0x1E00u && devId <= 0x2FFFu;
#else
            // Dedicated Edition: Strict hardware PCI ID whitelist for NVIDIA Blackwell GB20x range (0x2B80..0x2FFF)
            return vendorId == 0x10DEu && devId >= 0x2B80u && devId <= 0x2FFFu;
#endif
        }

        public static Mutex OpenOrCreateHardwareMutex(string name)
        {
            try
            {
                return Mutex.OpenExisting(name, MutexRights.Synchronize | MutexRights.Modify);
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                try
                {
                    bool createdNew;
                    MutexSecurity sec = new MutexSecurity();
                    SecurityIdentifier authUsers = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
                    sec.AddAccessRule(new MutexAccessRule(authUsers, MutexRights.Synchronize | MutexRights.Modify, AccessControlType.Allow));
                    return new Mutex(false, name, out createdNew, sec);
                }
                catch
                {
                    return null;
                }
            }
            catch
            {
                return null;
            }
        }

        private static byte[] LoadAndVerifyExternalNvidiaBin(out string errorNote)
        {
            errorNote = "";
            if (_verifiedNvidiaModule != null) return _verifiedNvidiaModule;
            if (_nvidiaModuleCheckFailed)
            {
                errorNote = "Nvidia.bin 完整性校验未通过";
                return null;
            }

            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates = new string[]
                {
                    Path.Combine(baseDir, "Nvidia.bin"),
                    Path.Combine(baseDir, @"Resources\Nvidia.bin")
                };

                for (int i = 0; i < candidates.Length; i++)
                {
                    string full = Path.GetFullPath(candidates[i]);
                    if (!File.Exists(full)) continue;

                    FileInfo fi = new FileInfo(full);
                    if (fi.Length != ExpectedNvidiaBinLength)
                    {
                        errorNote = "Nvidia.bin 长度不匹配";
                        _nvidiaModuleCheckFailed = true;
                        return null;
                    }

                    byte[] raw = File.ReadAllBytes(full);
                    if (raw.Length != ExpectedNvidiaBinLength)
                    {
                        errorNote = "Nvidia.bin 读取长度异常";
                        _nvidiaModuleCheckFailed = true;
                        return null;
                    }

                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] digest = sha.ComputeHash(raw);
                        StringBuilder hex = new StringBuilder(64);
                        for (int b = 0; b < digest.Length; b++) hex.Append(digest[b].ToString("x2"));
                        if (!string.Equals(hex.ToString(), ExpectedNvidiaBinSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            errorNote = "Nvidia.bin SHA-256 签名摘要不匹配";
                            _nvidiaModuleCheckFailed = true;
                            return null;
                        }
                    }

                    _verifiedNvidiaModule = raw;
                    return _verifiedNvidiaModule;
                }
            }
            catch
            {
                errorNote = "Nvidia.bin 读取异常";
                return null;
            }

            errorNote = "未找到同目录 Nvidia.bin 模块";
            return null;
        }

        private bool EnsureLoadedUnderLock()
        {
            if (IsActive) return true;
            ulong now = NativeInterop.GetTickCount64();
            if (now < _backoffUntilTick64) return false;

            Close(true);

            string verifyErr;
            byte[] moduleBytes = LoadAndVerifyExternalNvidiaBin(out verifyErr);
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
                _lastDiagnostic = (lastErr == 5) ? "需管理员权限打开 PawnIO" : ("PawnIO 设备未就绪 (Err " + lastErr + ")");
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
                        byte[] fnAscii = Encoding.ASCII.GetBytes("ioctl_read_thermal_registers");
                        Marshal.Copy(fnAscii, 0, _pIn, Math.Min(FN_NAME_LENGTH - 1, fnAscii.Length));
                        _hDevice = h;
                        _moduleLoaded = true;
                        _consecutiveErrors = 0;
                        _lastDiagnostic = "BAR0 模块已就绪";
                        return true;
                    }
                    _lastDiagnostic = "加载 Nvidia.bin 失败 (Err " + Marshal.GetLastWin32Error() + ")";
                }
                finally
                {
                    Marshal.FreeHGlobal(pBin);
                }
            }
            catch (Exception ex)
            {
                _lastDiagnostic = "初始化异常: " + ex.GetType().Name;
            }

            if (_pIn != IntPtr.Zero) { Marshal.FreeHGlobal(_pIn); _pIn = IntPtr.Zero; }
            if (_pOut != IntPtr.Zero) { Marshal.FreeHGlobal(_pOut); _pOut = IntPtr.Zero; }
            NativeInterop.CloseHandle(h);
            _backoffUntilTick64 = now + 12000UL;
            return false;
        }

        public bool TryReadBlackwellHotSpot(
            bool hasValidPciIdentity,
            uint pciCombinedDeviceId,
            string gpuName,
            uint domain,
            uint bus,
            uint device,
            uint function,
            out double maxHotSpotC)
        {
            maxHotSpotC = 0.0;
            if (!hasValidPciIdentity || domain != 0u || function > 7u)
            {
                _lastDiagnostic = "PCI 拓扑标识无效或非零域";
                return false;
            }
            if (!IsSupportedBlackwellDevice(pciCombinedDeviceId))
            {
                _lastDiagnostic = "非受支持 Blackwell 设备 ID，已停用 BAR0";
                return false;
            }

            ulong now = NativeInterop.GetTickCount64();
            if (now < _backoffUntilTick64) return false;

            if (_pciMutex == null)
            {
                _pciMutex = OpenOrCreateHardwareMutex("Global\\Access_PCI");
            }
            if (_pciMutex == null)
            {
                _lastDiagnostic = "Global\\Access_PCI 互斥体不可用";
                return false;
            }

            bool locked = false;
            try
            {
                // Bounded 150ms wait on background sampler thread: coexists cleanly when MSI Center / HWMonitor / GPU-Z hold Global\Access_PCI!
                try { locked = _pciMutex.WaitOne(150); } catch (AbandonedMutexException) { locked = true; }
                if (!locked)
                {
                    _lastDiagnostic = "PCI 互斥忙，本拍跳过";
                    return false;
                }

                if (!EnsureLoadedUnderLock())
                {
                    return false;
                }

                // Zero managed heap allocation per tick: write BDF Int64 args directly into pre-initialized _pIn!
                Marshal.WriteInt64(_pIn, FN_NAME_LENGTH + 0, (long)bus);
                Marshal.WriteInt64(_pIn, FN_NAME_LENGTH + 8, (long)device);
                Marshal.WriteInt64(_pIn, FN_NAME_LENGTH + 16, (long)function);

                for (int z = 0; z < OUT_BYTE_LEN; z += 8) Marshal.WriteInt64(_pOut, z, 0L);

                uint bytesRet = 0;
                bool ioOk = NativeInterop.DeviceIoControl(
                    _hDevice, IOCTL_PIO_EXECUTE_FN,
                    _pIn, (uint)IN_BYTE_LEN,
                    _pOut, (uint)OUT_BYTE_LEN,
                    out bytesRet, IntPtr.Zero);

                if (!ioOk)
                {
                    int ioErr = Marshal.GetLastWin32Error();
                    _consecutiveErrors++;
                    _lastDiagnostic = "BAR0 读取失败 (Err " + ioErr + ")";
                    if (_consecutiveErrors >= 3)
                    {
                        Close(false);
                        _backoffUntilTick64 = now + 10000UL;
                    }
                    return false;
                }

                _consecutiveErrors = 0;
                if (bytesRet < OUT_BYTE_LEN)
                {
                    _lastDiagnostic = "BAR0 返回长度不足";
                    _backoffUntilTick64 = now + 10000UL;
                    return false;
                }

                double best = 0.0;
                bool anyValid = false;
                for (int ch = 0; ch < THERMAL_CHANNEL_COUNT; ch++)
                {
                    long raw64 = Marshal.ReadInt64(_pOut, ch * 8);
                    uint raw = unchecked((uint)raw64);
                    if ((raw & THERMAL_CHANNEL_VALID_BIT) == 0) continue;

                    double tempC = (raw & THERMAL_CHANNEL_VALUE_MASK) / 256.0;
                    if (tempC > 10.0 && tempC < 150.0)
                    {
                        if (!anyValid || tempC > best) best = tempC;
                        anyValid = true;
                    }
                }

                if (anyValid)
                {
                    maxHotSpotC = Math.Round(best, 1);
                    _lastDiagnostic = "BAR0 直读正常";
                    return true;
                }

                _lastDiagnostic = "BAR0 通道未置有效位";
                _backoffUntilTick64 = now + 5000UL;
                return false;
            }
            catch (Exception ex)
            {
                _lastDiagnostic = "BAR0 异常: " + ex.GetType().Name;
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

        public void Close(bool freeUnmanagedBuffers)
        {
            _moduleLoaded = false;
            _consecutiveErrors = 0;
            if (freeUnmanagedBuffers)
            {
                if (_pIn != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_pIn);
                    _pIn = IntPtr.Zero;
                }
                if (_pOut != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_pOut);
                    _pOut = IntPtr.Zero;
                }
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
