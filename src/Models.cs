using System;
using System.Collections.Generic;

namespace PulseGuard
{
    public enum HotSpotMeasurementState
    {
        Unavailable = 0,
        Measured = 1,
        HeldShort = 2,
        Estimated = 3
    }

    public class MetricValue
    {
        public double Current { get; set; }
        public double Min { get; set; }
        public double Max { get; set; }
        private bool _initialized;

        public bool HasValue
        {
            get { return _initialized; }
        }

        public void Update(double val)
        {
            if (double.IsNaN(val) || double.IsInfinity(val)) return;
            Current = val;
            if (!_initialized)
            {
                Min = val;
                Max = val;
                _initialized = true;
            }
            else
            {
                if (val < Min) Min = val;
                if (val > Max) Max = val;
            }
        }

        public void ResetExtremes()
        {
            if (_initialized)
            {
                Min = Current;
                Max = Current;
            }
        }

        public MetricValue Clone()
        {
            MetricValue c = new MetricValue();
            c.Current = this.Current;
            c.Min = this.Min;
            c.Max = this.Max;
            c._initialized = this._initialized;
            return c;
        }
    }

    public class SuperIoSnapshot
    {
        public bool Available { get; set; }
        public string BoardProduct { get; set; }
        public string ChipName { get; set; }
        public ushort BasePort { get; set; }

        public bool HasCpuFan { get; set; }
        public int CpuFanRpm { get; set; }
        public int CpuFanDutyPct { get; set; }

        public bool HasAioPump { get; set; }
        public int AioPumpRpm { get; set; }
        public int AioPumpDutyPct { get; set; }

        public bool HasEzConnFan { get; set; }
        public int EzConnFanRpm { get; set; }

        public int[] SysFanRpms { get; set; }
        public int ActiveSysFanCount { get; set; }
        public int SysFanMinRpm { get; set; }
        public int SysFanMaxRpm { get; set; }

        public bool HasMoboSysTemp { get; set; }
        public double MoboSysTempC { get; set; }
        public bool HasMoboMosTemp { get; set; }
        public double MoboMosTempC { get; set; }
        public bool HasMoboPchTemp { get; set; }
        public double MoboPchTempC { get; set; }
        public bool HasCpuSocketTemp { get; set; }
        public double CpuSocketTempC { get; set; }

        public bool HasMobo12V { get; set; }
        public double Mobo12V { get; set; }
        public bool HasMobo5V { get; set; }
        public double Mobo5V { get; set; }
        public bool HasMobo3V3 { get; set; }
        public double Mobo3V3 { get; set; }
        public bool HasCpuVcore { get; set; }
        public double CpuVcoreV { get; set; }
        public bool HasCpuSocVolt { get; set; }
        public double CpuSocVoltV { get; set; }
        public bool HasDramVdd { get; set; }
        public double DramVddV { get; set; }
    }

    public class CoreTelemetry
    {
        public int CoreIndex { get; set; }
        public int CcdIndex { get; set; }
        public byte EfficiencyClass { get; set; }
        public double PowerW { get; set; }
        public double ClockMHz { get; set; }
        public double UtilityPct { get; set; }
        public double PerfUtilityPct { get; set; }
        public bool IsLowActivity { get; set; }
        public bool IsParked { get; set; }
    }

    public class AmdSmuInfo
    {
        public bool Available { get; set; }
        public ulong LastSuccessTick64 { get; set; }
        public string LastUpdated { get; set; }
        public bool HasTemp { get; set; }
        public double CpuTempC { get; set; }
        public bool HasCoreVolt { get; set; }
        public double CpuCoreVoltV { get; set; }
        public bool HasSocVolt { get; set; }
        public double CpuSocVoltV { get; set; }
        public double MemClkMHz { get; set; }
        public double UclkMHz { get; set; }
        public double FclkMHz { get; set; }
        public bool IsUclkOneToOne { get; set; }
        public string UclkRatioText { get; set; }
        public double PptValueW { get; set; }
        public double PptLimitW { get; set; }
        public double TdcValueA { get; set; }
        public double TdcLimitA { get; set; }
        public double EdcValueA { get; set; }
        public double EdcLimitA { get; set; }

        public int Tcl { get; set; }
        public int Trcdrd { get; set; }
        public int Trcdwr { get; set; }
        public int Trp { get; set; }
        public int Tras { get; set; }
        public int Trc { get; set; }
        public int Trfc { get; set; }
        public int Tfaw { get; set; }
        public string GearDownMode { get; set; }
        public string CommandRate { get; set; }
        public string TimingsSummary { get; set; }

