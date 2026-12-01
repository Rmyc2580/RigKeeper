using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PulseGuard
{
    public class FastTelemetryCollector : IDisposable
    {
        private class CpuCoreSlot
        {
            public int CoreIndex;
            public int CcdIndex;
            public byte EfficiencyClass;
            public IntPtr CounterCorePower;
            public readonly List<IntPtr> ThreadPerfCounters = new List<IntPtr>(2);
            public readonly List<IntPtr> ThreadTimeCounters = new List<IntPtr>(2);
            public readonly List<IntPtr> ThreadUtilCounters = new List<IntPtr>(2);
            public readonly List<IntPtr> ThreadActualFreqCounters = new List<IntPtr>(2);
        }

        private class CachedPhysicalNic
        {
            public string Id;
            public string Name;
            public string Description;
            public string IpAddress;
            public NetworkInterface Adapter;
        }

        private struct ExternalSensorEnrichment
        {
            public bool HasHotSpot;
            public double HotSpotC;
            public string HotSpotSource;
            public ulong HotSpotProducerTick64;

            public bool HasGpuCoreVolt;
            public double GpuCoreVoltV;
            public string GpuVoltSource;

            public bool HasGpu16PinVolt;
            public double Gpu16PinVoltV;
            public bool HasGpu16PinPower;
            public double Gpu16PinPowerW;
            public string Gpu16PinSource;

            public bool HasGpuChipPower;
            public double GpuChipPowerW;
            public bool HasGpuPcieSlotPower;
            public double GpuPcieSlotPowerW;

            public bool HasGpuBusLoad;
            public int GpuBusLoadPct;
            public string GpuBusLoadSource;

            public bool HasCpuTemp;
            public double CpuTempC;
            public string CpuTempSource;
        }

        private const ulong HotSpotShortHoldMaxMs = 8000UL;
        private const ulong SharedMemMaxStaleMs = 5000UL;

        private readonly object _nativeLock = new object();
        private IntPtr _pdhQuery = IntPtr.Zero;
        private IntPtr _cntPkgPower = IntPtr.Zero;
        private IntPtr _cntCpuTotalTime = IntPtr.Zero;
        private IntPtr _cntCpuTotalUtil = IntPtr.Zero;
        private readonly List<CpuCoreSlot> _cpuCores = new List<CpuCoreSlot>();
        private bool _isAuthenticAmd;
        private bool _hasDualCcdTopology;
        private double _cpuBaseMHz;

        private readonly Dictionary<string, IntPtr> _diskReadLatCounters = new Dictionary<string, IntPtr>();
        private readonly Dictionary<string, IntPtr> _diskWriteLatCounters = new Dictionary<string, IntPtr>();

        private bool _nvmlInitialized;
        private bool _nvmlReady;
        private uint _nvmlGpuCount;
        private IntPtr _nvmlDevice = IntPtr.Zero;
        private uint _gpuFanCount;
        private uint _gpuMaxPcieWidth;
        private bool _hasGpuPciIdentity;
        private uint _gpuPciCombinedId;
        private uint _gpuPciDomain;
        private uint _gpuPciBus;
        private uint _gpuPciDevice;
        private uint _gpuPciFunction;
        private bool _hasPrevReplays;
        private uint _prevGpuReplays;
        private string _gpuName = "";
        private readonly PawnIoNvidiaHotSpot _pawnNvidia = new PawnIoNvidiaHotSpot();
        private readonly PawnIoAmdFamily17 _pawnAmdCpu = new PawnIoAmdFamily17();
        private readonly MotherboardSuperIoCollector _superIo = new MotherboardSuperIoCollector();
#if UNIVERSAL_EDITION
        private readonly PawnIoIntelMsr _pawnIntelCpu = new PawnIoIntelMsr();
        private readonly UniversalAcpiAndBatteryCollector _univPowerAcpi = new UniversalAcpiAndBatteryCollector();
        private readonly UniversalWddmAndAdlGpuCollector _univGpuFallback = new UniversalWddmAndAdlGpuCollector();
#endif

        //Bounded 3-State HotSpot Machine (Measured -> <=8s HeldShort -> Stale/Estimated)
        private bool _hasMeasuredHotSpot;
        private double _lastHwHotSpotC;
        private double _lastHwCoreTempC;
        private double _lastHwDeltaC;
        private string _lastHwSource = "";
        private ulong _lastHwReadTick64;

        // Shared Memory Producer Liveness Tracking (require observed advance + adapter match; non-stacking age!)
        private long _lastHwinfoPollMarker = long.MinValue;
        private ulong _lastHwinfoAdvanceTick64;
        private int _hwinfoAdvanceObservations;
        private uint _lastGpuzUpdateMarker;
        private ulong _lastGpuzAdvanceTick64;
        private int _gpuzAdvanceObservations;

        private bool _nvapiInitialized;
        private bool _nvapiReady;
        private IntPtr _nvapiGpuHandle = IntPtr.Zero;
        private NativeInterop.NvApiUnloadDelegate _nvapiUnload;
        private NativeInterop.NvApiThermalSensorsGetDelegate _nvapiGetThermal;
        private NativeInterop.NvApiGetMemoryInfoDelegate _nvapiGetMemInfo;
        private NativeInterop.NvApiGetDynamicPstatesInfoExDelegate _nvapiGetDynPstates;
        private NativeInterop.NvApiGpuGetBufferDelegate _nvapiGetVoltRails;
        private NativeInterop.NvApiGpuGetBufferDelegate _nvapiGetPwrMonStatus;
        private IntPtr _nvapiThermBuf = IntPtr.Zero;
        private IntPtr _nvapiAuxBuf = IntPtr.Zero;
        private IntPtr _nvapiPwrStatBuf = IntPtr.Zero;
        private uint _nvapiPwrChMask;
        private readonly List<int> _nvapi16PinChannels = new List<int>(2);
        private int _nvapiPcieSlotChannel = -1;
        private int _nvapiChipPowerChannel = -1;

        private bool _hasCachedThrottle;
        private ulong _cachedThrottleMask;
        private string _cachedThrottleText = "";
        private string _cachedThrottleShortTok = "";

        private List<CachedPhysicalNic> _cachedPhysNics;
        private ulong _lastNicTopoRefreshTick64;
        private ulong _lastSelfMemPollTick64;
        private double _cachedSelfWsMB;
        private double _cachedSelfPrivWsMB;
        private double _cachedSelfPrivateCommitMB;

        private readonly Dictionary<string, long> _prevNicRx = new Dictionary<string, long>();
        private readonly Dictionary<string, long> _prevNicTx = new Dictionary<string, long>();
        private readonly Dictionary<string, long> _prevNicErr = new Dictionary<string, long>();
        private readonly Dictionary<string, ulong> _prevNicTick64 = new Dictionary<string, ulong>();
        private readonly Dictionary<string, long> _maxNicSpeedMbps = new Dictionary<string, long>();

        private readonly int _selfPid;
        private IntPtr _lastFgHwnd = IntPtr.Zero;
        private uint _lastFgPid;
        private string _lastFgProcName = "";
        private int _fullscreen3DTicks;

        private readonly Dictionary<string, MetricValue> _extremes = new Dictionary<string, MetricValue>();
        private readonly object _sync = new object();
        private volatile bool _disposed;

        public FastTelemetryCollector()
        {
            try
            {
                using (Process self = Process.GetCurrentProcess())
                {
                    _selfPid = self.Id;
                }
            }
            catch { _selfPid = -1; }

            InitExtremes();
            DiscoverCpuRegistryIdentity();
            InitNvml();
            InitNvApi();
            InitPdh();
        }

        private void InitExtremes()
        {
            string[] keys = new string[]
            {
                "CpuTempC", "CpuCcdMaxTempC", "CpuCcd1TempC", "CpuCcd2TempC", "CpuSocketTempC", "CpuCoreVoltV", "CpuSocVoltV", "CpuPkgPowerW", "CpuCcd0PowerW", "CpuCcd1PowerW", "CpuMaxClockMHz", "CpuTotalUtilityPct", "CpuTaskMgrUtilityPct",
                "AioPumpRpm", "AioPumpDutyPct", "CpuFanRpm", "CpuFanDutyPct", "SysFanMaxRpm", "MoboSysTempC", "MoboMosTempC", "MoboPchTempC", "Mobo12V", "Mobo5V", "Mobo3V3", "DramVddV",
                "GpuTempC", "GpuHotSpotTempC", "GpuHotSpotDeltaC", "GpuMemTempC", "GpuPowerW", "GpuCoreVoltV", "Gpu16PinVoltV", "Gpu16PinPowerW", "GpuPcieSlotPowerW",
                "GpuFanPct", "GpuFan1Rpm", "GpuFan2Rpm", "GpuFan3Rpm", "GpuUtilPct", "GpuMemUtilPct", "GpuBusLoadPct", "GpuVramUsedMB", "GpuVramAppUsedMB", "GpuCoreClockMHz", "GpuMemClockMHz",
                "RamUsedGB", "RamAvailGB", "RamUsedPct", "MaxDiskReadLatencyMs", "MaxDiskWriteLatencyMs", "NetRxKBps", "NetTxKBps", "DualCpuGpuPowerW", "SelfMemoryMB",
                "BatteryChargePct", "BatteryRateWatts"
            };
            for (int i = 0; i < keys.Length; i++)
            {
                _extremes[keys[i]] = new MetricValue();
            }
        }

        public string GetMotherboardProduct()
        {
            return _superIo.BoardProduct;
        }

        private void DiscoverCpuRegistryIdentity()
        {
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (rk != null)
                    {
                        object mhzObj = rk.GetValue("~MHz");
                        if (mhzObj != null)
                        {
                            int mhz = Convert.ToInt32(mhzObj);
                            if (mhz >= 400 && mhz <= 9000) _cpuBaseMHz = mhz;
                        }
                        string vendor = rk.GetValue("VendorIdentifier") as string;
                        if (!string.IsNullOrEmpty(vendor) && vendor.IndexOf("AuthenticAMD", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            _isAuthenticAmd = true;
                        }
                    }
                }
            }
            catch { }
        }

        private static bool ParseAndVerifyPciBdf(string busId, uint expectedDomain, uint expectedBus, uint expectedDev, out uint fnOut)
        {
            fnOut = 0u;
            if (string.IsNullOrEmpty(busId)) return false;
            int nul = busId.IndexOf('\0');
            if (nul >= 0) busId = busId.Substring(0, nul);
            string trimmed = busId.Trim();

            // Expected format: DDDD:BB:DD.F or DDDDDDDD:BB:DD.F (all hex)
            int dot = trimmed.LastIndexOf('.');
            if (dot <= 0 || dot + 1 >= trimmed.Length) return false;

            string bdfLeft = trimmed.Substring(0, dot);
            string fnPart = trimmed.Substring(dot + 1);
            string[] segs = bdfLeft.Split(':');
            if (segs.Length != 3) return false;

            uint pDom, pBus, pDev, pFn;
            if (!uint.TryParse(segs[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out pDom)) return false;
            if (!uint.TryParse(segs[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out pBus)) return false;
            if (!uint.TryParse(segs[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out pDev)) return false;
            if (!uint.TryParse(fnPart, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out pFn)) return false;

            if (pDom != expectedDomain || pBus != expectedBus || pDev != expectedDev || pBus > 255u || pDev > 31u || pFn > 7u)
                return false;

            fnOut = pFn;
            return true;
        }

        private void InitNvml()
        {
            try
            {
                if (NativeInterop.nvmlInit_v2() == 0)
                {
                    _nvmlInitialized = true;
                    uint count;
                    if (NativeInterop.nvmlDeviceGetCount_v2(out count) == 0 && count > 0)
                    {
                        _nvmlGpuCount = count;
                        IntPtr dev;
                        if (NativeInterop.nvmlDeviceGetHandleByIndex_v2(0, out dev) == 0)
                        {
                            _nvmlDevice = dev;
                            StringBuilder sb = new StringBuilder(96);
                            if (NativeInterop.nvmlDeviceGetName(dev, sb, 96) == 0)
                            {
                                _gpuName = sb.ToString();
                            }
                            try { NativeInterop.nvmlDeviceGetNumFans(dev, out _gpuFanCount); } catch { _gpuFanCount = 0; }
                            try { NativeInterop.nvmlDeviceGetMaxPcieLinkWidth(dev, out _gpuMaxPcieWidth); } catch { _gpuMaxPcieWidth = 0; }
                            try
                            {
                                NativeInterop.nvmlPciInfo_t pciInfo;
                                if (NativeInterop.nvmlDeviceGetPciInfo_v3(dev, out pciInfo) == 0)
                                {
                                    uint fn;
                                    if (ParseAndVerifyPciBdf(pciInfo.busId, pciInfo.domain, pciInfo.bus, pciInfo.device, out fn))
                                    {
                                        _gpuPciCombinedId = pciInfo.pciDeviceId;
                                        _gpuPciDomain = pciInfo.domain;
                                        _gpuPciBus = pciInfo.bus;
                                        _gpuPciDevice = pciInfo.device;
                                        _gpuPciFunction = fn;
                                        _hasGpuPciIdentity = true;
                                    }
                                    else
                                    {
                                        _hasGpuPciIdentity = false;
                                    }
                                }
                            }
                            catch { _hasGpuPciIdentity = false; }
                            _nvmlReady = true;
                        }
                    }
                }
            }
            catch
            {
                _nvmlReady = false;
            }

            if (string.IsNullOrEmpty(_gpuName))
            {
                try
                {
                    using (System.Management.ManagementObjectSearcher vs = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                    using (System.Management.ManagementObjectCollection vCol = vs.Get())
                    {
                        foreach (System.Management.ManagementObject v in vCol)
                        {
                            using (v)
                            {
                                string nm = v["Name"] != null ? v["Name"].ToString().Trim() : "";
                                if (!string.IsNullOrEmpty(nm) && nm.IndexOf("Basic", StringComparison.OrdinalIgnoreCase) < 0)
                                {
                                    _gpuName = nm;
                                    break;
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            if (string.IsNullOrEmpty(_gpuName)) _gpuName = "图形显示适配器";
        }

        private void InitNvApi()
        {
            if (!_nvmlReady) return;
            try
            {
                IntPtr pInit = NativeInterop.NvApiQueryInterface(0x0150E828u);
                IntPtr pUnload = NativeInterop.NvApiQueryInterface(0xD22BDD7Eu);
                IntPtr pEnum = NativeInterop.NvApiQueryInterface(0xE5AC921Fu);
                IntPtr pBusId = NativeInterop.NvApiQueryInterface(0x1BE0B8E5u);
                IntPtr pTherm = NativeInterop.NvApiQueryInterface(0x65FE3AADu);
                IntPtr pMemInfo = NativeInterop.NvApiQueryInterface(0x07F9B368u);
                IntPtr pDynPstates = NativeInterop.NvApiQueryInterface(0x60DED2EDu);
                IntPtr pVoltRails = NativeInterop.NvApiQueryInterface(0x465F9BCFu);
                IntPtr pPwrMonInfo = NativeInterop.NvApiQueryInterface(0xC12EB19Eu);
                IntPtr pPwrMonStat = NativeInterop.NvApiQueryInterface(0xF40238EFu);
                if (pInit != IntPtr.Zero && pEnum != IntPtr.Zero && pTherm != IntPtr.Zero)
                {
                    NativeInterop.NvApiInitializeDelegate fnInit = (NativeInterop.NvApiInitializeDelegate)
                        Marshal.GetDelegateForFunctionPointer(pInit, typeof(NativeInterop.NvApiInitializeDelegate));
                    if (pUnload != IntPtr.Zero)
                    {
                        _nvapiUnload = (NativeInterop.NvApiUnloadDelegate)
                            Marshal.GetDelegateForFunctionPointer(pUnload, typeof(NativeInterop.NvApiUnloadDelegate));
                    }
                    NativeInterop.NvApiEnumPhysicalGpusDelegate fnEnum = (NativeInterop.NvApiEnumPhysicalGpusDelegate)
                        Marshal.GetDelegateForFunctionPointer(pEnum, typeof(NativeInterop.NvApiEnumPhysicalGpusDelegate));
                    NativeInterop.NvApiGpuGetBusIdDelegate fnGetBus = pBusId != IntPtr.Zero
                        ? (NativeInterop.NvApiGpuGetBusIdDelegate)Marshal.GetDelegateForFunctionPointer(pBusId, typeof(NativeInterop.NvApiGpuGetBusIdDelegate))
                        : null;

                    if (fnInit() == 0)
                    {
                        _nvapiInitialized = true;
                        IntPtr[] gpus = new IntPtr[64];
                        int cnt;
                        if (fnEnum(gpus, out cnt) == 0 && cnt > 0)
                        {
                            IntPtr matchedHandle = IntPtr.Zero;
                            if (_hasGpuPciIdentity && fnGetBus != null)
                            {
                                for (int i = 0; i < cnt; i++)
                                {
                                    uint bus;
                                    if (fnGetBus(gpus[i], out bus) == 0 && bus == _gpuPciBus)
                                    {
                                        matchedHandle = gpus[i];
                                        break;
                                    }
                                }
                            }
                            else if (cnt == 1)
                            {
                                matchedHandle = gpus[0];
                            }

                            if (matchedHandle != IntPtr.Zero)
                            {
                                _nvapiGpuHandle = matchedHandle;
                                _nvapiGetThermal = (NativeInterop.NvApiThermalSensorsGetDelegate)
                                    Marshal.GetDelegateForFunctionPointer(pTherm, typeof(NativeInterop.NvApiThermalSensorsGetDelegate));
                                if (pMemInfo != IntPtr.Zero)
                                {
                                    _nvapiGetMemInfo = (NativeInterop.NvApiGetMemoryInfoDelegate)
                                        Marshal.GetDelegateForFunctionPointer(pMemInfo, typeof(NativeInterop.NvApiGetMemoryInfoDelegate));
                                }
                                if (pDynPstates != IntPtr.Zero)
                                {
                                    _nvapiGetDynPstates = (NativeInterop.NvApiGetDynamicPstatesInfoExDelegate)
                                        Marshal.GetDelegateForFunctionPointer(pDynPstates, typeof(NativeInterop.NvApiGetDynamicPstatesInfoExDelegate));
                                }
                                if (pVoltRails != IntPtr.Zero)
                                {
                                    _nvapiGetVoltRails = (NativeInterop.NvApiGpuGetBufferDelegate)
                                        Marshal.GetDelegateForFunctionPointer(pVoltRails, typeof(NativeInterop.NvApiGpuGetBufferDelegate));
                                }
                                if (pPwrMonInfo != IntPtr.Zero && pPwrMonStat != IntPtr.Zero)
                                {
                                    try
                                    {
                                        NativeInterop.NvApiGpuGetBufferDelegate fnPwrInfo = (NativeInterop.NvApiGpuGetBufferDelegate)
                                            Marshal.GetDelegateForFunctionPointer(pPwrMonInfo, typeof(NativeInterop.NvApiGpuGetBufferDelegate));
                                        IntPtr tmpInfo = Marshal.AllocHGlobal(0xAA8);
                                        try
                                        {
                                            for (int z = 0; z < 0xAA8; z += 8) Marshal.WriteInt64(tmpInfo, z, 0L);
                                            Marshal.WriteInt32(tmpInfo, 0, (1 << 16) | 0xAA8);
                                            if (fnPwrInfo(matchedHandle, tmpInfo) == 0)
                                            {
                                                uint chMask = unchecked((uint)Marshal.ReadInt32(tmpInfo, 0x10));
                                                if (chMask != 0u)
                                                {
                                                    _nvapi16PinChannels.Clear();
                                                    _nvapiPcieSlotChannel = -1;
                                                    _nvapiChipPowerChannel = -1;
                                                    for (int ch = 0; ch < 32; ch++)
                                                    {
                                                        if ((chMask & (1u << ch)) == 0u) continue;
                                                        int infoOff = 0x34 + ch * 0x3C;
                                                        int chType = Marshal.ReadInt32(tmpInfo, infoOff);
                                                        int railEnum = Marshal.ReadInt32(tmpInfo, infoOff + 4);
                                                        if (railEnum == 0xDA || railEnum == 0xDB)
                                                        {
                                                            _nvapi16PinChannels.Add(ch);
                                                        }
                                                        else if (railEnum == 0xFF && _nvapiPcieSlotChannel < 0)
                                                        {
                                                            _nvapiPcieSlotChannel = ch;
                                                        }
                                                        else if (chType == 6 && railEnum == 0x01 && _nvapiChipPowerChannel < 0)
                                                        {
                                                            _nvapiChipPowerChannel = ch;
                                                        }
                                                    }
                                                    if (_nvapi16PinChannels.Count > 0 || _nvapiPcieSlotChannel >= 0)
                                                    {
                                                        _nvapiPwrChMask = chMask;
                                                        _nvapiGetPwrMonStatus = (NativeInterop.NvApiGpuGetBufferDelegate)
                                                            Marshal.GetDelegateForFunctionPointer(pPwrMonStat, typeof(NativeInterop.NvApiGpuGetBufferDelegate));
                                                        _nvapiPwrStatBuf = Marshal.AllocHGlobal(0x600);
                                                    }
                                                }
                                            }
                                        }
                                        finally
                                        {
                                            Marshal.FreeHGlobal(tmpInfo);
                                        }
                                    }
                                    catch { }
                                }
                                _nvapiThermBuf = Marshal.AllocHGlobal(256);
                                _nvapiAuxBuf = Marshal.AllocHGlobal(128);
                                _nvapiReady = true;
                            }
                        }
                    }
                }
            }
            catch
            {
                _nvapiReady = false;
            }
        }

        private void InitPdh()
        {
            try
            {
                IntPtr q;
                if (NativeInterop.PdhOpenQueryW(IntPtr.Zero, IntPtr.Zero, out q) != 0u) return;
                _pdhQuery = q;

                NativeInterop.PdhAddEnglishCounterW(q, "\\Energy Meter(RAPL_Package0_PKG)\\Power", IntPtr.Zero, out _cntPkgPower);
                NativeInterop.PdhAddEnglishCounterW(q, "\\Processor Information(_Total)\\% Processor Time", IntPtr.Zero, out _cntCpuTotalTime);
                NativeInterop.PdhAddEnglishCounterW(q, "\\Processor Information(_Total)\\% Processor Utility", IntPtr.Zero, out _cntCpuTotalUtil);

                BuildDynamicCpuCoreCounters(q);
                BuildLocalizedSafeDiskLatencyCounters(q);

                NativeInterop.PdhCollectQueryData(_pdhQuery);
            }
            catch { }
        }

        private void BuildDynamicCpuCoreCounters(IntPtr pdhQuery)
        {
            _cpuCores.Clear();
            uint retLen = 0;
            NativeInterop.GetLogicalProcessorInformationEx(NativeInterop.RelationProcessorCore, IntPtr.Zero, ref retLen);
            if (retLen > 0 && retLen <= 262144u)
            {
                IntPtr pBuf = Marshal.AllocHGlobal((int)retLen);
                try
                {
                    if (NativeInterop.GetLogicalProcessorInformationEx(NativeInterop.RelationProcessorCore, pBuf, ref retLen))
                    {
                        List<ushort> groups = new List<ushort>();
                        List<ulong> masks = new List<ulong>();
                        List<byte> effClasses = new List<byte>();

                        int offset = 0;
                        while (offset + 8 <= (int)retLen)
                        {
                            int rel = Marshal.ReadInt32(pBuf, offset);
                            int sz = Marshal.ReadInt32(pBuf, offset + 4);
                            if (sz <= 0 || offset + sz > (int)retLen) break;

                            if (rel == NativeInterop.RelationProcessorCore && sz >= 48)
                            {
                                // PROCESSOR_RELATIONSHIP starts at offset + 8:
                                // +8: Flags (byte), +9: EfficiencyClass (byte), +30: GroupCount (ushort), +32: GroupMask[0].Mask (ulong), +40: GroupMask[0].Group (ushort)
                                byte eff = Marshal.ReadByte(pBuf, offset + 9);
                                ushort grpCnt = unchecked((ushort)Marshal.ReadInt16(pBuf, offset + 30));
                                if (grpCnt >= 1)
                                {
                                    ulong mask = unchecked((ulong)Marshal.ReadInt64(pBuf, offset + 32));
                                    ushort grp = unchecked((ushort)Marshal.ReadInt16(pBuf, offset + 40));
                                    groups.Add(grp);
                                    masks.Add(mask);
                                    effClasses.Add(eff);
                                }
                            }
                            offset += sz;
                        }

                        int totalPhys = masks.Count;
                        List<ulong> l3DomainMasks = QueryVerifiedL3CacheDomainMasks();
                        bool validDisjointDualL3 = _isAuthenticAmd && (l3DomainMasks.Count == 2) && ((l3DomainMasks[0] & l3DomainMasks[1]) == 0UL) && (totalPhys >= 8);
                        if (validDisjointDualL3)
                        {
                            for (int vc = 0; vc < totalPhys; vc++)
                            {
                                bool in0 = groups[vc] == 0 && (masks[vc] & l3DomainMasks[0]) == masks[vc];
                                bool in1 = groups[vc] == 0 && (masks[vc] & l3DomainMasks[1]) == masks[vc];
                                if (in0 == in1) { validDisjointDualL3 = false; break; }
                            }
                        }
                        _hasDualCcdTopology = validDisjointDualL3;

                        for (int c = 0; c < totalPhys && c < 64; c++)
                        {
                            CpuCoreSlot slot = new CpuCoreSlot();
                            slot.CoreIndex = c;
                            int resolvedCcd = 0;
                            if (_hasDualCcdTopology && groups[c] == 0)
                            {
                                if ((masks[c] & l3DomainMasks[1]) != 0UL) resolvedCcd = 1;
                            }
                            slot.CcdIndex = resolvedCcd;
                            slot.EfficiencyClass = effClasses[c];

                            IntPtr hCorePwr;
                            string pwrPath = string.Format("\\Energy Meter(RAPL_Package0_Core{0}_Core)\\Power", c);
                            if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, pwrPath, IntPtr.Zero, out hCorePwr) == 0u)
                            {
                                slot.CounterCorePower = hCorePwr;
                            }

                            ushort grp = groups[c];
                            ulong mask = masks[c];
                            for (int bit = 0; bit < 64; bit++)
                            {
                                if ((mask & (1UL << bit)) != 0UL)
                                {
                                    IntPtr hp, ht, hu, hf;
                                    string pPath = string.Format("\\Processor Information({0},{1})\\% Processor Performance", grp, bit);
                                    string tPath = string.Format("\\Processor Information({0},{1})\\% Processor Time", grp, bit);
                                    string uPath = string.Format("\\Processor Information({0},{1})\\% Processor Utility", grp, bit);
                                    string fPath = string.Format("\\Processor Information({0},{1})\\Actual Frequency", grp, bit);
                                    if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, pPath, IntPtr.Zero, out hp) == 0u && hp != IntPtr.Zero)
                                        slot.ThreadPerfCounters.Add(hp);
                                    if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, tPath, IntPtr.Zero, out ht) == 0u && ht != IntPtr.Zero)
                                        slot.ThreadTimeCounters.Add(ht);
                                    if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, uPath, IntPtr.Zero, out hu) == 0u && hu != IntPtr.Zero)
                                        slot.ThreadUtilCounters.Add(hu);
                                    if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, fPath, IntPtr.Zero, out hf) == 0u && hf != IntPtr.Zero)
                                        slot.ThreadActualFreqCounters.Add(hf);
                                }
                            }
                            _cpuCores.Add(slot);
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(pBuf);
                }
            }

            if (_cpuCores.Count == 0)
            {
                int logical = Math.Max(1, Math.Min(64, Environment.ProcessorCount));
                for (int t = 0; t < logical; t++)
                {
                    CpuCoreSlot slot = new CpuCoreSlot();
                    slot.CoreIndex = t;
                    slot.CcdIndex = 0;
                    IntPtr hp, ht, hu, hf;
                    if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, string.Format("\\Processor Information(0,{0})\\% Processor Performance", t), IntPtr.Zero, out hp) == 0u && hp != IntPtr.Zero)
                        slot.ThreadPerfCounters.Add(hp);
                    if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, string.Format("\\Processor Information(0,{0})\\% Processor Time", t), IntPtr.Zero, out ht) == 0u && ht != IntPtr.Zero)
                        slot.ThreadTimeCounters.Add(ht);
                    if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, string.Format("\\Processor Information(0,{0})\\% Processor Utility", t), IntPtr.Zero, out hu) == 0u && hu != IntPtr.Zero)
                        slot.ThreadUtilCounters.Add(hu);
                    if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, string.Format("\\Processor Information(0,{0})\\Actual Frequency", t), IntPtr.Zero, out hf) == 0u && hf != IntPtr.Zero)
                        slot.ThreadActualFreqCounters.Add(hf);
                    _cpuCores.Add(slot);
                }
            }
        }

        private static List<ulong> QueryVerifiedL3CacheDomainMasks()
        {
            List<ulong> l3Masks = new List<ulong>();
            uint len = 0;
            NativeInterop.GetLogicalProcessorInformationEx(NativeInterop.RelationCache, IntPtr.Zero, ref len);
            if (len == 0 || len > 262144u) return l3Masks;

            IntPtr buf = Marshal.AllocHGlobal((int)len);
            try
            {
                if (NativeInterop.GetLogicalProcessorInformationEx(NativeInterop.RelationCache, buf, ref len))
                {
                    int off = 0;
                    while (off + 8 <= (int)len)
                    {
                        int rel = Marshal.ReadInt32(buf, off);
                        int sz = Marshal.ReadInt32(buf, off + 4);
                        if (sz <= 0 || off + sz > (int)len) break;

                        if (rel == NativeInterop.RelationCache && sz >= 56)
                        {
                            byte level = Marshal.ReadByte(buf, off + 8);
                            ushort grpCnt = unchecked((ushort)Marshal.ReadInt16(buf, off + 38));
                            if (level == 3 && grpCnt >= 1)
                            {
                                ulong mask = unchecked((ulong)Marshal.ReadInt64(buf, off + 40));
                                ushort grp = unchecked((ushort)Marshal.ReadInt16(buf, off + 48));
                                if (grp == 0 && mask != 0UL && !l3Masks.Contains(mask))
                                {
                                    l3Masks.Add(mask);
                                }
                            }
                        }
                        off += sz;
                    }
                }
            }
            catch { l3Masks.Clear(); }
            finally { Marshal.FreeHGlobal(buf); }
            return l3Masks;
        }

        private static string LookupPerfName(uint index, string fallback)
        {
            try
            {
                uint sz = 256;
                StringBuilder sb = new StringBuilder((int)sz);
                if (NativeInterop.PdhLookupPerfNameByIndexW(null, index, sb, ref sz) == 0u && sb.Length > 0)
                {
                    return sb.ToString();
                }
            }
            catch { }
            return fallback;
        }

        private void BuildLocalizedSafeDiskLatencyCounters(IntPtr pdhQuery)
        {
            try
            {
                // PerfLib standard indices: 234 = PhysicalDisk, 208 = Avg. Disk sec/Read
                string objLocal = LookupPerfName(234u, "PhysicalDisk");
                string cntLocal = LookupPerfName(208u, "Avg. Disk sec/Read");
                string[] wildcards = new string[]
                {
                    string.Format("\\{0}(*)\\{1}", objLocal, cntLocal),
                    "\\PhysicalDisk(*)\\Avg. Disk sec/Read"
                };

                for (int w = 0; w < wildcards.Length; w++)
                {
                    uint bufLen = 0;
                    NativeInterop.PdhExpandWildCardPathW(null, wildcards[w], null, ref bufLen, 0);
                    if (bufLen == 0 || bufLen > 65536u) continue;

                    char[] buf = new char[bufLen + 2];
                    if (NativeInterop.PdhExpandWildCardPathW(null, wildcards[w], buf, ref bufLen, 0) == 0u)
                    {
                        string allPaths = new string(buf, 0, (int)bufLen);
                        string[] paths = allPaths.Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int i = 0; i < paths.Length; i++)
                        {
                            int p1 = paths[i].IndexOf('(');
                            int p2 = paths[i].IndexOf(')');
                            if (p1 < 0 || p2 <= p1) continue;
                            string inst = paths[i].Substring(p1 + 1, p2 - p1 - 1);
                            if (string.Equals(inst, "_Total", StringComparison.OrdinalIgnoreCase)) continue;
                            if (_diskReadLatCounters.ContainsKey(inst)) continue;

                            IntPtr hr, hw;
                            if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, string.Format("\\PhysicalDisk({0})\\Avg. Disk sec/Read", inst), IntPtr.Zero, out hr) == 0u && hr != IntPtr.Zero)
                                _diskReadLatCounters[inst] = hr;
                            if (NativeInterop.PdhAddEnglishCounterW(pdhQuery, string.Format("\\PhysicalDisk({0})\\Avg. Disk sec/Write", inst), IntPtr.Zero, out hw) == 0u && hw != IntPtr.Zero)
                                _diskWriteLatCounters[inst] = hw;
                        }
                        if (_diskReadLatCounters.Count > 0) break;
                    }
                }
            }
            catch { }
        }

        private static bool TryReadPdhDouble(IntPtr hCounter, bool allowAbove100, out double result)
        {
            result = 0.0;
            if (hCounter == IntPtr.Zero) return false;
            NativeInterop.PDH_FMT_COUNTERVALUE_DOUBLE val;
            uint fmt = allowAbove100 ? (NativeInterop.PDH_FMT_DOUBLE | NativeInterop.PDH_FMT_NOCAP100) : NativeInterop.PDH_FMT_DOUBLE;
            uint status = NativeInterop.PdhGetFormattedCounterValue(hCounter, fmt, IntPtr.Zero, out val);
            if (status == 0u
                && (val.CStatus == NativeInterop.PDH_CSTATUS_VALID_DATA || val.CStatus == NativeInterop.PDH_CSTATUS_NEW_DATA)
                && !double.IsNaN(val.DoubleValue) && !double.IsInfinity(val.DoubleValue))
            {
                result = val.DoubleValue;
                return true;
            }
            return false;
        }

        public TelemetryPoint Sample(
            AppConfig cfg,
            out List<CoreTelemetry> coresOut,
            out List<NicTelemetry> nicsOut,
            out Dictionary<string, double> diskReadLatMs,
            out Dictionary<string, double> diskWriteLatMs)
        {
            coresOut = new List<CoreTelemetry>(_cpuCores.Count);
            nicsOut = new List<NicTelemetry>();
            diskReadLatMs = new Dictionary<string, double>();
            diskWriteLatMs = new Dictionary<string, double>();

            TelemetryPoint pt = new TelemetryPoint();
            DateTime nowLocal = DateTime.Now;
            pt.Timestamp = nowLocal.ToString("HH:mm:ss");
            pt.UnixMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            pt.MonotonicMs = NativeInterop.GetTickCount64();
            pt.CpuHasDualCcd = _hasDualCcdTopology;
            pt.GpuName = _gpuName;

            bool freshMeasuredHotSpot = false;
            ulong freshMeasuredOriginTick64 = pt.MonotonicMs;

            lock (_nativeLock)
            {
                if (_disposed) return pt;

                // 1. Collect PDH counters
                if (_pdhQuery != IntPtr.Zero && NativeInterop.PdhCollectQueryData(_pdhQuery) == 0u)
                {
                    double rawPkgMw;
                    if (TryReadPdhDouble(_cntPkgPower, true, out rawPkgMw) && rawPkgMw >= 0.0)
                    {
                        pt.CpuPkgPowerW = Math.Round(rawPkgMw / 1000.0, 2);
                        pt.HasCpuPower = true;
                    }

                    double totalTime;
                    bool hasTotalTime = TryReadPdhDouble(_cntCpuTotalTime, false, out totalTime);
                    double totalUtil;
                    bool hasTotalUtil = TryReadPdhDouble(_cntCpuTotalUtil, true, out totalUtil);
                    if (hasTotalUtil)
                    {
                        pt.CpuTaskMgrUtilityPct = Math.Round(Math.Max(0.0, totalUtil), 1);
                    }
                    if (hasTotalTime)
                    {
                        pt.CpuTotalUtilityPct = Math.Round(Math.Max(0.0, Math.Min(100.0, totalTime)), 1);
                    }
                    else if (hasTotalUtil)
                    {
                        pt.CpuTotalUtilityPct = Math.Round(Math.Max(0.0, Math.Min(100.0, totalUtil)), 1);
                    }

                    double ccd0W = 0.0, ccd1W = 0.0, maxClock = 0.0;
                    int act0 = 0, act1 = 0;
                    bool anyClockSample = false;
                    bool usedDirectActualFreq = false;

                    for (int c = 0; c < _cpuCores.Count; c++)
                    {
                        CpuCoreSlot slot = _cpuCores[c];
                        double cw = 0.0;
                        double rawCoreMw;
                        if (TryReadPdhDouble(slot.CounterCorePower, true, out rawCoreMw) && rawCoreMw >= 0.0)
                        {
                            cw = rawCoreMw / 1000.0;
                        }

                        double bestActFreq = 0.0;
                        bool hasActFreq = false;
                        for (int t = 0; t < slot.ThreadActualFreqCounters.Count; t++)
                        {
                            double fv;
                            if (TryReadPdhDouble(slot.ThreadActualFreqCounters[t], true, out fv) && fv > 100.0 && fv < 12000.0)
                            {
                                if (!hasActFreq || fv > bestActFreq) bestActFreq = fv;
                                hasActFreq = true;
                            }
                        }

                        double bestPerf = 0.0;
                        bool hasPerf = false;
                        for (int t = 0; t < slot.ThreadPerfCounters.Count; t++)
                        {
                            double pv;
                            if (TryReadPdhDouble(slot.ThreadPerfCounters[t], true, out pv) && pv > 0.0)
                            {
                                if (!hasPerf || pv > bestPerf) bestPerf = pv;
                                hasPerf = true;
                            }
                        }

                        double timeSum = 0.0;
                        int timeCnt = 0;
                        for (int t = 0; t < slot.ThreadTimeCounters.Count; t++)
                        {
                            double tv;
                            if (TryReadPdhDouble(slot.ThreadTimeCounters[t], false, out tv) && tv >= 0.0)
                            {
                                timeSum += tv;
                                timeCnt++;
                            }
                        }

                        double utilSum = 0.0;
                        int utilCnt = 0;
                        for (int t = 0; t < slot.ThreadUtilCounters.Count; t++)
                        {
                            double uv;
                            if (TryReadPdhDouble(slot.ThreadUtilCounters[t], true, out uv) && uv >= 0.0)
                            {
                                utilSum += uv;
                                utilCnt++;
                            }
                        }
                        double avgPerfUtil = utilCnt > 0 ? (utilSum / utilCnt) : 0.0;
                        double avgTime = timeCnt > 0 ? (timeSum / timeCnt) : Math.Min(100.0, avgPerfUtil);
                        double mhz = 0.0;
                        if (hasActFreq)
                        {
                            mhz = bestActFreq;
                            usedDirectActualFreq = true;
                        }
                        else if (_cpuBaseMHz > 0.0 && hasPerf)
                        {
                            mhz = _cpuBaseMHz * (bestPerf / 100.0);
                        }
                        bool lowAct = (avgTime < 1.5 && cw < 0.9);

                        if (mhz > 0.0)
                        {
                            anyClockSample = true;
                            if ((!lowAct || maxClock <= 0.0) && mhz > maxClock) maxClock = mhz;
                        }

                        if (slot.CcdIndex == 0)
                        {
                            ccd0W += cw;
                            if (!lowAct) act0++;
                        }
                        else
                        {
                            ccd1W += cw;
                            if (!lowAct) act1++;
                        }

                        CoreTelemetry ct = new CoreTelemetry();
                        ct.CoreIndex = slot.CoreIndex;
                        ct.CcdIndex = slot.CcdIndex;
                        ct.EfficiencyClass = slot.EfficiencyClass;
                        ct.PowerW = Math.Round(cw, 2);
                        ct.ClockMHz = Math.Round(mhz, 0);
                        ct.UtilityPct = Math.Round(Math.Min(100.0, avgTime), 1);
                        ct.PerfUtilityPct = Math.Round(avgPerfUtil, 1);
                        ct.IsLowActivity = lowAct;
                        ct.IsParked = false;
                        coresOut.Add(ct);
                    }

                    pt.CpuCcd0PowerW = Math.Round(ccd0W, 2);
                    pt.CpuCcd1PowerW = Math.Round(ccd1W, 2);
                    pt.CpuCoresSumPowerW = Math.Round(ccd0W + ccd1W, 2);
                    if (!pt.HasCpuPower && pt.CpuCoresSumPowerW > 0.5)
                    {
                        pt.CpuPkgPowerW = pt.CpuCoresSumPowerW;
                        pt.HasCpuPower = true;
                        pt.CpuPowerIsCoreSumFallback = true;
                    }
                    pt.HasCpuClock = anyClockSample && maxClock > 100.0;
                    pt.CpuMaxClockMHz = pt.HasCpuClock ? Math.Round(maxClock, 0) : 0.0;
                    pt.CpuClockSource = usedDirectActualFreq ? "PDH Actual Frequency" : "PDH % Processor Performance";
                    pt.ActiveCoresCcd0 = act0;
                    pt.ActiveCoresCcd1 = act1;

                    double maxRLat = 0.0, maxWLat = 0.0;
                    string worstRDisk = "", worstWDisk = "";
                    foreach (KeyValuePair<string, IntPtr> kv in _diskReadLatCounters)
                    {
                        double rSec;
                        if (TryReadPdhDouble(kv.Value, false, out rSec) && rSec >= 0.0)
                        {
                            double rMs = Math.Round(rSec * 1000.0, 2);
                            diskReadLatMs[kv.Key] = rMs;
                            if (rMs > maxRLat)
                            {
                                maxRLat = rMs;
                                worstRDisk = kv.Key;
                            }
                        }
                    }
                    foreach (KeyValuePair<string, IntPtr> kv in _diskWriteLatCounters)
                    {
                        double wSec;
                        if (TryReadPdhDouble(kv.Value, false, out wSec) && wSec >= 0.0)
                        {
                            double wMs = Math.Round(wSec * 1000.0, 2);
                            diskWriteLatMs[kv.Key] = wMs;
                            if (wMs > maxWLat)
                            {
                                maxWLat = wMs;
                                worstWDisk = kv.Key;
                            }
                        }
                    }
                    pt.MaxDiskReadLatencyMs = maxRLat;
                    pt.MaxDiskWriteLatencyMs = maxWLat;
                    pt.HighestReadDisk = worstRDisk;
                    pt.HighestWriteDisk = worstWDisk;
                    pt.HighestLatencyDisk = (maxRLat >= maxWLat && !string.IsNullOrEmpty(worstRDisk)) ? worstRDisk : worstWDisk;
                }

                // 2. Collect NVIDIA NVML GPU Telemetry (every optional call guarded individually)
                if (_nvmlReady && _nvmlDevice != IntPtr.Zero)
                {
                    uint temp, pwrMw, limMw, fan, clkGfx, clkMem, pcieGen, pcieWidth, replays;
                    ulong throttle;
                    NativeInterop.nvmlMemory_t mem;
                    NativeInterop.nvmlUtilization_t util;

                    try { if (NativeInterop.nvmlDeviceGetTemperature(_nvmlDevice, 0, out temp) == 0) pt.GpuTempC = temp; } catch { }
                    try { if (NativeInterop.nvmlDeviceGetPowerUsage(_nvmlDevice, out pwrMw) == 0) pt.GpuPowerW = Math.Round(pwrMw / 1000.0, 2); } catch { }
                    try { if (NativeInterop.nvmlDeviceGetPowerManagementLimit(_nvmlDevice, out limMw) == 0) pt.GpuPowerLimitW = Math.Round(limMw / 1000.0, 0); } catch { }
                    try { if (NativeInterop.nvmlDeviceGetFanSpeed(_nvmlDevice, out fan) == 0) pt.GpuFanPct = (int)fan; } catch { }

                    pt.GpuFanCount = (int)_gpuFanCount;
                    pt.GpuMaxPcieWidth = (int)_gpuMaxPcieWidth;
                    try
                    {
                        uint fanStructSize = (uint)Marshal.SizeOf(typeof(NativeInterop.nvmlFanSpeedInfo_t));
                        for (uint f = 0; f < Math.Min(3u, _gpuFanCount); f++)
                        {
                            NativeInterop.nvmlFanSpeedInfo_t fi = new NativeInterop.nvmlFanSpeedInfo_t();
                            fi.version = 0x01000000u | fanStructSize;
                            fi.fan = f;
                            if (NativeInterop.nvmlDeviceGetFanSpeedRPM(_nvmlDevice, ref fi) == 0)
                            {
                                if (f == 0) { pt.GpuFan1Rpm = (int)fi.speed; pt.GpuFan1Valid = true; }
                                else if (f == 1) { pt.GpuFan2Rpm = (int)fi.speed; pt.GpuFan2Valid = true; }
                                else if (f == 2) { pt.GpuFan3Rpm = (int)fi.speed; pt.GpuFan3Valid = true; }
                            }
                        }
                        pt.GpuFanRpmValid = pt.GpuFan1Valid;
                    }
                    catch { }

                    try
                    {
                        if (NativeInterop.nvmlDeviceGetUtilizationRates(_nvmlDevice, out util) == 0)
                        {
                            pt.GpuUtilPct = (int)util.gpu;
                            pt.GpuMemUtilPct = (int)util.memory;
                        }
                    }
                    catch { }
                    try
                    {
                        double usableTotalMB = 0.0, freeMB = 0.0, appUsedMB = 0.0, drvResMB = 0.0;
                        bool hasV1 = (NativeInterop.nvmlDeviceGetMemoryInfo(_nvmlDevice, out mem) == 0 && mem.total > 0UL);
                        if (hasV1)
                        {
                            usableTotalMB = mem.total / 1048576.0;
                            freeMB = mem.free / 1048576.0;
                            appUsedMB = mem.used / 1048576.0;
                            drvResMB = Math.Max(0.0, usableTotalMB - freeMB - appUsedMB);
                        }

                        try
                        {
                            NativeInterop.nvmlMemory_v2_t mem2 = new NativeInterop.nvmlMemory_v2_t();
                            mem2.version = (uint)Marshal.SizeOf(typeof(NativeInterop.nvmlMemory_v2_t)) | (2u << 24);
                            if (NativeInterop.nvmlDeviceGetMemoryInfo_v2(_nvmlDevice, ref mem2) == 0 && mem2.total > 0UL)
                            {
                                usableTotalMB = mem2.total / 1048576.0;
                                freeMB = mem2.free / 1048576.0;
                                drvResMB = mem2.reserved / 1048576.0;
                                // Verified on Driver 591.86 WDDM: mem2.used equals exact dedicated usage (excluding reserved), while total - free = used + reserved!
                                appUsedMB = mem2.used / 1048576.0;
                            }
                        }
                        catch { }

                        bool nvapiMemMatched = false;
                        if (usableTotalMB > 0.0 && _nvapiReady && _nvapiGetMemInfo != null && _nvapiAuxBuf != IntPtr.Zero)
                        {
                            try
                            {
                                for (int z = 0; z < 32; z += 8) Marshal.WriteInt64(_nvapiAuxBuf, z, 0L);
                                // NV_DISPLAY_DRIVER_MEMORY_INFO_V2: sizeof = 24 (0x18), version = 2 -> 0x00020018
                                Marshal.WriteInt32(_nvapiAuxBuf, 0, 0x00020018);
                                if (_nvapiGetMemInfo(_nvapiGpuHandle, _nvapiAuxBuf) == 0)
                                {
                                    uint dedTotalKB = unchecked((uint)Marshal.ReadInt32(_nvapiAuxBuf, 4));
                                    uint availUsableKB = unchecked((uint)Marshal.ReadInt32(_nvapiAuxBuf, 8));
                                    uint curFreeKB = unchecked((uint)Marshal.ReadInt32(_nvapiAuxBuf, 20));
                                    double nvPhysTotalMB = dedTotalKB / 1024.0;
                                    double nvUsableMB = availUsableKB / 1024.0;
                                    double nvFreeMB = curFreeKB / 1024.0;

                                    if (nvPhysTotalMB >= usableTotalMB && Math.Abs(nvUsableMB - usableTotalMB) <= 32.0 && nvFreeMB <= nvPhysTotalMB)
                                    {
                                        pt.GpuVramTotalMB = Math.Round(nvPhysTotalMB, 0);
                                        pt.GpuVramUsedMB = Math.Round(Math.Max(0.0, nvPhysTotalMB - nvFreeMB), 0);
                                        pt.GpuVramAppUsedMB = Math.Round(appUsedMB, 0);
                                        pt.GpuVramReservedMB = Math.Round(Math.Max(0.0, pt.GpuVramUsedMB - pt.GpuVramAppUsedMB), 0);
                                        pt.GpuVramSource = "NVAPI 物理总显存 + NVML 专用拆分";
                                        nvapiMemMatched = true;
                                    }
                                }
                            }
                            catch { }
                        }

                        if (!nvapiMemMatched && usableTotalMB > 0.0)
                        {
                            double allocUsedMB = (usableTotalMB >= freeMB && freeMB > 0.0) ? (usableTotalMB - freeMB) : (appUsedMB + drvResMB);
                            pt.GpuVramTotalMB = Math.Round(usableTotalMB, 0);
                            pt.GpuVramUsedMB = Math.Round(Math.Max(appUsedMB, allocUsedMB), 0);
                            pt.GpuVramAppUsedMB = Math.Round(appUsedMB, 0);
                            pt.GpuVramReservedMB = Math.Round(Math.Max(0.0, drvResMB), 0);
                            pt.GpuVramSource = "NVML v2 (含驱动保留)";
                        }
                    }
                    catch { }
                    try { if (NativeInterop.nvmlDeviceGetClockInfo(_nvmlDevice, 0, out clkGfx) == 0) pt.GpuCoreClockMHz = (int)clkGfx; } catch { }
                    try { if (NativeInterop.nvmlDeviceGetClockInfo(_nvmlDevice, 2, out clkMem) == 0) pt.GpuMemClockMHz = (int)clkMem; } catch { }
                    try { if (NativeInterop.nvmlDeviceGetCurrPcieLinkGeneration(_nvmlDevice, out pcieGen) == 0) pt.GpuPcieGen = (int)pcieGen; } catch { }
                    try { if (NativeInterop.nvmlDeviceGetCurrPcieLinkWidth(_nvmlDevice, out pcieWidth) == 0) pt.GpuPcieWidth = (int)pcieWidth; } catch { }
                    try
                    {
                        if (NativeInterop.nvmlDeviceGetPcieReplayCounter(_nvmlDevice, out replays) == 0)
                        {
                            pt.GpuPcieReplays = replays;
                            if (_hasPrevReplays && replays >= _prevGpuReplays)
                            {
                                pt.GpuPcieReplayDelta = replays - _prevGpuReplays;
                            }
                            _prevGpuReplays = replays;
                            _hasPrevReplays = true;
                        }
                    }
                    catch { }
                    try
                    {
                        if (NativeInterop.nvmlDeviceGetCurrentClocksEventReasons(_nvmlDevice, out throttle) == 0)
                        {
                            pt.HasGpuThrottleMask = true;
                            pt.GpuThrottleMask = throttle;
                            if (!_hasCachedThrottle || throttle != _cachedThrottleMask)
                            {
                                string shortTok;
                                _cachedThrottleText = DecodeThrottleMask(throttle, out shortTok);
                                _cachedThrottleShortTok = shortTok;
                                _cachedThrottleMask = throttle;
                                _hasCachedThrottle = true;
                            }
                            pt.GpuThrottleText = _cachedThrottleText;
                            pt.GpuLimitShortToken = _cachedThrottleShortTok;
                        }
                    }
                    catch { }
                }

                // 2a. Native NVAPI Bus Interface & Video Engine Utilization (zero external process, <10us)
                if (_nvapiReady && _nvapiGetDynPstates != null && _nvapiAuxBuf != IntPtr.Zero)
                {
                    try
                    {
                        for (int z = 0; z < 72; z += 8) Marshal.WriteInt64(_nvapiAuxBuf, z, 0L);
                        // NV_GPU_DYNAMIC_PSTATES_INFO_EX: sizeof = 72 (0x48), version = 1 -> 0x00010048
                        Marshal.WriteInt32(_nvapiAuxBuf, 0, 0x00010048);
                        if (_nvapiGetDynPstates(_nvapiGpuHandle, _nvapiAuxBuf) == 0)
                        {
                            // domain[2] = VID (offset 8 + 16 = 24), domain[3] = BUS (offset 8 + 24 = 32)
                            int vidPresent = Marshal.ReadInt32(_nvapiAuxBuf, 24);
                            int vidPct = Marshal.ReadInt32(_nvapiAuxBuf, 28);
                            if ((vidPresent & 1) != 0 && vidPct >= 0 && vidPct <= 100)
                            {
                                pt.HasGpuVideoLoad = true;
                                pt.GpuVideoLoadPct = vidPct;
                            }

                            int busPresent = Marshal.ReadInt32(_nvapiAuxBuf, 32);
                            int busPct = Marshal.ReadInt32(_nvapiAuxBuf, 36);
                            if ((busPresent & 1) != 0 && busPct >= 0 && busPct <= 100)
                            {
                                pt.HasGpuBusLoad = true;
                                pt.GpuBusLoadPct = busPct;
                                pt.GpuBusLoadSource = "NVIDIA NVAPI DynamicPstates";
                            }
                        }
                    }
                    catch { }
                }

                // 2a-2. Native NVAPI GPU Core Voltage (VDDC) & On-Board PMGR 16-Pin / PCIe Power & Voltage Rails (zero external tool needed!)
                if (_nvapiReady && _nvapiGetVoltRails != null && _nvapiAuxBuf != IntPtr.Zero)
                {
                    try
                    {
                        for (int z = 0; z < 80; z += 8) Marshal.WriteInt64(_nvapiAuxBuf, z, 0L);
                        // NV_GPU_CLIENT_VOLT_RAILS_STATUS_V1: sizeof = 0x4C (76), version = 1 -> 0x0001004C
                        Marshal.WriteInt32(_nvapiAuxBuf, 0, 0x0001004C);
                        if (_nvapiGetVoltRails(_nvapiGpuHandle, _nvapiAuxBuf) == 0)
                        {
                            uint uv = unchecked((uint)Marshal.ReadInt32(_nvapiAuxBuf, 0x28));
                            if (uv >= 300000u && uv <= 1650000u)
                            {
                                pt.HasGpuCoreVolt = true;
                                pt.GpuCoreVoltV = Math.Round(uv / 1000000.0, 3);
                                pt.GpuVoltSource = "NVIDIA NVAPI 直读";
                            }
                        }
                    }
                    catch { }
                }

                if (_nvapiReady && _nvapiGetPwrMonStatus != null && _nvapiPwrStatBuf != IntPtr.Zero && _nvapiPwrChMask != 0u)
                {
                    try
                    {
                        for (int z = 0; z < 0x5A0; z += 8) Marshal.WriteInt64(_nvapiPwrStatBuf, z, 0L);
                        // NV_GPU_POWER_MONITOR_STATUS_V1: sizeof = 0x59C (1436), version = 1 -> 0x0001059C
                        Marshal.WriteInt32(_nvapiPwrStatBuf, 0, 0x0001059C);
                        Marshal.WriteInt32(_nvapiPwrStatBuf, 4, unchecked((int)_nvapiPwrChMask));
                        if (_nvapiGetPwrMonStatus(_nvapiGpuHandle, _nvapiPwrStatBuf) == 0)
                        {
                            if (_nvapi16PinChannels.Count > 0)
                            {
                                ulong sum16Mw = 0UL;
                                uint min16Uv = uint.MaxValue;
                                bool any16 = false;
                                for (int i = 0; i < _nvapi16PinChannels.Count; i++)
                                {
                                    int statOff = 0x1C + _nvapi16PinChannels[i] * 0x2C;
                                    uint chMw = unchecked((uint)Marshal.ReadInt32(_nvapiPwrStatBuf, statOff));
                                    uint chUv = unchecked((uint)Marshal.ReadInt32(_nvapiPwrStatBuf, statOff + 16));
                                    if (chMw <= 1200000u)
                                    {
                                        sum16Mw += chMw;
                                        any16 = true;
                                    }
                                    if (chUv >= 8000000u && chUv <= 15000000u && chUv < min16Uv)
                                    {
                                        min16Uv = chUv;
                                    }
                                }
                                if (any16)
                                {
                                    pt.HasGpu16PinPower = true;
                                    pt.Gpu16PinPowerW = Math.Round(sum16Mw / 1000.0, 1);
                                    pt.Gpu16PinSource = "NVIDIA NVAPI PMGR 直读";
                                }
                                if (min16Uv < uint.MaxValue)
                                {
                                    pt.HasGpu16PinVolt = true;
                                    pt.Gpu16PinVoltV = Math.Round(min16Uv / 1000000.0, 3);
                                    pt.Gpu16PinSource = "NVIDIA NVAPI PMGR 直读";
                                }
                            }

                            if (_nvapiPcieSlotChannel >= 0)
                            {
                                int pcieOff = 0x1C + _nvapiPcieSlotChannel * 0x2C;
                                uint pcieMw = unchecked((uint)Marshal.ReadInt32(_nvapiPwrStatBuf, pcieOff));
                                if (pcieMw <= 150000u)
                                {
                                    pt.HasGpuPcieSlotPower = true;
                                    pt.GpuPcieSlotPowerW = Math.Round(pcieMw / 1000.0, 1);
                                }
                            }

                            if (_nvapiChipPowerChannel >= 0)
                            {
                                int chipOff = 0x1C + _nvapiChipPowerChannel * 0x2C;
                                uint chipMw = unchecked((uint)Marshal.ReadInt32(_nvapiPwrStatBuf, chipOff));
                                if (chipMw > 0u && chipMw <= 1000000u)
                                {
                                    pt.HasGpuChipPower = true;
                                    pt.GpuChipPowerW = Math.Round(chipMw / 1000.0, 1);
                                }
                            }
                        }
                    }
                    catch { }
                }

                // 2b. Bus-matched NvAPI Thermal Sensors
                pt.GpuHotSpotState = HotSpotMeasurementState.Unavailable;
                pt.GpuHotSpotSource = "未检测";
                if (_nvapiReady && _nvapiThermBuf != IntPtr.Zero && _nvapiGetThermal != null)
                {
                    try
                    {
                        for (int z = 0; z < 176; z += 8) Marshal.WriteInt64(_nvapiThermBuf, z, 0L);
                        Marshal.WriteInt32(_nvapiThermBuf, 0, 0x000200A8);
                        Marshal.WriteInt32(_nvapiThermBuf, 4, 0x0E);
                        if (_nvapiGetThermal(_nvapiGpuHandle, _nvapiThermBuf) == 0)
                        {
                            int rawCore = Marshal.ReadInt32(_nvapiThermBuf, 11 * 4);
                            int rawMem = Marshal.ReadInt32(_nvapiThermBuf, 12 * 4);
                            int rawHot = Marshal.ReadInt32(_nvapiThermBuf, 13 * 4);
                            if (rawCore > 0 && rawCore < 38400) pt.GpuTempC = Math.Round(rawCore / 256.0, 1);
                            if (rawMem > 0 && rawMem < 38400) pt.GpuMemTempC = Math.Round(rawMem / 256.0, 1);

                            if (rawHot > 0 && rawHot < 51200 && pt.GpuTempC > 0)
                            {
                                pt.GpuHotSpotTempC = Math.Round(rawHot / 256.0, 1);
                                pt.GpuHotSpotDeltaC = Math.Round(Math.Max(0.0, pt.GpuHotSpotTempC - pt.GpuTempC), 1);
                                pt.GpuHotSpotState = HotSpotMeasurementState.Measured;
                                pt.GpuHotSpotMasked = false;
                                pt.GpuHotSpotIsEstimated = false;
                                pt.GpuHotSpotSource = "NvAPI Ch3";
                                freshMeasuredHotSpot = true;
                            }
                            else if (rawHot >= 65024)
                            {
                                pt.GpuHotSpotMasked = true;
                            }
                        }
                    }
                    catch { }
                }

                // 2c. Hardware-gated, SHA-256 verified Blackwell BAR0+0xAD0A90 Direct Reader
                if (!freshMeasuredHotSpot && _nvmlReady && pt.GpuTempC > 0)
                {
                    double bar0Hot;
                    if (_pawnNvidia.TryReadBlackwellHotSpot(
                        _hasGpuPciIdentity, _gpuPciCombinedId, _gpuName,
                        _gpuPciDomain, _gpuPciBus, _gpuPciDevice, _gpuPciFunction, out bar0Hot))
                    {
                        pt.GpuHotSpotTempC = bar0Hot;
                        pt.GpuHotSpotDeltaC = Math.Round(Math.Max(0.0, pt.GpuHotSpotTempC - pt.GpuTempC), 1);
                        pt.GpuHotSpotState = HotSpotMeasurementState.Measured;
                        pt.GpuHotSpotMasked = false;
                        pt.GpuHotSpotIsEstimated = false;
                        pt.GpuHotSpotSource = "BAR0 直读";
                        freshMeasuredHotSpot = true;
                    }
                    pt.PawnIoStatusText = _pawnNvidia.LastDiagnostic;
                }

                // 2c-2. 1s Zero-Subprocess AMD Zen..Zen 5 Native SMN Die Thermal Reader
                double smnTdieC, smnCcd1C, smnCcd2C, smnCcdMaxC;
                bool smnHasCcd;
                if (_pawnAmdCpu.TryReadThermal(out smnTdieC, out smnHasCcd, out smnCcd1C, out smnCcd2C, out smnCcdMaxC))
                {
                    pt.CpuTempC = smnTdieC;
                    pt.CpuTempSource = "AMD SMN Tctl/Tdie 直读";
                    if (smnHasCcd)
                    {
                        pt.HasCpuCcdTemp = true;
                        pt.CpuCcd1TempC = smnCcd1C;
                        pt.CpuCcd2TempC = smnCcd2C;
                        pt.CpuCcdMaxTempC = smnCcdMaxC;
                    }
                }
#if UNIVERSAL_EDITION
                else if (_pawnIntelCpu.IsIntelCpu)
                {
                    bool iHasTemp, iHasPwr, iHasVid;
                    double iTempC, iPkgW, iCoreW, iVidV;
                    if (_pawnIntelCpu.TrySampleIntel(pt.MonotonicMs, out iHasTemp, out iTempC, out iHasPwr, out iPkgW, out iCoreW, out iHasVid, out iVidV))
                    {
                        if (iHasTemp && pt.CpuTempC <= 0)
                        {
                            pt.CpuTempC = iTempC;
                            pt.CpuTempSource = "Intel DTS MSR 直读";
                        }
                        if (iHasPwr && !pt.HasCpuPower)
                        {
                            pt.HasCpuPower = true;
                            pt.CpuPkgPowerW = iPkgW;
                            pt.CpuCcd0PowerW = iCoreW;
                        }
                        if (iHasVid && pt.CpuCoreVoltV <= 0)
                        {
                            pt.CpuCoreVoltV = iVidV;
                            pt.CpuCoreVoltSource = "Intel VID MSR 直读";
                        }
                    }
                }
#endif

                // 2c-3. 1s Cooperative Zero-Disturbance Read-Only Motherboard Super I/O Reader (Fans, Pump, Voltages, Temps)
                SuperIoSnapshot sio;
                if (_superIo.TrySample(out sio) && sio.Available)
                {
                    pt.HasSuperIo = true;
                    pt.SuperIoChipName = sio.ChipName;
                    pt.SuperIoDiagnostic = _superIo.LastDiagnostic;

                    pt.HasAioPump = sio.HasAioPump;
                    pt.AioPumpRpm = sio.AioPumpRpm;
                    pt.AioPumpDutyPct = sio.AioPumpDutyPct;

                    pt.HasCpuFan = sio.HasCpuFan;
                    pt.CpuFanRpm = sio.CpuFanRpm;
                    pt.CpuFanDutyPct = sio.CpuFanDutyPct;

                    pt.HasEzConnFan = sio.HasEzConnFan;
                    pt.EzConnFanRpm = sio.EzConnFanRpm;

                    pt.ActiveSysFanCount = sio.ActiveSysFanCount;
                    pt.SysFanMinRpm = sio.SysFanMinRpm;
                    pt.SysFanMaxRpm = sio.SysFanMaxRpm;
                    if (sio.SysFanRpms != null && sio.SysFanRpms.Length >= 6)
                    {
                        pt.SysFan1Rpm = sio.SysFanRpms[0];
                        pt.SysFan2Rpm = sio.SysFanRpms[1];
                        pt.SysFan3Rpm = sio.SysFanRpms[2];
                        pt.SysFan4Rpm = sio.SysFanRpms[3];
                        pt.SysFan5Rpm = sio.SysFanRpms[4];
                        pt.SysFan6Rpm = sio.SysFanRpms[5];
                    }

                    pt.HasMoboSysTemp = sio.HasMoboSysTemp;
                    pt.MoboSysTempC = sio.MoboSysTempC;
                    pt.HasMoboMosTemp = sio.HasMoboMosTemp;
                    pt.MoboMosTempC = sio.MoboMosTempC;
                    pt.HasMoboPchTemp = sio.HasMoboPchTemp;
                    pt.MoboPchTempC = sio.MoboPchTempC;
                    pt.HasCpuSocketTemp = sio.HasCpuSocketTemp;
                    pt.CpuSocketTempC = sio.CpuSocketTempC;

                    pt.HasMobo12V = sio.HasMobo12V;
                    pt.Mobo12V = sio.Mobo12V;
                    pt.HasMobo5V = sio.HasMobo5V;
                    pt.Mobo5V = sio.Mobo5V;
                    pt.HasMobo3V3 = sio.HasMobo3V3;
                    pt.Mobo3V3 = sio.Mobo3V3;
                    pt.HasDramVdd = sio.HasDramVdd;
                    pt.DramVddV = sio.DramVddV;

                    if (sio.HasCpuVcore && sio.CpuVcoreV > 0)
                    {
                        pt.CpuCoreVoltV = sio.CpuVcoreV;
                        pt.CpuCoreVoltSource = sio.ChipName + " 板载直读";
                    }
                    if (sio.HasCpuSocVolt && sio.CpuSocVoltV > 0)
                    {
                        pt.CpuSocVoltV = sio.CpuSocVoltV;
                        pt.CpuSocVoltSource = sio.ChipName + " 板载直读";
                    }
                }
                else
                {
                    pt.SuperIoDiagnostic = _superIo.LastDiagnostic;
                    pt.SysFan1Rpm = -1;
                    pt.SysFan2Rpm = -1;
                    pt.SysFan3Rpm = -1;
                    pt.SysFan4Rpm = -1;
                    pt.SysFan5Rpm = -1;
                    pt.SysFan6Rpm = -1;
                }
            }

            // 2d. Liveness-, Bus- & Adapter-verified Passive Shared Memory Enrichment (outside _nativeLock!)
            ExternalSensorEnrichment extEnrich;
            TryReadLiveExternalSharedMemEnrichment(pt.MonotonicMs, _gpuName, out extEnrich);
            if (!freshMeasuredHotSpot && pt.GpuTempC > 0 && extEnrich.HasHotSpot)
            {
                pt.GpuHotSpotTempC = Math.Round(extEnrich.HotSpotC, 1);
                pt.GpuHotSpotDeltaC = Math.Round(Math.Max(0.0, pt.GpuHotSpotTempC - pt.GpuTempC), 1);
                pt.GpuHotSpotState = HotSpotMeasurementState.Measured;
                pt.GpuHotSpotMasked = false;
                pt.GpuHotSpotIsEstimated = false;
                pt.GpuHotSpotSource = extEnrich.HotSpotSource;
                freshMeasuredHotSpot = true;
                freshMeasuredOriginTick64 = extEnrich.HotSpotProducerTick64;
            }
            if (!pt.HasGpuCoreVolt && extEnrich.HasGpuCoreVolt)
            {
                pt.HasGpuCoreVolt = true;
                pt.GpuCoreVoltV = Math.Round(extEnrich.GpuCoreVoltV, 3);
                pt.GpuVoltSource = extEnrich.GpuVoltSource;
            }
            if (!pt.HasGpu16PinVolt && extEnrich.HasGpu16PinVolt)
            {
                pt.HasGpu16PinVolt = true;
                pt.Gpu16PinVoltV = Math.Round(extEnrich.Gpu16PinVoltV, 3);
                pt.Gpu16PinSource = extEnrich.Gpu16PinSource;
            }
            if (!pt.HasGpu16PinPower && extEnrich.HasGpu16PinPower)
            {
                pt.HasGpu16PinPower = true;
                pt.Gpu16PinPowerW = Math.Round(extEnrich.Gpu16PinPowerW, 1);
                if (string.IsNullOrEmpty(pt.Gpu16PinSource)) pt.Gpu16PinSource = extEnrich.Gpu16PinSource;
            }
            if (!pt.HasGpuChipPower && extEnrich.HasGpuChipPower)
            {
                pt.HasGpuChipPower = true;
                pt.GpuChipPowerW = Math.Round(extEnrich.GpuChipPowerW, 1);
            }
            if (!pt.HasGpuPcieSlotPower && extEnrich.HasGpuPcieSlotPower)
            {
                pt.HasGpuPcieSlotPower = true;
                pt.GpuPcieSlotPowerW = Math.Round(extEnrich.GpuPcieSlotPowerW, 1);
            }
            if (!pt.HasGpuBusLoad && extEnrich.HasGpuBusLoad)
            {
                pt.HasGpuBusLoad = true;
                pt.GpuBusLoadPct = extEnrich.GpuBusLoadPct;
                pt.GpuBusLoadSource = extEnrich.GpuBusLoadSource;
            }
            if (pt.CpuTempC <= 0 && extEnrich.HasCpuTemp)
            {
                pt.CpuTempC = Math.Round(extEnrich.CpuTempC, 1);
                pt.CpuTempSource = extEnrich.CpuTempSource;
            }
#if UNIVERSAL_EDITION
            _univPowerAcpi.SampleBattery(pt.MonotonicMs, pt);
            if (pt.CpuTempC <= 0)
            {
                double acpiTzC;
                if (_univPowerAcpi.TryReadAcpiThermalZoneTempC(out acpiTzC))
                {
                    pt.CpuTempC = acpiTzC;
                    pt.CpuTempSource = "ACPI Thermal Zone";
                }
            }
            if (!_nvmlReady)
            {
                _univGpuFallback.SampleFallbackGpuIfNeeded(pt.MonotonicMs, pt, ref freshMeasuredHotSpot);
            }
#endif

            // 2e. 4-State HotSpot Resolution (non-stacking monotonic producer age!)
            if (freshMeasuredHotSpot)
            {
                bool firstMeasured = !_hasMeasuredHotSpot;
                _hasMeasuredHotSpot = true;
                _lastHwHotSpotC = pt.GpuHotSpotTempC;
                _lastHwCoreTempC = pt.GpuTempC;
                _lastHwDeltaC = pt.GpuHotSpotDeltaC;
                _lastHwSource = pt.GpuHotSpotSource;
                _lastHwReadTick64 = freshMeasuredOriginTick64;
                ulong curAge = pt.MonotonicMs >= freshMeasuredOriginTick64 ? (pt.MonotonicMs - freshMeasuredOriginTick64) : 0UL;
                pt.GpuHotSpotAgeMs = (long)curAge;

                if (firstMeasured)
                {
                    lock (_sync)
                    {
                        _extremes["GpuHotSpotTempC"] = new MetricValue();
                        _extremes["GpuHotSpotDeltaC"] = new MetricValue();
                    }
                }
            }
            else if (_hasMeasuredHotSpot && pt.GpuTempC > 0 && (pt.MonotonicMs - _lastHwReadTick64) <= HotSpotShortHoldMaxMs)
            {
                ulong ageMs = pt.MonotonicMs - _lastHwReadTick64;
                pt.GpuHotSpotTempC = _lastHwHotSpotC;
                pt.GpuHotSpotDeltaC = _lastHwDeltaC;
                pt.GpuHotSpotState = HotSpotMeasurementState.HeldShort;
                pt.GpuHotSpotAgeMs = (long)ageMs;
                pt.GpuHotSpotIsEstimated = false;
                pt.GpuHotSpotSource = string.Format("{0} (短时保持 {1:0.0}s)", _lastHwSource, ageMs / 1000.0);
            }
            else
            {
                // Hardware source expired (>8s) or never connected: never pretend old values are live silicon!
                _hasMeasuredHotSpot = false;
                if (_nvmlReady && pt.GpuTempC > 0 && PawnIoNvidiaHotSpot.IsSupportedBlackwellDevice(_gpuPciCombinedId))
                {
                    double vramCoupling = pt.GpuMemTempC > pt.GpuTempC ? (pt.GpuMemTempC - pt.GpuTempC) * 0.12 : 0.0;
                    double estDelta = 2.8 + 0.034 * pt.GpuPowerW + 0.015 * pt.GpuUtilPct + vramCoupling;
                    if (estDelta < 2.8) estDelta = 2.8;
                    if (estDelta > 22.0) estDelta = 22.0;
                    pt.GpuHotSpotTempC = Math.Round(pt.GpuTempC + estDelta, 1);
                    pt.GpuHotSpotDeltaC = Math.Round(estDelta, 1);
                    pt.GpuHotSpotState = HotSpotMeasurementState.Estimated;
                    pt.GpuHotSpotIsEstimated = true;
                    pt.GpuHotSpotSource = PawnIoNvidiaHotSpot.IsPawnIoDriverInstalled()
                        ? ("热阻估算 (" + (string.IsNullOrEmpty(pt.PawnIoStatusText) ? "待连接" : pt.PawnIoStatusText) + ")")
                        : "IBHE 热阻估算";
                }
                else
                {
                    pt.GpuHotSpotTempC = 0.0;
                    pt.GpuHotSpotDeltaC = 0.0;
                    pt.GpuHotSpotState = HotSpotMeasurementState.Unavailable;
                    pt.GpuHotSpotIsEstimated = false;
                    pt.GpuHotSpotSource = "传感器未公开";
                }
            }

            // 3. Collect Physical RAM via GlobalMemoryStatusEx
            NativeInterop.MEMORYSTATUSEX memEx = new NativeInterop.MEMORYSTATUSEX();
            if (NativeInterop.GlobalMemoryStatusEx(memEx) && memEx.ullTotalPhys > 0)
            {
                double totalGB = memEx.ullTotalPhys / 1073741824.0;
                double availGB = memEx.ullAvailPhys / 1073741824.0;
                pt.RamTotalGB = Math.Round(totalGB, 2);
                pt.RamUsedGB = Math.Round(totalGB - availGB, 2);
                pt.RamUsedPct = Math.Round(((totalGB - availGB) / totalGB) * 100.0, 1);
            }

            // 4. Collect Physical Network Interfaces & Per-Adapter Monotonic Deltas
            CollectPhysicalNetworkTelemetry(pt, nicsOut);

            // 5. Zero-Handle Foreground Game & Fullscreen 3D Load Detection + 1s Live Zero-Alloc Self Memory
            DetectActiveGameZeroHandle(cfg, pt);
            if (_cachedSelfWsMB <= 0.0 || (pt.MonotonicMs - _lastSelfMemPollTick64) >= 900UL)
            {
                _lastSelfMemPollTick64 = pt.MonotonicMs;
                try
                {
                    IntPtr hSelf = NativeInterop.GetCurrentProcess();
                    NativeInterop.PROCESS_MEMORY_COUNTERS_EX2 pmc2;
                    uint cb2 = (uint)Marshal.SizeOf(typeof(NativeInterop.PROCESS_MEMORY_COUNTERS_EX2));
                    if (NativeInterop.K32GetProcessMemoryInfoEx2(hSelf, out pmc2, cb2) && pmc2.PrivateWorkingSetSize.ToUInt64() > 0UL)
                    {
                        _cachedSelfWsMB = Math.Round(pmc2.WorkingSetSize.ToUInt64() / 1048576.0, 2);
                        _cachedSelfPrivWsMB = Math.Round(pmc2.PrivateWorkingSetSize.ToUInt64() / 1048576.0, 2);
                        _cachedSelfPrivateCommitMB = Math.Round(pmc2.PrivateUsage.ToUInt64() / 1048576.0, 2);
                    }
                    else
                    {
                        NativeInterop.PROCESS_MEMORY_COUNTERS_EX pmc;
                        uint cb = (uint)Marshal.SizeOf(typeof(NativeInterop.PROCESS_MEMORY_COUNTERS_EX));
                        if (NativeInterop.K32GetProcessMemoryInfo(hSelf, out pmc, cb))
                        {
                            _cachedSelfWsMB = Math.Round(pmc.WorkingSetSize.ToUInt64() / 1048576.0, 2);
                            _cachedSelfPrivWsMB = _cachedSelfWsMB;
                            _cachedSelfPrivateCommitMB = Math.Round(pmc.PrivateUsage.ToUInt64() / 1048576.0, 2);
                        }
                    }
                }
                catch { }
            }
            pt.SelfMemoryMB = _cachedSelfWsMB;
            pt.SelfPrivateWorkingSetMB = _cachedSelfPrivWsMB > 0.0 ? _cachedSelfPrivWsMB : _cachedSelfWsMB;
            pt.SelfPrivateCommitMB = _cachedSelfPrivateCommitMB;

            // 6. Update Session-Wide Min/Max Extremes ONLY with valid measured values!
            lock (_sync)
            {
                if (pt.CpuTempC > 0) _extremes["CpuTempC"].Update(pt.CpuTempC);
                if (pt.HasCpuCcdTemp && pt.CpuCcdMaxTempC > 0) _extremes["CpuCcdMaxTempC"].Update(pt.CpuCcdMaxTempC);
                if (pt.HasCpuCcdTemp && pt.CpuCcd1TempC > 0) _extremes["CpuCcd1TempC"].Update(pt.CpuCcd1TempC);
                if (pt.HasCpuCcdTemp && pt.CpuHasDualCcd && pt.CpuCcd2TempC > 0) _extremes["CpuCcd2TempC"].Update(pt.CpuCcd2TempC);
                if (pt.HasCpuSocketTemp && pt.CpuSocketTempC > 0) _extremes["CpuSocketTempC"].Update(pt.CpuSocketTempC);
                if (pt.CpuCoreVoltV > 0) _extremes["CpuCoreVoltV"].Update(pt.CpuCoreVoltV);
                if (pt.CpuSocVoltV > 0) _extremes["CpuSocVoltV"].Update(pt.CpuSocVoltV);
                if (pt.HasCpuPower && !pt.CpuPowerIsCoreSumFallback) _extremes["CpuPkgPowerW"].Update(pt.CpuPkgPowerW);
                if (pt.HasCpuPower && pt.CpuCcd0PowerW >= 0) _extremes["CpuCcd0PowerW"].Update(pt.CpuCcd0PowerW);
                if (pt.HasCpuPower && pt.CpuHasDualCcd && pt.CpuCcd1PowerW >= 0) _extremes["CpuCcd1PowerW"].Update(pt.CpuCcd1PowerW);
                if (pt.HasCpuClock) _extremes["CpuMaxClockMHz"].Update(pt.CpuMaxClockMHz);
                _extremes["CpuTotalUtilityPct"].Update(pt.CpuTotalUtilityPct);
                if (pt.CpuTaskMgrUtilityPct >= 0) _extremes["CpuTaskMgrUtilityPct"].Update(pt.CpuTaskMgrUtilityPct);

                if (pt.HasAioPump && pt.AioPumpRpm >= 0) _extremes["AioPumpRpm"].Update(pt.AioPumpRpm);
                if (pt.HasAioPump && pt.AioPumpDutyPct >= 0) _extremes["AioPumpDutyPct"].Update(pt.AioPumpDutyPct);
                if (pt.HasCpuFan && pt.CpuFanRpm >= 0) _extremes["CpuFanRpm"].Update(pt.CpuFanRpm);
                if (pt.HasCpuFan && pt.CpuFanDutyPct >= 0) _extremes["CpuFanDutyPct"].Update(pt.CpuFanDutyPct);
                if (pt.ActiveSysFanCount > 0 && pt.SysFanMaxRpm > 0) _extremes["SysFanMaxRpm"].Update(pt.SysFanMaxRpm);
                if (pt.HasMoboSysTemp && pt.MoboSysTempC > 0) _extremes["MoboSysTempC"].Update(pt.MoboSysTempC);
                if (pt.HasMoboMosTemp && pt.MoboMosTempC > 0) _extremes["MoboMosTempC"].Update(pt.MoboMosTempC);
                if (pt.HasMoboPchTemp && pt.MoboPchTempC > 0) _extremes["MoboPchTempC"].Update(pt.MoboPchTempC);
                if (pt.HasMobo12V && pt.Mobo12V > 0) _extremes["Mobo12V"].Update(pt.Mobo12V);
                if (pt.HasMobo5V && pt.Mobo5V > 0) _extremes["Mobo5V"].Update(pt.Mobo5V);
                if (pt.HasMobo3V3 && pt.Mobo3V3 > 0) _extremes["Mobo3V3"].Update(pt.Mobo3V3);
                if (pt.HasDramVdd && pt.DramVddV > 0) _extremes["DramVddV"].Update(pt.DramVddV);

                if (pt.GpuTempC > 0) _extremes["GpuTempC"].Update(pt.GpuTempC);
                if (pt.GpuHotSpotState == HotSpotMeasurementState.Measured && pt.GpuHotSpotTempC > 0)
                {
                    _extremes["GpuHotSpotTempC"].Update(pt.GpuHotSpotTempC);
                    _extremes["GpuHotSpotDeltaC"].Update(pt.GpuHotSpotDeltaC);
                }
                if (pt.GpuMemTempC > 0) _extremes["GpuMemTempC"].Update(pt.GpuMemTempC);
                if (pt.HasGpuCoreVolt && pt.GpuCoreVoltV > 0) _extremes["GpuCoreVoltV"].Update(pt.GpuCoreVoltV);
                if (pt.HasGpu16PinVolt && pt.Gpu16PinVoltV > 0) _extremes["Gpu16PinVoltV"].Update(pt.Gpu16PinVoltV);
                if (pt.HasGpu16PinPower && pt.Gpu16PinPowerW >= 0) _extremes["Gpu16PinPowerW"].Update(pt.Gpu16PinPowerW);
                if (pt.HasGpuPcieSlotPower && pt.GpuPcieSlotPowerW >= 0) _extremes["GpuPcieSlotPowerW"].Update(pt.GpuPcieSlotPowerW);
                if (pt.HasGpuBusLoad) _extremes["GpuBusLoadPct"].Update(pt.GpuBusLoadPct);
                if (_nvmlReady)
                {
                    _extremes["GpuPowerW"].Update(pt.GpuPowerW);
                    _extremes["GpuFanPct"].Update(pt.GpuFanPct);
                    if (pt.GpuFan1Valid) _extremes["GpuFan1Rpm"].Update(pt.GpuFan1Rpm);
                    if (pt.GpuFan2Valid) _extremes["GpuFan2Rpm"].Update(pt.GpuFan2Rpm);
                    if (pt.GpuFan3Valid) _extremes["GpuFan3Rpm"].Update(pt.GpuFan3Rpm);
                    _extremes["GpuUtilPct"].Update(pt.GpuUtilPct);
                    _extremes["GpuMemUtilPct"].Update(pt.GpuMemUtilPct);
                    if (pt.GpuVramTotalMB > 0)
                    {
                        _extremes["GpuVramUsedMB"].Update(pt.GpuVramUsedMB);
                        _extremes["GpuVramAppUsedMB"].Update(pt.GpuVramAppUsedMB);
                    }
                    if (pt.GpuCoreClockMHz > 0) _extremes["GpuCoreClockMHz"].Update(pt.GpuCoreClockMHz);
                    if (pt.GpuMemClockMHz > 0) _extremes["GpuMemClockMHz"].Update(pt.GpuMemClockMHz);
                }
#if UNIVERSAL_EDITION
                else if (!string.IsNullOrEmpty(pt.GpuName))
                {
                    _extremes["GpuUtilPct"].Update(pt.GpuUtilPct);
                    if (pt.GpuPowerW > 0) _extremes["GpuPowerW"].Update(pt.GpuPowerW);
                    if (pt.GpuFan1Valid) _extremes["GpuFan1Rpm"].Update(pt.GpuFan1Rpm);
                    if (pt.GpuVramTotalMB > 0 && pt.GpuVramUsedMB >= 0) _extremes["GpuVramUsedMB"].Update(pt.GpuVramUsedMB);
                    if (pt.GpuCoreClockMHz > 0) _extremes["GpuCoreClockMHz"].Update(pt.GpuCoreClockMHz);
                    if (pt.GpuMemClockMHz > 0) _extremes["GpuMemClockMHz"].Update(pt.GpuMemClockMHz);
                }
                if (pt.HasBattery)
                {
                    _extremes["BatteryChargePct"].Update(pt.BatteryChargePct);
                    if (pt.BatteryRateWatts >= 0) _extremes["BatteryRateWatts"].Update(pt.BatteryRateWatts);
                }
#endif
                if (pt.RamTotalGB > 0)
                {
                    _extremes["RamUsedGB"].Update(pt.RamUsedGB);
                    _extremes["RamAvailGB"].Update(Math.Max(0.0, Math.Round(pt.RamTotalGB - pt.RamUsedGB, 2)));
                    _extremes["RamUsedPct"].Update(pt.RamUsedPct);
                }
                if (pt.HasCpuPower || _nvmlReady)
                {
                    _extremes["DualCpuGpuPowerW"].Update(Math.Round(pt.CpuPkgPowerW + pt.GpuPowerW, 1));
                }
                if (diskReadLatMs.Count > 0) _extremes["MaxDiskReadLatencyMs"].Update(pt.MaxDiskReadLatencyMs);
                if (diskWriteLatMs.Count > 0) _extremes["MaxDiskWriteLatencyMs"].Update(pt.MaxDiskWriteLatencyMs);
                _extremes["NetRxKBps"].Update(pt.NetRxKBps);
                _extremes["NetTxKBps"].Update(pt.NetTxKBps);
                if (pt.SelfMemoryMB > 0) _extremes["SelfMemoryMB"].Update(pt.SelfMemoryMB);
            }

            return pt;
        }

        private static bool IsVirtualOrTunnelAdapter(NetworkInterface ni)
        {
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback
                || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel
                || ni.NetworkInterfaceType == NetworkInterfaceType.Ppp)
            {
                return true;
            }
            string d = (ni.Description ?? "") + " " + (ni.Name ?? "");
            string[] virtualMarkers = new string[]
            {
                "Virtual", "Hyper-V", "vEthernet", "WSL", "VMware", "VirtualBox",
                "TAP-", "TAP ", "TUN", "WireGuard", "Wintun", "Tailscale", "ZeroTier",
                "WAN Miniport", "Npcap", "Loopback", "Bridge", "Teredo", "ISATAP", "Bluetooth", "Clash", "Sing-box", "Mihomo"
            };
            for (int i = 0; i < virtualMarkers.Length; i++)
            {
                if (d.IndexOf(virtualMarkers[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private void RefreshCachedPhysicalNics(ulong nowMono)
        {
            List<CachedPhysicalNic> list = new List<CachedPhysicalNic>(6);
            HashSet<string> activeIds = new HashSet<string>(StringComparer.Ordinal);
            NetworkInterface[] ifs = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < ifs.Length; i++)
            {
                NetworkInterface ni = ifs[i];
                if (IsVirtualOrTunnelAdapter(ni)) continue;
                string id = ni.Id ?? ni.Name ?? i.ToString();
                activeIds.Add(id);

                CachedPhysicalNic entry = new CachedPhysicalNic();
                entry.Id = id;
                entry.Name = ni.Name ?? "";
                entry.Description = ni.Description ?? "";
                entry.IpAddress = "";
                entry.Adapter = ni;

                if (ni.OperationalStatus == OperationalStatus.Up)
                {
                    try
                    {
                        IPInterfaceProperties ipProps = ni.GetIPProperties();
                        foreach (UnicastIPAddressInformation ua in ipProps.UnicastAddresses)
                        {
                            if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                            {
                                entry.IpAddress = ua.Address.ToString();
                                break;
                            }
                        }
                    }
                    catch { }
                }
                list.Add(entry);
            }

            if (_prevNicTick64.Count > activeIds.Count + 4)
            {
                List<string> stale = new List<string>();
                foreach (KeyValuePair<string, ulong> kv in _prevNicTick64)
                {
                    if (!activeIds.Contains(kv.Key)) stale.Add(kv.Key);
                }
                for (int s = 0; s < stale.Count; s++)
                {
                    string k = stale[s];
                    _prevNicTick64.Remove(k);
                    _prevNicRx.Remove(k);
                    _prevNicTx.Remove(k);
                    _prevNicErr.Remove(k);
                    _maxNicSpeedMbps.Remove(k);
                }
            }

            _cachedPhysNics = list;
            _lastNicTopoRefreshTick64 = nowMono;
        }

        private void CollectPhysicalNetworkTelemetry(TelemetryPoint pt, List<NicTelemetry> nicsOut)
        {
            ulong nowMono = pt.MonotonicMs;
            try
            {
                if (_cachedPhysNics == null || (nowMono - _lastNicTopoRefreshTick64) >= 15000UL)
                {
                    RefreshCachedPhysicalNics(nowMono);
                }

                if (_cachedPhysNics == null) return;
                for (int i = 0; i < _cachedPhysNics.Count; i++)
                {
                    CachedPhysicalNic entry = _cachedPhysNics[i];
                    NetworkInterface ni = entry.Adapter;
                    string id = entry.Id;
                    OperationalStatus opStatus = ni.OperationalStatus;

                    NicTelemetry nt = new NicTelemetry();
                    nt.Name = entry.Name;
                    nt.Description = entry.Description;
                    nt.IsPhysical = true;
                    nt.Status = opStatus == OperationalStatus.Up ? "Up" : opStatus.ToString();
                    nt.LinkSpeedMbps = (opStatus == OperationalStatus.Up && ni.Speed > 0) ? (ni.Speed / 1000000L) : 0L;
                    nt.IpAddress = entry.IpAddress;

                    long prevMaxSpd;
                    if (_maxNicSpeedMbps.TryGetValue(id, out prevMaxSpd) && prevMaxSpd > nt.LinkSpeedMbps)
                    {
                        nt.MaxObservedSpeedMbps = prevMaxSpd;
                    }
                    else if (nt.LinkSpeedMbps > 0)
                    {
                        nt.MaxObservedSpeedMbps = nt.LinkSpeedMbps;
                        _maxNicSpeedMbps[id] = nt.LinkSpeedMbps;
                    }

                    // Skip GetIPStatistics() on unplugged/Down adapters to cut per-tick syscalls!
                    if (opStatus == OperationalStatus.Up)
                    {
                        try
                        {
                            IPInterfaceStatistics stats = ni.GetIPStatistics();
                            long rx = stats.BytesReceived;
                            long tx = stats.BytesSent;
                            long errs = stats.IncomingPacketsWithErrors + stats.OutgoingPacketsWithErrors;
                            nt.TotalRxMB = rx / 1048576L;
                            nt.TotalTxMB = tx / 1048576L;
                            nt.PacketErrors = errs;
                            nt.Discards = stats.IncomingPacketsDiscarded + stats.OutgoingPacketsDiscarded;

                            long prevErr;
                            if (_prevNicErr.TryGetValue(id, out prevErr) && errs >= prevErr)
                            {
                                nt.PacketErrorDelta = errs - prevErr;
                            }
                            _prevNicErr[id] = errs;

                            ulong prevTick;
                            long prevRx, prevTx;
                            if (_prevNicTick64.TryGetValue(id, out prevTick) && nowMono > prevTick)
                            {
                                double dtSec = Math.Max(0.2, (nowMono - prevTick) / 1000.0);
                                if (_prevNicRx.TryGetValue(id, out prevRx) && rx >= prevRx)
                                {
                                    nt.RxKBps = Math.Round(((rx - prevRx) / 1024.0) / dtSec, 1);
                                }
                                if (_prevNicTx.TryGetValue(id, out prevTx) && tx >= prevTx)
                                {
                                    nt.TxKBps = Math.Round(((tx - prevTx) / 1024.0) / dtSec, 1);
                                }
                            }
                            _prevNicRx[id] = rx;
                            _prevNicTx[id] = tx;
                            _prevNicTick64[id] = nowMono;
                        }
                        catch { }

                        pt.NetRxKBps = Math.Round(pt.NetRxKBps + nt.RxKBps, 1);
                        pt.NetTxKBps = Math.Round(pt.NetTxKBps + nt.TxKBps, 1);
                    }

                    nicsOut.Add(nt);
                }
            }
            catch { }
        }

        private static long QueryMappedViewBytes(IntPtr pView)
        {
            if (pView == IntPtr.Zero) return 0L;
            NativeInterop.MEMORY_BASIC_INFORMATION mbi;
            UIntPtr sz = (UIntPtr)Marshal.SizeOf(typeof(NativeInterop.MEMORY_BASIC_INFORMATION));
            if (NativeInterop.VirtualQuery(pView, out mbi, sz) == UIntPtr.Zero) return 0L;
            return (long)mbi.RegionSize.ToUInt64();
        }

        private bool TryReadLiveExternalSharedMemEnrichment(
            ulong nowMonoMs,
            string expectedGpuName,
            out ExternalSensorEnrichment enrich)
        {
            enrich = new ExternalSensorEnrichment();
            string shortExpected = string.IsNullOrEmpty(expectedGpuName) ? "" : expectedGpuName.Replace("NVIDIA ", "").Replace("GeForce ", "").Trim();

            // 1. Bounds-, adapter-, ABI- & seqlock-checked HWiNFO Shared Memory v2 (poll_time is __time64_t at offset 12..19!)
            string[] hwNames = new string[] { "Global\\HWiNFO_SENS_SM2", "HWiNFO_SENS_SM2" };
            for (int n = 0; n < hwNames.Length; n++)
            {
                IntPtr hMap = NativeInterop.OpenFileMappingW(NativeInterop.FILE_MAP_READ, false, hwNames[n]);
                if (hMap != IntPtr.Zero)
                {
                    IntPtr pView = NativeInterop.MapViewOfFile(hMap, NativeInterop.FILE_MAP_READ, 0, 0, UIntPtr.Zero);
                    try
                    {
                        long viewBytes = QueryMappedViewBytes(pView);
                        if (pView != IntPtr.Zero && viewBytes >= 44L)
                        {
                            uint sig = (uint)Marshal.ReadInt32(pView, 0);
                            int ver = Marshal.ReadInt32(pView, 4);
                            long pollTimeBefore = Marshal.ReadInt64(pView, 12);
                            if (sig == 0x53695748u && ver >= 1)
                            {
                                if (_lastHwinfoPollMarker == long.MinValue)
                                {
                                    _lastHwinfoPollMarker = pollTimeBefore;
                                }
                                else if (pollTimeBefore != _lastHwinfoPollMarker)
                                {
                                    _lastHwinfoPollMarker = pollTimeBefore;
                                    _lastHwinfoAdvanceTick64 = nowMonoMs;
                                    if (_hwinfoAdvanceObservations < 10) _hwinfoAdvanceObservations++;
                                }

                                if (_hwinfoAdvanceObservations >= 1 && (nowMonoMs - _lastHwinfoAdvanceTick64) <= 4000UL)
                                {
                                    int sensOff = Marshal.ReadInt32(pView, 20);
                                    int sensSz = Marshal.ReadInt32(pView, 24);
                                    int sensCnt = Marshal.ReadInt32(pView, 28);
                                    int readOff = Marshal.ReadInt32(pView, 32);
                                    int readSz = Marshal.ReadInt32(pView, 36);
                                    int readCnt = Marshal.ReadInt32(pView, 40);
                                    long endSens = (long)sensOff + (long)sensCnt * (long)sensSz;
                                    long endRead = (long)readOff + (long)readCnt * (long)readSz;

                                    if (readOff >= 44 && readSz >= 316 && readSz <= 4096 && readCnt > 0 && readCnt <= 4096 && endRead > 0 && endRead <= viewBytes)
                                    {
                                        int matchedGpuSensIdx = -1;
                                        int matchedCpuSensIdx = -1;
                                        if (sensOff >= 44 && sensSz >= 136 && sensCnt > 0 && sensCnt <= 512 && endSens <= viewBytes)
                                        {
                                            for (int s = 0; s < sensCnt; s++)
                                            {
                                                IntPtr sPtr = new IntPtr(pView.ToInt64() + sensOff + (long)s * sensSz);
                                                string sTitle = Marshal.PtrToStringAnsi(new IntPtr(sPtr.ToInt64() + 8), 128);
                                                if (sTitle != null)
                                                {
                                                    int snul = sTitle.IndexOf('\0');
                                                    if (snul >= 0) sTitle = sTitle.Substring(0, snul);
                                                    if (matchedGpuSensIdx < 0 && _nvmlGpuCount <= 1u && !string.IsNullOrEmpty(shortExpected)
                                                        && sTitle.IndexOf(shortExpected, StringComparison.OrdinalIgnoreCase) >= 0)
                                                    {
                                                        matchedGpuSensIdx = s;
                                                    }
                                                    if (matchedCpuSensIdx < 0
                                                        && (sTitle.IndexOf("CPU [#0]", StringComparison.OrdinalIgnoreCase) >= 0
                                                         || sTitle.IndexOf("Ryzen", StringComparison.OrdinalIgnoreCase) >= 0
                                                         || sTitle.IndexOf("Core i", StringComparison.OrdinalIgnoreCase) >= 0
                                                         || sTitle.IndexOf("Core Ultra", StringComparison.OrdinalIgnoreCase) >= 0))
                                                    {
                                                        matchedCpuSensIdx = s;
                                                    }
                                                }
                                            }
                                        }

                                        ExternalSensorEnrichment candidate = new ExternalSensorEnrichment();
                                        for (int i = 0; i < readCnt; i++)
                                        {
                                            IntPtr elem = new IntPtr(pView.ToInt64() + readOff + (long)i * readSz);
                                            int rType = Marshal.ReadInt32(elem, 0);
                                            int rSensIdx = Marshal.ReadInt32(elem, 4);
                                            if (rSensIdx != matchedGpuSensIdx && rSensIdx != matchedCpuSensIdx) continue;

                                            string lbl = Marshal.PtrToStringAnsi(new IntPtr(elem.ToInt64() + 12), 64);
                                            if (lbl == null) continue;
                                            int nul = lbl.IndexOf('\0');
                                            if (nul >= 0) lbl = lbl.Substring(0, nul);
                                            if (string.IsNullOrEmpty(lbl)) continue;

                                            double val = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(elem, 284));
                                            if (double.IsNaN(val) || double.IsInfinity(val)) continue;

                                            if (rSensIdx == matchedCpuSensIdx && rType == 1)
                                            {
                                                if (!candidate.HasCpuTemp && val > 10.0 && val < 125.0
                                                    && (lbl.IndexOf("Tctl", StringComparison.OrdinalIgnoreCase) >= 0
                                                     || string.Equals(lbl.Trim(), "CPU Package", StringComparison.OrdinalIgnoreCase)))
                                                {
                                                    candidate.HasCpuTemp = true;
                                                    candidate.CpuTempC = val;
                                                    candidate.CpuTempSource = "HWiNFO 共享内存";
                                                }
                                            }
                                            else if (rSensIdx == matchedGpuSensIdx)
                                            {
                                                if (rType == 1 && !candidate.HasHotSpot && val > 10.0 && val < 150.0
                                                    && ((lbl.IndexOf("GPU", StringComparison.OrdinalIgnoreCase) >= 0 && lbl.IndexOf("Hot Spot", StringComparison.OrdinalIgnoreCase) >= 0)
                                                     || string.Equals(lbl.Trim(), "GPU Hot Spot Temperature", StringComparison.OrdinalIgnoreCase)))
                                                {
                                                    candidate.HasHotSpot = true;
                                                    candidate.HotSpotC = val;
                                                    candidate.HotSpotSource = "HWiNFO 共享内存";
                                                    candidate.HotSpotProducerTick64 = _lastHwinfoAdvanceTick64;
                                                }
                                                else if (rType == 2 && !candidate.HasGpuCoreVolt && val >= 0.30 && val <= 1.65
                                                    && (lbl.IndexOf("Core Voltage", StringComparison.OrdinalIgnoreCase) >= 0
                                                     || lbl.IndexOf("VDDC", StringComparison.OrdinalIgnoreCase) >= 0))
                                                {
                                                    candidate.HasGpuCoreVolt = true;
                                                    candidate.GpuCoreVoltV = val;
                                                    candidate.GpuVoltSource = "HWiNFO 共享内存";
                                                }
                                                else if (rType == 2 && !candidate.HasGpu16PinVolt && val >= 8.0 && val <= 15.0
                                                    && (lbl.IndexOf("16-Pin", StringComparison.OrdinalIgnoreCase) >= 0
                                                     || lbl.IndexOf("12VHPWR", StringComparison.OrdinalIgnoreCase) >= 0
                                                     || lbl.IndexOf("12V-2x6", StringComparison.OrdinalIgnoreCase) >= 0))
                                                {
                                                    candidate.HasGpu16PinVolt = true;
                                                    candidate.Gpu16PinVoltV = val;
                                                    candidate.Gpu16PinSource = "HWiNFO 共享内存";
                                                }
                                                else if (rType == 5 && !candidate.HasGpu16PinPower && val >= 0.0 && val <= 1000.0
                                                    && (lbl.IndexOf("16-Pin", StringComparison.OrdinalIgnoreCase) >= 0
                                                     || lbl.IndexOf("12VHPWR", StringComparison.OrdinalIgnoreCase) >= 0
                                                     || lbl.IndexOf("12V-2x6", StringComparison.OrdinalIgnoreCase) >= 0))
                                                {
                                                    candidate.HasGpu16PinPower = true;
                                                    candidate.Gpu16PinPowerW = val;
                                                    candidate.Gpu16PinSource = "HWiNFO 共享内存";
                                                }
                                            }
                                        }

                                        long pollTimeAfter = Marshal.ReadInt64(pView, 12);
                                        if (pollTimeAfter == pollTimeBefore)
                                        {
                                            enrich = candidate;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        if (pView != IntPtr.Zero) NativeInterop.UnmapViewOfFile(pView);
                        NativeInterop.CloseHandle(hMap);
                    }
                }
            }

            // 2. Bounds-, PCI-Bus-, CardName-, & seqlock-checked GPU-Z Shared Memory (GPUZShMem)
            IntPtr hGpuz = NativeInterop.OpenFileMappingW(NativeInterop.FILE_MAP_READ, false, "GPUZShMem");
            if (hGpuz != IntPtr.Zero)
            {
                IntPtr pView = NativeInterop.MapViewOfFile(hGpuz, NativeInterop.FILE_MAP_READ, 0, 0, UIntPtr.Zero);
                try
                {
                    long viewBytes = QueryMappedViewBytes(pView);
                    const int sensorBase = 131084;
                    const int sensorStride = 540;
                    if (pView != IntPtr.Zero && viewBytes >= (long)(sensorBase + 16 * sensorStride))
                    {
                        int ver = Marshal.ReadInt32(pView, 0);
                        int busyBefore = Marshal.ReadInt32(pView, 4);
                        uint lastUpdBefore = unchecked((uint)Marshal.ReadInt32(pView, 8));
                        if (ver == 1 && busyBefore == 0)
                        {
                            if (_lastGpuzUpdateMarker == 0u)
                            {
                                _lastGpuzUpdateMarker = lastUpdBefore;
                            }
                            else if (lastUpdBefore != _lastGpuzUpdateMarker)
                            {
                                _lastGpuzUpdateMarker = lastUpdBefore;
                                _lastGpuzAdvanceTick64 = nowMonoMs;
                                if (_gpuzAdvanceObservations < 10) _gpuzAdvanceObservations++;
                            }

                            if (_gpuzAdvanceObservations >= 1 && (nowMonoMs - _lastGpuzAdvanceTick64) <= 4000UL)
                            {
                                bool gpuzCardMatched = false;
                                bool gpuzBusVerified = false;
                                bool gpuzBusMismatch = false;
                                for (int r = 0; r < 128 && (12 + (r + 1) * 1024) <= sensorBase; r++)
                                {
                                    IntPtr recData = new IntPtr(pView.ToInt64() + 12 + r * 1024);
                                    string kName = Marshal.PtrToStringUni(recData, 64);
                                    if (string.IsNullOrEmpty(kName)) break;
                                    int knul = kName.IndexOf('\0');
                                    if (knul >= 0) kName = kName.Substring(0, knul);
                                    if (string.IsNullOrEmpty(kName)) break;

                                    if (string.Equals(kName, "CardName", StringComparison.OrdinalIgnoreCase))
                                    {
                                        string vName = Marshal.PtrToStringUni(new IntPtr(recData.ToInt64() + 512), 128);
                                        if (vName != null)
                                        {
                                            int vnul = vName.IndexOf('\0');
                                            if (vnul >= 0) vName = vName.Substring(0, vnul);
                                            if (!string.IsNullOrEmpty(shortExpected) && vName.IndexOf(shortExpected, StringComparison.OrdinalIgnoreCase) >= 0)
                                                gpuzCardMatched = true;
                                        }
                                    }
                                    else if (string.Equals(kName, "Bus", StringComparison.OrdinalIgnoreCase) && _hasGpuPciIdentity)
                                    {
                                        string vBus = Marshal.PtrToStringUni(new IntPtr(recData.ToInt64() + 512), 32);
                                        if (vBus != null)
                                        {
                                            int bnul = vBus.IndexOf('\0');
                                            if (bnul >= 0) vBus = vBus.Substring(0, bnul);
                                            uint parsedBus;
                                            if (uint.TryParse(vBus.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedBus))
                                            {
                                                if (parsedBus == _gpuPciBus) gpuzBusVerified = true;
                                                else gpuzBusMismatch = true;
                                            }
                                            else
                                            {
                                                gpuzBusMismatch = true;
                                            }
                                        }
                                    }
                                }

                                bool allowGpuFields = gpuzCardMatched && !gpuzBusMismatch
                                    && ((_nvmlGpuCount <= 1u && (!_hasGpuPciIdentity || gpuzBusVerified))
                                     || (_hasGpuPciIdentity && gpuzBusVerified));
                                ExternalSensorEnrichment gpuzCand = enrich;
                                int maxSensors = (int)Math.Min(128L, (viewBytes - sensorBase) / sensorStride);
                                for (int i = 0; i < maxSensors; i++)
                                {
                                    IntPtr rec = new IntPtr(pView.ToInt64() + sensorBase + i * sensorStride);
                                    string sName = Marshal.PtrToStringUni(rec, 128);
                                    if (string.IsNullOrEmpty(sName)) break;
                                    int nul = sName.IndexOf('\0');
                                    if (nul >= 0) sName = sName.Substring(0, nul);
                                    if (string.IsNullOrEmpty(sName)) break;

                                    double val = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(rec, 532));
                                    if (double.IsNaN(val) || double.IsInfinity(val)) continue;

                                    if (!gpuzCand.HasCpuTemp && string.Equals(sName, "CPU Temperature", StringComparison.OrdinalIgnoreCase) && val > 10.0 && val < 125.0)
                                    {
                                        gpuzCand.HasCpuTemp = true;
                                        gpuzCand.CpuTempC = val;
                                        gpuzCand.CpuTempSource = "GPU-Z 共享内存";
                                    }
                                    else if (allowGpuFields)
                                    {
                                        if (!gpuzCand.HasHotSpot && sName.IndexOf("Hot Spot", StringComparison.OrdinalIgnoreCase) >= 0 && val > 10.0 && val < 150.0)
                                        {
                                            gpuzCand.HasHotSpot = true;
                                            gpuzCand.HotSpotC = val;
                                            gpuzCand.HotSpotSource = "GPU-Z 共享内存";
                                            gpuzCand.HotSpotProducerTick64 = _lastGpuzAdvanceTick64;
                                        }
                                        else if (!gpuzCand.HasGpuCoreVolt && string.Equals(sName, "GPU Voltage", StringComparison.OrdinalIgnoreCase) && val >= 0.30 && val <= 1.65)
                                        {
                                            gpuzCand.HasGpuCoreVolt = true;
                                            gpuzCand.GpuCoreVoltV = val;
                                            gpuzCand.GpuVoltSource = "GPU-Z 共享内存";
                                        }
                                        else if (!gpuzCand.HasGpu16PinVolt
                                            && (string.Equals(sName, "16-Pin Voltage", StringComparison.OrdinalIgnoreCase)
                                             || string.Equals(sName, "12VHPWR Voltage", StringComparison.OrdinalIgnoreCase))
                                            && val >= 8.0 && val <= 15.0)
                                        {
                                            gpuzCand.HasGpu16PinVolt = true;
                                            gpuzCand.Gpu16PinVoltV = val;
                                            gpuzCand.Gpu16PinSource = "GPU-Z 共享内存";
                                        }
                                        else if (!gpuzCand.HasGpu16PinPower
                                            && (string.Equals(sName, "16-Pin Power", StringComparison.OrdinalIgnoreCase)
                                             || string.Equals(sName, "12VHPWR Power", StringComparison.OrdinalIgnoreCase))
                                            && val >= 0.0 && val <= 1000.0)
                                        {
                                            gpuzCand.HasGpu16PinPower = true;
                                            gpuzCand.Gpu16PinPowerW = val;
                                            gpuzCand.Gpu16PinSource = "GPU-Z 共享内存";
                                        }
                                        else if (!gpuzCand.HasGpuChipPower && string.Equals(sName, "GPU Chip Power Draw", StringComparison.OrdinalIgnoreCase) && val >= 0.0 && val <= 1000.0)
                                        {
                                            gpuzCand.HasGpuChipPower = true;
                                            gpuzCand.GpuChipPowerW = val;
                                        }
                                        else if (!gpuzCand.HasGpuPcieSlotPower && string.Equals(sName, "PCIe Slot Power", StringComparison.OrdinalIgnoreCase) && val >= 0.0 && val <= 150.0)
                                        {
                                            gpuzCand.HasGpuPcieSlotPower = true;
                                            gpuzCand.GpuPcieSlotPowerW = val;
                                        }
                                        else if (!gpuzCand.HasGpuBusLoad && string.Equals(sName, "Bus Interface Load", StringComparison.OrdinalIgnoreCase) && val >= 0.0 && val <= 100.0)
                                        {
                                            gpuzCand.HasGpuBusLoad = true;
                                            gpuzCand.GpuBusLoadPct = (int)Math.Round(val);
                                            gpuzCand.GpuBusLoadSource = "GPU-Z 共享内存";
                                        }
                                    }
                                }

                                int busyAfter = Marshal.ReadInt32(pView, 4);
                                uint lastUpdAfter = unchecked((uint)Marshal.ReadInt32(pView, 8));
                                if (busyAfter == 0 && lastUpdAfter == lastUpdBefore)
                                {
                                    enrich = gpuzCand;
                                }
                            }
                        }
                    }
                }
                catch { }
                finally
                {
                    if (pView != IntPtr.Zero) NativeInterop.UnmapViewOfFile(pView);
                    NativeInterop.CloseHandle(hGpuz);
                }
            }

            return enrich.HasHotSpot || enrich.HasGpuCoreVolt || enrich.HasGpu16PinVolt || enrich.HasCpuTemp;
        }

        public void RecordCpuSmuExtremes(double cpuTempC, double cpuVcoreV, double cpuSocV = 0.0)
        {
            lock (_sync)
            {
                if (cpuTempC > 0) _extremes["CpuTempC"].Update(cpuTempC);
                if (cpuVcoreV > 0) _extremes["CpuCoreVoltV"].Update(cpuVcoreV);
                if (cpuSocV > 0) _extremes["CpuSocVoltV"].Update(cpuSocV);
            }
        }

        private static bool IsExcludedDesktopApp(string procName)
        {
            if (string.IsNullOrEmpty(procName)) return true;
            string[] desktopApps = new string[]
            {
                "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "TextInputHost",
                "ApplicationFrameHost", "LockApp", "dwm", "taskmgr", "cmd", "powershell", "pwsh", "WindowsTerminal",
                "RigKeeper", "PulseGuard",
                "msedge", "chrome", "firefox", "brave", "opera", "vivaldi",
                "Code", "devenv", "rider64", "idea64", "wechat", "Weixin", "QQ", "Telegram", "Discord", "potplayer", "PotPlayerMini64", "vlc", "mpv"
            };
            for (int i = 0; i < desktopApps.Length; i++)
            {
                if (string.Equals(procName, desktopApps[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// Ultra-lightweight foreground game & fullscreen 3D load detector:
        /// 1) Zero GetProcessesByName polling loops;
        /// 2) Evaluates foreground HWND visibility, cloaked state, and monitor coverage geometry with ZERO process handles;
        /// 3) Only resolves ProcessName once when foreground PID changes.
        /// </summary>
        private void DetectActiveGameZeroHandle(AppConfig cfg, TelemetryPoint pt)
        {
            pt.IsGameRunning = false;
            pt.IsKnownGameProcess = false;
            pt.IsFullscreen3DLoad = false;
            pt.ActiveGameName = "";

            try
            {
                IntPtr fg = NativeInterop.GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == NativeInterop.GetShellWindow())
                {
                    _fullscreen3DTicks = 0;
                    return;
                }
                if (!NativeInterop.IsWindowVisible(fg) || NativeInterop.IsIconic(fg))
                {
                    _fullscreen3DTicks = 0;
                    return;
                }

                int cloaked = 0;
                if (NativeInterop.DwmGetWindowAttribute(fg, NativeInterop.DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                {
                    _fullscreen3DTicks = 0;
                    return;
                }

                uint fgPid;
                NativeInterop.GetWindowThreadProcessId(fg, out fgPid);
                if (fgPid <= 4u || (int)fgPid == _selfPid)
                {
                    _fullscreen3DTicks = 0;
                    return;
                }

                if (fg != _lastFgHwnd || fgPid != _lastFgPid)
                {
                    _fullscreen3DTicks = 0;
                    _lastFgHwnd = fg;
                    if (fgPid != _lastFgPid)
                    {
                        _lastFgPid = fgPid;
                        _lastFgProcName = "";
                        try
                        {
                            using (Process p = Process.GetProcessById((int)fgPid))
                            {
                                _lastFgProcName = p.ProcessName ?? "";
                            }
                        }
                        catch { _lastFgProcName = ""; }
                    }
                }

                string pn = _lastFgProcName;
                if (!string.IsNullOrEmpty(pn) && cfg != null && cfg.GameProcessKeywords != null)
                {
                    for (int i = 0; i < cfg.GameProcessKeywords.Count; i++)
                    {
                        string kw = cfg.GameProcessKeywords[i];
                        if (!string.IsNullOrEmpty(kw) && pn.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            pt.IsKnownGameProcess = true;
                            pt.IsGameRunning = true;
                            pt.ActiveGameName = pn;
                            _fullscreen3DTicks = 3;
                            return;
                        }
                    }
                }

                if (!IsExcludedDesktopApp(pn))
                {
                    NativeInterop.RECT winRect;
                    if (NativeInterop.GetWindowRect(fg, out winRect))
                    {
                        IntPtr hMon = NativeInterop.MonitorFromWindow(fg, NativeInterop.MONITOR_DEFAULTTONEAREST);
                        if (hMon != IntPtr.Zero)
                        {
                            NativeInterop.MONITORINFO mi = new NativeInterop.MONITORINFO();
                            mi.cbSize = Marshal.SizeOf(typeof(NativeInterop.MONITORINFO));
                            if (NativeInterop.GetMonitorInfoW(hMon, ref mi))
                            {
                                int mw = mi.rcMonitor.Right - mi.rcMonitor.Left;
                                int mh = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                                int ww = winRect.Right - winRect.Left;
                                int wh = winRect.Bottom - winRect.Top;
                                bool coversMonitor = (mw > 400 && mh > 300)
                                    && winRect.Left <= mi.rcMonitor.Left + 2
                                    && winRect.Top <= mi.rcMonitor.Top + 2
                                    && winRect.Right >= mi.rcMonitor.Right - 2
                                    && winRect.Bottom >= mi.rcMonitor.Bottom - 2
                                    && ww >= mw - 4 && wh >= mh - 4;

                                if (coversMonitor && (pt.GpuUtilPct >= 40 || pt.GpuPowerW >= 85.0))
                                {
                                    if (_fullscreen3DTicks < 10) _fullscreen3DTicks++;
                                }
                                else
                                {
                                    _fullscreen3DTicks = 0;
                                }

                                if (_fullscreen3DTicks >= 3)
                                {
                                    pt.IsFullscreen3DLoad = true;
                                    pt.IsGameRunning = true;
                                    pt.ActiveGameName = string.IsNullOrEmpty(pn) ? "全屏 3D 负载" : pn;
                                    return;
                                }
                            }
                        }
                    }
                }
                else
                {
                    _fullscreen3DTicks = 0;
                }
            }
            catch { }
        }

        private static string DecodeThrottleMask(ulong mask, out string shortToken)
        {
            if (mask == 0UL)
            {
                shortToken = "未限频";
                return "未报告时钟限制";
            }

            List<string> reasons = new List<string>();
            shortToken = "动态";

            if ((mask & NativeInterop.nvmlClocksThrottleReasonHwThermalSlowdown) != 0)
            {
                reasons.Add("硬件过热降频");
                shortToken = "硬件过热";
            }
            if ((mask & NativeInterop.nvmlClocksThrottleReasonSwThermalSlowdown) != 0)
            {
                reasons.Add("温度墙限频");
                if (shortToken == "动态") shortToken = "温度墙";
            }
            if ((mask & NativeInterop.nvmlClocksThrottleReasonHwPowerBrakeSlowdown) != 0)
            {
                reasons.Add("外部供电保护");
                if (shortToken == "动态") shortToken = "供电保护";
            }
            if ((mask & NativeInterop.nvmlClocksThrottleReasonHwSlowdown) != 0)
            {
                reasons.Add("硬件保护降频");
                if (shortToken == "动态") shortToken = "硬件限频";
            }
            if ((mask & NativeInterop.nvmlClocksThrottleReasonSwPowerCap) != 0)
            {
                reasons.Add("TGP功耗墙");
                if (shortToken == "动态") shortToken = "功耗墙";
            }
            if ((mask & NativeInterop.nvmlClocksThrottleReasonApplicationsClocksSetting) != 0)
            {
                reasons.Add("应用锁定频率");
                if (shortToken == "动态") shortToken = "锁频";
            }
            if ((mask & NativeInterop.nvmlClocksThrottleReasonSyncBoost) != 0)
            {
                reasons.Add("同步加速限制");
            }
            if ((mask & NativeInterop.nvmlClocksThrottleReasonDisplayClockSetting) != 0)
            {
                reasons.Add("显示时钟约束");
            }
            if ((mask & NativeInterop.nvmlClocksThrottleReasonGpuIdle) != 0)
            {
                reasons.Add("空闲节能(Idle)");
                if (shortToken == "动态") shortToken = "空闲";
            }

            const ulong knownMask = NativeInterop.nvmlClocksThrottleReasonGpuIdle
                                  | NativeInterop.nvmlClocksThrottleReasonApplicationsClocksSetting
                                  | NativeInterop.nvmlClocksThrottleReasonSwPowerCap
                                  | NativeInterop.nvmlClocksThrottleReasonHwSlowdown
                                  | NativeInterop.nvmlClocksThrottleReasonSyncBoost
                                  | NativeInterop.nvmlClocksThrottleReasonSwThermalSlowdown
                                  | NativeInterop.nvmlClocksThrottleReasonHwThermalSlowdown
                                  | NativeInterop.nvmlClocksThrottleReasonHwPowerBrakeSlowdown
                                  | NativeInterop.nvmlClocksThrottleReasonDisplayClockSetting;
            ulong extra = mask & ~knownMask;
            if (extra != 0UL)
            {
                reasons.Add(string.Format("板卡/电压限制(0x{0:X})", extra));
                if (shortToken == "动态") shortToken = "电压/上限";
            }

            return string.Join(" | ", reasons.ToArray());
        }

        public Dictionary<string, MetricValue> GetExtremesSnapshot()
        {
            lock (_sync)
            {
                Dictionary<string, MetricValue> copy = new Dictionary<string, MetricValue>(_extremes.Count);
                foreach (KeyValuePair<string, MetricValue> kv in _extremes)
                {
                    copy[kv.Key] = kv.Value.Clone();
                }
                return copy;
            }
        }

        public void ResetExtremes()
        {
            lock (_sync)
            {
                foreach (KeyValuePair<string, MetricValue> kv in _extremes)
                {
                    kv.Value.ResetExtremes();
                }
            }
        }

        public void ResetPawnIoBackoff()
        {
            PawnIoNvidiaHotSpot.IsPawnIoDriverInstalled(true);
            _pawnNvidia.ResetBackoff();
            _pawnAmdCpu.ResetBackoff();
            _superIo.ResetBackoff();
#if UNIVERSAL_EDITION
            _pawnIntelCpu.ResetBackoff();
#endif
        }

        public void Dispose()
        {
            lock (_nativeLock)
            {
                if (_disposed) return;
                _disposed = true;

                _pawnNvidia.Dispose();
                _pawnAmdCpu.Dispose();
                _superIo.Dispose();
#if UNIVERSAL_EDITION
                _pawnIntelCpu.Dispose();
                _univPowerAcpi.Dispose();
                _univGpuFallback.Dispose();
#endif

                IntPtr tb = _nvapiThermBuf;
                _nvapiThermBuf = IntPtr.Zero;
                IntPtr ab = _nvapiAuxBuf;
                _nvapiAuxBuf = IntPtr.Zero;
                IntPtr pb = _nvapiPwrStatBuf;
                _nvapiPwrStatBuf = IntPtr.Zero;
                _nvapiReady = false;
                if (tb != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(tb);
                }
                if (ab != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(ab);
                }
                if (pb != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(pb);
                }
                if (_nvapiInitialized && _nvapiUnload != null)
                {
                    _nvapiInitialized = false;
                    try { _nvapiUnload(); } catch { }
                }

                IntPtr pq = _pdhQuery;
                _pdhQuery = IntPtr.Zero;
                if (pq != IntPtr.Zero)
                {
                    NativeInterop.PdhCloseQuery(pq);
                }

                _nvmlReady = false;
                if (_nvmlInitialized)
                {
                    _nvmlInitialized = false;
                    try { NativeInterop.nvmlShutdown(); } catch { }
                }
            }
        }
    }
}
