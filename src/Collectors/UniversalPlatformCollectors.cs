#if UNIVERSAL_EDITION
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace PulseGuard
{
    /// <summary>
    /// Universal Edition (全机型通用版) cross-vendor hardware collectors:
    /// 1) PawnIoIntelMsr: SHA-256 verified signed IntelMSR.bin reader for Intel Core / Core Ultra / Xeon (Temp, RAPL Power, VID Vcore);
    /// 2) UniversalAcpiAndBatteryCollector: Laptop battery charge/rate/capacity (Win32 Power APIs) + ACPI Thermal Zone PDH fallback;
    /// 3) UniversalGpuCollector: AMD Radeon ADL2 PMLog (Core/HotSpot/VRAM Temp, Clock, Power, Fan) + WDDM 2.x PDH 3D/VRAM for Intel Arc/Iris/UHD & AMD GPUs.
    /// Compiled ONLY when UNIVERSAL_EDITION is defined — zero footprint in Dedicated Edition.
    /// </summary>
    internal sealed class PawnIoIntelMsr : IDisposable
    {
        private const uint DEVICE_TYPE_PIO = 41394u << 16;
        private const uint IOCTL_PIO_LOAD_BINARY = DEVICE_TYPE_PIO | (0x821u << 2);
        private const uint IOCTL_PIO_EXECUTE_FN = DEVICE_TYPE_PIO | (0x841u << 2);
        private const int FN_NAME_LENGTH = 32;
        private const int IN_BYTE_LEN = FN_NAME_LENGTH + sizeof(long);
        private const int OUT_BYTE_LEN = sizeof(long);

        private const uint MSR_IA32_PERF_STATUS = 0x00000198u;
        private const uint MSR_IA32_THERM_STATUS = 0x0000019Cu;
        private const uint MSR_TEMPERATURE_TARGET = 0x000001A2u;
        private const uint MSR_IA32_PACKAGE_THERM_STATUS = 0x000001B1u;
        private const uint MSR_RAPL_POWER_UNIT = 0x00000606u;
        private const uint MSR_PKG_ENERGY_STATUS = 0x00000611u;
        private const uint MSR_PP0_ENERGY_STATUS = 0x00000639u;

        private const int ExpectedBinLength = 5324;
        private const string ExpectedBinSha256 = "d6ed85d65ab17a22f813ef98207d6d537155ee2ded5976a21cb48413c9b92e5f";

        private static byte[] _verifiedModule;
        private static bool _moduleVerifyFailed;

        private readonly bool _isIntelCpu;
        private IntPtr _hDevice = NativeInterop.INVALID_HANDLE_VALUE;
        private IntPtr _pIn = IntPtr.Zero;
        private IntPtr _pOut = IntPtr.Zero;
        private bool _moduleLoaded;
        private ulong _backoffUntilTick64;
        private double _tjMaxC;
        private double _raplEnergyUnitJoules;
        private bool _hasPrevRapl;
        private uint _prevPkgEnergyRaw;
        private uint _prevPp0EnergyRaw;
        private ulong _prevRaplTick64;
        private double _lastPkgPowerW;
        private double _lastCorePowerW;

        public PawnIoIntelMsr()
        {
            _isIntelCpu = DetectGenuineIntel();
        }

        public bool IsIntelCpu
        {
            get { return _isIntelCpu; }
        }

        private static bool DetectGenuineIntel()
        {
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (rk == null) return false;
                    string vendor = rk.GetValue("VendorIdentifier") as string;
                    return !string.IsNullOrEmpty(vendor) && vendor.IndexOf("GenuineIntel", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        private static byte[] LoadAndVerifyModule()
        {
            if (_verifiedModule != null) return _verifiedModule;
            if (_moduleVerifyFailed) return null;

            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates = new string[]
                {
                    Path.Combine(baseDir, "IntelMSR.bin"),
                    Path.Combine(baseDir, @"Resources\IntelMSR.bin")
                };

                for (int i = 0; i < candidates.Length; i++)
                {
                    string full = Path.GetFullPath(candidates[i]);
                    if (!File.Exists(full)) continue;

                    FileInfo fi = new FileInfo(full);
                    if (fi.Length != ExpectedBinLength)
                    {
                        _moduleVerifyFailed = true;
                        return null;
                    }

                    byte[] raw = File.ReadAllBytes(full);
                    if (raw.Length != ExpectedBinLength)
                    {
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
                            _moduleVerifyFailed = true;
                            return null;
                        }
                    }

                    _verifiedModule = raw;
                    return _verifiedModule;
                }
            }
            catch { }
            return null;
        }

        private bool EnsureLoaded()
        {
            if (_moduleLoaded && _hDevice != IntPtr.Zero && _hDevice != NativeInterop.INVALID_HANDLE_VALUE)
                return true;

            ulong now = NativeInterop.GetTickCount64();
            if (now < _backoffUntilTick64) return false;

            Close(true);
            byte[] moduleBytes = LoadAndVerifyModule();
            if (moduleBytes == null)
            {
                _backoffUntilTick64 = now + 20000UL;
                return false;
            }

            string[] devPaths = new string[] { @"\\?\GLOBALROOT\Device\PawnIO", @"\\.\PawnIO" };
            IntPtr h = NativeInterop.INVALID_HANDLE_VALUE;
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
            }

            if (h == IntPtr.Zero || h == NativeInterop.INVALID_HANDLE_VALUE)
            {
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
                        NativeInterop.CloseHandle(h);
                        _backoffUntilTick64 = now + 15000UL;
                        return false;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(pBin);
                }

                _pIn = Marshal.AllocHGlobal(IN_BYTE_LEN);
                _pOut = Marshal.AllocHGlobal(OUT_BYTE_LEN);
                for (int z = 0; z < IN_BYTE_LEN; z++) Marshal.WriteByte(_pIn, z, 0);
                byte[] fnAscii = Encoding.ASCII.GetBytes("ioctl_read_msr");
                Marshal.Copy(fnAscii, 0, _pIn, Math.Min(FN_NAME_LENGTH - 1, fnAscii.Length));
                _hDevice = h;
                _moduleLoaded = true;

                ulong tTarget;
                if (TryReadMsrRaw(MSR_TEMPERATURE_TARGET, out tTarget))
                {
                    uint tj = (uint)((tTarget >> 16) & 0xFFUL);
                    if (tj >= 75u && tj <= 120u) _tjMaxC = tj;
                }
                if (_tjMaxC <= 0.0) _tjMaxC = 100.0;

                ulong raplUnit;
                if (TryReadMsrRaw(MSR_RAPL_POWER_UNIT, out raplUnit))
                {
                    int esu = (int)((raplUnit >> 8) & 0x1FUL);
                    if (esu > 0 && esu < 31) _raplEnergyUnitJoules = 1.0 / (1 << esu);
                }
                return true;
            }
            catch
            {
                Close(true);
                _backoffUntilTick64 = now + 15000UL;
                return false;
            }
        }

        private bool TryReadMsrRaw(uint msrIndex, out ulong val)
        {
            val = 0UL;
            if (!_moduleLoaded || _hDevice == IntPtr.Zero || _hDevice == NativeInterop.INVALID_HANDLE_VALUE)
                return false;

            Marshal.WriteInt64(_pIn, FN_NAME_LENGTH, (long)msrIndex);
            Marshal.WriteInt64(_pOut, 0, 0L);
            uint bytesRet;
            if (!NativeInterop.DeviceIoControl(
                _hDevice, IOCTL_PIO_EXECUTE_FN,
                _pIn, (uint)IN_BYTE_LEN,
                _pOut, (uint)OUT_BYTE_LEN,
                out bytesRet, IntPtr.Zero) || bytesRet < 8u)
            {
                return false;
            }
            val = unchecked((ulong)Marshal.ReadInt64(_pOut, 0));
            return true;
        }

        public bool TrySampleIntel(
            ulong nowMonoMs,
            out bool hasTemp, out double pkgTempC,
            out bool hasPower, out double pkgPowerW, out double corePowerW,
            out bool hasVcore, out double vcoreV)
        {
            hasTemp = false; pkgTempC = 0.0;
            hasPower = false; pkgPowerW = 0.0; corePowerW = 0.0;
            hasVcore = false; vcoreV = 0.0;

            if (!_isIntelCpu || !PawnIoNvidiaHotSpot.IsPawnIoDriverInstalled())
                return false;

            if (!EnsureLoaded())
                return false;

            // 1. Intel Package Digital Thermal Sensor (0x1B1, fallback Core 0 DTS 0x19C)
            ulong thermVal;
            if (TryReadMsrRaw(MSR_IA32_PACKAGE_THERM_STATUS, out thermVal) && (thermVal & 0x80000000UL) != 0UL)
            {
                int delta = (int)((thermVal >> 16) & 0x7FUL);
                double t = _tjMaxC - delta;
                if (t > 5.0 && t < 125.0) { hasTemp = true; pkgTempC = t; }
            }
            if (!hasTemp && TryReadMsrRaw(MSR_IA32_THERM_STATUS, out thermVal) && (thermVal & 0x80000000UL) != 0UL)
            {
                int delta = (int)((thermVal >> 16) & 0x7FUL);
                double t = _tjMaxC - delta;
                if (t > 5.0 && t < 125.0) { hasTemp = true; pkgTempC = t; }
            }

            // 2. Intel RAPL Package & PP0 Core Energy Delta (wrap-safe 32-bit counter)
            ulong pkgERaw;
            if (_raplEnergyUnitJoules > 0.0 && TryReadMsrRaw(MSR_PKG_ENERGY_STATUS, out pkgERaw))
            {
                uint curPkg = unchecked((uint)(pkgERaw & 0xFFFFFFFFUL));
                ulong pp0ERaw;
                uint curPp0 = TryReadMsrRaw(MSR_PP0_ENERGY_STATUS, out pp0ERaw) ? unchecked((uint)(pp0ERaw & 0xFFFFFFFFUL)) : 0u;

                if (_hasPrevRapl && nowMonoMs > _prevRaplTick64)
                {
                    double dtSec = (nowMonoMs - _prevRaplTick64) / 1000.0;
                    if (dtSec >= 0.25 && dtSec <= 15.0)
                    {
                        uint dPkg = unchecked(curPkg - _prevPkgEnergyRaw);
                        double pw = (dPkg * _raplEnergyUnitJoules) / dtSec;
                        if (pw >= 0.2 && pw <= 450.0)
                        {
                            _lastPkgPowerW = Math.Round(pw, 1);
                            uint dPp0 = unchecked(curPp0 - _prevPp0EnergyRaw);
                            double cw = (dPp0 * _raplEnergyUnitJoules) / dtSec;
                            _lastCorePowerW = (cw >= 0.0 && cw <= pw + 5.0) ? Math.Round(cw, 1) : 0.0;
                        }
                    }
                }
                _prevPkgEnergyRaw = curPkg;
                _prevPp0EnergyRaw = curPp0;
                _prevRaplTick64 = nowMonoMs;
                _hasPrevRapl = true;

                if (_lastPkgPowerW > 0.0)
                {
                    hasPower = true;
                    pkgPowerW = _lastPkgPowerW;
                    corePowerW = _lastCorePowerW;
                }
            }

            // 3. Intel Core VID Voltage (IA32_PERF_STATUS[47:32] / 8192.0)
            ulong perfStat;
            if (TryReadMsrRaw(MSR_IA32_PERF_STATUS, out perfStat))
            {
                uint vid = (uint)((perfStat >> 32) & 0xFFFFUL);
                if (vid > 0u)
                {
                    double v = vid / 8192.0;
                    if (v >= 0.45 && v <= 1.72)
                    {
                        hasVcore = true;
                        vcoreV = Math.Round(v, 3);
                    }
                }
            }

            return hasTemp || hasPower || hasVcore;
        }

        public void ResetBackoff()
        {
            _backoffUntilTick64 = 0UL;
        }

        public void Close(bool freeBuffers)
        {
            _moduleLoaded = false;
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
        }
    }

    internal sealed class UniversalAcpiAndBatteryCollector : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_BATTERY_STATE
        {
            [MarshalAs(UnmanagedType.U1)] public bool AcOnLine;
            [MarshalAs(UnmanagedType.U1)] public bool BatteryPresent;
            [MarshalAs(UnmanagedType.U1)] public bool Charging;
            [MarshalAs(UnmanagedType.U1)] public bool Discharging;
            public byte Spare0;
            public byte Spare1;
            public byte Spare2;
            public byte Tag;
            public uint MaxCapacity;
            public uint RemainingCapacity;
            public int Rate; // mW (negative when discharging, positive when charging)
            public uint EstimatedTime;
            public uint DefaultAlert1;
            public uint DefaultAlert2;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint CallNtPowerInformation(
            int InformationLevel,
            IntPtr lpInputBuffer,
            uint nInputBufferSize,
            out SYSTEM_BATTERY_STATE lpOutputBuffer,
            uint nOutputBufferSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhExpandWildCardPathW(
            string szDataSource,
            string szWildCardPath,
            char[] mszExpandedPathList,
            ref uint pcchPathListLength,
            uint dwFlags);

        private const int SystemBatteryStateLevel = 5;

        private IntPtr _tzQuery = IntPtr.Zero;
        private readonly List<IntPtr> _tzHighPrecCounters = new List<IntPtr>();
        private readonly List<IntPtr> _tzKelvinCounters = new List<IntPtr>();
        private bool _tzInitialized;
        private ulong _lastBatPollTick64;
        private bool _cachedHasBat;
        private bool _cachedAcOnline;
        private double _cachedBatPct;
        private double _cachedBatRateW;
        private double _cachedBatFullWh;

        public void SampleBattery(ulong nowMonoMs, TelemetryPoint pt)
        {
            if (pt == null) return;
            if (_lastBatPollTick64 == 0UL || (nowMonoMs - _lastBatPollTick64) >= 2000UL)
            {
                _lastBatPollTick64 = nowMonoMs;
                try
                {
                    SYSTEM_POWER_STATUS sps;
                    if (GetSystemPowerStatus(out sps) && (sps.BatteryFlag & 128) == 0 && sps.BatteryFlag != 255)
                    {
                        _cachedHasBat = true;
                        _cachedAcOnline = (sps.ACLineStatus == 1);
                        if (sps.BatteryLifePercent <= 100) _cachedBatPct = sps.BatteryLifePercent;

                        SYSTEM_BATTERY_STATE sbs;
                        uint st = CallNtPowerInformation(
                            SystemBatteryStateLevel,
                            IntPtr.Zero, 0u,
                            out sbs, (uint)Marshal.SizeOf(typeof(SYSTEM_BATTERY_STATE)));
                        if (st == 0u && sbs.BatteryPresent)
                        {
                            _cachedAcOnline = sbs.AcOnLine;
                            if (sbs.MaxCapacity > 0u && sbs.RemainingCapacity <= sbs.MaxCapacity * 2u)
                            {
                                _cachedBatFullWh = Math.Round(sbs.MaxCapacity / 1000.0, 1);
                                double calcPct = (sbs.RemainingCapacity * 100.0) / sbs.MaxCapacity;
                                if (calcPct >= 0.0 && calcPct <= 100.0)
                                    _cachedBatPct = Math.Round(calcPct, 1);
                            }
                            if (sbs.Rate != int.MinValue && Math.Abs(sbs.Rate) < 350000)
                            {
                                _cachedBatRateW = Math.Round(Math.Abs(sbs.Rate) / 1000.0, 1);
                            }
                        }
                    }
                    else
                    {
                        _cachedHasBat = false;
                    }
                }
                catch { }
            }

            if (_cachedHasBat)
            {
                pt.HasBattery = true;
                pt.BatteryAcOnline = _cachedAcOnline;
                pt.BatteryChargePct = _cachedBatPct;
                pt.BatteryRateWatts = _cachedBatRateW;
                pt.BatteryFullWh = _cachedBatFullWh;
            }
        }

        private void EnsureThermalZoneQuery()
        {
            if (_tzInitialized) return;
            _tzInitialized = true;
            try
            {
                IntPtr q;
                if (NativeInterop.PdhOpenQueryW(IntPtr.Zero, IntPtr.Zero, out q) != 0u) return;
                _tzQuery = q;

                AddExpandedCounters(q, "\\Thermal Zone Information(*)\\High Precision Temperature", _tzHighPrecCounters);
                if (_tzHighPrecCounters.Count == 0)
                {
                    AddExpandedCounters(q, "\\Thermal Zone Information(*)\\Temperature", _tzKelvinCounters);
                }

                if (_tzHighPrecCounters.Count > 0 || _tzKelvinCounters.Count > 0)
                {
                    NativeInterop.PdhCollectQueryData(_tzQuery);
                }
            }
            catch { }
        }

        private static void AddExpandedCounters(IntPtr q, string wildcard, List<IntPtr> dest)
        {
            uint len = 0;
            PdhExpandWildCardPathW(null, wildcard, null, ref len, 0);
            if (len == 0 || len > 32768u) return;
            char[] buf = new char[len + 2];
            if (PdhExpandWildCardPathW(null, wildcard, buf, ref len, 0) != 0u) return;

            int start = 0;
            for (int i = 0; i < buf.Length; i++)
            {
                if (buf[i] == '\0')
                {
                    if (i > start)
                    {
                        string path = new string(buf, start, i - start);
                        IntPtr hc;
                        if (NativeInterop.PdhAddEnglishCounterW(q, path, IntPtr.Zero, out hc) == 0u && hc != IntPtr.Zero)
                            dest.Add(hc);
                    }
                    start = i + 1;
                    if (start < buf.Length && buf[start] == '\0') break;
                }
            }
        }

        public bool TryReadAcpiThermalZoneTempC(out double maxZoneTempC)
        {
            maxZoneTempC = 0.0;
            EnsureThermalZoneQuery();
            if (_tzQuery == IntPtr.Zero || (_tzHighPrecCounters.Count == 0 && _tzKelvinCounters.Count == 0))
                return false;

            try
            {
                if (NativeInterop.PdhCollectQueryData(_tzQuery) != 0u) return false;
                double best = 0.0;

                for (int i = 0; i < _tzHighPrecCounters.Count; i++)
                {
                    NativeInterop.PDH_FMT_COUNTERVALUE_DOUBLE cv;
                    if (NativeInterop.PdhGetFormattedCounterValue(_tzHighPrecCounters[i], NativeInterop.PDH_FMT_DOUBLE, IntPtr.Zero, out cv) == 0u && cv.CStatus <= 1u)
                    {
                        double c = (cv.DoubleValue >= 2500.0 && cv.DoubleValue <= 4000.0)
                            ? ((cv.DoubleValue / 10.0) - 273.15)
                            : ((cv.DoubleValue >= 250.0 && cv.DoubleValue <= 400.0) ? (cv.DoubleValue - 273.15) : 0.0);
                        if (c > 8.0 && c < 118.0 && c > best) best = c;
                    }
                }

                for (int i = 0; i < _tzKelvinCounters.Count; i++)
                {
                    NativeInterop.PDH_FMT_COUNTERVALUE_DOUBLE cv;
                    if (NativeInterop.PdhGetFormattedCounterValue(_tzKelvinCounters[i], NativeInterop.PDH_FMT_DOUBLE, IntPtr.Zero, out cv) == 0u && cv.CStatus <= 1u)
                    {
                        double c = (cv.DoubleValue >= 250.0 && cv.DoubleValue <= 400.0)
                            ? (cv.DoubleValue - 273.15)
                            : ((cv.DoubleValue >= 2500.0 && cv.DoubleValue <= 4000.0) ? ((cv.DoubleValue / 10.0) - 273.15) : 0.0);
                        if (c > 8.0 && c < 118.0 && c > best) best = c;
                    }
                }

                if (best > 8.0)
                {
                    maxZoneTempC = Math.Round(best, 1);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public void Dispose()
        {
            if (_tzQuery != IntPtr.Zero)
            {
                try { NativeInterop.PdhCloseQuery(_tzQuery); } catch { }
                _tzQuery = IntPtr.Zero;
            }
        }
    }

    internal sealed class UniversalWddmAndAdlGpuCollector : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhExpandWildCardPathW(
            string szDataSource,
            string szWildCardPath,
            char[] mszExpandedPathList,
            ref uint pcchPathListLength,
            uint dwFlags);

        // AMD Display Library (ADL2) lightweight P/Invoke for Radeon RX / Radeon 780M/890M GPUs
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr AdlMainMallocCallback(int size);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2MainControlCreateDelegate(AdlMainMallocCallback callback, int enumConnectedAdapters, out IntPtr context);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2MainControlDestroyDelegate(IntPtr context);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2AdapterNumberOfAdaptersGetDelegate(IntPtr context, out int numAdapters);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2NewQueryPmLogDataGetDelegate(IntPtr context, int adapterIndex, IntPtr pmLogDataOutput);

        private static readonly AdlMainMallocCallback SharedAdlMalloc = AdlAllocCallback;

        private static IntPtr AdlAllocCallback(int size)
        {
            return Marshal.AllocHGlobal(Math.Max(16, size));
        }

        private string _adapterName = "";
        private double _adapterVramTotalMB;
        private bool _isAmdVendor;
        private bool _discovered;

        private IntPtr _hAdlDll = IntPtr.Zero;
        private IntPtr _adlContext = IntPtr.Zero;
        private IntPtr _pmLogBuf = IntPtr.Zero;
        private Adl2MainControlDestroyDelegate _fnAdlDestroy;
        private Adl2NewQueryPmLogDataGetDelegate _fnAdlPmLog;
        private int _adlAdapterCount;
        private bool _adlTried;

        private IntPtr _gpuPdhQuery = IntPtr.Zero;
        private readonly List<IntPtr> _engine3DCounters = new List<IntPtr>();
        private readonly List<IntPtr> _vramDedicatedCounters = new List<IntPtr>();
        private ulong _lastPdhRebuildTick64;

        private void DiscoverDisplayAdapterOnce()
        {
            if (_discovered) return;
            _discovered = true;
            try
            {
                using (RegistryKey clsKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (clsKey == null) return;
                    string[] subs = clsKey.GetSubKeyNames();
                    double bestVramMB = -1.0;
                    string bestName = "";
                    bool bestAmd = false;

                    for (int i = 0; i < subs.Length; i++)
                    {
                        if (subs[i].Length != 4 || subs[i][0] < '0' || subs[i][0] > '9') continue;
                        using (RegistryKey sk = clsKey.OpenSubKey(subs[i]))
                        {
                            if (sk == null) continue;
                            string desc = (sk.GetValue("DriverDesc") as string ?? "").Trim();
                            if (string.IsNullOrEmpty(desc)) continue;
                            if (desc.IndexOf("Basic", StringComparison.OrdinalIgnoreCase) >= 0
                                || desc.IndexOf("Remote", StringComparison.OrdinalIgnoreCase) >= 0
                                || desc.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0
                                || desc.IndexOf("Parsec", StringComparison.OrdinalIgnoreCase) >= 0
                                || desc.IndexOf("IddSample", StringComparison.OrdinalIgnoreCase) >= 0)
                                continue;

                            string matchId = (sk.GetValue("MatchingDeviceId") as string ?? "").ToUpperInvariant();
                            bool isAmd = matchId.IndexOf("VEN_1002", StringComparison.Ordinal) >= 0 || desc.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool isDiscrete = isAmd || matchId.IndexOf("VEN_10DE", StringComparison.Ordinal) >= 0 || desc.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0;

                            double vramMB = 0.0;
                            object qwMem = sk.GetValue("HardwareInformation.qwMemorySize");
                            if (qwMem is long)
                                vramMB = ((long)qwMem) / 1048576.0;
                            else if (qwMem is byte[] && ((byte[])qwMem).Length >= 8)
                                vramMB = BitConverter.ToUInt64((byte[])qwMem, 0) / 1048576.0;
                            else
                            {
                                object dwMem = sk.GetValue("HardwareInformation.MemorySize");
                                if (dwMem is int && (int)dwMem > 0)
                                    vramMB = ((uint)(int)dwMem) / 1048576.0;
                                else if (dwMem is byte[] && ((byte[])dwMem).Length >= 4)
                                    vramMB = BitConverter.ToUInt32((byte[])dwMem, 0) / 1048576.0;
                            }

                            double score = vramMB + (isDiscrete ? 2048.0 : 0.0);
                            if (score > bestVramMB)
                            {
                                bestVramMB = score;
                                bestName = desc;
                                _adapterVramTotalMB = Math.Round(vramMB, 0);
                                bestAmd = isAmd;
                            }
                        }
                    }
                    _adapterName = bestName;
                    _isAmdVendor = bestAmd;
                }
            }
            catch { }
        }

        private void EnsureAdlIfAmd()
        {
            if (_adlTried || !_isAmdVendor) return;
            _adlTried = true;
            try
            {
                string sysAdl = Path.Combine(Environment.SystemDirectory, "atiadlxx.dll");
                if (!File.Exists(sysAdl)) return;
                _hAdlDll = LoadLibrary(sysAdl);
                if (_hAdlDll == IntPtr.Zero) return;

                IntPtr pCreate = GetProcAddress(_hAdlDll, "ADL2_Main_Control_Create");
                IntPtr pDestroy = GetProcAddress(_hAdlDll, "ADL2_Main_Control_Destroy");
                IntPtr pCount = GetProcAddress(_hAdlDll, "ADL2_Adapter_NumberOfAdapters_Get");
                IntPtr pPmLog = GetProcAddress(_hAdlDll, "ADL2_New_QueryPMLogData_Get");

                if (pCreate == IntPtr.Zero || pDestroy == IntPtr.Zero || pCount == IntPtr.Zero || pPmLog == IntPtr.Zero)
                    return;

                Adl2MainControlCreateDelegate fnCreate = (Adl2MainControlCreateDelegate)Marshal.GetDelegateForFunctionPointer(pCreate, typeof(Adl2MainControlCreateDelegate));
                _fnAdlDestroy = (Adl2MainControlDestroyDelegate)Marshal.GetDelegateForFunctionPointer(pDestroy, typeof(Adl2MainControlDestroyDelegate));
                Adl2AdapterNumberOfAdaptersGetDelegate fnCnt = (Adl2AdapterNumberOfAdaptersGetDelegate)Marshal.GetDelegateForFunctionPointer(pCount, typeof(Adl2AdapterNumberOfAdaptersGetDelegate));
                _fnAdlPmLog = (Adl2NewQueryPmLogDataGetDelegate)Marshal.GetDelegateForFunctionPointer(pPmLog, typeof(Adl2NewQueryPmLogDataGetDelegate));

                IntPtr ctx;
                if (fnCreate(SharedAdlMalloc, 1, out ctx) == 0 && ctx != IntPtr.Zero)
                {
                    _adlContext = ctx;
                    int cnt;
                    if (fnCnt(ctx, out cnt) == 0 && cnt > 0)
                    {
                        _adlAdapterCount = Math.Min(cnt, 16);
                        _pmLogBuf = Marshal.AllocHGlobal(1024); // ADLPMLogDataOutput = int size + [64 * (int supported, int value)] = 516 bytes
                    }
                }
            }
            catch { }
        }

        private void EnsureWddmGpuPdhCounters(ulong nowMonoMs)
        {
            if (_gpuPdhQuery != IntPtr.Zero && (nowMonoMs - _lastPdhRebuildTick64) < 30000UL)
                return;

            _lastPdhRebuildTick64 = nowMonoMs;
            if (_gpuPdhQuery != IntPtr.Zero)
            {
                try { NativeInterop.PdhCloseQuery(_gpuPdhQuery); } catch { }
                _gpuPdhQuery = IntPtr.Zero;
            }
            _engine3DCounters.Clear();
            _vramDedicatedCounters.Clear();

            try
            {
                IntPtr q;
                if (NativeInterop.PdhOpenQueryW(IntPtr.Zero, IntPtr.Zero, out q) != 0u) return;
                _gpuPdhQuery = q;

                AddWildcardPdh(q, "\\GPU Engine(*engtype_3D)\\Utilization Percentage", _engine3DCounters, 64);
                AddWildcardPdh(q, "\\GPU Adapter Memory(*)\\Dedicated Usage", _vramDedicatedCounters, 16);

                if (_engine3DCounters.Count > 0 || _vramDedicatedCounters.Count > 0)
                {
                    NativeInterop.PdhCollectQueryData(_gpuPdhQuery);
                }
            }
            catch { }
        }

        private static void AddWildcardPdh(IntPtr q, string wildcard, List<IntPtr> list, int cap)
        {
            uint len = 0;
            PdhExpandWildCardPathW(null, wildcard, null, ref len, 0);
            if (len == 0 || len > 131072u) return;
            char[] buf = new char[len + 2];
            if (PdhExpandWildCardPathW(null, wildcard, buf, ref len, 0) != 0u) return;

            int start = 0;
            for (int i = 0; i < buf.Length && list.Count < cap; i++)
            {
                if (buf[i] == '\0')
                {
                    if (i > start)
                    {
                        string path = new string(buf, start, i - start);
                        IntPtr hc;
                        if (NativeInterop.PdhAddEnglishCounterW(q, path, IntPtr.Zero, out hc) == 0u && hc != IntPtr.Zero)
                            list.Add(hc);
                    }
                    start = i + 1;
                    if (start < buf.Length && buf[start] == '\0') break;
                }
            }
        }

        public void SampleFallbackGpuIfNeeded(ulong nowMonoMs, TelemetryPoint pt, ref bool freshHotSpot)
        {
            if (pt == null) return;
            DiscoverDisplayAdapterOnce();
            if (string.IsNullOrEmpty(_adapterName)) return;

            if (string.IsNullOrEmpty(pt.GpuName))
                pt.GpuName = _adapterName;
            if (pt.GpuVramTotalMB <= 0.0 && _adapterVramTotalMB > 0.0)
                pt.GpuVramTotalMB = _adapterVramTotalMB;

            // 1. AMD Radeon ADL2 PMLog (Edge Temp, HotSpot, Mem Temp, Clocks, Power, Fan, Activity)
            EnsureAdlIfAmd();
            if (_adlContext != IntPtr.Zero && _fnAdlPmLog != null && _pmLogBuf != IntPtr.Zero && _adlAdapterCount > 0)
            {
                for (int idx = 0; idx < _adlAdapterCount; idx++)
                {
                    for (int z = 0; z < 544; z += 8) Marshal.WriteInt64(_pmLogBuf, z, 0L);
                    Marshal.WriteInt32(_pmLogBuf, 0, 516);
                    if (_fnAdlPmLog(_adlContext, idx, _pmLogBuf) != 0) continue;

                    // ADLPMLogSensors indices (standard AMD ADL SDK):
                    // 1 = GFXCLK, 2 = MEMCLK, 5 = TEMP_EDGE, 6 = TEMP_MEM, 9 = FAN_RPM, 10 = FAN_PERCENTAGE,
                    // 19 = GFX_ACTIVITY, 22 = ASIC_POWER, 27 = TEMP_HOTSPOT
                    int edgeSupp = Marshal.ReadInt32(_pmLogBuf, 4 + 5 * 8);
                    int edgeVal = Marshal.ReadInt32(_pmLogBuf, 4 + 5 * 8 + 4);
                    if (edgeSupp != 0 && edgeVal > 5 && edgeVal < 120)
                    {
                        pt.GpuTempC = edgeVal;
                        if (Marshal.ReadInt32(_pmLogBuf, 4 + 1 * 8) != 0)
                            pt.GpuCoreClockMHz = Math.Max(0, Marshal.ReadInt32(_pmLogBuf, 4 + 1 * 8 + 4));
                        if (Marshal.ReadInt32(_pmLogBuf, 4 + 2 * 8) != 0)
                            pt.GpuMemClockMHz = Math.Max(0, Marshal.ReadInt32(_pmLogBuf, 4 + 2 * 8 + 4));
                        if (Marshal.ReadInt32(_pmLogBuf, 4 + 19 * 8) != 0)
                            pt.GpuUtilPct = Math.Max(0, Math.Min(100, Marshal.ReadInt32(_pmLogBuf, 4 + 19 * 8 + 4)));
                        if (Marshal.ReadInt32(_pmLogBuf, 4 + 22 * 8) != 0)
                            pt.GpuPowerW = Math.Max(0, Marshal.ReadInt32(_pmLogBuf, 4 + 22 * 8 + 4));
                        if (Marshal.ReadInt32(_pmLogBuf, 4 + 6 * 8) != 0)
                        {
                            int mt = Marshal.ReadInt32(_pmLogBuf, 4 + 6 * 8 + 4);
                            if (mt > 5 && mt < 125) pt.GpuMemTempC = mt;
                        }
                        if (Marshal.ReadInt32(_pmLogBuf, 4 + 9 * 8) != 0)
                        {
                            int rpm = Marshal.ReadInt32(_pmLogBuf, 4 + 9 * 8 + 4);
                            if (rpm >= 0 && rpm < 9000) { pt.GpuFan1Valid = true; pt.GpuFanRpmValid = true; pt.GpuFan1Rpm = rpm; }
                        }
                        if (Marshal.ReadInt32(_pmLogBuf, 4 + 27 * 8) != 0)
                        {
                            int hs = Marshal.ReadInt32(_pmLogBuf, 4 + 27 * 8 + 4);
                            if (hs > 5 && hs < 130)
                            {
                                pt.GpuHotSpotTempC = hs;
                                pt.GpuHotSpotDeltaC = Math.Max(0.0, hs - pt.GpuTempC);
                                pt.GpuHotSpotState = HotSpotMeasurementState.Measured;
                                pt.GpuHotSpotSource = "AMD ADL2 PMLog";
                                freshHotSpot = true;
                            }
                        }
                        break;
                    }
                }
            }

            // 2. Universal WDDM 2.x PDH 3D Load & Dedicated VRAM Usage (Intel Arc/Iris/UHD, AMD Radeon, Qualcomm)
            EnsureWddmGpuPdhCounters(nowMonoMs);
            if (_gpuPdhQuery != IntPtr.Zero)
            {
                try
                {
                    if (NativeInterop.PdhCollectQueryData(_gpuPdhQuery) == 0u)
                    {
                        if (pt.GpuUtilPct <= 0 && _engine3DCounters.Count > 0)
                        {
                            double sum3D = 0.0;
                            for (int i = 0; i < _engine3DCounters.Count; i++)
                            {
                                NativeInterop.PDH_FMT_COUNTERVALUE_DOUBLE cv;
                                if (NativeInterop.PdhGetFormattedCounterValue(_engine3DCounters[i], NativeInterop.PDH_FMT_DOUBLE, IntPtr.Zero, out cv) == 0u && cv.CStatus <= 1u)
                                {
                                    if (cv.DoubleValue > 0.0) sum3D += cv.DoubleValue;
                                }
                            }
                            pt.GpuUtilPct = (int)Math.Max(0.0, Math.Min(100.0, Math.Round(sum3D)));
                        }

                        if (pt.GpuVramUsedMB <= 0.0 && _vramDedicatedCounters.Count > 0)
                        {
                            double maxDedBytes = 0.0;
                            for (int i = 0; i < _vramDedicatedCounters.Count; i++)
                            {
                                NativeInterop.PDH_FMT_COUNTERVALUE_DOUBLE cv;
                                if (NativeInterop.PdhGetFormattedCounterValue(_vramDedicatedCounters[i], NativeInterop.PDH_FMT_DOUBLE, IntPtr.Zero, out cv) == 0u && cv.CStatus <= 1u)
                                {
                                    if (cv.DoubleValue > maxDedBytes) maxDedBytes = cv.DoubleValue;
                                }
                            }
                            if (maxDedBytes > 0.0)
                            {
                                pt.GpuVramUsedMB = Math.Round(maxDedBytes / 1048576.0, 0);
                                pt.GpuVramSource = "WDDM Adapter Memory";
                            }
                        }
                    }
                }
                catch { }
            }
        }

        public void Dispose()
        {
            if (_gpuPdhQuery != IntPtr.Zero)
            {
                try { NativeInterop.PdhCloseQuery(_gpuPdhQuery); } catch { }
                _gpuPdhQuery = IntPtr.Zero;
            }
            if (_pmLogBuf != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_pmLogBuf);
                _pmLogBuf = IntPtr.Zero;
            }
            if (_adlContext != IntPtr.Zero && _fnAdlDestroy != null)
            {
                try { _fnAdlDestroy(_adlContext); } catch { }
                _adlContext = IntPtr.Zero;
            }
            if (_hAdlDll != IntPtr.Zero)
            {
                try { FreeLibrary(_hAdlDll); } catch { }
                _hAdlDll = IntPtr.Zero;
            }
        }
    }
}
#endif