        public AmdSmuInfo Clone()
        {
            return (AmdSmuInfo)this.MemberwiseClone();
        }
    }

    public class LatencyLadderStep
    {
        public string Label { get; set; }
        public int SizeKB { get; set; }
        public double LatencyNs { get; set; }
    }

    public class LatencyBenchResult
    {
        public string Timestamp { get; set; }
        public string StatusNote { get; set; }
        public double L1Ns { get; set; }
        public double L2Ns { get; set; }
        public double L3Ns { get; set; }
        public double DramNs { get; set; }
        public List<LatencyLadderStep> Steps { get; set; }
    }

    public class AtaSmartAttrRecord
    {
        public int Id { get; set; }
        public int Current { get; set; }
        public int Worst { get; set; }
        public long RawValue { get; set; }

        public AtaSmartAttrRecord Clone()
        {
            return (AtaSmartAttrRecord)this.MemberwiseClone();
        }
    }

    public class DiskHistoryEntry
    {
        public long UtcUnixSec { get; set; }
        public string LocalTime { get; set; }
        public long HostWritesGiB { get; set; }
        public long HostReadsGiB { get; set; }
        public long PowerOnHours { get; set; }
        public long PowerOnCount { get; set; }
        public int PercentageUsed { get; set; }
        public int AvailableSparePct { get; set; }
        public int AvailableSpareThresholdPct { get; set; }
        public long MediaErrors { get; set; }
        public long UnsafeShutdowns { get; set; }
        public long NvmeDataUnitsRead { get; set; }
        public long NvmeDataUnitsWritten { get; set; }
        public long NvmeHostReadCommands { get; set; }
        public long NvmeHostWriteCommands { get; set; }
        public long NvmeControllerBusyMinutes { get; set; }
        public long NvmeErrorLogEntries { get; set; }
        public long NvmeWarnTempMinutes { get; set; }
        public long NvmeCritTempMinutes { get; set; }
        public List<int> NvmeTempSensorKelvin { get; set; }
        public long NvmeTmt1Transitions { get; set; }
        public long NvmeTmt2Transitions { get; set; }
        public long NvmeTmt1TotalSeconds { get; set; }
        public long NvmeTmt2TotalSeconds { get; set; }
        public bool HasTemperature { get; set; }
        public int TemperatureC { get; set; }

        // Mechanical HDD / SATA SMART historical tracking (focus on 0xC1 Load/Unload & sectors)
        public bool HasAtaSmart { get; set; }
        public bool PredictFailure { get; set; }
        public long LoadCycleCount { get; set; }
        public int LoadCycleNormalized { get; set; }
        public long StartStopCount { get; set; }
        public int ReallocatedSectors { get; set; }
        public int PendingSectors { get; set; }
        public int UncorrectableSectors { get; set; }
        public long UdmaCrcErrors { get; set; }
        public long PowerOffRetracts { get; set; }
        public long HeadFlyingHours { get; set; }
        public List<AtaSmartAttrRecord> AtaAttrs { get; set; }
    }

    public class DiskHistoryTrack
    {
        public string UniqueId { get; set; }
        public string Model { get; set; }
        public List<DiskHistoryEntry> Entries { get; set; }
    }

    public class DiskHistoryStoreModel
    {
        public int SchemaVersion { get; set; }
        public List<DiskHistoryTrack> Tracks { get; set; }
    }

    public class DiskWindowDelta
    {
        public bool Available { get; set; }
        public bool CounterResetDetected { get; set; }
        public string WindowLabel { get; set; }
        public double ElapsedDays { get; set; }
        public long DeltaWritesGiB { get; set; }
        public double DailyWriteGiB { get; set; }
        public long DeltaReadsGiB { get; set; }
        public double DailyReadGiB { get; set; }
        public long DeltaPowerOnHours { get; set; }
        public bool HasDeltaPowerOnCount { get; set; }
        public long DeltaPowerOnCount { get; set; }
        public int DeltaWearPctPoints { get; set; }
        public int DeltaSparePctPoints { get; set; }
        public long DeltaMediaErrors { get; set; }
        public long DeltaUnsafeShutdowns { get; set; }
        public bool HasDeltaTemp { get; set; }
        public int DeltaTempC { get; set; }

