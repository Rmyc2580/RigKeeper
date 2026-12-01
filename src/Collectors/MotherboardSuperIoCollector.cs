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
    /// Cooperative Non-Control Motherboard Super I/O Collector via signed PawnIO LpcIO.bin.
    /// Behavior & Hardware Safety Rules:
    /// 1) Verifies exact byte length (18,076) and SHA-256 digest of external LpcIO.bin before loading;
    /// 2) Enters Super I/O configuration mode (0x87,0x87) ONLY ONCE at startup under Global\Access_ISABUS.HTP.Method
    ///    to read Chip ID/Revision and Hardware Monitor BAR, and ALWAYS exits configuration mode (0xAA) in finally;
    /// 3) Never writes fan control mode, PWM command, or sensor initialization data registers (0x180, 0x1BB..0x1BF);
    ///    runtime reads write only the standard EC page/index selector ports (base+4, base+5) or bank selector (0x4E)
    ///    to read sensor data from base+6, restoring EC page 0xFF in finally before releasing Global\Access_ISABUS.HTP.Method;
    /// 4) Conservatively gates named rails and headers on verified board + chip identity; skips samples without forcing if EC page is busy.
    /// </summary>
    internal sealed class MotherboardSuperIoCollector : IDisposable
    {
        private enum SuperIoKind
        {
            None = 0,
            Nct6687DrMsi800 = 1,
            Nct6687Generic = 2,
            Nct679xBanked = 3,
            Ite86xxEnv = 4
        }

        private const uint DEVICE_TYPE_PIO = 41394u << 16;
        private const uint IOCTL_PIO_LOAD_BINARY = DEVICE_TYPE_PIO | (0x821u << 2);
        private const uint IOCTL_PIO_EXECUTE_FN = DEVICE_TYPE_PIO | (0x841u << 2);
        private const int FN_NAME_LENGTH = 32;
        private const int MAX_IN_BYTES = FN_NAME_LENGTH + 2 * sizeof(long);
        private const int MAX_OUT_BYTES = sizeof(long);

        private const byte EC_SPACE_PAGE_SELECT = 0xFF;
        private const ushort EC_PAGE_OFFSET = 4;
        private const ushort EC_INDEX_OFFSET = 5;
        private const ushort EC_DATA_OFFSET = 6;

        private const ushort BANK_ADDR_OFFSET = 5;
        private const ushort BANK_DATA_OFFSET = 6;
        private const byte BANK_SELECT_REG = 0x4E;

        private const int ExpectedLpcBinLength = 18076;
        private const string ExpectedLpcBinSha256 = "b3896a1cab0d808fca31fe2ebcae045d59dac690da87b17c858bb8da357eb45e";

        // NCT6687DR fan tachometer registers: CPU, PUMP, PCH, EZ-Conn, SYS1..SYS6
        private static readonly ushort[] Nct6687DrSysFanRegs = new ushort[] { 0x15E, 0x15C, 0x15A, 0x158, 0x156, 0x154 };
        private static readonly ushort[] Nct6687DrSysPwmRegs = new ushort[] { 0xE05, 0xE04, 0xE03, 0xE02, 0xE01, 0xE00 };
        private static readonly ushort[] Nct6687GenericSysFanRegs = new ushort[] { 0x144, 0x146, 0x148, 0x14A, 0x14C, 0x14E };
        private static readonly ushort[] Nct679xFanCountRegs = new ushort[] { 0x4B0, 0x4B2, 0x4B4, 0x4B6, 0x4B8, 0x4BA, 0x4CC };

        private static byte[] _verifiedModule;
        private static bool _moduleVerifyFailed;

        private readonly string _boardVendor;
        private readonly string _boardProduct;
        private readonly bool _isMsi800SeriesBoard;
        private readonly bool _isMsiX870ETomahawkFamily;

        private IntPtr _hDevice = NativeInterop.INVALID_HANDLE_VALUE;
        private IntPtr _pIn = IntPtr.Zero;
        private IntPtr _pOut = IntPtr.Zero;
        private Mutex _isaMutex;
        private bool _moduleLoaded;
        private bool _discovered;
        private SuperIoKind _chipKind = SuperIoKind.None;
        private string _chipName = "";
        private ushort _hmBasePort;
        private int _consecutiveErrors;
        private ulong _backoffUntilTick64;
        private string _lastDiagnostic = "未初始化";

        public MotherboardSuperIoCollector()
        {
            ReadBoardIdentityFromRegistry(out _boardVendor, out _boardProduct);
            bool isMsi = !string.IsNullOrEmpty(_boardVendor)
                && (_boardVendor.IndexOf("Micro-Star", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardVendor.IndexOf("MSI", StringComparison.OrdinalIgnoreCase) >= 0);

            _isMsi800SeriesBoard = isMsi && !string.IsNullOrEmpty(_boardProduct)
                && (_boardProduct.IndexOf("X870", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("B850", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("B840", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("Z890", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("B860", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("7E59", StringComparison.OrdinalIgnoreCase) >= 0);

            _isMsiX870ETomahawkFamily = isMsi && !string.IsNullOrEmpty(_boardProduct)
                && (_boardProduct.IndexOf("7E59", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("X870E TOMAHAWK", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("X870E EDGE", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("X870E CARBON", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("X870E ACE", StringComparison.OrdinalIgnoreCase) >= 0
                 || _boardProduct.IndexOf("X870E GODLIKE", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public string BoardProduct
        {
            get { return _boardProduct; }
        }

        public string ChipName
        {
            get { return _chipName; }
        }

        public string LastDiagnostic
        {
            get { return _lastDiagnostic; }
        }

        private static void ReadBoardIdentityFromRegistry(out string vendor, out string product)
        {
            vendor = "";
            product = "";
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
                {
                    if (rk != null)
                    {
                        vendor = (rk.GetValue("BaseBoardManufacturer") as string ?? "").Trim();
                        product = (rk.GetValue("BaseBoardProduct") as string ?? "").Trim();
                    }
                }
            }
            catch { }
        }

        private static byte[] LoadAndVerifyLpcBin(out string err)
        {
            err = "";
            if (_verifiedModule != null) return _verifiedModule;
            if (_moduleVerifyFailed)
            {
                err = "LpcIO.bin 校验未通过";
                return null;
            }

            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates = new string[]
                {
                    Path.Combine(baseDir, "LpcIO.bin"),
                    Path.Combine(baseDir, @"Resources\LpcIO.bin")
                };

                for (int i = 0; i < candidates.Length; i++)
                {
                    string full = Path.GetFullPath(candidates[i]);
                    if (!File.Exists(full)) continue;

                    FileInfo fi = new FileInfo(full);
                    if (fi.Length != ExpectedLpcBinLength)
                    {
                        err = "LpcIO.bin 长度不匹配";
                        _moduleVerifyFailed = true;
                        return null;
                    }

                    byte[] raw = File.ReadAllBytes(full);
                    if (raw.Length != ExpectedLpcBinLength)
                    {
                        err = "LpcIO.bin 读取长度异常";
                        _moduleVerifyFailed = true;
                        return null;
                    }

                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] digest = sha.ComputeHash(raw);
                        StringBuilder hex = new StringBuilder(64);
                        for (int b = 0; b < digest.Length; b++) hex.Append(digest[b].ToString("x2"));
                        if (!string.Equals(hex.ToString(), ExpectedLpcBinSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            err = "LpcIO.bin SHA-256 不匹配";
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
                err = "LpcIO.bin 读取异常";
                return null;
            }

            err = "未找到同目录 LpcIO.bin";
            return null;
        }

        private void WriteFnName(string fn)
        {
            for (int z = 0; z < MAX_IN_BYTES; z++) Marshal.WriteByte(_pIn, z, 0);
            for (int i = 0; i < fn.Length && i < FN_NAME_LENGTH - 1; i++)
            {
                Marshal.WriteByte(_pIn, i, (byte)fn[i]);
            }
        }

        private bool ExecNoOut(string fn, int argCount, long a0, long a1)
        {
            WriteFnName(fn);
            if (argCount >= 1) Marshal.WriteInt64(_pIn, FN_NAME_LENGTH, a0);
            if (argCount >= 2) Marshal.WriteInt64(_pIn, FN_NAME_LENGTH + 8, a1);
            uint ret;
            return NativeInterop.DeviceIoControl(
                _hDevice, IOCTL_PIO_EXECUTE_FN,
                _pIn, (uint)(FN_NAME_LENGTH + argCount * 8),
                IntPtr.Zero, 0u, out ret, IntPtr.Zero);
        }

        private bool ExecOneOut(string fn, long a0, out long result)
        {
            result = 0L;
            WriteFnName(fn);
            Marshal.WriteInt64(_pIn, FN_NAME_LENGTH, a0);
            Marshal.WriteInt64(_pOut, 0, 0L);
            uint ret;
            if (!NativeInterop.DeviceIoControl(
                _hDevice, IOCTL_PIO_EXECUTE_FN,
                _pIn, (uint)(FN_NAME_LENGTH + 8),
                _pOut, (uint)MAX_OUT_BYTES, out ret, IntPtr.Zero) || ret < 8u)
            {
                return false;
            }
            result = Marshal.ReadInt64(_pOut, 0);
            return true;
        }

        private bool ReadPort(ushort port, out byte val)
        {
            long r;
            if (ExecOneOut("ioctl_pio_inb", port, out r))
            {
                val = (byte)(r & 0xFFL);
                return true;
            }
            val = 0;
            return false;
        }

        private bool WritePort(ushort port, byte val)
        {
            return ExecNoOut("ioctl_pio_outb", 2, port, val);
        }

        private bool EnsureModuleAndChipDiscoveredUnderIsaLock()
        {
            if (_discovered && _moduleLoaded && _hDevice != IntPtr.Zero && _hDevice != NativeInterop.INVALID_HANDLE_VALUE)
                return _chipKind != SuperIoKind.None && _hmBasePort >= 0x100;

            ulong now = NativeInterop.GetTickCount64();
            if (now < _backoffUntilTick64) return false;

            Close(true);

            string verifyErr;
            byte[] moduleBytes = LoadAndVerifyLpcBin(out verifyErr);
            if (moduleBytes == null)
            {
                _lastDiagnostic = verifyErr;
                _backoffUntilTick64 = now + 20000UL;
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
                _lastDiagnostic = (lastErr == 5) ? "需管理员权限读取主板 Super I/O" : ("PawnIO 未就绪 (Err " + lastErr + ")");
                _backoffUntilTick64 = now + 12000UL;
                return false;
            }

            try
            {
                IntPtr pBin = Marshal.AllocHGlobal(moduleBytes.Length);
                try
                {
                    Marshal.Copy(moduleBytes, 0, pBin, moduleBytes.Length);
                    uint retBytes;
                    if (!NativeInterop.DeviceIoControl(h, IOCTL_PIO_LOAD_BINARY, pBin, (uint)moduleBytes.Length, IntPtr.Zero, 0u, out retBytes, IntPtr.Zero))
                    {
                        _lastDiagnostic = "加载 LpcIO.bin 失败";
                        NativeInterop.CloseHandle(h);
                        _backoffUntilTick64 = now + 15000UL;
                        return false;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(pBin);
                }

                _hDevice = h;
                _pIn = Marshal.AllocHGlobal(MAX_IN_BYTES);
                _pOut = Marshal.AllocHGlobal(MAX_OUT_BYTES);
                _moduleLoaded = true;

                // One-time Super I/O slot scan (0 -> 0x2E, 1 -> 0x4E); guaranteed 0xAA exit in finally!
                ushort[] regPorts = new ushort[] { 0x2E, 0x4E };
                for (int slot = 0; slot < 2; slot++)
                {
                    ushort regPort = regPorts[slot];
                    if (!ExecNoOut("ioctl_select_slot", 1, slot, 0)) continue;

                    bool entered = false;
                    try
                    {
                        if (!WritePort(regPort, 0x87) || !WritePort(regPort, 0x87)) continue;
                        entered = true;

                        long idRaw, revRaw;
                        if (!ExecOneOut("ioctl_superio_inb", 0x20, out idRaw)) continue;
                        if (!ExecOneOut("ioctl_superio_inb", 0x21, out revRaw)) continue;
                        byte chipId = (byte)(idRaw & 0xFF);
                        byte chipRev = (byte)(revRaw & 0xFF);
                        if (chipId == 0x00 || chipId == 0xFF) continue;

                        SuperIoKind detectedKind = SuperIoKind.None;
                        string detectedName = "";
                        if (chipId == 0xD5 && chipRev == 0x92)
                        {
                            detectedKind = _isMsi800SeriesBoard ? SuperIoKind.Nct6687DrMsi800 : SuperIoKind.Nct6687Generic;
                            detectedName = _isMsi800SeriesBoard ? "Nuvoton NCT6687DR" : "Nuvoton NCT6687D";
                        }
                        else if ((chipId == 0xC7 && chipRev == 0x32) || (chipId == 0xD4 && (chipRev == 0x40 || chipRev == 0x41)))
                        {
                            detectedKind = SuperIoKind.Nct6687Generic;
                            detectedName = chipId == 0xC7 ? "Nuvoton NCT6683D" : "Nuvoton NCT6686D";
                        }
                        else if (chipId == 0xC8 || chipId == 0xC9 || chipId == 0xD1 || chipId == 0xD3 || chipId == 0xD4 || chipId == 0xD8
#if UNIVERSAL_EDITION
                              || chipId == 0xB4 || chipId == 0xC3 || chipId == 0xC5
#endif
                        )
                        {
                            detectedKind = SuperIoKind.Nct679xBanked;
                            detectedName = string.Format("Nuvoton NCT67xx (0x{0:X2})", chipId);
                        }

                        if (detectedKind == SuperIoKind.None) continue;

                        // Populate LpcIO.bin's allowed BAR port table in kernel memory (read-only scan of LDN BARs)
                        if (!ExecNoOut("ioctl_find_bars", 0, 0, 0)) continue;
                        if (!ExecNoOut("ioctl_superio_outb", 2, 0x07, 0x0B)) continue;

                        long bar1, bar2;
                        if (!ExecOneOut("ioctl_superio_inw", 0x60, out bar1)) continue;
                        Thread.Sleep(1);
                        if (!ExecOneOut("ioctl_superio_inw", 0x60, out bar2)) continue;
                        if (bar1 != bar2) continue;

                        ushort baseAddr = (ushort)(bar1 & 0xFFFF);
                        if ((baseAddr & 0x07) == 0x05) baseAddr &= 0xFFF8;
                        if (baseAddr < 0x100 || baseAddr == 0xFFFF) continue;

                        _chipKind = detectedKind;
                        _chipName = detectedName;
                        _hmBasePort = baseAddr;
                        _discovered = true;
                        _lastDiagnostic = string.Format("{0} @ 0x{1:X4} 监测就绪", _chipName, _hmBasePort);
                        return true;
                    }
                    finally
                    {
                        if (entered)
                        {
                            try { WritePort(regPort, 0xAA); } catch { }
                        }
                    }
                }

#if UNIVERSAL_EDITION
                // Universal Edition: Safe one-time read-only probe for ITE IT86xx / IT87xx Super I/O (Gigabyte / ASUS / ASRock boards)
                for (int slot = 0; slot < 2; slot++)
                {
                    ushort regPort = regPorts[slot];
                    if (!ExecNoOut("ioctl_select_slot", 1, slot, 0)) continue;
                    bool enteredIte = false;
                    try
                    {
                        byte secondKey = (regPort == 0x2E) ? (byte)0x55 : (byte)0xAA;
                        if (!WritePort(regPort, 0x87) || !WritePort(regPort, 0x01) || !WritePort(regPort, 0x55) || !WritePort(regPort, secondKey))
                            continue;
                        enteredIte = true;

                        long idHi, idLo;
                        if (!ExecOneOut("ioctl_superio_inb", 0x20, out idHi) || !ExecOneOut("ioctl_superio_inb", 0x21, out idLo))
                            continue;
                        ushort iteId = (ushort)(((idHi & 0xFF) << 8) | (idLo & 0xFF));
                        if (iteId != 0x8686 && iteId != 0x8688 && iteId != 0x8689 && iteId != 0x8665
                            && iteId != 0x8655 && iteId != 0x8620 && iteId != 0x8628 && iteId != 0x8728 && iteId != 0x8733)
                            continue;

                        if (!ExecNoOut("ioctl_find_bars", 0, 0, 0)) continue;
                        if (!ExecNoOut("ioctl_superio_outb", 2, 0x07, 0x04)) continue; // LDN 0x04 = Environment Controller
                        long ibar1, ibar2;
                        if (!ExecOneOut("ioctl_superio_inw", 0x60, out ibar1)) continue;
                        Thread.Sleep(1);
                        if (!ExecOneOut("ioctl_superio_inw", 0x60, out ibar2) || ibar1 != ibar2) continue;

                        ushort iteBase = (ushort)(ibar1 & 0xFFFF);
                        if (iteBase < 0x100 || iteBase == 0xFFFF) continue;

                        _chipKind = SuperIoKind.Ite86xxEnv;
                        _chipName = string.Format("ITE IT{0:X4}E", iteId);
                        _hmBasePort = iteBase;
                        _discovered = true;
                        _lastDiagnostic = string.Format("{0} @ 0x{1:X4} 监测就绪", _chipName, _hmBasePort);
                        return true;
                    }
                    finally
                    {
                        if (enteredIte)
                        {
                            try { ExecNoOut("ioctl_superio_outb", 2, 0x02, 0x02); } catch { }
                        }
                    }
                }
#endif

                // Unsupported or absent Super I/O: mark discovered so we do not repeatedly poke LPC slots!
                _discovered = true;
                _chipKind = SuperIoKind.None;
                _lastDiagnostic = "未匹配受支持 Nuvoton Super I/O (已保持静默)";
                Close(true);
                return false;
            }
            catch (Exception ex)
            {
                _lastDiagnostic = "Super I/O 探测异常: " + ex.GetType().Name;
                Close(true);
                _backoffUntilTick64 = now + 20000UL;
                return false;
            }
        }

        private bool TryReadEcByteCooperative(ushort address, out byte val)
        {
            val = 0;
            ushort pagePort = (ushort)(_hmBasePort + EC_PAGE_OFFSET);
            ushort idxPort = (ushort)(_hmBasePort + EC_INDEX_OFFSET);
            ushort dataPort = (ushort)(_hmBasePort + EC_DATA_OFFSET);

            // Cooperative non-forcing wait (<= 20ms): NEVER overwrite EC_SPACE_PAGE_SELECT if another tool/firmware holds it!
            byte access = 0;
            bool ready = false;
            for (int spin = 0; spin < 20; spin++)
            {
                if (!ReadPort(pagePort, out access)) return false;
                if (access == EC_SPACE_PAGE_SELECT)
                {
                    ready = true;
                    break;
                }
                Thread.Sleep(1);
            }
            if (!ready) return false;

            byte page = (byte)(address >> 8);
            byte index = (byte)(address & 0xFF);
            try
            {
                if (!WritePort(pagePort, page)) return false;
                if (!WritePort(idxPort, index)) return false;
                if (!ReadPort(dataPort, out val)) return false;
                return true;
            }
            finally
            {
                try { WritePort(pagePort, EC_SPACE_PAGE_SELECT); } catch { }
            }
        }

        private bool TryReadEcWordBigEndian(ushort address, out int wordVal)
        {
            wordVal = 0;
            byte hi, lo;
            if (!TryReadEcByteCooperative(address, out hi)) return false;
            if (!TryReadEcByteCooperative((ushort)(address + 1), out lo)) return false;
            wordVal = (hi << 8) | lo;
            return true;
        }

        private bool TryReadEcVoltageRaw(ushort address, out double rawVolts)
        {
            rawVolts = 0.0;
            byte hi, lo;
            if (!TryReadEcByteCooperative(address, out hi)) return false;
            if (!TryReadEcByteCooperative((ushort)(address + 1), out lo)) return false;
            if (hi == 0xFF && lo == 0xFF) return false;
            int mv = (16 * hi) + (lo >> 4);
            if (mv <= 0) return false;
            rawVolts = mv * 0.001;
            return true;
        }

        private bool TryReadEcHalfDegTemp(ushort address, out double tempC)
        {
            tempC = 0.0;
            byte intByte, fracByte;
            if (!TryReadEcByteCooperative(address, out intByte)) return false;
            if (!TryReadEcByteCooperative((ushort)(address + 1), out fracByte)) return false;
            if (intByte == 0x00 || intByte == 0xFF || intByte == 0x7F || intByte == 0x80) return false;
            int signedInt = unchecked((sbyte)intByte);
            double t = signedInt + 0.5 * ((fracByte >> 7) & 0x01);
            if (t <= 5.0 || t >= 125.0) return false;
            tempC = t;
            return true;
        }

        private bool TryReadBankedByte(ushort address, out byte val)
        {
            val = 0;
            ushort addrPort = (ushort)(_hmBasePort + BANK_ADDR_OFFSET);
            ushort dataPort = (ushort)(_hmBasePort + BANK_DATA_OFFSET);
            byte bank = (byte)(address >> 8);
            byte reg = (byte)(address & 0xFF);
            if (!WritePort(addrPort, BANK_SELECT_REG)) return false;
            if (!WritePort(dataPort, bank)) return false;
            if (!WritePort(addrPort, reg)) return false;
            return ReadPort(dataPort, out val);
        }

        public bool TrySample(out SuperIoSnapshot snap)
        {
            snap = new SuperIoSnapshot();
            snap.BoardProduct = _boardProduct;

            if (!PawnIoNvidiaHotSpot.IsPawnIoDriverInstalled())
                return false;

            ulong now = NativeInterop.GetTickCount64();
            if (now < _backoffUntilTick64) return false;

            if (_isaMutex == null)
            {
                _isaMutex = PawnIoNvidiaHotSpot.OpenOrCreateHardwareMutex("Global\\Access_ISABUS.HTP.Method");
            }
            if (_isaMutex == null) return false;

            bool locked = false;
            try
            {
                try { locked = _isaMutex.WaitOne(80); } catch (AbandonedMutexException) { locked = true; }
                if (!locked)
                {
                    _lastDiagnostic = "ISA 互斥忙，本拍跳过";
                    return false;
                }

                if (!EnsureModuleAndChipDiscoveredUnderIsaLock())
                    return false;

                snap.ChipName = _chipName;
                snap.BasePort = _hmBasePort;

                if (_chipKind == SuperIoKind.Nct6687DrMsi800 || _chipKind == SuperIoKind.Nct6687Generic)
                {
                    // Zero-disturbance initialization check: ONLY read 0x180, NEVER write 0x180 or 0x1BB..0x1BF!
                    byte initReg;
                    if (!TryReadEcByteCooperative(0x180, out initReg))
                    {
                        _consecutiveErrors++;
                        if (_consecutiveErrors >= 5) _backoffUntilTick64 = now + 8000UL;
                        return false;
                    }
                    _consecutiveErrors = 0;

                    bool isMsi800 = (_chipKind == SuperIoKind.Nct6687DrMsi800);

                    // 1. Cooling Tachometers (CPU Fan, AIO Pump, System Fans)
                    int cpuRpm;
                    if (TryReadEcWordBigEndian(0x140, out cpuRpm) && cpuRpm >= 0 && cpuRpm < 9500)
                    {
                        byte dutyRaw;
                        int dutyPct = TryReadEcByteCooperative(0x160, out dutyRaw) ? (int)Math.Round(dutyRaw / 2.55) : -1;
                        if (cpuRpm > 0 || dutyPct > 0)
                        {
                            snap.HasCpuFan = true;
                            snap.CpuFanRpm = cpuRpm;
                            snap.CpuFanDutyPct = Math.Max(0, Math.Min(100, dutyPct));
                        }
                    }

                    int pumpRpm;
                    if (TryReadEcWordBigEndian(0x142, out pumpRpm) && pumpRpm >= 0 && pumpRpm < 12000)
                    {
                        byte pDutyRaw;
                        int pDutyPct = TryReadEcByteCooperative(0x161, out pDutyRaw) ? (int)Math.Round(pDutyRaw / 2.55) : -1;
                        if (pumpRpm > 0 || pDutyPct > 0)
                        {
                            snap.HasAioPump = true;
                            snap.AioPumpRpm = pumpRpm;
                            snap.AioPumpDutyPct = Math.Max(0, Math.Min(100, pDutyPct));
                        }
                    }

                    if (isMsi800)
                    {
                        int ezRpm;
                        if (TryReadEcWordBigEndian(0x146, out ezRpm) && ezRpm > 0 && ezRpm < 9500)
                        {
                            snap.HasEzConnFan = true;
                            snap.EzConnFanRpm = ezRpm;
                        }
                    }

                    ushort[] sysRegs = isMsi800 ? Nct6687DrSysFanRegs : Nct6687GenericSysFanRegs;
                    snap.SysFanRpms = new int[6];
                    int activeSys = 0;
                    int minSys = int.MaxValue;
                    int maxSys = 0;
                    for (int i = 0; i < 6; i++)
                    {
                        int sRpm;
                        if (TryReadEcWordBigEndian(sysRegs[i], out sRpm) && sRpm > 0 && sRpm < 9500)
                        {
                            snap.SysFanRpms[i] = sRpm;
                            activeSys++;
                            if (sRpm < minSys) minSys = sRpm;
                            if (sRpm > maxSys) maxSys = sRpm;
                        }
                        else if (isMsi800)
                        {
                            byte sDuty;
                            if (TryReadEcByteCooperative(Nct6687DrSysPwmRegs[i], out sDuty) && sDuty == 0)
                            {
                                snap.SysFanRpms[i] = 0;
                            }
                            else
                            {
                                snap.SysFanRpms[i] = -1;
                            }
                        }
                        else
                        {
                            snap.SysFanRpms[i] = -1;
                        }
                    }
                    snap.ActiveSysFanCount = activeSys;
                    snap.SysFanMinRpm = activeSys > 0 ? minSys : 0;
                    snap.SysFanMaxRpm = activeSys > 0 ? maxSys : 0;

                    // 2. Motherboard Temperatures (System 0x102, VRM MOS 0x104, Chipset 0x106, Socket 0x108)
                    double tSys, tMos, tPch, tSock;
                    if (TryReadEcHalfDegTemp(0x102, out tSys)) { snap.HasMoboSysTemp = true; snap.MoboSysTempC = tSys; }
                    if (TryReadEcHalfDegTemp(0x104, out tMos)) { snap.HasMoboMosTemp = true; snap.MoboMosTempC = tMos; }
                    if (TryReadEcHalfDegTemp(0x106, out tPch)) { snap.HasMoboPchTemp = true; snap.MoboPchTempC = tPch; }
                    if (isMsi800 && TryReadEcHalfDegTemp(0x108, out tSock)) { snap.HasCpuSocketTemp = true; snap.CpuSocketTempC = tSock; }

                    // 3. Voltage Rails: Gate named board-specific rails strictly on verified board + chip identity!
                    double raw12, raw5, raw3v3;
                    if (TryReadEcVoltageRaw(0x120, out raw12))
                    {
                        double v12 = Math.Round(raw12 * 12.0, 3);
                        if (v12 >= 9.0 && v12 <= 15.0) { snap.HasMobo12V = true; snap.Mobo12V = v12; }
                    }
                    if (TryReadEcVoltageRaw(0x122, out raw5))
                    {
                        double v5 = Math.Round(raw5 * 5.0, 3);
                        if (v5 >= 3.8 && v5 <= 6.2) { snap.HasMobo5V = true; snap.Mobo5V = v5; }
                    }
                    if (TryReadEcVoltageRaw(0x130, out raw3v3))
                    {
                        double v33 = Math.Round(raw3v3, 3);
                        if (v33 >= 2.5 && v33 <= 4.0) { snap.HasMobo3V3 = true; snap.Mobo3V3 = v33; }
                    }

                    if (_isMsiX870ETomahawkFamily && isMsi800)
                    {
                        // Verified MSI X870E (MS-7E59 / NCT6687DR) divider map:
                        // 0x124 = CPU NB/SoC (x1), 0x126 = DIMM VDD (x2), 0x128 = CPU Vcore (x1), 0x12A = Chipset (x1)
                        double rawSoc, rawDimm, rawVcore;
                        if (TryReadEcVoltageRaw(0x124, out rawSoc) && rawSoc >= 0.45 && rawSoc <= 1.60)
                        {
                            snap.HasCpuSocVolt = true;
                            snap.CpuSocVoltV = Math.Round(rawSoc, 3);
                        }
                        if (TryReadEcVoltageRaw(0x126, out rawDimm))
                        {
                            double vDimm = Math.Round(rawDimm * 2.0, 3);
                            if (vDimm >= 0.90 && vDimm <= 1.95)
                            {
                                snap.HasDramVdd = true;
                                snap.DramVddV = vDimm;
                            }
                        }
                        if (TryReadEcVoltageRaw(0x128, out rawVcore) && rawVcore >= 0.25 && rawVcore <= 1.75)
                        {
                            snap.HasCpuVcore = true;
                            snap.CpuVcoreV = Math.Round(rawVcore, 3);
                        }
                    }

                    snap.Available = snap.HasCpuFan || snap.HasAioPump || snap.ActiveSysFanCount > 0
                                  || snap.HasMobo12V || snap.HasMoboSysTemp;
                    return snap.Available;
                }
                else if (_chipKind == SuperIoKind.Nct679xBanked)
                {
                    // Portable pure read-only fallback for standard banked NCT679xD boards
                    snap.SysFanRpms = new int[6];
                    for (int z = 0; z < 6; z++) snap.SysFanRpms[z] = -1;

                    int activeSys = 0;
                    int minSys = int.MaxValue;
                    int maxSys = 0;
                    for (int f = 0; f < Nct679xFanCountRegs.Length && f < 7; f++)
                    {
                        byte fHi, fLo;
                        if (!TryReadBankedByte(Nct679xFanCountRegs[f], out fHi)) continue;
                        if (!TryReadBankedByte((ushort)(Nct679xFanCountRegs[f] + 1), out fLo)) continue;
                        int cnt = (fHi << 5) | (fLo & 0x1F);
                        int rpm = (cnt >= 0x15 && cnt < 0x1FFF) ? (int)Math.Round(1350000.0 / cnt) : 0;
                        if (f == 0 && rpm > 0)
                        {
                            snap.HasCpuFan = true;
                            snap.CpuFanRpm = rpm;
                        }
                        else if (f == 1 && rpm > 0)
                        {
                            snap.HasAioPump = true;
                            snap.AioPumpRpm = rpm;
                        }
                        else if (f >= 2 && (f - 2) < 6 && rpm > 0)
                        {
                            snap.SysFanRpms[f - 2] = rpm;
                            activeSys++;
                            if (rpm < minSys) minSys = rpm;
                            if (rpm > maxSys) maxSys = rpm;
                        }
                    }
                    snap.ActiveSysFanCount = activeSys;
                    snap.SysFanMinRpm = activeSys > 0 ? minSys : 0;
                    snap.SysFanMaxRpm = activeSys > 0 ? maxSys : 0;

                    byte sysTin;
                    if (TryReadBankedByte(0x027, out sysTin))
                    {
                        int st = unchecked((sbyte)sysTin);
                        if (st > 5 && st < 115) { snap.HasMoboSysTemp = true; snap.MoboSysTempC = st; }
                    }
                    byte avccRaw;
                    if (TryReadBankedByte(0x482, out avccRaw) && avccRaw > 0)
                    {
                        double v33 = Math.Round(avccRaw * 0.016, 3);
                        if (v33 >= 2.8 && v33 <= 3.8) { snap.HasMobo3V3 = true; snap.Mobo3V3 = v33; }
                    }

                    snap.Available = snap.HasCpuFan || snap.HasAioPump || snap.ActiveSysFanCount > 0 || snap.HasMoboSysTemp;
                    return snap.Available;
                }
#if UNIVERSAL_EDITION
                else if (_chipKind == SuperIoKind.Ite86xxEnv)
                {
                    // Pure read-only ITE IT86xx/IT87xx Environment Controller (addr = base+5, data = base+6)
                    ushort iAddr = (ushort)(_hmBasePort + 5);
                    ushort iData = (ushort)(_hmBasePort + 6);
                    snap.SysFanRpms = new int[6];
                    for (int z = 0; z < 6; z++) snap.SysFanRpms[z] = -1;

                    byte[] fanLoRegs = new byte[] { 0x0D, 0x0E, 0x0F, 0x80, 0x82 };
                    byte[] fanHiRegs = new byte[] { 0x18, 0x19, 0x1A, 0x81, 0x83 };
                    int activeSys = 0, minSys = int.MaxValue, maxSys = 0;
                    for (int f = 0; f < fanLoRegs.Length; f++)
                    {
                        byte lo, hi;
                        if (!WritePort(iAddr, fanLoRegs[f]) || !ReadPort(iData, out lo)) continue;
                        if (!WritePort(iAddr, fanHiRegs[f]) || !ReadPort(iData, out hi)) continue;
                        int cnt = (hi << 8) | lo;
                        int rpm = (cnt > 0x10 && cnt < 0xFFFF) ? (int)Math.Round(1350000.0 / (cnt * 2.0)) : 0;
                        if (rpm <= 0 || rpm >= 9500) continue;
                        if (f == 0) { snap.HasCpuFan = true; snap.CpuFanRpm = rpm; }
                        else if (f == 1) { snap.HasAioPump = true; snap.AioPumpRpm = rpm; }
                        else if ((f - 2) < 6)
                        {
                            snap.SysFanRpms[f - 2] = rpm;
                            activeSys++;
                            if (rpm < minSys) minSys = rpm;
                            if (rpm > maxSys) maxSys = rpm;
                        }
                    }
                    snap.ActiveSysFanCount = activeSys;
                    snap.SysFanMinRpm = activeSys > 0 ? minSys : 0;
                    snap.SysFanMaxRpm = activeSys > 0 ? maxSys : 0;

                    byte tin1, tin2;
                    if (WritePort(iAddr, 0x29) && ReadPort(iData, out tin1))
                    {
                        int t1 = unchecked((sbyte)tin1);
                        if (t1 > 5 && t1 < 115) { snap.HasMoboSysTemp = true; snap.MoboSysTempC = t1; }
                    }
                    if (WritePort(iAddr, 0x2A) && ReadPort(iData, out tin2))
                    {
                        int t2 = unchecked((sbyte)tin2);
                        if (t2 > 5 && t2 < 118) { snap.HasMoboMosTemp = true; snap.MoboMosTempC = t2; }
                    }
                    snap.Available = snap.HasCpuFan || snap.HasAioPump || snap.ActiveSysFanCount > 0 || snap.HasMoboSysTemp;
                    return snap.Available;
                }
#endif

                return false;
            }
            catch
            {
                _backoffUntilTick64 = now + 10000UL;
                return false;
            }
            finally
            {
                if (locked && _isaMutex != null)
                {
                    try { _isaMutex.ReleaseMutex(); } catch { }
                }
            }
        }

        public void ResetBackoff()
        {
            _backoffUntilTick64 = 0UL;
            _consecutiveErrors = 0;
            if (_chipKind == SuperIoKind.None)
            {
                _discovered = false;
            }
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
            if (_isaMutex != null)
            {
                try { _isaMutex.Dispose(); } catch { }
                _isaMutex = null;
            }
        }
    }
}
