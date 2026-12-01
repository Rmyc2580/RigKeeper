using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace PulseGuard
{
    public class RootCauseEngine
    {
        private const int MaxRingSize = 64;
        private readonly List<TelemetryPoint> _ring = new List<TelemetryPoint>(MaxRingSize);
        private readonly List<AnomalyIncident> _incidents = new List<AnomalyIncident>();
        private readonly Dictionary<string, ulong> _cooldownStartMonoMs = new Dictionary<string, ulong>();
        private readonly Dictionary<string, ulong> _cooldownDurationMs = new Dictionary<string, ulong>();
        private readonly Dictionary<int, double> _prevProcCpuSec = new Dictionary<int, double>();
        private readonly string _logsDir;
        private readonly object _sync = new object();
        private int _unexplainedHighPowerTicks;
        private int _low16PinVoltTicks;
        private bool _sag16PinLatched;
        private double _minObserved16PinSagVolt;
        private int _pumpFailTicks;
        private int _cpuFanStopTicks;
        private int _atx12vBadTicks;
        private bool _atx12vLatched;
        private int _atx5vBadTicks;
        private bool _atx5vLatched;
        private int _atx3v3BadTicks;
        private bool _atx3v3Latched;
        private int _mosHighTempTicks;
        private int _incidentSeq;
        private string _lastLoggedHotSpotMode = "";

        public event Action<AnomalyIncident> OnIncidentDetected;

        public RootCauseEngine(string logsDir)
        {
            _logsDir = logsDir;
        }

        public void ClearIncidents()
        {
            lock (_sync)
            {
                _incidents.Clear();
            }
        }

        public void PushTelemetryAndAnalyze(
            TelemetryPoint pt,
            List<CoreTelemetry> cores,
            List<DiskHealthInfo> disks,
            List<NicTelemetry> nics)
        {
            if (pt == null) return;

            lock (_sync)
            {
                if (_ring.Count >= MaxRingSize)
                {
                    _ring.RemoveAt(0);
                }
                _ring.Add(pt);
            }

            // 1. GPU Thermal / Power Brake Hardware Slowdown Check
            if (pt.HasGpuThrottleMask && (pt.GpuThrottleMask & (NativeInterop.nvmlClocksThrottleReasonHwThermalSlowdown | NativeInterop.nvmlClocksThrottleReasonSwThermalSlowdown)) != 0)
            {
                string fanDiagnosis = pt.GpuFanPct < 35
                    ? string.Format("风扇目标占空比 {0}% → GPU 驱动置位温控降频标志", pt.GpuFanPct)
                    : string.Format("GPU 板卡功率 {0:0.0} W 持续输出 → 核心温度 {1:0.0} °C 触发温控降频", pt.GpuPowerW, pt.GpuTempC);

                TriggerIncident(
                    "GPU_THERMAL_THROTTLE",
                    "Critical",
                    "GPU",
                    string.Format("显卡触发温控降频保护 ({0:0.0} °C)", pt.GpuTempC),
                    string.Format("GPU 核心 {0:0.0} °C · 频率 {1} MHz · {2}", pt.GpuTempC, pt.GpuCoreClockMHz, pt.GpuThrottleText),
                    fanDiagnosis,
                    "已确认",
                    "gpu_temp",
                    "检查机箱进风与显卡风扇策略；持续高负载建议改善机箱排风。",
                    TimeSpan.FromMinutes(3));
            }
            else if (pt.HasGpuThrottleMask && (pt.GpuThrottleMask & NativeInterop.nvmlClocksThrottleReasonHwPowerBrakeSlowdown) != 0)
            {
                TriggerIncident(
                    "GPU_POWER_BRAKE",
                    "Critical",
                    "GPU",
                    "显卡报告外部供电保护信号 (Power Brake)",
                    string.Format("GPU 功率 {0:0.0} W · 核心频率 {1} MHz", pt.GpuPowerW, pt.GpuCoreClockMHz),
                    "NVML HwPowerBrakeSlowdown 硬件保护位置位",
                    "已确认",
                    "gpu_power",
                    "建议关机断电后检查显卡供电线插头与电源负载余量。",
                    TimeSpan.FromMinutes(5));
            }

            // 1a-0. RTX 40/50 16-Pin (12V-2x6 / 12VHPWR) Connector Load Voltage-Sag Guard
            if (pt.HasGpu16PinVolt && pt.Gpu16PinVoltV >= 6.0 && pt.Gpu16PinVoltV <= 15.0)
            {
                bool underLoad = (pt.GpuPowerW >= 75.0) || (pt.HasGpu16PinPower && pt.Gpu16PinPowerW >= 55.0);
                if (underLoad && pt.Gpu16PinVoltV < 11.60)
                {
                    _low16PinVoltTicks++;
                    if (_low16PinVoltTicks == 1 || pt.Gpu16PinVoltV < _minObserved16PinSagVolt)
                    {
                        _minObserved16PinSagVolt = pt.Gpu16PinVoltV;
                    }
                    if (_low16PinVoltTicks >= 3)
                    {
                        _sag16PinLatched = true;
                        string sagSev = _minObserved16PinSagVolt < 11.45 ? "Critical" : "Warning";
                        string pwrPart = pt.HasGpu16PinPower
                            ? string.Format("16-Pin 功率 {0:0.0} W · 板卡 {1:0.0} W", pt.Gpu16PinPowerW, pt.GpuPowerW)
                            : string.Format("板卡功率 {0:0.0} W", pt.GpuPowerW);
                        TriggerIncident(
                            "GPU_16PIN_VOLTAGE_SAG",
                            sagSev,
                            "GPU",
                            string.Format("16-Pin (12V-2x6) 供电电压偏低 ({0:0.00} V)", pt.Gpu16PinVoltV),
                            string.Format("当前 {0:0.00} V (本轮最低 {1:0.00} V) · {2} · 来源: {3}",
                                pt.Gpu16PinVoltV, _minObserved16PinSagVolt, pwrPart, pt.Gpu16PinSource ?? "传感器"),
                            string.Format("负载下连续 {0} 秒观测到 16-Pin 输入电压低于 11.60 V 预警线", _low16PinVoltTicks),
                            "已确认",
                            "gpu_16pin_v",
                            "建议关机断电后检查显卡 16-Pin (12V-2x6) 插头是否完全插到底、有无过度弯折，或排查电源 +12V 负载余量。",
                            TimeSpan.FromMinutes(5));
                    }
                }
                else
                {
                    _low16PinVoltTicks = 0;
                    if (!_sag16PinLatched || pt.Gpu16PinVoltV >= 11.75)
                    {
                        _sag16PinLatched = false;
                        _minObserved16PinSagVolt = 0.0;
                    }
                }
            }
            else
            {
                _low16PinVoltTicks = 0;
            }

            // 1a. Track GPU Hot Spot Source State honestly (Measured vs HeldShort vs Estimated)
            if (pt.GpuHotSpotTempC > 0 && !string.IsNullOrEmpty(pt.GpuHotSpotSource))
            {
                string modeKey = pt.GpuHotSpotState.ToString() + ":" + (pt.GpuHotSpotState == HotSpotMeasurementState.Measured ? pt.GpuHotSpotSource : "");
                if (pt.GpuHotSpotState != HotSpotMeasurementState.HeldShort && _lastLoggedHotSpotMode != modeKey)
                {
                    _lastLoggedHotSpotMode = modeKey;
                    bool isMeasured = (pt.GpuHotSpotState == HotSpotMeasurementState.Measured);
                    bool isBar0 = isMeasured && pt.GpuHotSpotSource.IndexOf("BAR0") >= 0;

                    string title = isBar0 ? "GPU 热点温度已连接 BAR0 实测直读" :
                                   (isMeasured ? ("GPU 热点温度已连接实测传感器 (" + pt.GpuHotSpotSource + ")") : "GPU 热点温度当前处于热阻估算模式");
                    string chain = isBar0
                        ? "已通过 SHA-256 校验的签名模块读取 Blackwell 片上热敏通道峰值"
                        : (isMeasured
                            ? ("当前通过 " + pt.GpuHotSpotSource + " 获取实时物理热点温度")
                            : "当前未连接实测热点通道，使用热阻模型仅提供趋势参考（估算值不触发严重告警、不计入物理极值）");
                    string rec = isMeasured
                        ? "实测热点与同适配器核心温差 ΔT 监测已就绪。"
                        : "如需物理实测热点，请以管理员身份运行并确认已安装微软签名 PawnIO 驱动。";

                    UpsertModeInfoIncident(
                        "GPU_HOTSPOT_MODE_INFO",
                        title,
                        string.Format("核心 {0:0.0} °C · 热点 {1}{2:0.0} °C (ΔT +{3:0.0} °C) · 来源: {4}",
                            pt.GpuTempC, isMeasured ? "" : "≈", pt.GpuHotSpotTempC, pt.GpuHotSpotDeltaC, pt.GpuHotSpotSource),
                        chain,
                        isMeasured ? "已确认" : "模型估算",
                        "gpu_hotspot",
                        rec);
                }
            }

            // 1b. GPU Hot Spot & Physical Delta Check: ONLY fresh Measured silicon may trigger Warning/Critical!
            if (pt.GpuHotSpotState == HotSpotMeasurementState.Measured && pt.GpuHotSpotTempC > 0)
            {
                bool physicalDeltaHigh = (pt.GpuHotSpotDeltaC >= 22.0 && pt.GpuTempC >= 60.0);
                if (pt.GpuHotSpotTempC >= 100.0 || physicalDeltaHigh)
                {
                    string hsSev = pt.GpuHotSpotTempC >= 105.0 ? "Critical" : "Warning";
                    string chain = physicalDeltaHigh
                        ? string.Format("实测核心与热点温差达 {0:0.0} °C (>22 °C 阈值) → 可能存在导热介质退化或散热器接触不均", pt.GpuHotSpotDeltaC)
                        : "高负载下实测局部峰值结温越过 100 °C 警戒线";

                    TriggerIncident(
                        "GPU_HOTSPOT_ANOMALY",
                        hsSev,
                        "GPU",
                        string.Format("GPU 实测热点温度偏高 ({0:0.0} °C / ΔT {1:0.0} °C)", pt.GpuHotSpotTempC, pt.GpuHotSpotDeltaC),
                        string.Format("核心 {0:0.0} °C · 实测热点 {1:0.0} °C · ΔT {2:0.0} °C ({3})",
                            pt.GpuTempC, pt.GpuHotSpotTempC, pt.GpuHotSpotDeltaC, pt.GpuHotSpotSource),
                        chain,
                        "已确认",
                        "gpu_hotspot",
                        physicalDeltaHigh
                            ? "建议持续观察高负载下实测 ΔT 趋势；若长期大于 25 °C 可检查扣具压力或导热介质。"
                            : "适度提高显卡高温段风扇曲线并保持机箱风道通畅。",
                        TimeSpan.FromMinutes(10));
                }
            }

            if (pt.GpuMemTempC >= 96.0)
            {
                TriggerIncident(
                    "GPU_VRAM_OVERHEAT",
                    "Warning",
                    "GPU",
                    string.Format("显存结温偏高 ({0:0.0} °C)", pt.GpuMemTempC),
                    string.Format("核心 {0:0.0} °C · 显存 {1:0.0} °C · 风扇 {2}%", pt.GpuTempC, pt.GpuMemTempC, pt.GpuFanPct),
                    "显存高负载持续 → 显存传感器结温越过 96 °C 提醒线",
                    "已确认",
                    "gpu_mem_temp",
                    "适度提高显卡风扇转速并改善机箱通风。",
                    TimeSpan.FromMinutes(10));
            }

            if (pt.CpuTempC >= 92.0)
            {
                TriggerIncident(
                    "CPU_TEMP_HIGH",
                    "Warning",
                    "CPU",
                    string.Format("CPU 封装温度偏高 ({0:0.0} °C)", pt.CpuTempC),
                    string.Format("CPU 封装 {0:0.0} °C · 功率 {1:0.0} W · 峰值频率 {2:0} MHz", pt.CpuTempC, pt.CpuPkgPowerW, pt.CpuMaxClockMHz),
                    pt.HasCpuPower && pt.CpuPkgPowerW > 160.0
                        ? string.Format("CPU 封装功率达 {0:0.0} W，高负载满睿频运行使温度逼近上限", pt.CpuPkgPowerW)
                        : string.Format("当前封装功率 {0:0.0} W 下温度达 {1:0.0} °C，建议核查散热器风量或水泵转速", pt.CpuPkgPowerW, pt.CpuTempC),
                    pt.HasCpuPower && pt.CpuPkgPowerW > 160.0 ? "观测记录" : "可能相关",
                    "cpu_temp",
                    "高负载下可按需在 BIOS 设置温度墙，低功耗高温请检查散热器贴合与风扇/水泵状态。",
                    TimeSpan.FromMinutes(10));
            }

            // 1c. AIO Liquid Cooler Pump Failure & CPU Radiator Fan Stop Protection (3 consecutive verified 1s ticks)
            if (pt.HasAioPump && pt.AioPumpRpm < 800 && pt.CpuTempC >= 75.0)
            {
                _pumpFailTicks++;
                if (_pumpFailTicks >= 3)
                {
                    TriggerIncident(
                        "AIO_PUMP_FAILURE",
                        "Critical",
                        "Cooling",
                        string.Format("水冷水泵转速异常偏低 ({0} RPM / CPU {1:0.0} °C)", pt.AioPumpRpm, pt.CpuTempC),
                        string.Format("PUMP_SYS1 实测 {0} RPM · CPU 封装 {1:0.0} °C · 功率 {2:0.0} W", pt.AioPumpRpm, pt.CpuTempC, pt.CpuPkgPowerW),
                        string.Format("连续 {0} 秒检测到水泵转速低于 800 RPM 且 CPU 温度升至 75 °C 以上", _pumpFailTicks),
                        "已确认",
                        "aio_pump",
                        "请立即保存工作并检查一体式水冷供电线、主板 PUMP_SYS1 接口及冷头工作状态！",
                        TimeSpan.FromMinutes(3));
                }
            }
            else
            {
                _pumpFailTicks = 0;
            }

            if (pt.HasCpuFan && pt.CpuFanRpm == 0 && (pt.CpuTempC >= 78.0 || (pt.HasCpuPower && pt.CpuPkgPowerW >= 95.0)))
            {
                _cpuFanStopTicks++;
                if (_cpuFanStopTicks >= 3)
                {
                    TriggerIncident(
                        "CPU_FAN_STOP_LOAD",
                        pt.CpuTempC >= 88.0 ? "Critical" : "Warning",
                        "Cooling",
                        string.Format("高负载下 CPU 冷排风扇停转 (0 RPM / {0:0.0} °C)", pt.CpuTempC),
                        string.Format("CPU_FAN1 实测 0 RPM · CPU {0:0.0} °C · 功率 {1:0.0} W", pt.CpuTempC, pt.CpuPkgPowerW),
                        string.Format("高负载/高温状态下连续 {0} 秒观测到 CPU_FAN1 转速为 0 RPM", _cpuFanStopTicks),
                        "已确认",
                        "cpu_fan",
                        "请检查冷排风扇集线器插头是否松脱或风扇扇叶是否受阻。",
                        TimeSpan.FromMinutes(5));
                }
            }
            else
            {
                _cpuFanStopTicks = 0;
            }

            if (pt.HasMoboMosTemp && pt.MoboMosTempC >= 95.0)
            {
                _mosHighTempTicks++;
                if (_mosHighTempTicks >= 3)
                {
                    TriggerIncident(
                        "MOBO_MOS_OVERHEAT",
                        pt.MoboMosTempC >= 105.0 ? "Critical" : "Warning",
                        "Cooling",
                        string.Format("主板供电 (VRM MOS) 温度偏高 ({0:0.0} °C)", pt.MoboMosTempC),
                        string.Format("VRM MOS {0:0.0} °C · 主板 {1:0.0} °C · CPU 功率 {2:0.0} W", pt.MoboMosTempC, pt.MoboSysTempC, pt.CpuPkgPowerW),
                        "主板供电区域热敏传感器连续越过 95 °C 警戒线",
                        "已确认",
                        "mobo_mos_temp",
                        "水冷装机建议增强机箱顶部与前部气流以辅助主板供电散热。",
                        TimeSpan.FromMinutes(10));
                }
            }
            else
            {
                _mosHighTempTicks = 0;
            }

            // 1d. ATX Motherboard Voltage Rail ±5% Spec Guard with Recovery Hysteresis
            EvaluateAtxRailSpec(pt.HasMobo12V, pt.Mobo12V, 11.40, 12.60, 11.55, 12.45, 11.20, 12.80,
                ref _atx12vBadTicks, ref _atx12vLatched, "ATX_12V_OUT_OF_SPEC", "主板 +12V 监测点", "mobo_12v");
            EvaluateAtxRailSpec(pt.HasMobo5V, pt.Mobo5V, 4.75, 5.25, 4.82, 5.18, 4.60, 5.40,
                ref _atx5vBadTicks, ref _atx5vLatched, "ATX_5V_OUT_OF_SPEC", "主板 +5V 监测点", "mobo_5v");
            EvaluateAtxRailSpec(pt.HasMobo3V3, pt.Mobo3V3, 3.135, 3.465, 3.18, 3.42, 3.05, 3.55,
                ref _atx3v3BadTicks, ref _atx3v3Latched, "ATX_3V3_OUT_OF_SPEC", "主板 +3.3V 监测点", "mobo_3v3");

            // 2. GPU VRAM Spillover Stutter Diagnosis
            if (pt.GpuVramTotalMB > 0 && (pt.GpuVramUsedMB / pt.GpuVramTotalMB) > 0.95 && pt.GpuUtilPct > 40)
            {
                TriggerIncident(
                    "GPU_VRAM_SPILLOVER",
                    "Warning",
                    "GPU",
                    string.Format("显存接近满载 ({0:0} / {1:0} MB)", pt.GpuVramUsedMB, pt.GpuVramTotalMB),
                    string.Format("显存占用率 >95% · GPU 占用 {0}%", pt.GpuUtilPct),
                    "专用显存接近上限 → 资源可能回退共享系统内存引发帧时间波动",
                    "可能相关",
                    "gpu_vram",
                    "关闭后台硬件加速窗口或适度下调游戏贴图设置。",
                    TimeSpan.FromMinutes(10));
            }

            // 3. GPU PCIe Link Downgrade or Replay Burst
            bool widthDegradedUnderLoad = (pt.GpuUtilPct >= 25 && pt.GpuPcieWidth > 0 && pt.GpuMaxPcieWidth >= 8 && pt.GpuPcieWidth < pt.GpuMaxPcieWidth);
            if (widthDegradedUnderLoad || pt.GpuPcieReplayDelta > 5)
            {
                TriggerIncident(
                    "GPU_PCIE_DEGRADED",
                    "Warning",
                    "GPU",
                    string.Format("显卡 PCIe 链路告警 (Gen{0} ×{1}, 新增重传 +{2})", pt.GpuPcieGen, pt.GpuPcieWidth, pt.GpuPcieReplayDelta),
                    string.Format("当前协商宽度 ×{0} (设备支持上限 ×{1})，本周期新增重传 {2}", pt.GpuPcieWidth, pt.GpuMaxPcieWidth > 0 ? pt.GpuMaxPcieWidth : 16, pt.GpuPcieReplayDelta),
                    widthDegradedUnderLoad ? "3D 负载下链路协商宽度低于显卡原生上限" : "本采样周期检测到 PCIe 链路新增信号重传",
                    "已确认",
                    "gpu_clock",
                    "若频繁出现重传或掉通道，建议检查显卡金手指接触或延长线质量。",
                    TimeSpan.FromMinutes(30));
            }

            // 4. Dual-CCD Scheduling Check
            if (pt.CpuHasDualCcd && pt.IsGameRunning && pt.ActiveCoresCcd0 >= 4 && pt.ActiveCoresCcd1 >= 4 && pt.CpuCcd1PowerW > 12.0 && pt.CpuTotalUtilityPct < 65.0)
            {
                TriggerIncident(
                    "CPU_DUAL_CCD_SPILL",
                    "Info",
                    "CPU",
                    string.Format("游戏期间双 CCD 同时活跃 ({0})", pt.ActiveGameName),
                    string.Format("CCD0 活跃 {0} 核 ({1:0.0} W) · CCD1 活跃 {2} 核 ({3:0.0} W)", pt.ActiveCoresCcd0, pt.CpuCcd0PowerW, pt.ActiveCoresCcd1, pt.CpuCcd1PowerW),
                    "双 CCD 均有活跃功耗，跨 CCD 访存可能增加部分网游帧时间波动",
                    "观测记录",
                    "cpu_ccd1_w",
                    "如需单 CCD 优先调度，可确认电源计划处于「平衡」档位并开启 Game Bar 识别。",
                    TimeSpan.FromMinutes(15));
            }

            // 5. Disk Blocking I/O Latency Spike & Live Disk Thermal Guard
            CheckLiveDiskOverheat(disks);
            bool readSpike = pt.MaxDiskReadLatencyMs > 150.0;
            bool writeSpike = pt.MaxDiskWriteLatencyMs > 200.0;
            if (readSpike || writeSpike)
            {
                bool pickRead = readSpike && (!writeSpike || pt.MaxDiskReadLatencyMs >= pt.MaxDiskWriteLatencyMs);
                string targetInst = pickRead ? (pt.HighestReadDisk ?? "") : (pt.HighestWriteDisk ?? "");
                double targetPeakMs = pickRead ? pt.MaxDiskReadLatencyMs : pt.MaxDiskWriteLatencyMs;
                DiskHealthInfo matchedDisk = MatchDiskByPdhInstance(disks, targetInst);
                bool isHdd = matchedDisk != null && string.Equals(matchedDisk.DiskKind, "Hdd", StringComparison.Ordinal);

                string chain = isHdd
                    ? string.Format("机械盘 [{0}] 观测到 {1}延迟尖峰 ({2:0.0} ms)，可能处于盘片寻道或系统唤醒阶段",
                        targetInst, pickRead ? "读" : "写", targetPeakMs)
                    : string.Format("物理盘 [{0}] 瞬时队列繁忙 → {1}延迟 {2:0.0} ms",
                        targetInst, pickRead ? "读" : "写", targetPeakMs);

                TriggerIncident(
                    "DISK_LATENCY_SPIKE",
                    "Info",
                    "Storage",
                    string.Format("磁盘 I/O 延迟尖峰 ({0:0} ms)", targetPeakMs),
                    string.Format("目标实例 [{0}] · 本拍最大读 {1:0.0} ms · 最大写 {2:0.0} ms", targetInst, pt.MaxDiskReadLatencyMs, pt.MaxDiskWriteLatencyMs),
                    chain,
                    "观测记录",
                    "disk_read_lat",
                    "若非主动大文件传输，可点击「定位传感器」查看实时读写延迟极值。",
                    TimeSpan.FromMinutes(5));
            }

            // 5b. Sustained Non-Game High Hardware Power Observation
            if (!pt.IsGameRunning && (pt.GpuPowerW > 130.0 || (pt.HasCpuPower && !pt.CpuPowerIsCoreSumFallback && pt.CpuPkgPowerW > 135.0)))
            {
                _unexplainedHighPowerTicks++;
                if (_unexplainedHighPowerTicks == 1)
                {
                    CaptureProcessCpuBaselineInMemory();
                }
                else if (_unexplainedHighPowerTicks >= 16)
                {
                    _unexplainedHighPowerTicks = 0;
                    ulong nowMono = NativeInterop.GetTickCount64();
                    if (!IsOnCooldown("SUSPECT_IDLE_HIGH_POWER", nowMono))
                    {
                        string suspectName = FindTopCpuDeltaProcessNameInMemory();
                        string dispProc = string.IsNullOrEmpty(suspectName) ? "未定名高负载进程" : suspectName;

                        TriggerIncident(
                            "SUSPECT_IDLE_HIGH_POWER",
                            "Info",
                            "Power",
                            string.Format("非游戏时段持续高功耗 (CPU {0:0} W / GPU {1:0} W)", pt.CpuPkgPowerW, pt.GpuPowerW),
                            string.Format("未检测到前台全屏 3D 游戏 · 15 秒窗口内 CPU 增量最高进程: {0}", dispProc),
                            string.Format("后台或桌面进程 {0} 持续满载运行，使处理器或显卡功耗维持高位", dispProc),
                            "观测记录",
                            "cpu_power",
                            "若非主动执行的编译、渲染或推理任务，可在任务管理器中核查该进程负载。",
                            TimeSpan.FromMinutes(15));
                    }
                }
            }
            else
            {
                _unexplainedHighPowerTicks = 0;
            }

            // 6. Physical Network Link Session-Downgrade or Interface Error Delta Check
            if (nics != null)
            {
                for (int i = 0; i < nics.Count; i++)
                {
                    NicTelemetry nic = nics[i];
                    if (!nic.IsPhysical || nic.Status != "Up") continue;

                    bool isWireless = nic.Description != null
                        && (nic.Description.IndexOf("Wi-Fi", StringComparison.OrdinalIgnoreCase) >= 0
                         || nic.Description.IndexOf("Wireless", StringComparison.OrdinalIgnoreCase) >= 0
                         || nic.Description.IndexOf("802.11", StringComparison.OrdinalIgnoreCase) >= 0);

                    if (!isWireless && nic.MaxObservedSpeedMbps >= 1000 && nic.LinkSpeedMbps > 0 && nic.LinkSpeedMbps < 1000)
                    {
                        TriggerIncident(
                            "NIC_LINK_DOWNGRADE_" + nic.Name,
                            "Warning",
                            "Network",
                            string.Format("有线网卡协商速率降级 ({0} → {1} Mbps)", nic.MaxObservedSpeedMbps, nic.LinkSpeedMbps),
                            string.Format("物理网卡 [{0}] 低于本会话已观测速率 {1} Mbps", nic.Name, nic.MaxObservedSpeedMbps),
                            "同一物理接口协商速率较会话基线回落",
                            "已确认",
                            "net_rx",
                            "可检查网线水晶头接触或对端交换机/路由器端口状态。",
                            TimeSpan.FromMinutes(30));
                    }
                    if (!isWireless && nic.PacketErrorDelta > 0)
                    {
                        TriggerIncident(
                            "NIC_PACKET_ERRORS_" + nic.Name,
                            "Info",
                            "Network",
                            string.Format("网卡接口统计新增错包 (+{0})", nic.PacketErrorDelta),
                            string.Format("物理网卡 [{0}] 本周期新增接口错包 {1} (累计 {2})", nic.Name, nic.PacketErrorDelta, nic.PacketErrors),
                            "操作系统网络接口统计记录到新增输入/输出错包计数",
                            "观测记录",
                            "net_rx",
                            "偶发少量计数无需处理；若持续增长可排查网线与对端端口。",
                            TimeSpan.FromMinutes(30));
                    }
                }
            }
        }

        private void EvaluateAtxRailSpec(
            bool hasVal, double val,
            double minOk, double maxOk,
            double minRecover, double maxRecover,
            double minCrit, double maxCrit,
            ref int badTicks, ref bool latched,
            string key, string railLabel, string sensorKey)
        {
            if (!hasVal || val <= 0.1)
            {
                badTicks = 0;
                return;
            }
            if (val < minOk || val > maxOk)
            {
                badTicks++;
                if (badTicks >= 3)
                {
                    latched = true;
                    string sev = (val < minCrit || val > maxCrit) ? "Critical" : "Warning";
                    TriggerIncident(
                        key,
                        sev,
                        "Power",
                        string.Format("{0}超出 ATX ±5% 规范 ({1:0.000} V)", railLabel, val),
                        string.Format("当前实测 {0:0.000} V · ATX 允许区间 [{1:0.00}, {2:0.00}] V", val, minOk, maxOk),
                        string.Format("连续 {0} 秒观测到 {1} 偏离标准 ATX 供电稳压范围", badTicks, railLabel),
                        "已确认",
                        sensorKey,
                        "建议排查主板 24-Pin 供电线插接可靠性及电源稳压状态。",
                        TimeSpan.FromMinutes(10));
                }
            }
            else
            {
                badTicks = 0;
                if (!latched || (val >= minRecover && val <= maxRecover))
                {
                    latched = false;
                }
            }
        }

        private static DiskHealthInfo MatchDiskByPdhInstance(List<DiskHealthInfo> disks, string pdhInst)
        {
            if (disks == null || string.IsNullOrEmpty(pdhInst)) return null;
            string trimmed = pdhInst.Trim();
            int sp = trimmed.IndexOf(' ');
            string numPart = sp > 0 ? trimmed.Substring(0, sp) : trimmed;
            int dNum;
            if (int.TryParse(numPart, out dNum))
            {
                for (int i = 0; i < disks.Count; i++)
                {
                    if (disks[i].DiskNumber == dNum) return disks[i];
                }
            }
            return null;
        }

        public void HandleKernelHardwareEvent(string provider, int eventId, int level, string description)
        {
            string sev = level <= 2 ? "Critical" : "Warning";
            string chain = "Windows 系统事件日志记录底层硬件或驱动告警";
            string conf = "观测记录";
            string sensorKey = "cpu_power";

            if (provider.IndexOf("WHEA", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                chain = "WHEA 硬件错误记录 → 建议结合核心电压与总线状态排查";
                conf = "已确认";
                sensorKey = "cpu_vcore";
            }
            else if (provider.IndexOf("nvlddmkm", StringComparison.OrdinalIgnoreCase) >= 0 || provider.IndexOf("Display", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bool isTdr = (eventId == 4101)
                          || (description != null && description.IndexOf("stopped responding", StringComparison.OrdinalIgnoreCase) >= 0)
                          || (description != null && description.IndexOf("停止响应", StringComparison.OrdinalIgnoreCase) >= 0);
                chain = isTdr
                    ? "显示驱动发生超时重置 (TDR) → 建议核查事件前后的 GPU 频率与功率轨迹"
                    : "显示驱动写入系统告警事件 → 建议核对事件说明与 GPU 状态";
                conf = isTdr ? "已确认" : "可能相关";
                sensorKey = "gpu_clock";
            }
            else if (provider.IndexOf("stornvme", StringComparison.OrdinalIgnoreCase) >= 0 || provider.IndexOf("disk", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                chain = "存储栈写入系统告警事件 → 建议核查磁盘 I/O 延迟与健康度";
                conf = "已确认";
                sensorKey = "disk_read_lat";
            }

            string cleanDesc = string.IsNullOrEmpty(description) ? ("Event ID " + eventId) : description.Replace("\r", " ").Replace("\n", " ");
            if (cleanDesc.Length > 200) cleanDesc = cleanDesc.Substring(0, 200) + "...";

            TriggerIncident(
                string.Format("KERNEL_{0}_{1}", provider, eventId),
                sev,
                "Kernel",
                string.Format("系统硬件/驱动事件: {0} (ID {1})", provider, eventId),
                cleanDesc,
                chain,
                conf,
                sensorKey,
                "点击「定位传感器」核查对应传感器当前值与极值。",
                TimeSpan.FromMinutes(2));
        }

        public string ExportManualSnapshotToDisk()
        {
            try
            {
                DateTime now = DateTime.Now;
                ulong nowMono = NativeInterop.GetTickCount64();
                List<TelemetryPoint> ringSnapshot;
                lock (_sync)
                {
                    ringSnapshot = new List<TelemetryPoint>();
                    for (int i = 0; i < _ring.Count; i++)
                    {
                        TelemetryPoint p = _ring[i];
                        if (p != null && (p.MonotonicMs == 0UL || (nowMono - p.MonotonicMs) <= 65000UL))
                        {
                            ringSnapshot.Add(p);
                        }
                    }
                }
                List<TopProcessItem> topProcs = CaptureTopProcesses();

                int seq = Interlocked.Increment(ref _incidentSeq);
                AnomalyIncident inc = new AnomalyIncident();
                inc.Id = string.Format("{0}_{1:D4}", now.ToString("yyyyMMdd_HHmmss_fff"), seq % 10000);
                inc.Timestamp = now.ToString("yyyy-MM-dd HH:mm:ss");
                inc.TimeShort = now.ToString("HH:mm:ss");
                inc.Severity = "Info";
                inc.Category = "System";
                inc.Title = "手动导出 60 秒现场快照";
                inc.Symptom = "用户主动请求将当前内存环形窗口导出至本地文件";
                inc.RootCause = string.Format("共导出 {0} 个实时采样点", ringSnapshot.Count);
                inc.Recommendation = "文件已保存于 logs 目录。";

                if (!Directory.Exists(_logsDir))
                {
                    Directory.CreateDirectory(_logsDir);
                }
                return WriteMarkdownReport(inc, ringSnapshot, topProcs);
            }
            catch
            {
                return "";
            }
        }

        private bool IsOnCooldown(string key, ulong nowMonoMs)
        {
            lock (_sync)
            {
                ulong startMs, durMs;
                if (_cooldownStartMonoMs.TryGetValue(key, out startMs) && _cooldownDurationMs.TryGetValue(key, out durMs))
                {
                    if (durMs > 0UL && (nowMonoMs - startMs) < durMs) return true;
                }
                return false;
            }
        }

        private void UpsertModeInfoIncident(
            string key, string title, string symptom, string chain, string confidence, string sensorKey, string recommendation)
        {
            DateTime now = DateTime.Now;
            long nowUnixMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            ulong nowMonoMs = NativeInterop.GetTickCount64();
            lock (_sync)
            {
                for (int i = 0; i < _incidents.Count; i++)
                {
                    if (_incidents[i].Key == key)
                    {
                        _incidents[i].LastUpdatedUnixMs = nowUnixMs;
                        _incidents[i].LastUpdatedMonoMs = nowMonoMs;
                        _incidents[i].TimeShort = now.ToString("HH:mm:ss");
                        _incidents[i].Timestamp = now.ToString("yyyy-MM-dd HH:mm:ss");
                        _incidents[i].Title = title;
                        _incidents[i].Symptom = symptom;
                        _incidents[i].EvidenceChain = chain;
                        _incidents[i].RootCause = chain;
                        _incidents[i].Confidence = confidence;
                        _incidents[i].Recommendation = recommendation;
                        _incidents[i].EvidenceSamples = BuildEvidenceSamples(_ring);
                        return;
                    }
                }
            }
            TriggerIncident(key, "Info", "GPU", title, symptom, chain, confidence, sensorKey, recommendation, TimeSpan.Zero);
        }

        private static int SeverityRank(string sev)
        {
            if (string.Equals(sev, "Critical", StringComparison.OrdinalIgnoreCase)) return 3;
            if (string.Equals(sev, "Warning", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }

        private AnomalyIncident TriggerIncident(
            string key,
            string severity,
            string category,
            string title,
            string symptom,
            string evidenceChain,
            string confidence,
            string relatedSensorKey,
            string recommendation,
            TimeSpan cooldown)
        {
            DateTime now = DateTime.Now;
            long nowUnixMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            ulong nowMonoMs = NativeInterop.GetTickCount64();
            ulong cooldownMs = cooldown > TimeSpan.Zero ? (ulong)cooldown.TotalMilliseconds : 0UL;

            List<TelemetryPoint> ringSnapshot = null;
            AnomalyIncident escalatedToNotify = null;

            lock (_sync)
            {
                for (int i = 0; i < _incidents.Count; i++)
                {
                    AnomalyIncident existing = _incidents[i];
                    if (existing.Key == key && (nowMonoMs - existing.LastUpdatedMonoMs) < 90000UL)
                    {
                        bool upgraded = SeverityRank(severity) > SeverityRank(existing.Severity);
                        if (!upgraded && (nowMonoMs - existing.LastUpdatedMonoMs) < 10000UL)
                        {
                            return null;
                        }
                        existing.LastUpdatedUnixMs = nowUnixMs;
                        existing.LastUpdatedMonoMs = nowMonoMs;
                        existing.TimeShort = now.ToString("HH:mm:ss");
                        existing.Timestamp = now.ToString("yyyy-MM-dd HH:mm:ss");
                        if (upgraded) existing.Severity = severity;
                        existing.Title = title;
                        existing.Symptom = symptom;
                        existing.EvidenceChain = evidenceChain;
                        existing.RootCause = evidenceChain;
                        existing.Confidence = confidence;
                        existing.Recommendation = recommendation;
                        existing.EvidenceSamples = BuildEvidenceSamples(_ring);
                        if (upgraded)
                        {
                            escalatedToNotify = CloneIncident(existing);
                            break;
                        }
                        return null;
                    }
                }

                if (escalatedToNotify == null)
                {
                    ulong lastStart, lastDur;
                    if (cooldownMs > 0UL && _cooldownStartMonoMs.TryGetValue(key, out lastStart) && _cooldownDurationMs.TryGetValue(key, out lastDur))
                    {
                        if ((nowMonoMs - lastStart) < lastDur) return null;
                    }
                    _cooldownStartMonoMs[key] = nowMonoMs;
                    _cooldownDurationMs[key] = cooldownMs;
                    ringSnapshot = new List<TelemetryPoint>(_ring);
                }
            }

            if (escalatedToNotify != null)
            {
                Action<AnomalyIncident> escHandler = OnIncidentDetected;
                if (escHandler != null) escHandler(escalatedToNotify);
                return escalatedToNotify;
            }

            StringBuilder procSb = new StringBuilder();
            if (!string.Equals(severity, "Info", StringComparison.OrdinalIgnoreCase))
            {
                List<TopProcessItem> topProcs = CaptureTopProcesses();
                for (int i = 0; i < topProcs.Count; i++)
                {
                    if (i > 0) procSb.Append(" · ");
                    procSb.AppendFormat("{0} ({1:0} MB)", topProcs[i].Name, topProcs[i].MemoryMB);
                }
            }

            int seq = Interlocked.Increment(ref _incidentSeq);
            AnomalyIncident inc = new AnomalyIncident();
            inc.Key = key;
            inc.Id = string.Format("{0}_{1:D4}", now.ToString("yyyyMMdd_HHmmss_fff"), seq % 10000);
            inc.Timestamp = now.ToString("yyyy-MM-dd HH:mm:ss");
            inc.TimeShort = now.ToString("HH:mm:ss");
            inc.LastUpdatedUnixMs = nowUnixMs;
            inc.LastUpdatedMonoMs = nowMonoMs;
            inc.Severity = severity;
            inc.Category = category;
            inc.Title = title;
            inc.Symptom = symptom;
            inc.EvidenceChain = evidenceChain;
            inc.Confidence = confidence;
            inc.RelatedSensorKey = relatedSensorKey;
            inc.RootCause = evidenceChain;
            inc.Recommendation = recommendation;
            inc.ContextSummary = procSb.Length > 0 ? ("驻留进程: " + procSb.ToString()) : "";
            inc.EvidenceSamples = BuildEvidenceSamples(ringSnapshot);
            inc.ReportFilePath = "";

            AnomalyIncident notifyCopy;
            lock (_sync)
            {
                _incidents.Insert(0, inc);
                if (_incidents.Count > 30) _incidents.RemoveAt(_incidents.Count - 1);
                notifyCopy = CloneIncident(inc);
            }

            Action<AnomalyIncident> handler = OnIncidentDetected;
            if (handler != null)
            {
                handler(notifyCopy);
            }
            return notifyCopy;
        }

        private static AnomalyIncident CloneIncident(AnomalyIncident src)
        {
            return src != null ? src.Clone() : null;
        }

        private static List<string> BuildEvidenceSamples(List<TelemetryPoint> ring)
        {
            List<string> lines = new List<string>();
            if (ring == null || ring.Count == 0) return lines;
            int start = Math.Max(0, ring.Count - 6);
            ulong prevMono = 0UL;
            for (int i = start; i < ring.Count; i++)
            {
                TelemetryPoint p = ring[i];
                if (p == null) continue;
                if (prevMono > 0UL && p.MonotonicMs > prevMono && (p.MonotonicMs - prevMono) > 3500UL)
                {
                    lines.Add(string.Format("  [采样间隔缺口 {0:0.0} s]", (p.MonotonicMs - prevMono) / 1000.0));
                }
                prevMono = p.MonotonicMs;
                string cpuT = p.CpuTempC > 0 ? (p.CpuTempC.ToString("0.0") + " °C") : "—";
                string hsPrefix = (p.GpuHotSpotState == HotSpotMeasurementState.Estimated) ? "≈" : "";
                lines.Add(string.Format("{0}   CPU {1,6:0.0} W ({2})   GPU {3,5:0.0} W ({4:0.0} °C / 热点 {5}{6:0.0} °C)   盘延迟 {7:0.0} ms",
                    p.Timestamp, p.CpuPkgPowerW, cpuT, p.GpuPowerW, p.GpuTempC, hsPrefix, p.GpuHotSpotTempC, Math.Max(p.MaxDiskReadLatencyMs, p.MaxDiskWriteLatencyMs)));
            }
            return lines;
        }

        private string WriteMarkdownReport(AnomalyIncident inc, List<TelemetryPoint> ring, List<TopProcessItem> procs)
        {
            try
            {
                string fileName = string.Format("snapshot_{0}.md", inc.Id);
                string fullPath = Path.Combine(_logsDir, fileName);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# RigKeeper 60 秒硬件遥测与归因快照");
                sb.AppendLine();
                sb.AppendLine("- **导出时间**：" + inc.Timestamp);
                sb.AppendLine("- **摘要**：" + inc.Title);
                sb.AppendLine("- **覆盖点数**：" + inc.RootCause);
                sb.AppendLine();
                sb.AppendLine("## 驻留内存 Top 进程");
                for (int i = 0; i < procs.Count; i++)
                {
                    sb.AppendLine(string.Format("- `{0}` (PID {1}) — {2:0.0} MB", procs[i].Name, procs[i].Pid, procs[i].MemoryMB));
                }
                sb.AppendLine();
                sb.AppendLine("## 最近 60 秒采样序列");
                sb.AppendLine("| 时间 | CPU功率(W) | CPU温度(°C) | GPU温度(°C) | GPU热点(°C) | 热点状态与来源 | GPU功率(W) | 显存(MB) | 最大读延迟(ms) |");
                sb.AppendLine("| :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |");
                ulong prevMono = 0UL;
                for (int i = 0; i < ring.Count; i++)
                {
                    TelemetryPoint p = ring[i];
                    if (prevMono > 0UL && p.MonotonicMs > prevMono && (p.MonotonicMs - prevMono) > 3500UL)
                    {
                        sb.AppendLine(string.Format("| *(缺口 {0:0.0}s)* | — | — | — | — | — | — | — | — |", (p.MonotonicMs - prevMono) / 1000.0));
                    }
                    prevMono = p.MonotonicMs;
                    string hsTxt = p.GpuHotSpotTempC > 0
                        ? ((p.GpuHotSpotState == HotSpotMeasurementState.Estimated ? "≈" : "") + p.GpuHotSpotTempC.ToString("0.0"))
                        : "—";
                    sb.AppendLine(string.Format("| {0} | {1:0.0} | {2} | {3:0.0} | {4} | {5} | {6:0.0} | {7:0} | {8:0.0} |",
                        p.Timestamp, p.CpuPkgPowerW, p.CpuTempC > 0 ? p.CpuTempC.ToString("0.0") : "—",
                        p.GpuTempC, hsTxt, p.GpuHotSpotSource ?? "—", p.GpuPowerW, p.GpuVramUsedMB, p.MaxDiskReadLatencyMs));
                }
                File.WriteAllText(fullPath, sb.ToString(), Encoding.UTF8);
                return fullPath;
            }
            catch
            {
                return "";
            }
        }

        private static List<TopProcessItem> CaptureTopProcesses()
        {
            List<TopProcessItem> items = new List<TopProcessItem>();
            try
            {
                Process[] all = Process.GetProcesses();
                for (int i = 0; i < all.Length; i++)
                {
                    try
                    {
                        TopProcessItem it = new TopProcessItem();
                        it.Name = all[i].ProcessName;
                        it.Pid = all[i].Id;
                        it.MemoryMB = Math.Round(all[i].WorkingSet64 / 1048576.0, 1);
                        items.Add(it);
                    }
                    catch { }
                    finally
                    {
                        all[i].Dispose();
                    }
                }
                items.Sort(delegate(TopProcessItem a, TopProcessItem b) { return b.MemoryMB.CompareTo(a.MemoryMB); });
                if (items.Count > 5) items.RemoveRange(5, items.Count - 5);
            }
            catch { }
            return items;
        }

        private void CheckLiveDiskOverheat(List<DiskHealthInfo> disks)
        {
            if (disks == null || disks.Count == 0) return;
            ulong nowMono = NativeInterop.GetTickCount64();
            int nvmeOrd = 0;
            for (int i = 0; i < disks.Count; i++)
            {
                DiskHealthInfo d = disks[i];
                if (d == null || string.IsNullOrEmpty(d.UniqueId) || d.IsSleeping || !d.HasTemperature)
                {
                    if (d != null && string.Equals(d.DiskKind, "NVMe", StringComparison.Ordinal)) nvmeOrd++;
                    continue;
                }

                // Strictly require monotonic hardware measurement freshness (<= 25s) so stale/missed reads never fire live overheat alerts
                bool freshlyMeasured = d.LastLiveTempMonoMs > 0UL
                                    && nowMono >= d.LastLiveTempMonoMs
                                    && (nowMono - d.LastLiveTempMonoMs) <= 25000UL;

                if (string.Equals(d.DiskKind, "NVMe", StringComparison.Ordinal))
                {
                    string targetKey = (nvmeOrd == 0) ? "nvme1_temp" : ((nvmeOrd == 1) ? "nvme2_temp" : ("storage_disk_" + d.DiskNumber));
                    nvmeOrd++;
                    if (!freshlyMeasured) continue;

                    if (d.TemperatureC >= 70 || ((d.CriticalWarningMask & 0x02) != 0))
                    {
                        TriggerIncident(
                            "DISK_OVERHEAT_" + d.UniqueId,
                            d.TemperatureC >= 78 ? "Critical" : "Warning",
                            "Storage",
                            string.Format("NVMe 固态盘 [{0}] 实时温度达 {1} °C", d.Model, d.TemperatureC),
                            ((d.CriticalWarningMask & 0x02) != 0) ? "NVMe 控制器已置位过温告警位 (Bit 1)" : "实时综合温度达到 70 °C 提醒阈值",
                            "连续高负载读写使 NVMe 控制器实时综合温度升高",
                            "已确认",
                            targetKey,
                            "建议暂停连续大体积写入并检查 M.2 散热片贴合与机箱风道。",
                            TimeSpan.FromMinutes(15));
                    }
                }
                else if (string.Equals(d.DiskKind, "Hdd", StringComparison.Ordinal) || string.Equals(d.DiskKind, "SataSsd", StringComparison.Ordinal))
                {
                    if (!freshlyMeasured) continue;
                    bool isHdd = string.Equals(d.DiskKind, "Hdd", StringComparison.Ordinal);
                    int warnT = isHdd ? 56 : 68;
                    if (d.TemperatureC >= warnT)
                    {
                        TriggerIncident(
                            "DISK_OVERHEAT_" + d.UniqueId,
                            d.TemperatureC >= (warnT + 6) ? "Critical" : "Warning",
                            "Storage",
                            string.Format("磁盘 [{0}] 盘体温度偏高 ({1} °C)", d.Model, d.TemperatureC),
                            string.Format("唤醒活跃态实测温度达 {0} °C (警戒线 {1} °C)", d.TemperatureC, warnT),
                            "连续磁盘读写与机箱硬盘仓散热气流不足导致盘体升温",
                            "已确认",
                            "storage_disk_" + d.DiskNumber,
                            "建议增强机箱前部硬盘仓进风风量。",
                            TimeSpan.FromMinutes(15));
                    }
                }
            }
        }

        public void CheckDisksSlowHealth(List<DiskHealthInfo> disks, double dailyWriteWarnGiB = 300.0)
        {
            if (disks == null) return;
            if (dailyWriteWarnGiB < 50.0) dailyWriteWarnGiB = 300.0;
            int nvmeOrdinal = 0;
            for (int i = 0; i < disks.Count; i++)
            {
                DiskHealthInfo d = disks[i];
                if (string.Equals(d.DiskKind, "Hdd", StringComparison.Ordinal) || string.Equals(d.DiskKind, "SataSsd", StringComparison.Ordinal))
                {
                    if (!d.HasValidSmartRead || !d.HasAtaSmart || !d.IsFreshPullThisPass || d.IsCachedFallback || string.IsNullOrEmpty(d.UniqueId))
                        continue;

                    string hddSensorKey = "storage_disk_" + d.DiskNumber;
                    bool newSectorErr = (d.PrevDelta != null && d.PrevDelta.Available && !d.PrevDelta.CounterResetDetected
                                      && (d.PrevDelta.DeltaReallocated > 0 || d.PrevDelta.DeltaPending > 0 || d.PrevDelta.DeltaUncorrectable > 0));
                    if (d.PredictFailure || d.ReallocatedSectors > 0 || d.PendingSectors > 0 || d.UncorrectableSectors > 0 || newSectorErr)
                    {
                        string sev = (d.PredictFailure || d.PendingSectors > 0 || d.UncorrectableSectors > 0 || newSectorErr) ? "Critical" : "Warning";
                        TriggerIncident(
                            "ATA_SECTOR_WARN_" + d.UniqueId,
                            sev,
                            "Storage",
                            string.Format("磁盘 [{0}] 扇区健康告警", d.Model),
                            string.Format("05重映射={0} · C5待映射={1} · C6不可纠正={2} · 固件预警={3}",
                                d.ReallocatedSectors, d.PendingSectors, d.UncorrectableSectors, d.PredictFailure ? "已触发" : "正常"),
                            newSectorErr
                                ? string.Format("阶段比对检测到新增异常扇区 (Δ05=+{0}, ΔC5=+{1}, ΔC6=+{2})",
                                    d.PrevDelta.DeltaReallocated, d.PrevDelta.DeltaPending, d.PrevDelta.DeltaUncorrectable)
                                : "ATA SMART 检测到重映射、待映射或无法纠正的物理扇区非零",
                            "已确认",
                            hddSensorKey,
                            "请立即备份该硬盘上的重要数据并密切关注 05/C5/C6 阶段增量！",
                            TimeSpan.FromHours(2));
                    }

                    if (string.Equals(d.DiskKind, "Hdd", StringComparison.Ordinal)
                        && d.PrevDelta != null && d.PrevDelta.Available && !d.PrevDelta.CounterResetDetected
                        && d.PrevDelta.ElapsedDays >= 0.04 && d.PrevDelta.HourlyLoadCycles >= 12.0 && d.PrevDelta.DeltaLoadCycles >= 15)
                    {
                        TriggerIncident(
                            "HDD_C1_STORM_" + d.UniqueId,
                            "Warning",
                            "Storage",
                            string.Format("机械盘 [{0}] C1 磁头频繁归位 (+{1}次 · {2:0.0}次/h)", d.Model, d.PrevDelta.DeltaLoadCycles, d.PrevDelta.HourlyLoadCycles),
                            string.Format("{0} 内 0xC1 磁头加载/卸载新增 +{1} 次 (累计 {2} 次, 归一化 {3})",
                                d.PrevDelta.WindowLabel, d.PrevDelta.DeltaLoadCycles, d.LoadCycleCount, d.LoadCycleNormalized),
                            "短时间内磁头频繁执行空闲卸载与重新加载循环，长期将加速机械机构磨损",
                            "已确认",
                            hddSensorKey,
                            "建议排查后台周期性唤醒该盘符的程序，或检查硬盘 APM 高级电源管理磁头驻留策略。",
                            TimeSpan.FromHours(6));
                    }
                    continue;
                }

                if (!string.Equals(d.DiskKind, "NVMe", StringComparison.Ordinal)) continue;
                string targetSensorKey = (nvmeOrdinal == 0) ? "nvme1_temp" : ((nvmeOrdinal == 1) ? "nvme2_temp" : ("storage_disk_" + d.DiskNumber));
                string rateSensorKey = (nvmeOrdinal == 0) ? "nvme1_wrate" : ((nvmeOrdinal == 1) ? "nvme2_wrate" : targetSensorKey);
                nvmeOrdinal++;

                if (!d.HasValidSmartRead || !d.IsFreshPullThisPass || d.IsCachedFallback || string.IsNullOrEmpty(d.UniqueId)) continue;

                bool newMediaErrDelta = (d.PrevDelta != null && d.PrevDelta.Available && !d.PrevDelta.CounterResetDetected && d.PrevDelta.DeltaMediaErrors > 0);
                bool critHealthBit = ((d.CriticalWarningMask & 0x1D) != 0)
                                  || (d.AvailableSpareThresholdPct > 0 && d.AvailableSparePct > 0 && d.AvailableSparePct < d.AvailableSpareThresholdPct);

                if (critHealthBit || newMediaErrDelta || d.MediaErrors > 0)
                {
                    string sev = (critHealthBit || newMediaErrDelta) ? "Critical" : "Warning";
                    TriggerIncident(
                        "NVME_HEALTH_WARN_" + d.UniqueId,
                        sev,
                        "Storage",
                        string.Format("NVMe 固态盘 [{0}] 健康告警", d.Model),
                        string.Format("CriticalWarning=0x{0:X2} · 备用空间 {1}% (阈值 {2}%) · 介质完整性错误累计 {3}",
                            d.CriticalWarningMask, d.AvailableSparePct, d.AvailableSpareThresholdPct, d.MediaErrors),
                        newMediaErrDelta
                            ? string.Format("周期比对检测到新增介质与数据完整性错误 (+{0})", d.PrevDelta.DeltaMediaErrors)
                            : "NVMe 健康日志报告可靠性/备用空间告警位或介质完整性错误计数非零",
                        "已确认",
                        targetSensorKey,
                        "建议及时备份该固态盘上的关键数据。",
                        TimeSpan.FromHours(2));
                }
                else if ((d.HasTemperature && d.TemperatureC >= 70) || ((d.CriticalWarningMask & 0x02) != 0))
                {
                    TriggerIncident(
                        "DISK_OVERHEAT_" + d.UniqueId,
                        "Warning",
                        "Storage",
                        string.Format("NVMe 固态盘 [{0}] 综合温度达 {1} °C", d.Model, d.TemperatureC),
                        ((d.CriticalWarningMask & 0x02) != 0) ? "NVMe 控制器已置位过温告警位 (Bit 1)" : "综合温度达到 70 °C 提醒阈值",
                        "连续高负载读写使 NVMe 控制器综合温度升高",
                        "已确认",
                        targetSensorKey,
                        "建议暂停连续大体积写入并检查 M.2 散热片贴合与机箱风道。",
                        TimeSpan.FromMinutes(15));
                }

                if (d.PrevDelta != null && d.PrevDelta.Available && !d.PrevDelta.CounterResetDetected)
                {
                    if (d.PrevDelta.DeltaUnsafeShutdowns > 0)
                    {
                        TriggerIncident(
                            "NVME_UNSAFE_SHUTDOWN_DELTA_" + d.UniqueId,
                            "Info",
                            "Storage",
                            string.Format("NVMe [{0}] 周期新增非安全关机 (+{1})", d.Model, d.PrevDelta.DeltaUnsafeShutdowns),
                            string.Format("{0} 内非安全关机计数新增 +{1} (累计 {2})", d.PrevDelta.WindowLabel, d.PrevDelta.DeltaUnsafeShutdowns, d.UnsafeShutdowns),
                            "两次定检拉取之间检测到断电、强制长按关机或系统异常重启导致的控制器未收尾计数增加",
                            "已确认",
                            targetSensorKey,
                            "偶发强制重启无需担忧；若频繁增加建议排查意外断电或蓝屏事件。",
                            TimeSpan.FromHours(6));
                    }

                    if (d.PrevDelta.ElapsedDays >= 0.5 && d.PrevDelta.DailyWriteGiB >= dailyWriteWarnGiB)
                    {
                        TriggerIncident(
                            "NVME_HIGH_DAILY_WRITE_" + d.UniqueId,
                            "Warning",
                            "Storage",
                            string.Format("NVMe [{0}] 日均写入量偏高 ({1:0.0} GiB/天)", d.Model, d.PrevDelta.DailyWriteGiB),
                            string.Format("{0} 累计写入 +{1} GiB (折合 {2:0.0} GiB/天, 阈值 {3:0} GiB/天) · 磨损 +{4}%",
                                d.PrevDelta.WindowLabel, d.PrevDelta.DeltaWritesGiB, d.PrevDelta.DailyWriteGiB, dailyWriteWarnGiB, d.PrevDelta.DeltaWearPctPoints),
                            "周期历史快照对比发现日均主机写入量超过预设关注阈值",
                            "观测记录",
                            rateSensorKey,
                            "若非主动大型游戏安装或视频剪辑缓存，可排查后台异常录屏、索引或虚拟内存刷盘。",
                            TimeSpan.FromHours(12));
                    }
                }
            }
        }

        private void CaptureProcessCpuBaselineInMemory()
        {
            Dictionary<int, double> snap = new Dictionary<int, double>();
            try
            {
                Process[] all = Process.GetProcesses();
                for (int i = 0; i < all.Length; i++)
                {
                    Process p = all[i];
                    try { snap[p.Id] = p.TotalProcessorTime.TotalSeconds; }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            lock (_sync)
            {
                _prevProcCpuSec.Clear();
                foreach (KeyValuePair<int, double> kv in snap) _prevProcCpuSec[kv.Key] = kv.Value;
            }
        }

        private string FindTopCpuDeltaProcessNameInMemory()
        {
            string bestProcName = "";
            double bestCpuDelta = 0.25;
            Dictionary<int, double> nextMap = new Dictionary<int, double>();
            try
            {
                Process[] all = Process.GetProcesses();
                for (int i = 0; i < all.Length; i++)
                {
                    Process p = all[i];
                    try
                    {
                        string n = p.ProcessName;
                        if (string.Equals(n, "Idle", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(n, "System", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(n, "Memory Compression", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(n, "RigKeeper", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(n, "PulseGuard", StringComparison.OrdinalIgnoreCase))
                            continue;

                        double cpuSec = p.TotalProcessorTime.TotalSeconds;
                        nextMap[p.Id] = cpuSec;
                        double prevSec;
                        double delta = _prevProcCpuSec.TryGetValue(p.Id, out prevSec) ? (cpuSec - prevSec) : 0.0;
                        if (delta > bestCpuDelta)
                        {
                            bestCpuDelta = delta;
                            bestProcName = n;
                        }
                    }
                    catch { }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch { }

            lock (_sync)
            {
                _prevProcCpuSec.Clear();
                foreach (KeyValuePair<int, double> kv in nextMap)
                {
                    _prevProcCpuSec[kv.Key] = kv.Value;
                }
            }
            return bestProcName;
        }

        public bool HasActiveWarningOrCritical(long withinWindowMs)
        {
            ulong nowMono = NativeInterop.GetTickCount64();
            ulong win = withinWindowMs > 0 ? (ulong)withinWindowMs : 180000UL;
            lock (_sync)
            {
                for (int i = 0; i < _incidents.Count; i++)
                {
                    AnomalyIncident inc = _incidents[i];
                    if (string.Equals(inc.Severity, "Info", StringComparison.OrdinalIgnoreCase)) continue;
                    if ((nowMono - inc.LastUpdatedMonoMs) <= win) return true;
                }
                return false;
            }
        }

        public List<AnomalyIncident> GetIncidentsSnapshot()
        {
            lock (_sync)
            {
                List<AnomalyIncident> copy = new List<AnomalyIncident>(_incidents.Count);
                for (int i = 0; i < _incidents.Count; i++)
                {
                    copy.Add(_incidents[i].Clone());
                }
                return copy;
            }
        }

        public List<TelemetryPoint> GetRecentRingSnapshot()
        {
            lock (_sync)
            {
                return new List<TelemetryPoint>(_ring);
            }
        }
    }
}