        // Mechanical HDD / SATA period deltas
        public bool HasAtaDeltas { get; set; }
        public long DeltaLoadCycles { get; set; }
        public double HourlyLoadCycles { get; set; }
        public double DailyLoadCycles { get; set; }
        public long DeltaStartStops { get; set; }
        public int DeltaReallocated { get; set; }
        public int DeltaPending { get; set; }
        public int DeltaUncorrectable { get; set; }
        public long DeltaUdmaCrc { get; set; }
        public long DeltaPowerOffRetracts { get; set; }

        public DiskWindowDelta Clone()
        {
            return (DiskWindowDelta)this.MemberwiseClone();
        }
    }

    public class DiskHealthInfo
    {
        public int DiskNumber { get; set; }
        public string UniqueId { get; set; }
        public string DiskKind { get; set; } // "NVMe", "SataSsd", "Hdd", "ExternalOrUnknown"
        public bool HasValidSmartRead { get; set; }
        public bool IsFreshPullThisPass { get; set; }
        public bool IsScheduledHold { get; set; }
        public bool IsCachedFallback { get; set; }
        public string Model { get; set; }
        public double TotalCapacityGB { get; set; }
        public string RotationRateText { get; set; }
        public string DriveLettersJoined { get; set; }
        public string MediaType { get; set; }
        public string InterfaceMode { get; set; }
        public string Firmware { get; set; }
        public string HealthStatus { get; set; }
        public byte CriticalWarningMask { get; set; }
        public int PercentageUsed { get; set; }
        public int LifeRemainingPct { get; set; }
        public int AvailableSparePct { get; set; }
        public int AvailableSpareThresholdPct { get; set; }
        public long UnsafeShutdowns { get; set; }
        public long NvmeDataUnitsRead { get; set; }
        public long NvmeDataUnitsWritten { get; set; }
        public long NvmeHostReadCommands { get; set; }
        public long NvmeHostWriteCommands { get; set; }
        public long NvmeControllerBusyMinutes { get; set; }
        public long NvmeErrorLogEntries { get; set; }
        public long NvmeWarnTempMinutes { get; set; }
        public long NvmeCritTempMinutes { get; set; }
        public List<int> NvmeTempSensorKelvin { get; set; }
        public long NvmeTmt1Transitions { get; set; }
        public long NvmeTmt2Transitions { get; set; }
        public long NvmeTmt1TotalSeconds { get; set; }
        public long NvmeTmt2TotalSeconds { get; set; }
        public bool HasTemperature { get; set; }
        public int TemperatureC { get; set; }
        public ulong LastLiveTempMonoMs { get; set; }
        public string TempLiveStateText { get; set; }
        public long PowerOnHours { get; set; }
        public long PowerOnCount { get; set; }
        public long HostReadsGiB { get; set; }
        public long HostWritesGiB { get; set; }
        public int HostReadsGB { get; set; }
        public int HostWritesGB { get; set; }
        public bool HasAtaSmart { get; set; }
        public bool PredictFailure { get; set; }
        public int ReallocatedSectors { get; set; }
        public int PendingSectors { get; set; }
        public long MediaErrors { get; set; }
        public int UncorrectableSectors { get; set; }
        public long LoadCycleCount { get; set; }
        public int LoadCycleNormalized { get; set; }
        public long StartStopCount { get; set; }
        public long UdmaCrcErrors { get; set; }
        public long PowerOffRetracts { get; set; }
        public long HeadFlyingHours { get; set; }
        public List<AtaSmartAttrRecord> AtaAttrs { get; set; }
        public List<AtaSmartAttrRecord> PrevAtaAttrs { get; set; }
        public List<AtaSmartAttrRecord> SevenDayAtaAttrs { get; set; }
        public bool IsSleeping { get; set; }
        public bool PowerStateKnown { get; set; }
        public string SmartSource { get; set; }
        public string LastCheckedTime { get; set; }
        public long LastPullUtcSec { get; set; }
        public double LastPullAgeHours { get; set; }
        public string NextDueTimeText { get; set; }
        public int HistoryRecordCount { get; set; }
        public string PeriodSummaryText { get; set; }
        public DiskWindowDelta PrevDelta { get; set; }
        public DiskWindowDelta SevenDayDelta { get; set; }
        public DiskWindowDelta ThirtyDayDelta { get; set; }
        public string PrimaryVolumeLetter { get; set; }
        public string VolumesSummary { get; set; }
        public double UsedPct { get; set; }
        public double ReadLatencyMs { get; set; }
        public double WriteLatencyMs { get; set; }

        public DiskHealthInfo Clone()
        {
            DiskHealthInfo c = (DiskHealthInfo)this.MemberwiseClone();
            if (this.PrevDelta != null) c.PrevDelta = this.PrevDelta.Clone();
            if (this.SevenDayDelta != null) c.SevenDayDelta = this.SevenDayDelta.Clone();
            if (this.ThirtyDayDelta != null) c.ThirtyDayDelta = this.ThirtyDayDelta.Clone();
            c.AtaAttrs = CloneAttrList(this.AtaAttrs);
            c.PrevAtaAttrs = CloneAttrList(this.PrevAtaAttrs);
            c.SevenDayAtaAttrs = CloneAttrList(this.SevenDayAtaAttrs);
            if (this.NvmeTempSensorKelvin != null) c.NvmeTempSensorKelvin = new List<int>(this.NvmeTempSensorKelvin);
            return c;
        }

        private static List<AtaSmartAttrRecord> CloneAttrList(List<AtaSmartAttrRecord> src)
        {
            if (src == null) return null;
            List<AtaSmartAttrRecord> dst = new List<AtaSmartAttrRecord>(src.Count);
            for (int i = 0; i < src.Count; i++)
            {
                if (src[i] != null) dst.Add(src[i].Clone());
            }
            return dst;
        }
    }

    public class NicTelemetry
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public bool IsPhysical { get; set; }
        public string Status { get; set; }
        public long LinkSpeedMbps { get; set; }
        public long MaxObservedSpeedMbps { get; set; }
        public string IpAddress { get; set; }
        public double RxKBps { get; set; }
        public double TxKBps { get; set; }
        public long TotalRxMB { get; set; }
        public long TotalTxMB { get; set; }
        public long PacketErrors { get; set; }
        public long PacketErrorDelta { get; set; }
        public long Discards { get; set; }
    }

    public class TopProcessItem
    {
        public string Name { get; set; }
        public int Pid { get; set; }
        public double MemoryMB { get; set; }
    }

    public class TelemetryPoint
    {
        public string Timestamp { get; set; }
        public long UnixMs { get; set; }
        public ulong MonotonicMs { get; set; }
        public double CpuTempC { get; set; }
        public string CpuTempSource { get; set; }
        public bool HasCpuCcdTemp { get; set; }
        public double CpuCcd1TempC { get; set; }
        public double CpuCcd2TempC { get; set; }
        public double CpuCcdMaxTempC { get; set; }
        public double CpuCoreVoltV { get; set; }
        public string CpuCoreVoltSource { get; set; }
        public double CpuSocVoltV { get; set; }
        public string CpuSocVoltSource { get; set; }
        public bool HasCpuPower { get; set; }
        public bool CpuPowerIsCoreSumFallback { get; set; }
        public double CpuPkgPowerW { get; set; }
        public double CpuCoresSumPowerW { get; set; }
        public double CpuCcd0PowerW { get; set; }
        public double CpuCcd1PowerW { get; set; }
        public bool CpuHasDualCcd { get; set; }
        public bool HasCpuClock { get; set; }
        public string CpuClockSource { get; set; }
        public double CpuMaxClockMHz { get; set; }
        public double CpuTotalUtilityPct { get; set; }
        public double CpuTaskMgrUtilityPct { get; set; }
        public int ActiveCoresCcd0 { get; set; }
        public int ActiveCoresCcd1 { get; set; }

        // Motherboard Super I/O Cooling & Rails (Read-Only)
        public bool HasSuperIo { get; set; }
        public string SuperIoChipName { get; set; }
        public string SuperIoDiagnostic { get; set; }
        public bool HasAioPump { get; set; }
        public int AioPumpRpm { get; set; }
        public int AioPumpDutyPct { get; set; }
        public bool HasCpuFan { get; set; }
        public int CpuFanRpm { get; set; }
        public int CpuFanDutyPct { get; set; }
        public bool HasEzConnFan { get; set; }
        public int EzConnFanRpm { get; set; }
        public int ActiveSysFanCount { get; set; }
        public int SysFanMinRpm { get; set; }
        public int SysFanMaxRpm { get; set; }
        public int SysFan1Rpm { get; set; }
        public int SysFan2Rpm { get; set; }
        public int SysFan3Rpm { get; set; }
        public int SysFan4Rpm { get; set; }
        public int SysFan5Rpm { get; set; }
        public int SysFan6Rpm { get; set; }

        public bool HasMoboSysTemp { get; set; }
        public double MoboSysTempC { get; set; }
        public bool HasMoboMosTemp { get; set; }
        public double MoboMosTempC { get; set; }
        public bool HasMoboPchTemp { get; set; }
        public double MoboPchTempC { get; set; }
        public bool HasCpuSocketTemp { get; set; }
        public double CpuSocketTempC { get; set; }

        public bool HasMobo12V { get; set; }
        public double Mobo12V { get; set; }
        public bool HasMobo5V { get; set; }
        public double Mobo5V { get; set; }
        public bool HasMobo3V3 { get; set; }
        public double Mobo3V3 { get; set; }
        public bool HasDramVdd { get; set; }
        public double DramVddV { get; set; }

        public string GpuName { get; set; }
        public double GpuTempC { get; set; }
        public double GpuHotSpotTempC { get; set; }
        public double GpuHotSpotDeltaC { get; set; }
        public HotSpotMeasurementState GpuHotSpotState { get; set; }
        public long GpuHotSpotAgeMs { get; set; }
        public bool GpuHotSpotMasked { get; set; }
        public bool GpuHotSpotIsEstimated { get; set; }
        public string GpuHotSpotSource { get; set; }
        public string PawnIoStatusText { get; set; }
        public double GpuMemTempC { get; set; }
        public double GpuPowerW { get; set; }
        public double GpuPowerLimitW { get; set; }
        public bool HasGpuCoreVolt { get; set; }
        public double GpuCoreVoltV { get; set; }
        public string GpuVoltSource { get; set; }
        public bool HasGpu16PinVolt { get; set; }
        public double Gpu16PinVoltV { get; set; }
        public bool HasGpu16PinPower { get; set; }
        public double Gpu16PinPowerW { get; set; }
        public string Gpu16PinSource { get; set; }
        public bool HasGpuChipPower { get; set; }
        public double GpuChipPowerW { get; set; }
        public bool HasGpuPcieSlotPower { get; set; }
        public double GpuPcieSlotPowerW { get; set; }
        public bool HasGpuBusLoad { get; set; }
        public int GpuBusLoadPct { get; set; }
        public string GpuBusLoadSource { get; set; }
        public bool HasGpuVideoLoad { get; set; }
        public int GpuVideoLoadPct { get; set; }
        public int GpuFanCount { get; set; }
        public int GpuFanPct { get; set; }
        public int GpuFan1Rpm { get; set; }
        public int GpuFan2Rpm { get; set; }
        public int GpuFan3Rpm { get; set; }
        public bool GpuFan1Valid { get; set; }
        public bool GpuFan2Valid { get; set; }
        public bool GpuFan3Valid { get; set; }
        public bool GpuFanRpmValid { get; set; }
        public int GpuUtilPct { get; set; }
        public int GpuMemUtilPct { get; set; }
        public double GpuVramUsedMB { get; set; }
        public double GpuVramAppUsedMB { get; set; }
        public double GpuVramReservedMB { get; set; }
        public double GpuVramTotalMB { get; set; }
        public string GpuVramSource { get; set; }
        public int GpuCoreClockMHz { get; set; }
        public int GpuMemClockMHz { get; set; }
        public int GpuPcieGen { get; set; }
        public int GpuPcieWidth { get; set; }
        public int GpuMaxPcieWidth { get; set; }
        public uint GpuPcieReplays { get; set; }
        public uint GpuPcieReplayDelta { get; set; }
        public bool HasGpuThrottleMask { get; set; }
        public ulong GpuThrottleMask { get; set; }
        public string GpuThrottleText { get; set; }
        public string GpuLimitShortToken { get; set; }

        public double RamUsedGB { get; set; }
        public double RamTotalGB { get; set; }
        public double RamUsedPct { get; set; }

        public double MaxDiskReadLatencyMs { get; set; }
        public double MaxDiskWriteLatencyMs { get; set; }
        public string HighestReadDisk { get; set; }
        public string HighestWriteDisk { get; set; }
        public string HighestLatencyDisk { get; set; }

        public double NetRxKBps { get; set; }
        public double NetTxKBps { get; set; }

        public bool IsGameRunning { get; set; }
        public bool IsKnownGameProcess { get; set; }
        public bool IsFullscreen3DLoad { get; set; }
        public string ActiveGameName { get; set; }
        public double SelfMemoryMB { get; set; }
        public double SelfPrivateWorkingSetMB { get; set; }
        public double SelfPrivateCommitMB { get; set; }

        // Laptop Battery & Adapter Telemetry (Universal Edition)
        public bool HasBattery { get; set; }
        public bool BatteryAcOnline { get; set; }
        public double BatteryChargePct { get; set; }
        public double BatteryRateWatts { get; set; }
        public double BatteryFullWh { get; set; }
    }

    public class AnomalyIncident
    {
        public string Key { get; set; }
        public string Id { get; set; }
        public string Timestamp { get; set; }
        public string TimeShort { get; set; }
        public long LastUpdatedUnixMs { get; set; }
        public ulong LastUpdatedMonoMs { get; set; }
        public string Severity { get; set; }
        public string Category { get; set; }
        public string Title { get; set; }
        public string Symptom { get; set; }
        public string EvidenceChain { get; set; }
        public string Confidence { get; set; }
        public string RelatedSensorKey { get; set; }
        public string RootCause { get; set; }
        public string Recommendation { get; set; }
        public string ContextSummary { get; set; }
        public List<string> EvidenceSamples { get; set; }
        public string ReportFilePath { get; set; }
        public bool NotifiedPopup { get; set; }

        public AnomalyIncident Clone()
        {
            AnomalyIncident c = (AnomalyIncident)this.MemberwiseClone();
            if (this.EvidenceSamples != null) c.EvidenceSamples = new List<string>(this.EvidenceSamples);
            return c;
        }
    }

    public class MsiHubStatus
    {
        public bool MsiCenterServiceRunning { get; set; }
        public string ControlMode { get; set; }
        public string ActiveScenario { get; set; }
        public string ActivePowerSchemeGuid { get; set; }
        public string ActivePowerSchemeName { get; set; }
        public bool AutoGameBoost { get; set; }
    }

    // ==================== Hardware Model & Rig Profile Models (Auto-Detected + User Supplemented) ====================
    public class HardwareSpecOverride
    {
        public string SlotKey { get; set; }        // "cpu", "mobo", "gpu", "ram", "storage", "display_net", "cooler", "psu", "chassis", "case_fans"
        public string CustomModel { get; set; }    // User-entered model / override
        public string CustomNote { get; set; }     // User-entered spec / purchase / fan layout note
        public int RatedWatts { get; set; }        // Optional PSU rated watts (e.g. 850) used on PSU gauge!
        public string UpdatedAt { get; set; }
    }

    public class HardwareProfileStore
    {
        public int SchemaVersion { get; set; }
        public string UpdatedAt { get; set; }
        public List<HardwareSpecOverride> Overrides { get; set; }
    }

    public class HardwareSpecItem
    {
        public string SlotKey { get; set; }
        public string CategoryTag { get; set; }    // e.g. "CPU", "主板", "显卡", "内存", "硬盘", "散热", "电源", "机箱", "外设", "风道"
        public string Title { get; set; }          // e.g. "中央处理器", "一体式水冷 / 风冷散热器"
        public bool IsAutoDetectable { get; set; } // true = software detectable, false = manual supplement slot
        public bool HasAutoValue { get; set; }
        public string AutoModel { get; set; }      // Raw/verified auto-detected model
        public string AutoDetail { get; set; }     // Secondary specs (BIOS, DIMM part numbers, PCI IDs, EDID, FW)
        public string AutoConfidence { get; set; } // "SMBIOS 实测", "PCI 子系统实测", "EDID 实测", "需手动补充"
        public bool HasUserOverride { get; set; }
        public string UserModel { get; set; }
        public string UserNote { get; set; }
        public int RatedWatts { get; set; }

        public string EffectiveModel
        {
            get
            {
                if (HasUserOverride && !string.IsNullOrEmpty(UserModel)) return UserModel;
                if (HasAutoValue && !string.IsNullOrEmpty(AutoModel)) return AutoModel;
                return "";
            }
        }

        public HardwareSpecItem Clone()
        {
            return (HardwareSpecItem)this.MemberwiseClone();
        }
    }

    public class HardwareLineEntry
    {
        public string Label { get; set; }
        public string Value { get; set; }
        public string IconSlot { get; set; }
        public string EditSlotKey { get; set; }
        public bool IsMissingManual { get; set; }

        public HardwareLineEntry Clone()
        {
            return (HardwareLineEntry)this.MemberwiseClone();
        }
    }

    public class HardwareProfilePayload
    {
        public string LastScannedAt { get; set; }
        public int EffectivePsuWatts { get; set; }
        public bool HasUserPsuWatts { get; set; }
        public List<HardwareSpecItem> Items { get; set; }
        public List<HardwareLineEntry> FlatRows { get; set; }

        public HardwareProfilePayload Clone()
        {
            HardwareProfilePayload c = new HardwareProfilePayload();
            c.LastScannedAt = this.LastScannedAt;
            c.EffectivePsuWatts = this.EffectivePsuWatts;
            c.HasUserPsuWatts = this.HasUserPsuWatts;
            if (this.Items != null)
            {
                c.Items = new List<HardwareSpecItem>(this.Items.Count);
                for (int i = 0; i < this.Items.Count; i++)
                {
                    c.Items.Add(this.Items[i].Clone());
                }
            }
            if (this.FlatRows != null)
            {
                c.FlatRows = new List<HardwareLineEntry>(this.FlatRows.Count);
                for (int i = 0; i < this.FlatRows.Count; i++)
                {
                    c.FlatRows.Add(this.FlatRows[i].Clone());
                }
            }
            return c;
        }
    }

    public class AppConfig
    {
        public AppConfig()
        {
            CloseToTray = true;
        }

        public bool GameDoNotDisturb { get; set; }
        public bool AutoGameScenario { get; set; }
        public string PreferredScenario { get; set; }

        // Fixed-Period Disk Health Pull (strictly >= 1 day: {1, 3, 7})
        public int DiskPullIntervalDays { get; set; }
        public double DiskDailyWriteWarnGiB { get; set; }

        // Window Backdrop Theme (Dark: "Aurora", "Midnight", "Obsidian", "MatteDark" | Light: "Glacier", "CloudSilk", "MistJade", "MatteLight")
        public string Language { get; set; }               // "zh-CN" (Simplified Chinese) or "en-US" (English)
        public string BackdropTheme { get; set; }
        public string LastDarkWallpaper { get; set; }
        public string LastLightWallpaper { get; set; }
        public bool ThemeFollowSystem { get; set; }
        public bool UseFahrenheit { get; set; }
        public bool CloseToTray { get; set; }

        // Main Window Placement Memory (Remember last closed coordinates or center on screen)
        public bool RememberWindowPosition { get; set; }
        public bool HasSavedWindowPos { get; set; }
        public int SavedWindowX { get; set; }
        public int SavedWindowY { get; set; }

        // Customizable System Tray Hover Tooltip (Strictly capped at <= 4 items)
        public bool TrayTooltipCustomized { get; set; }
        public List<string> TrayTooltipItems { get; set; }

        // Customizable Frameless Desktop OSD Settings (v4 Studio)
        public int HudStyleVersion { get; set; }
        public bool HudEnabled { get; set; }
        public bool HudAutoShowInGame { get; set; }        // true = auto-show when 3D game runs, zero-RAM standby on desktop
        public bool HudHotkeyEnabled { get; set; }
        public string HudLayout { get; set; }              // "Grouped", "CompactGrid", "Vertical", "Horizontal"
        public int HudFontSizePx { get; set; }             // 11..28 (default 15)
        public int HudBgAlphaPct { get; set; }             // 0..85 (default 0 = pure frameless floating text)
        public int HudMasterOpacityPct { get; set; }       // 40..100 (default 100 = full crisp opacity)
        public int HudPreviewScene { get; set; }           // 0 = Dark Scene, 1 = Bright Sky/Snow, 2 = Tactical Grid
        public string HudColorTheme { get; set; }          // "MysticTeal", "RtssAmber", "CyberCyan", "PureSilver", "MatrixGreen"
        public bool HudLockedClickThrough { get; set; }    // true = click-through locked, false = draggable
        public string HudCorner { get; set; }              // "TopLeft", "TopCenter", "TopRight", "BottomLeft", "BottomCenter", "BottomRight", "Custom"
        public bool HudHasCustomPos { get; set; }          // Explicit custom position flag (supports negative multi-monitor coords!)
        public string HudMonitorDevice { get; set; }       // Persistent monitor DeviceName
        public int HudCustomX { get; set; }
        public int HudCustomY { get; set; }
        public List<string> HudItems { get; set; }
        public int HudOpacityPct { get; set; }             // Legacy v1 compatibility
        public List<string> GameProcessKeywords { get; set; }

        public static List<string> CreateDefaultHudItems()
        {
            return new List<string>
            {
                "gpu_util", "gpu_temp", "gpu_clock", "gpu_power", "gpu_fan",
                "cpu_util", "cpu_temp", "cpu_power"
            };
        }

        public static List<string> CreateDefaultTrayTooltipItems()
        {
            return new List<string>
            {
                "cpu_temp", "cpu_power", "gpu_hotspot", "aio_pump"
            };
        }

        public static AppConfig CreateDefault()
        {
            AppConfig cfg = new AppConfig();
            cfg.GameDoNotDisturb = true;
            cfg.AutoGameScenario = false;
            cfg.PreferredScenario = "Balanced";
            cfg.DiskPullIntervalDays = 1;         // Minimum 1 day (24h) fixed-period SMART pull
            cfg.DiskDailyWriteWarnGiB = 300.0;
            cfg.Language = "zh-CN";
            cfg.BackdropTheme = "Dark";
            cfg.LastDarkWallpaper = "Dark";
            cfg.LastLightWallpaper = "Light";
            cfg.ThemeFollowSystem = false;
            cfg.UseFahrenheit = false;
            cfg.CloseToTray = true;

            cfg.RememberWindowPosition = true;
            cfg.HasSavedWindowPos = false;
            cfg.SavedWindowX = 0;
            cfg.SavedWindowY = 0;

            cfg.TrayTooltipCustomized = false;
            cfg.TrayTooltipItems = CreateDefaultTrayTooltipItems();

            cfg.HudStyleVersion = 7;
            cfg.HudEnabled = false;
            cfg.HudAutoShowInGame = false;
            cfg.HudHotkeyEnabled = false;         // Global hotkey & shortcuts OFF by default per user design
            cfg.HudLayout = "Horizontal";         // Clean inline pipe-separated bar matching Image 2
            cfg.HudFontSizePx = 15;
            cfg.HudBgAlphaPct = 70;
            cfg.HudMasterOpacityPct = 100;
            cfg.HudPreviewScene = 0;
            cfg.HudColorTheme = "PureSilver";
            cfg.HudLockedClickThrough = true;
            cfg.HudCorner = "TopLeft";
            cfg.HudHasCustomPos = false;
            cfg.HudMonitorDevice = "";
            cfg.HudCustomX = 0;
            cfg.HudCustomY = 0;
            cfg.HudItems = CreateDefaultHudItems();
            cfg.HudOpacityPct = 100;
            cfg.GameProcessKeywords = new List<string>
            {
                "StarRail", "GenshinImpact", "YuanShen", "ZenlessZoneZero",
                "BlackMyth", "b1-Win64-Shipping", "cs2", "valorant", "cyberpunk2077",
                "EldenRing", "MonsterHunter", "witcher3", "helldivers2", "DeltaForce",
                "NarakaBladepoint", "Wuthering", "Client-Win64-Shipping", "Apex", "r5apex", "overwatch"
            };
            return cfg;
        }
    }

    public class DashboardPayload
    {
        public string HostName { get; set; }
        public string CpuName { get; set; }
        public string MotherboardName { get; set; }
        public string RamTypeName { get; set; }
        public string RamChannelSummary { get; set; }
        public bool IsElevated { get; set; }
        public bool IsAutoStartTaskInstalled { get; set; }
        public bool IsPawnIoInstalled { get; set; }
        public int RamSpeedMTs { get; set; }
        public string UptimeText { get; set; }
        public string HotkeyStatusText { get; set; }
        public bool HudSessionActive { get; set; }
        public bool HudCurrentlyOnScreen { get; set; }
        public bool IsSharedSlotRunning { get; set; }
        public string SharedSlotTaskName { get; set; }
        public TelemetryPoint Latest { get; set; }
        public AmdSmuInfo AmdSmu { get; set; }
        public LatencyBenchResult LatencyBench { get; set; }
        public Dictionary<string, MetricValue> Extremes { get; set; }
        public List<CoreTelemetry> Cores { get; set; }
        public List<DiskHealthInfo> Disks { get; set; }
        public List<NicTelemetry> Nics { get; set; }
        public List<AnomalyIncident> Incidents { get; set; }
        public MsiHubStatus MsiHub { get; set; }
        public HardwareProfilePayload HardwareProfile { get; set; }
        public HardwareCheckupReport CheckupReport { get; set; }
        public AiAnalysisState AiState { get; set; }
        public AppConfig Config { get; set; }
    }
}
