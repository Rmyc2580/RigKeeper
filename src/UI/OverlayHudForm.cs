using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PulseGuard
{
    internal sealed class HudMetricDef
    {
        public string Key;
        public string Label;          // Simplified Chinese label for OSD Studio
        public string LabelEn;        // English label for OSD Studio
        public string HudLabel;       // All-English uppercase abbreviation for Vertical / CompactGrid HUD
        public string ShortTag;       // All-English uppercase short tag for Grouped / Horizontal HUD
        public string Group;          // "GPU", "CPU", "FAN", "RAM", "SYS"
        public string StudioCategory; // "GPU", "CPU", "COOL", "SYS"
        public bool IsSecondaryAccent;
        public Func<DashboardPayload, TelemetryPoint, string> ValueFormatter;
        public Func<DashboardPayload, TelemetryPoint, string> CompactValueFormatter;
        public Func<DashboardPayload, TelemetryPoint, bool> WarnCheck;

        public string GetStudioLabel(bool en)
        {
            return en ? (LabelEn ?? HudLabel ?? Label) : (Label ?? HudLabel);
        }
    }

    internal sealed class TrayTooltipMetricDef
    {
        public string Key;
        public string Label;
        public string LabelEn;
        public string Category; // "CPU", "GPU", "COOL", "SYS"
        public Func<DashboardPayload, TelemetryPoint, bool, bool, string> StandardLine;
        public Func<DashboardPayload, TelemetryPoint, bool, bool, string> CompactLine;

        public string GetLabel(bool en)
        {
            return en ? (LabelEn ?? Label) : Label;
        }
    }

    internal static class TrayTooltipCatalog
    {
        public const int MaxItems = 4;
        public const int NotifyIconMaxChars = 63;
        public static readonly TrayTooltipMetricDef[] AllMetrics = BuildCatalog();

        private static string FmtT(double c, string fmt, bool useF)
        {
            double v = useF ? (c * 1.8 + 32.0) : c;
            return v.ToString(fmt) + (useF ? "°F" : "°C");
        }

        private static TrayTooltipMetricDef[] BuildCatalog()
        {
            List<TrayTooltipMetricDef> list = new List<TrayTooltipMetricDef>(24);

            // CPU
            Add(list, "cpu_temp", "CPU 封装温度", "CPU Package Temp", "CPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.CpuTempC > 0) ? ((en ? "CPU " : "CPU温 ") + FmtT(p.CpuTempC, "0.0", f)) : (en ? "CPU —" : "CPU温 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.CpuTempC > 0) ? ("CPU " + FmtT(p.CpuTempC, "0", f)) : "CPU —"; });
            Add(list, "cpu_ccd", "CPU CCD 峰值温", "CPU CCD Peak Temp", "CPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasCpuCcdTemp && p.CpuCcdMaxTempC > 0) ? ((en ? "CCD " : "CCD温 ") + FmtT(p.CpuCcdMaxTempC, "0.0", f)) : (en ? "CCD —" : "CCD温 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasCpuCcdTemp && p.CpuCcdMaxTempC > 0) ? ("CCD " + FmtT(p.CpuCcdMaxTempC, "0", f)) : "CCD —"; });
            Add(list, "cpu_power", "CPU 封装功耗", "CPU Package Power", "CPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasCpuPower) ? string.Format(en ? "CPU {0:0.0}W" : "CPU功 {0:0.0}W", p.CpuPkgPowerW) : (en ? "CPU —" : "CPU功 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasCpuPower) ? string.Format("CPU {0:0}W", p.CpuPkgPowerW) : "CPU —"; });
            Add(list, "cpu_util", "CPU 总占用率", "CPU Total Usage", "CPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return p != null ? string.Format(en ? "CPU {0:0}%" : "CPU占 {0:0}%", p.CpuTotalUtilityPct) : (en ? "CPU —" : "CPU占 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return p != null ? string.Format("CPU {0:0}%", p.CpuTotalUtilityPct) : "CPU —"; });
            Add(list, "cpu_clock", "CPU 峰值频率", "CPU Peak Clock", "CPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasCpuClock) ? string.Format(en ? "CPU {0:0}MHz" : "CPU频 {0:0}M", p.CpuMaxClockMHz) : (en ? "CPU —" : "CPU频 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasCpuClock) ? string.Format("CPU {0:0}M", p.CpuMaxClockMHz) : "CPU —"; });
            Add(list, "cpu_vcore", "CPU 核心电压", "CPU Core Voltage", "CPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.CpuCoreVoltV > 0) ? string.Format(en ? "Vcore {0:0.00}V" : "CPU压 {0:0.00}V", p.CpuCoreVoltV) : (en ? "Vcore —" : "CPU压 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.CpuCoreVoltV > 0) ? string.Format("CPU {0:0.00}V", p.CpuCoreVoltV) : "CPU —"; });

            // GPU
            Add(list, "gpu_temp", "GPU 核心温度", "GPU Core Temp", "GPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.GpuTempC > 0) ? ((en ? "GPU " : "GPU温 ") + FmtT(p.GpuTempC, "0.0", f)) : (en ? "GPU —" : "GPU温 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.GpuTempC > 0) ? ("GPU " + FmtT(p.GpuTempC, "0", f)) : "GPU —"; });
            Add(list, "gpu_hotspot", "GPU 热点温度", "GPU HotSpot Temp", "GPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    if (p == null || p.GpuHotSpotTempC <= 0 || p.GpuHotSpotState == HotSpotMeasurementState.Unavailable) return en ? "GPU Hot —" : "GPU热 —";
                    string pfx = p.GpuHotSpotState == HotSpotMeasurementState.Estimated ? "≈" : "";
                    return (en ? "GPU Hot " : "GPU热 ") + pfx + FmtT(p.GpuHotSpotTempC, "0.0", f);
                },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    if (p == null || p.GpuHotSpotTempC <= 0 || p.GpuHotSpotState == HotSpotMeasurementState.Unavailable) return en ? "Hot —" : "热点 —";
                    string pfx = p.GpuHotSpotState == HotSpotMeasurementState.Estimated ? "≈" : "";
                    return (en ? "Hot " : "热点 ") + pfx + FmtT(p.GpuHotSpotTempC, "0", f);
                });
            Add(list, "gpu_mem_temp", "GPU 显存结温", "GPU VRAM Temp", "GPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.GpuMemTempC > 0) ? ((en ? "VRAM " : "显存温 ") + FmtT(p.GpuMemTempC, "0", f)) : (en ? "VRAM —" : "显存温 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.GpuMemTempC > 0) ? ((en ? "VRAM " : "显温 ") + FmtT(p.GpuMemTempC, "0", f)) : (en ? "VRAM —" : "显温 —"); });
            Add(list, "gpu_power", "GPU 板卡功耗", "GPU Board Power", "GPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return p != null ? string.Format(en ? "GPU {0:0}W" : "GPU功 {0:0}W", p.GpuPowerW) : (en ? "GPU —" : "GPU功 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return p != null ? string.Format("GPU {0:0}W", p.GpuPowerW) : "GPU —"; });
            Add(list, "gpu_util", "GPU 核心占用", "GPU Core Load", "GPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return p != null ? string.Format(en ? "GPU {0}%" : "GPU占 {0}%", p.GpuUtilPct) : (en ? "GPU —" : "GPU占 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return p != null ? string.Format("GPU {0}%", p.GpuUtilPct) : "GPU —"; });
            Add(list, "gpu_vram", "GPU 显存已用", "GPU VRAM Used", "GPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.GpuVramTotalMB > 0) ? string.Format(en ? "VRAM {0:0.0}G" : "显存 {0:0.0}G", p.GpuVramUsedMB / 1024.0) : (en ? "VRAM —" : "显存 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.GpuVramTotalMB > 0) ? string.Format(en ? "VRAM {0:0.0}G" : "显存 {0:0.0}G", p.GpuVramUsedMB / 1024.0) : (en ? "VRAM —" : "显存 —"); });
            Add(list, "gpu_fan", "GPU 风扇转速", "GPU Fan Speed", "GPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    if (p == null) return en ? "GFan —" : "显卡扇 —";
                    if (p.GpuFan1Valid) return p.GpuFan1Rpm == 0 ? (en ? "GFan 0R" : "显卡扇 停转") : string.Format(en ? "GFan {0}R" : "显卡扇 {0}R", p.GpuFan1Rpm);
                    return string.Format(en ? "GFan {0}%" : "显卡扇 {0}%", p.GpuFanPct);
                },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    if (p == null) return en ? "GFan —" : "G扇 —";
                    if (p.GpuFan1Valid) return p.GpuFan1Rpm == 0 ? (en ? "GFan 0R" : "G扇 停转") : string.Format(en ? "GFan {0}R" : "G扇 {0}R", p.GpuFan1Rpm);
                    return string.Format(en ? "GFan {0}%" : "G扇 {0}%", p.GpuFanPct);
                });
            Add(list, "gpu_16pin", "16-Pin 供电电压", "16-Pin Voltage", "GPU",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasGpu16PinVolt && p.Gpu16PinVoltV > 0) ? string.Format("16Pin {0:0.00}V", p.Gpu16PinVoltV) : "16Pin —"; },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasGpu16PinVolt && p.Gpu16PinVoltV > 0) ? string.Format("16P {0:0.00}V", p.Gpu16PinVoltV) : "16P —"; });

            // COOL & POWER
            Add(list, "aio_pump", "水冷水泵转速", "AIO Pump Speed", "COOL",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasAioPump) ? string.Format(en ? "Pump {0}R" : "水泵 {0}R", p.AioPumpRpm) : (en ? "Pump —" : "水泵 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasAioPump) ? string.Format(en ? "Pmp {0}R" : "泵 {0}R", p.AioPumpRpm) : (en ? "Pmp —" : "泵 —"); });
            Add(list, "cpu_fan", "CPU 冷排风扇", "CPU Radiator Fan", "COOL",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasCpuFan) ? string.Format(en ? "CFan {0}R" : "冷排扇 {0}R", p.CpuFanRpm) : (en ? "CFan —" : "冷排扇 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasCpuFan) ? string.Format(en ? "CFan {0}R" : "冷排 {0}R", p.CpuFanRpm) : (en ? "CFan —" : "冷排 —"); });
            Add(list, "sys_fan", "机箱风扇峰值", "Case Fan Speed", "COOL",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.ActiveSysFanCount > 0) ? string.Format(en ? "SFan {0}R" : "机箱扇 {0}R", p.SysFanMaxRpm) : (en ? "SFan —" : "机箱扇 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.ActiveSysFanCount > 0) ? string.Format(en ? "SFan {0}R" : "箱扇 {0}R", p.SysFanMaxRpm) : (en ? "SFan —" : "箱扇 —"); });
            Add(list, "vrm_temp", "主板 VRM 温度", "Motherboard VRM Temp", "COOL",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasMoboMosTemp && p.MoboMosTempC > 0) ? ((en ? "VRM " : "VRM温 ") + FmtT(p.MoboMosTempC, "0", f)) : (en ? "VRM —" : "VRM温 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasMoboMosTemp && p.MoboMosTempC > 0) ? ("VRM " + FmtT(p.MoboMosTempC, "0", f)) : "VRM —"; });
            Add(list, "mobo_12v", "主板 +12V 电压", "Motherboard +12V", "COOL",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasMobo12V && p.Mobo12V > 0) ? string.Format("+12V {0:0.00}V", p.Mobo12V) : "+12V —"; },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.HasMobo12V && p.Mobo12V > 0) ? string.Format("12V {0:0.00}V", p.Mobo12V) : "12V —"; });

            // SYS / RAM / DISK / NET
            Add(list, "ram_used", "物理内存占用", "Physical RAM Usage", "SYS",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.RamTotalGB > 0) ? string.Format(en ? "RAM {0:0.0}G({1:0}%)" : "内存 {0:0.0}G({1:0}%)", p.RamUsedGB, p.RamUsedPct) : (en ? "RAM —" : "内存 —"); },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f) { return (p != null && p.RamTotalGB > 0) ? string.Format(en ? "RAM {0:0}%" : "内存 {0:0}%", p.RamUsedPct) : (en ? "RAM —" : "内存 —"); });
            Add(list, "ssd_temp", "固态盘最高温度", "Max SSD Temp", "SYS",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    int maxT = -999;
                    if (d != null && d.Disks != null)
                    {
                        for (int i = 0; i < d.Disks.Count; i++)
                        {
                            DiskHealthInfo dk = d.Disks[i];
                            if (!string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal) && dk.HasTemperature && dk.TemperatureC > maxT)
                                maxT = dk.TemperatureC;
                        }
                    }
                    return maxT > -100 ? ((en ? "SSD " : "固态温 ") + FmtT(maxT, "0", f)) : (en ? "SSD —" : "固态温 —");
                },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    int maxT = -999;
                    if (d != null && d.Disks != null)
                    {
                        for (int i = 0; i < d.Disks.Count; i++)
                        {
                            DiskHealthInfo dk = d.Disks[i];
                            if (!string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal) && dk.HasTemperature && dk.TemperatureC > maxT)
                                maxT = dk.TemperatureC;
                        }
                    }
                    return maxT > -100 ? ("SSD " + FmtT(maxT, "0", f)) : "SSD —";
                });
            Add(list, "hdd_temp", "机械盘温度/休眠", "HDD Temp / Sleep", "SYS",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    if (d != null && d.Disks != null)
                    {
                        for (int i = 0; i < d.Disks.Count; i++)
                        {
                            DiskHealthInfo dk = d.Disks[i];
                            if (string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal))
                            {
                                if (dk.IsSleeping) return en ? "HDD Sleep" : "机械盘 休眠";
                                if (dk.HasTemperature) return (en ? "HDD " : "机械盘 ") + FmtT(dk.TemperatureC, "0", f);
                                return en ? "HDD Active" : "机械盘 在线";
                            }
                        }
                    }
                    return en ? "HDD —" : "机械盘 —";
                },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    if (d != null && d.Disks != null)
                    {
                        for (int i = 0; i < d.Disks.Count; i++)
                        {
                            DiskHealthInfo dk = d.Disks[i];
                            if (string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal))
                            {
                                if (dk.IsSleeping) return en ? "HDD Slp" : "HDD 休眠";
                                if (dk.HasTemperature) return "HDD " + FmtT(dk.TemperatureC, "0", f);
                            }
                        }
                    }
                    return "HDD —";
                });
            Add(list, "net_speed", "实时上下行网速", "Network Speed", "SYS",
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    if (p == null) return en ? "Net —" : "网速 —";
                    return "↓" + ShortRate(p.NetRxKBps) + " ↑" + ShortRate(p.NetTxKBps);
                },
                delegate(DashboardPayload d, TelemetryPoint p, bool en, bool f)
                {
                    if (p == null) return en ? "Net —" : "网速 —";
                    return "↓" + ShortRate(p.NetRxKBps);
                });

            return list.ToArray();
        }

        private static string ShortRate(double kbps)
        {
            if (kbps < 0.0) kbps = 0.0;
            if (kbps >= 1024.0)
            {
                double m = kbps / 1024.0;
                return (m >= 100.0 ? m.ToString("0") : m.ToString("0.0")) + "M";
            }
            return kbps.ToString("0") + "K";
        }

        private static void Add(
            List<TrayTooltipMetricDef> list,
            string key,
            string label,
            string labelEn,
            string cat,
            Func<DashboardPayload, TelemetryPoint, bool, bool, string> stdLine,
            Func<DashboardPayload, TelemetryPoint, bool, bool, string> cmpLine)
        {
            TrayTooltipMetricDef m = new TrayTooltipMetricDef();
            m.Key = key;
            m.Label = label;
            m.LabelEn = labelEn;
            m.Category = cat;
            m.StandardLine = stdLine;
            m.CompactLine = cmpLine;
            list.Add(m);
        }

        public static TrayTooltipMetricDef FindMetric(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < AllMetrics.Length; i++)
            {
                if (string.Equals(AllMetrics[i].Key, key, StringComparison.OrdinalIgnoreCase))
                    return AllMetrics[i];
            }
            return null;
        }

        public static List<string> NormalizeItems(List<string> raw, bool isCustomized)
        {
            if (!isCustomized && (raw == null || raw.Count == 0))
            {
                return AppConfig.CreateDefaultTrayTooltipItems();
            }
            List<string> res = new List<string>(MaxItems);
            if (raw != null)
            {
                for (int i = 0; i < raw.Count && res.Count < MaxItems; i++)
                {
                    TrayTooltipMetricDef def = FindMetric(raw[i]);
                    if (def != null && !res.Contains(def.Key))
                    {
                        res.Add(def.Key);
                    }
                }
            }
            return res;
        }

        public static bool TryToggleSelectionWithCap(List<string> current, string key, out string blockMessage)
        {
            blockMessage = "";
            if (current == null) return false;

            // Enforce valid deduplicated <= MaxItems invariant even if caller passed an unnormalized list
            List<string> clean = NormalizeItems(current, true);
            current.Clear();
            current.AddRange(clean);

            TrayTooltipMetricDef def = FindMetric(key);
            if (def == null) return false;

            if (current.Contains(def.Key))
            {
                current.Remove(def.Key);
                return true;
            }
            if (current.Count >= MaxItems)
            {
                blockMessage = "最多限选 4 项参数，请先取消勾选任意一项后再选择。";
                return false;
            }

            // Keep catalog order for neat, predictable multi-line display
            List<string> ordered = new List<string>(MaxItems);
            for (int i = 0; i < AllMetrics.Length && ordered.Count < MaxItems; i++)
            {
                string k = AllMetrics[i].Key;
                if (k == def.Key || current.Contains(k))
                    ordered.Add(k);
            }
            current.Clear();
            current.AddRange(ordered);
            return true;
        }

        public static string BuildTooltip(AppConfig cfg, DashboardPayload snap)
        {
            bool en = UiI18n.IsEn(cfg) || UiI18n.IsEn(snap);
            bool useF = false;
            string emptyFallback = en ? "RigKeeper · Active" : "RigKeeper 硬件管家 · 运行中";

            List<string> keys = NormalizeItems(
                cfg != null ? cfg.TrayTooltipItems : null,
                cfg != null && cfg.TrayTooltipCustomized);
            if (keys.Count == 0)
            {
                return emptyFallback;
            }

            TelemetryPoint pt = snap != null ? snap.Latest : null;
            List<string> stdLines = new List<string>(keys.Count);
            List<string> cmpLines = new List<string>(keys.Count);
            for (int i = 0; i < keys.Count && i < MaxItems; i++)
            {
                TrayTooltipMetricDef def = FindMetric(keys[i]);
                if (def == null) continue;
                stdLines.Add(def.StandardLine(snap, pt, en, useF));
                cmpLines.Add(def.CompactLine(snap, pt, en, useF));
            }
            if (stdLines.Count == 0) return emptyFallback;

            string stdCrLf = string.Join("\r\n", stdLines.ToArray());
            if (stdCrLf.Length <= NotifyIconMaxChars) return stdCrLf;

            string stdLf = string.Join("\n", stdLines.ToArray());
            if (stdLf.Length <= NotifyIconMaxChars) return stdLf;

            string cmpCrLf = string.Join("\r\n", cmpLines.ToArray());
            if (cmpCrLf.Length <= NotifyIconMaxChars) return cmpCrLf;

            string cmpLf = string.Join("\n", cmpLines.ToArray());
            if (cmpLf.Length <= NotifyIconMaxChars) return cmpLf;

            return cmpLf.Substring(0, NotifyIconMaxChars);
        }
    }

    internal sealed class OverlayHudForm : Form
    {
        private const int MaxHudPixelWidth = 3840;
        private const int MaxHudPixelHeight = 2160;
        private const string DragBannerText = "✥ DRAG TO MOVE · SNAP ENABLED · DBL-CLICK TO LOCK";

        public static readonly HudMetricDef[] AllMetrics = BuildMetricCatalog();
        private static readonly StringFormat SharedTypoFormat = CreateSharedTypoFormat();

        // Reusable UI-thread preview layer cache (eliminates per-second / slider-drag Bitmap churn; freed on Tab leave/hide)
        private static Bitmap _previewCacheBmp;
        private static string _previewCacheSig = "";

        private readonly Action _onCustomPositionDragged;
        private DashboardPayload _payload;
        private AppConfig _lastCfg;
        private string _preferredDeviceName = "";
        private float _lastDpiScale = 1.0f;

        private Font _fontEnBold;
        private Font _fontCnReg;
        private Font _fontSubCn;
        private Font _fontHint;
        private int _cachedFontPx = -1;

        // Anti-jitter width stabilization so TopCenter / TopRight / BottomRight never shake on 1s digit changes
        private int _stabilizedWidth;
        private string _stabilizedLayoutKey = "";

        // Persistent 32-bit Premultiplied-Alpha DIB surface, reusable staging Bitmap & pixel buffer (zero per-tick Bitmap/LOH churn!)
        private Bitmap _stagingBmp;
        private IntPtr _dibDc = IntPtr.Zero;
        private IntPtr _dibBmp = IntPtr.Zero;
        private IntPtr _dibOldBmp = IntPtr.Zero;
        private IntPtr _dibBits = IntPtr.Zero;
        private int _dibW;
        private int _dibH;
        private int[] _rowScratch; // Single-row buffer (<= 15 KiB even at 4K width — 100% LOH-free!)
        private string _lastRenderSignature = "";
        private Point _lastPushedPos = new Point(int.MinValue, int.MinValue);
        private byte _lastPushedMasterAlpha = 255;

        private bool _desiredClickThrough = true;
        private bool _appliedClickThrough = true;
        private bool _draggingWindow;
        private Point _dragStartMouseScreen;
        private Point _dragStartWinPos;

        private static StringFormat CreateSharedTypoFormat()
        {
            StringFormat sf = new StringFormat(StringFormat.GenericTypographic);
            sf.FormatFlags |= StringFormatFlags.NoWrap;
            return sf;
        }

        public OverlayHudForm(Screen preferredScreen, Action onCustomPositionDragged)
        {
            if (preferredScreen != null) _preferredDeviceName = preferredScreen.DeviceName ?? "";
            _onCustomPositionDragged = onCustomPositionDragged;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            AccessibleName = "RigKeeper 无框自定义桌面悬浮窗";

            SystemEvents.DisplaySettingsChanged += HandleDisplaySettingsChanged;
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeInterop.WS_EX_LAYERED
                            | NativeInterop.WS_EX_TOPMOST
                            | NativeInterop.WS_EX_TOOLWINDOW
                            | NativeInterop.WS_EX_NOACTIVATE
                            | NativeInterop.WS_EX_TRANSPARENT;
                cp.ClassStyle |= NativeInterop.CS_DBLCLKS;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _appliedClickThrough = !_desiredClickThrough;
            SyncClickThroughStyle(_desiredClickThrough);
        }

        private void HandleDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated || !Visible) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (!IsDisposed && Visible)
                    {
                        _lastRenderSignature = "";
                        _stabilizedWidth = 0;
                        NativeInterop.SetWindowPos(
                            Handle, NativeInterop.HWND_TOPMOST, 0, 0, 0, 0,
                            NativeInterop.SWP_NOMOVE | NativeInterop.SWP_NOSIZE | NativeInterop.SWP_NOACTIVATE);
                        UpdateHud(_lastCfg, _payload);
                    }
                });
            }
            catch { }
        }

        private static string FormatHudTemp(double tempC, string fmt, DashboardPayload d, bool withSpace)
        {
            return tempC.ToString(fmt) + (withSpace ? " °C" : "°C");
        }

        private static HudMetricDef[] BuildMetricCatalog()
        {
            List<HudMetricDef> list = new List<HudMetricDef>(28);

            // ==================== Category 1: GPU (13 items — Image 2 Clean Inline Style: GPU 92 % 58 °C 2685 MHz 173 W 1293 RPM) ====================
            AddDef(list, "gpu_util", "GPU 占用", "GPU Load", "GPU LOAD", "", "GPU", "GPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null ? (p.GpuUtilPct + " %") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null ? (p.GpuUtilPct + " %") : "—"; },
                null);

            AddDef(list, "gpu_temp", "核心温度", "GPU Core Temp", "GPU TEMP", "", "GPU", "GPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuTempC > 0) ? FormatHudTemp(p.GpuTempC, "0", d, true) : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuTempC > 0) ? FormatHudTemp(p.GpuTempC, "0", d, true) : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.GpuTempC >= 83.0; });

            AddDef(list, "gpu_hotspot", "热点温度", "GPU HotSpot", "GPU HOT", "", "GPU", "GPU", true,
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null || p.GpuHotSpotTempC <= 0 || p.GpuHotSpotState == HotSpotMeasurementState.Unavailable) return "—";
                    string pfx = p.GpuHotSpotState == HotSpotMeasurementState.Estimated ? "≈"
                               : (p.GpuHotSpotState == HotSpotMeasurementState.HeldShort ? "~" : "");
                    return pfx + FormatHudTemp(p.GpuHotSpotTempC, "0", d, true);
                },
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null || p.GpuHotSpotTempC <= 0 || p.GpuHotSpotState == HotSpotMeasurementState.Unavailable) return "—";
                    string pfx = p.GpuHotSpotState == HotSpotMeasurementState.Estimated ? "≈"
                               : (p.GpuHotSpotState == HotSpotMeasurementState.HeldShort ? "~" : "");
                    return pfx + FormatHudTemp(p.GpuHotSpotTempC, "0", d, true) + " (HOT)";
                },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.GpuHotSpotState == HotSpotMeasurementState.Measured && p.GpuHotSpotTempC >= 98.0; });

            AddDef(list, "gpu_mem_temp", "显存结温", "VRAM Temp", "VRAM TEMP", "", "GPU", "GPU", true,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuMemTempC > 0) ? FormatHudTemp(p.GpuMemTempC, "0", d, true) : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuMemTempC > 0) ? (FormatHudTemp(p.GpuMemTempC, "0", d, true) + " (VRAM)") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.GpuMemTempC >= 94.0; });

            AddDef(list, "gpu_clock", "核心频率", "GPU Clock", "GPU CLK", "", "GPU", "GPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuCoreClockMHz > 0) ? (p.GpuCoreClockMHz + " MHz") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuCoreClockMHz > 0) ? (p.GpuCoreClockMHz + " MHz") : "—"; },
                null);

            AddDef(list, "gpu_power", "GPU 功耗", "GPU Power", "GPU PWR", "", "GPU", "GPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null ? (p.GpuPowerW.ToString("0") + " W") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null ? (p.GpuPowerW.ToString("0") + " W") : "—"; },
                null);

            AddDef(list, "gpu_fan", "显卡风扇", "GPU Fan", "GPU FAN", "", "GPU", "GPU", false,
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null) return "—";
                    if (p.GpuFan1Valid) return p.GpuFan1Rpm == 0 ? "0 RPM" : (p.GpuFan1Rpm + " RPM");
                    return p.GpuFanPct + " %";
                },
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null) return "—";
                    if (p.GpuFan1Valid) return p.GpuFan1Rpm == 0 ? "0 RPM" : (p.GpuFan1Rpm + " RPM");
                    return p.GpuFanPct + " %";
                },
                null);

            AddDef(list, "gpu_vram", "显存已用", "VRAM Used", "VRAM", "", "GPU", "GPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuVramTotalMB > 0) ? ((p.GpuVramUsedMB / 1024.0).ToString("0.0") + " GB") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuVramTotalMB > 0) ? ((p.GpuVramUsedMB / 1024.0).ToString("0.0") + " GB") : "—"; },
                null);

            AddDef(list, "gpu_limit", "性能限制", "GPU Limit", "GPU LIM", "", "GPU", "GPU", true,
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null || !p.HasGpuThrottleMask) return "—";
                    return UiI18n.FormatGpuHudLimitToken(p);
                },
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null) return "—";
                    if (!p.HasGpuThrottleMask) return "";
                    return UiI18n.FormatGpuHudLimitToken(p);
                },
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null || !p.HasGpuThrottleMask) return false;
                    return (p.GpuThrottleMask & (NativeInterop.nvmlClocksThrottleReasonHwThermalSlowdown
                                               | NativeInterop.nvmlClocksThrottleReasonSwThermalSlowdown
                                               | NativeInterop.nvmlClocksThrottleReasonHwPowerBrakeSlowdown)) != 0UL;
                });

            AddDef(list, "gpu_16pin", "16Pin供电", "16-Pin Power", "16-PIN", "", "GPU", "GPU", true,
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null || !p.HasGpu16PinVolt || p.Gpu16PinVoltV <= 0) return "—";
                    if (p.HasGpu16PinPower && p.Gpu16PinPowerW > 0)
                        return string.Format("{0:0.00} V · {1:0} W", p.Gpu16PinVoltV, p.Gpu16PinPowerW);
                    return p.Gpu16PinVoltV.ToString("0.00") + " V";
                },
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null) return "—";
                    if (!p.HasGpu16PinVolt || p.Gpu16PinVoltV <= 0) return "";
                    return p.Gpu16PinVoltV.ToString("0.00") + " V (16P)";
                },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasGpu16PinVolt && p.Gpu16PinVoltV > 5.0 && p.Gpu16PinVoltV < 11.60; });

            AddDef(list, "gpu_vddc", "GPU 电压", "GPU VDDC", "GPU VDDC", "", "GPU", "GPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasGpuCoreVolt && p.GpuCoreVoltV > 0) ? (p.GpuCoreVoltV.ToString("0.000") + " V") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasGpuCoreVolt && p.GpuCoreVoltV > 0) ? (p.GpuCoreVoltV.ToString("0.000") + " V") : ""; },
                null);

            AddDef(list, "gpu_mem_clk", "显存频率", "VRAM Clock", "VRAM CLK", "", "GPU", "GPU", true,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuMemClockMHz > 0) ? (p.GpuMemClockMHz + " MHz") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.GpuMemClockMHz > 0) ? (p.GpuMemClockMHz + " MHz (VRAM)") : ""; },
                null);

            AddDef(list, "gpu_bus", "总线负载", "PCIe Bus", "PCIe BUS", "", "GPU", "GPU", false,
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null) return "—";
                    if (p.HasGpuBusLoad) return p.GpuBusLoadPct + " %";
                    if (p.GpuPcieGen > 0) return string.Format("Gen{0}x{1}", p.GpuPcieGen, p.GpuPcieWidth);
                    return "—";
                },
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (p == null) return "";
                    if (p.HasGpuBusLoad) return p.GpuBusLoadPct + " % (BUS)";
                    if (p.GpuPcieGen > 0) return string.Format("Gen{0}x{1}", p.GpuPcieGen, p.GpuPcieWidth);
                    return "";
                },
                null);

            // ==================== Category 2: CPU (6 items — Image 2 Clean Inline Style: CPU 36 % 64 °C 89 W) ====================
            AddDef(list, "cpu_util", "CPU 占用", "CPU Load", "CPU LOAD", "", "CPU", "CPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null ? (p.CpuTotalUtilityPct.ToString("0") + " %") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null ? (p.CpuTotalUtilityPct.ToString("0") + " %") : "—"; },
                null);

            AddDef(list, "cpu_temp", "CPU 温度", "CPU Temp", "CPU TEMP", "", "CPU", "CPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.CpuTempC > 0) ? FormatHudTemp(p.CpuTempC, "0", d, true) : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.CpuTempC > 0) ? FormatHudTemp(p.CpuTempC, "0", d, true) : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.CpuTempC >= 90.0; });

            AddDef(list, "cpu_ccd", "CCD 峰值", "CPU CCD Temp", "CPU CCD", "", "CPU", "CPU", true,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasCpuCcdTemp && p.CpuCcdMaxTempC > 0) ? FormatHudTemp(p.CpuCcdMaxTempC, "0", d, true) : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasCpuCcdTemp && p.CpuCcdMaxTempC > 0) ? (FormatHudTemp(p.CpuCcdMaxTempC, "0", d, true) + " (CCD)") : ""; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasCpuCcdTemp && p.CpuCcdMaxTempC >= 92.0; });

            AddDef(list, "cpu_clock", "CPU 频率", "CPU Clock", "CPU CLK", "", "CPU", "CPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasCpuClock) ? (p.CpuMaxClockMHz.ToString("0") + " MHz") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasCpuClock) ? (p.CpuMaxClockMHz.ToString("0") + " MHz") : "—"; },
                null);

            AddDef(list, "cpu_power", "CPU 功耗", "CPU Power", "CPU PWR", "", "CPU", "CPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasCpuPower) ? (p.CpuPkgPowerW.ToString("0") + " W") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasCpuPower) ? (p.CpuPkgPowerW.ToString("0") + " W") : "—"; },
                null);

            AddDef(list, "cpu_vcore", "CPU 电压", "CPU Vcore", "CPU VCORE", "", "CPU", "CPU", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.CpuCoreVoltV > 0) ? (p.CpuCoreVoltV.ToString("0.000") + " V") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.CpuCoreVoltV > 0) ? (p.CpuCoreVoltV.ToString("0.000") + " V") : ""; },
                null);

            // ==================== Category 3: COOL & RAILS (5 items) ====================
            AddDef(list, "aio_pump", "水泵转速", "AIO Pump", "AIO PUMP", "", "FAN", "COOL", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasAioPump) ? (p.AioPumpRpm + " RPM") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasAioPump) ? (p.AioPumpRpm + " RPM (PUMP)") : ""; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasAioPump && p.AioPumpRpm < 800; });

            AddDef(list, "cpu_fan", "冷排风扇", "CPU Fan", "CPU FAN", "", "FAN", "COOL", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasCpuFan) ? (p.CpuFanRpm + " RPM") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasCpuFan) ? (p.CpuFanRpm + " RPM") : ""; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasCpuFan && p.CpuFanRpm == 0 && p.CpuTempC >= 78.0; });

            AddDef(list, "sys_fan", "机箱风扇", "Case Fan", "SYS FAN", "", "FAN", "COOL", true,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.ActiveSysFanCount > 0 && p.SysFanMaxRpm > 0) ? (p.SysFanMaxRpm + " RPM") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.ActiveSysFanCount > 0 && p.SysFanMaxRpm > 0) ? (p.SysFanMaxRpm + " RPM (SYS)") : ""; },
                null);

            AddDef(list, "vrm_temp", "供电 VRM", "VRM Temp", "VRM TEMP", "", "SYS", "COOL", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasMoboMosTemp && p.MoboMosTempC > 0) ? FormatHudTemp(p.MoboMosTempC, "0", d, true) : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasMoboMosTemp && p.MoboMosTempC > 0) ? (FormatHudTemp(p.MoboMosTempC, "0", d, true) + " (VRM)") : ""; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasMoboMosTemp && p.MoboMosTempC >= 90.0; });

            AddDef(list, "mobo_12v", "主板 +12V", "+12V Rail", "+12V RAIL", "", "SYS", "COOL", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasMobo12V) ? (p.Mobo12V.ToString("0.00") + " V") : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.HasMobo12V) ? (p.Mobo12V.ToString("0.00") + " V (+12V)") : ""; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasMobo12V && (p.Mobo12V < 11.40 || p.Mobo12V > 12.60); });

            // ==================== Category 4: RAM / SSD / NET / TIME (4 items) ====================
            AddDef(list, "ram_used", "内存占用", "RAM Used", "RAM", "", "RAM", "SYS", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.RamTotalGB > 0) ? string.Format("{0:0.0} GB ({1:0}%)", p.RamUsedGB, p.RamUsedPct) : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return (p != null && p.RamTotalGB > 0) ? string.Format("{0:0.0} GB ({1:0}%)", p.RamUsedGB, p.RamUsedPct) : "—"; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.RamUsedPct >= 92.0; });

            AddDef(list, "ssd_temp", "固态定检温", "NVMe Temp", "NVME", "", "SSD", "SYS", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return FormatDualNvmeTemp(d, true); },
                delegate(DashboardPayload d, TelemetryPoint p) { return FormatDualNvmeTemp(d, true); },
                null);

            AddDef(list, "net_speed", "实时网速", "Net Speed", "NET I/O", "", "NET", "SYS", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return FormatNetSpeedFull(p); },
                delegate(DashboardPayload d, TelemetryPoint p) { return FormatNetSpeedCompact(p); },
                null);

            AddDef(list, "sys_clock", "系统时间", "System Time", "TIME", "", "TIME", "SYS", false,
                delegate(DashboardPayload d, TelemetryPoint p) { return DateTime.Now.ToString("HH:mm"); },
                delegate(DashboardPayload d, TelemetryPoint p) { return DateTime.Now.ToString("HH:mm"); },
                null);

            return list.ToArray();
        }

        private static string FormatNetSpeedFull(TelemetryPoint p)
        {
            if (p == null) return "—";
            return "↓" + FormatRateUnit(p.NetRxKBps, true) + " ↑" + FormatRateUnit(p.NetTxKBps, true);
        }

        private static string FormatNetSpeedCompact(TelemetryPoint p)
        {
            if (p == null) return "—";
            if (p.NetTxKBps >= 512.0)
            {
                return "↓" + FormatRateUnit(p.NetRxKBps, true) + " ↑" + FormatRateUnit(p.NetTxKBps, true);
            }
            return "↓" + FormatRateUnit(p.NetRxKBps, true);
        }

        private static string FormatRateUnit(double kbps, bool withPerSec)
        {
            if (kbps < 0.0) kbps = 0.0;
            if (kbps >= 1024.0)
            {
                double mbps = kbps / 1024.0;
                return (mbps >= 100.0 ? mbps.ToString("0") : mbps.ToString("0.0")) + (withPerSec ? " MB/s" : "M");
            }
            return kbps.ToString("0") + (withPerSec ? " KB/s" : "K");
        }

        private static string FormatDualNvmeTemp(DashboardPayload d, bool verbose)
        {
            if (d == null || d.Disks == null) return "—";
            const string unit = "°C";
            List<int> ssdTemps = new List<int>();
            for (int i = 0; i < d.Disks.Count; i++)
            {
                DiskHealthInfo dk = d.Disks[i];
                if (string.Equals(dk.DiskKind, "NVMe", StringComparison.Ordinal) && dk.HasTemperature)
                {
                    ssdTemps.Add(dk.TemperatureC);
                    if (ssdTemps.Count >= 2) break;
                }
            }
            if (ssdTemps.Count >= 2)
                return verbose ? string.Format("{0}/{1} {2}", ssdTemps[0], ssdTemps[1], unit) : string.Format("{0}/{1}{2}", ssdTemps[0], ssdTemps[1], unit);
            if (ssdTemps.Count == 1)
                return verbose ? string.Format("{0} {1}", ssdTemps[0], unit) : string.Format("{0}{1}", ssdTemps[0], unit);
            return "—";
        }

        private static void AddDef(
            List<HudMetricDef> list, string key, string labelZh, string labelEn, string hudLabel, string shortTag, string group, string studioCategory, bool secAccent,
            Func<DashboardPayload, TelemetryPoint, string> valFmt,
            Func<DashboardPayload, TelemetryPoint, string> compactValFmt,
            Func<DashboardPayload, TelemetryPoint, bool> warnChk)
        {
            HudMetricDef m = new HudMetricDef();
            m.Key = key;
            m.Label = labelZh;
            m.LabelEn = labelEn;
            m.HudLabel = hudLabel;
            m.ShortTag = shortTag;
            m.Group = group;
            m.StudioCategory = studioCategory;
            m.IsSecondaryAccent = secAccent;
            m.ValueFormatter = valFmt;
            m.CompactValueFormatter = compactValFmt;
            m.WarnCheck = warnChk;
            list.Add(m);
        }

        public static HudMetricDef FindMetric(string key)
        {
            for (int i = 0; i < AllMetrics.Length; i++)
                if (AllMetrics[i].Key == key) return AllMetrics[i];
            return null;
        }

        public static byte ResolveMasterAlphaByte(AppConfig cfg)
        {
            int pct = (cfg != null && cfg.HudMasterOpacityPct >= 40 && cfg.HudMasterOpacityPct <= 100)
                ? cfg.HudMasterOpacityPct
                : 100;
            int b = (int)Math.Round(pct * 2.55);
            if (b < 96) b = 96;
            if (b > 255) b = 255;
            return (byte)b;
        }

        public static void ResolveThemeColors(string themeName, out Color tagColor, out Color valColor, out Color secColor)
        {
            if (string.Equals(themeName, "RtssAmber", StringComparison.OrdinalIgnoreCase))
            {
                tagColor = Color.FromArgb(0xFF, 0xBE, 0x55);
                valColor = Color.FromArgb(0xFF, 0xF7, 0xE8);
                secColor = Color.FromArgb(0xEA, 0xCA, 0x92);
                return;
            }
            if (string.Equals(themeName, "CyberCyan", StringComparison.OrdinalIgnoreCase))
            {
                tagColor = Color.FromArgb(0x4C, 0xC9, 0xFF);
                valColor = Color.FromArgb(0xF4, 0xFA, 0xFF);
                secColor = Color.FromArgb(0xA6, 0xCE, 0xEC);
                return;
            }
            if (string.Equals(themeName, "PureSilver", StringComparison.OrdinalIgnoreCase))
            {
                // Exact Image 2 palette: Cool silver-gray Regular category tags + Crisp pure-white Bold values
                tagColor = Color.FromArgb(0xC2, 0xC9, 0xD4);
                valColor = Color.FromArgb(0xFF, 0xFF, 0xFF);
                secColor = Color.FromArgb(0xB8, 0xC0, 0xCC);
                return;
            }
            if (string.Equals(themeName, "MatrixGreen", StringComparison.OrdinalIgnoreCase))
            {
                tagColor = Color.FromArgb(0x6E, 0xE7, 0x87);
                valColor = Color.FromArgb(0xEC, 0xFF, 0xF0);
                secColor = Color.FromArgb(0xAD, 0xDF, 0xB8);
                return;
            }
            // MysticTeal
            tagColor = Color.FromArgb(0x5C, 0xE8, 0xD2);
            valColor = Color.FromArgb(0xF8, 0xFA, 0xFF);
            secColor = Color.FromArgb(0xBD, 0xCE, 0xEA);
        }

        private static Font CreateHudBoldFont(float pxSize)
        {
            float px = Math.Max(10f, (float)Math.Round(pxSize));
            return UiTheme.CreateEnglishDisplayFont(px, true);
        }

        private static Font CreateHudRegularFont(float pxSize)
        {
            float px = Math.Max(10f, (float)Math.Round(pxSize));
            return UiTheme.CreateEnglishTextFont(px, false);
        }

        private static Font CreateHudSemiboldFont(float pxSize)
        {
            float px = Math.Max(9.5f, (float)Math.Round(pxSize));
            return UiTheme.CreateEnglishTextFont(px, true);
        }

        private static void CreateHudFontSet(int scaledFontPx, out Font fVal, out Font fBadge, out Font fSub, out Font fHint)
        {
            int clamped = Math.Max(10, Math.Min(56, scaledFontPx));
            // Image 2 Typography: Regular category tag ("GPU", "CPU") at SAME cap-height as Bold white values ("92 % 58 °C 2685 MHz")
            fVal = CreateHudBoldFont(clamped);
            fBadge = CreateHudRegularFont(clamped);
            fSub = CreateHudRegularFont(Math.Max(10f, clamped * 0.92f));
            fHint = CreateHudSemiboldFont(Math.Max(9.5f, clamped * 0.76f));
        }

        private void EnsureFonts(int scaledFontPx)
        {
            int clamped = Math.Max(10, Math.Min(56, scaledFontPx));
            if (_fontEnBold != null && _cachedFontPx == clamped) return;

            DisposeFonts();
            _cachedFontPx = clamped;
            CreateHudFontSet(clamped, out _fontEnBold, out _fontCnReg, out _fontSubCn, out _fontHint);
        }

        private void DisposeFonts()
        {
            if (_fontEnBold != null) { _fontEnBold.Dispose(); _fontEnBold = null; }
            if (_fontCnReg != null) { _fontCnReg.Dispose(); _fontCnReg = null; }
            if (_fontSubCn != null) { _fontSubCn.Dispose(); _fontSubCn = null; }
            if (_fontHint != null) { _fontHint.Dispose(); _fontHint = null; }
            _cachedFontPx = -1;
        }

        public static void ReleasePreviewCache()
        {
            if (_previewCacheBmp != null)
            {
                _previewCacheBmp.Dispose();
                _previewCacheBmp = null;
            }
            _previewCacheSig = "";
        }

        private Bitmap EnsureStagingBitmap(int w, int h)
        {
            if (_stagingBmp != null && _stagingBmp.Width == w && _stagingBmp.Height == h)
            {
                return _stagingBmp;
            }
            if (_stagingBmp != null)
            {
                _stagingBmp.Dispose();
                _stagingBmp = null;
            }
            _stagingBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            return _stagingBmp;
        }

        private void ReleaseStagingBitmap()
        {
            if (_stagingBmp != null)
            {
                _stagingBmp.Dispose();
                _stagingBmp = null;
            }
        }

        private void ReleaseDibResources()
        {
            _lastPushedPos = new Point(int.MinValue, int.MinValue);
            _lastPushedMasterAlpha = 255;

            if (_dibDc != IntPtr.Zero && _dibOldBmp != IntPtr.Zero)
            {
                NativeInterop.SelectObject(_dibDc, _dibOldBmp);
                _dibOldBmp = IntPtr.Zero;
            }
            if (_dibBmp != IntPtr.Zero)
            {
                NativeInterop.DeleteObject(_dibBmp);
                _dibBmp = IntPtr.Zero;
            }
            if (_dibDc != IntPtr.Zero)
            {
                NativeInterop.DeleteDC(_dibDc);
                _dibDc = IntPtr.Zero;
            }
            _dibBits = IntPtr.Zero;
            _dibW = 0;
            _dibH = 0;
        }

        private bool EnsurePremultipliedDib(int w, int h)
        {
            if (_dibDc != IntPtr.Zero && _dibBmp != IntPtr.Zero && _dibBits != IntPtr.Zero && _dibW == w && _dibH == h)
            {
                return true;
            }

            ReleaseDibResources();

            IntPtr screenDc = NativeInterop.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;
            try
            {
                IntPtr memDc = NativeInterop.CreateCompatibleDC(screenDc);
                if (memDc == IntPtr.Zero) return false;

                NativeInterop.BITMAPINFO bmi = new NativeInterop.BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(NativeInterop.BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = w;
                bmi.bmiHeader.biHeight = -h; // Top-down 32-bit BGRA DIB
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = NativeInterop.DIB_RGB_COLORS;

                IntPtr bits;
                IntPtr hDib = NativeInterop.CreateDIBSection(memDc, ref bmi, NativeInterop.DIB_RGB_COLORS, out bits, IntPtr.Zero, 0);
                if (hDib == IntPtr.Zero || bits == IntPtr.Zero)
                {
                    if (hDib != IntPtr.Zero) NativeInterop.DeleteObject(hDib);
                    NativeInterop.DeleteDC(memDc);
                    return false;
                }

                IntPtr prevObj = NativeInterop.SelectObject(memDc, hDib);
                if (prevObj == IntPtr.Zero)
                {
                    NativeInterop.DeleteObject(hDib);
                    NativeInterop.DeleteDC(memDc);
                    return false;
                }

                _dibDc = memDc;
                _dibBmp = hDib;
                _dibOldBmp = prevObj;
                _dibBits = bits;
                _dibW = w;
                _dibH = h;
                return true;
            }
            finally
            {
                NativeInterop.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        public void SetPreferredScreen(Screen screen)
        {
            if (screen != null && !string.IsNullOrEmpty(screen.DeviceName))
            {
                _preferredDeviceName = screen.DeviceName;
            }
        }

        private void SyncClickThroughStyle(bool clickThrough)
        {
            _desiredClickThrough = clickThrough;
            if (!IsHandleCreated) return;
            if (_appliedClickThrough == clickThrough) return;

            long ex = NativeInterop.GetWindowLongPtr(Handle, NativeInterop.GWL_EXSTYLE).ToInt64();
            long targetEx = clickThrough
                ? (ex | NativeInterop.WS_EX_TRANSPARENT)
                : (ex & ~((long)NativeInterop.WS_EX_TRANSPARENT));

            NativeInterop.SetLastError(0u);
            IntPtr prev = NativeInterop.SetWindowLongPtr(Handle, NativeInterop.GWL_EXSTYLE, new IntPtr(targetEx));
            int err = Marshal.GetLastWin32Error();
            if (prev != IntPtr.Zero || err == 0)
            {
                _appliedClickThrough = clickThrough;
                Cursor = clickThrough ? Cursors.Default : Cursors.SizeAll;
            }
        }

        public void ApplyLayoutAndOpacityOnly(AppConfig cfg)
        {
            _lastRenderSignature = "";
            UpdateHud(cfg, _payload);
        }

        private int StabilizeHudWidth(int rawW, int maxAllowedW, string layout, int scaledPx, bool clickThrough, List<HudMetricDef> defs)
        {
            StringBuilder sb = new StringBuilder(96);
            sb.Append(layout).Append('|').Append(scaledPx).Append('|').Append(clickThrough ? '1' : '0');
            for (int i = 0; i < defs.Count; i++)
            {
                sb.Append('|').Append(defs[i].Key);
            }
            string key = sb.ToString();
            if (key != _stabilizedLayoutKey)
            {
                _stabilizedLayoutKey = key;
                _stabilizedWidth = 0;
            }

            int padded = ((rawW + 6 + 11) / 12) * 12;
            int clamped = Math.Max(80, Math.Min(maxAllowedW, padded));

            if (_stabilizedWidth <= 0 || clamped > _stabilizedWidth || clamped < _stabilizedWidth - 28)
            {
                _stabilizedWidth = clamped;
            }
            else if (_stabilizedWidth > maxAllowedW)
            {
                _stabilizedWidth = maxAllowedW;
            }
            return _stabilizedWidth;
        }

        public void UpdateHud(AppConfig cfg, DashboardPayload payload)
        {
            _lastCfg = cfg;
            _payload = payload;
            if (!IsHandleCreated) CreateHandle();

            List<HudMetricDef> defs = GetEnabledDefs(cfg);
            bool clickThrough = (cfg == null) || cfg.HudLockedClickThrough;
            SyncClickThroughStyle(clickThrough);

            // If user explicitly unchecked all items while locked, pause drawing cleanly
            if (defs.Count == 0 && clickThrough)
            {
                if (Visible) Hide();
                ReleaseStagingBitmap();
                ReleaseDibResources();
                _rowScratch = null;
                return;
            }

            Screen targetScr = ResolveTargetScreen(cfg, _preferredDeviceName);
            float dpiScale = 1.0f;
            try
            {
                uint winDpi = NativeInterop.GetDpiForWindow(Handle);
                if (winDpi >= 72 && winDpi <= 480) dpiScale = Math.Max(1.0f, winDpi / 96.0f);
                else
                {
                    using (Graphics gScreen = CreateGraphics())
                    {
                        dpiScale = Math.Max(1.0f, gScreen.DpiX / 96.0f);
                    }
                }
            }
            catch
            {
                dpiScale = 1.0f;
            }
            _lastDpiScale = dpiScale;

            int basePx = (cfg != null && cfg.HudFontSizePx >= 11 && cfg.HudFontSizePx <= 30) ? cfg.HudFontSizePx : 15;
            int scaledPx = (int)Math.Round(basePx * dpiScale);
            EnsureFonts(scaledPx);

            string layout = (cfg != null && !string.IsNullOrEmpty(cfg.HudLayout)) ? cfg.HudLayout : "Grouped";
            int maxAllowedW = Math.Min(MaxHudPixelWidth, Math.Max(200, targetScr.WorkingArea.Width - 16));
            int maxAllowedH = Math.Min(MaxHudPixelHeight, Math.Max(180, targetScr.WorkingArea.Height - 20));
            Size contentSize = MeasureHudSurfaceSize(cfg, payload, _fontEnBold, _fontCnReg, _fontSubCn, _fontHint, !clickThrough, maxAllowedW, maxAllowedH);
            int w = StabilizeHudWidth(contentSize.Width, maxAllowedW, layout, scaledPx, clickThrough, defs);
            int h = Math.Max(28, Math.Min(maxAllowedH, contentSize.Height));

            Point pos = ComputeTargetScreenPosition(targetScr, cfg, w, h, dpiScale);
            if (!_draggingWindow)
            {
                if (Left != pos.X || Top != pos.Y || Width != w || Height != h)
                {
                    SetBounds(pos.X, pos.Y, w, h);
                }
            }

            byte masterAlpha = ResolveMasterAlphaByte(cfg);
            string curSig = BuildRenderSignature(cfg, payload, defs, w, h, !clickThrough);
            if (curSig == _lastRenderSignature && _dibBits != IntPtr.Zero && _dibDc != IntPtr.Zero && _dibW == w && _dibH == h)
            {
                if (Left != _lastPushedPos.X || Top != _lastPushedPos.Y || masterAlpha != _lastPushedMasterAlpha)
                {
                    if (BlitExistingDibSurface(w, h, Left, Top, masterAlpha))
                    {
                        _lastPushedPos = new Point(Left, Top);
                        _lastPushedMasterAlpha = masterAlpha;
                    }
                }
                return;
            }

            Bitmap gdiBmp = EnsureStagingBitmap(w, h);
            using (Graphics g = Graphics.FromImage(gdiBmp))
            {
                RenderCustomOsdToBitmap(
                    g, new Rectangle(0, 0, w, h),
                    cfg, payload,
                    _fontEnBold, _fontCnReg, _fontSubCn, _fontHint,
                    !clickThrough, true);
            }

            bool pushedOk = PushPremultipliedDibSurface(gdiBmp, Left, Top, masterAlpha);
            if (pushedOk)
            {
                _lastRenderSignature = curSig;
                _lastPushedPos = new Point(Left, Top);
                _lastPushedMasterAlpha = masterAlpha;
            }
        }

        private static string BuildRenderSignature(
            AppConfig cfg,
            DashboardPayload data,
            List<HudMetricDef> defs,
            int w,
            int h,
            bool unlocked)
        {
            TelemetryPoint pt = data != null ? data.Latest : null;
            StringBuilder sb = new StringBuilder(224);
            sb.Append(w).Append('x').Append(h).Append('|').Append(unlocked ? '1' : '0');
            if (cfg != null)
            {
                sb.Append('|').Append(cfg.HudLayout).Append('|').Append(cfg.HudColorTheme)
                  .Append('|').Append(cfg.HudFontSizePx).Append('|').Append(cfg.HudBgAlphaPct);
            }
            for (int i = 0; i < defs.Count; i++)
            {
                bool isWarn = defs[i].WarnCheck != null && defs[i].WarnCheck(data, pt);
                sb.Append('|').Append(defs[i].Key).Append('=').Append(defs[i].ValueFormatter(data, pt)).Append(isWarn ? '!' : '.');
            }
            return sb.ToString();
        }

        private bool BlitExistingDibSurface(int w, int h, int screenX, int screenY, byte masterAlpha)
        {
            if (!IsHandleCreated || IsDisposed || _dibDc == IntPtr.Zero) return false;
            IntPtr screenDc = NativeInterop.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;
            try
            {
                NativeInterop.SIZE sz = new NativeInterop.SIZE(w, h);
                NativeInterop.POINT ptSrc = new NativeInterop.POINT(0, 0);
                NativeInterop.POINT ptDst = new NativeInterop.POINT(screenX, screenY);
                NativeInterop.BLENDFUNCTION blend = new NativeInterop.BLENDFUNCTION();
                blend.BlendOp = NativeInterop.AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = masterAlpha;
                blend.AlphaFormat = NativeInterop.AC_SRC_ALPHA;
                return NativeInterop.UpdateLayeredWindow(Handle, screenDc, ref ptDst, ref sz, _dibDc, ref ptSrc, 0, ref blend, NativeInterop.ULW_ALPHA);
            }
            finally
            {
                NativeInterop.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private bool PushPremultipliedDibSurface(Bitmap srcArgb, int screenX, int screenY, byte masterAlpha)
        {
            if (!IsHandleCreated || IsDisposed) return false;
            int w = srcArgb.Width;
            int h = srcArgb.Height;
            if (!EnsurePremultipliedDib(w, h)) return false;

            // Copy & explicitly premultiply RGB channels row-by-row using <=15 KiB L1-cache _rowScratch (100% ZERO LOH allocation even at 4K!)
            BitmapData bd = srcArgb.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                if (_rowScratch == null || _rowScratch.Length < w)
                {
                    _rowScratch = new int[Math.Max(256, w)];
                }
                int[] line = _rowScratch;
                long srcBase = bd.Scan0.ToInt64();
                long dstBase = _dibBits.ToInt64();
                long dstStride = (long)w * 4L;

                for (int row = 0; row < h; row++)
                {
                    IntPtr srcRowPtr = new IntPtr(srcBase + (long)row * bd.Stride);
                    Marshal.Copy(srcRowPtr, line, 0, w);
                    for (int x = 0; x < w; x++)
                    {
                        uint px = unchecked((uint)line[x]);
                        uint a = (px >> 24) & 0xFFu;
                        if (a == 0u)
                        {
                            line[x] = 0;
                        }
                        else if (a < 255u)
                        {
                            uint r = (((px >> 16) & 0xFFu) * a + 127u) / 255u;
                            uint g = (((px >> 8) & 0xFFu) * a + 127u) / 255u;
                            uint b = ((px & 0xFFu) * a + 127u) / 255u;
                            line[x] = unchecked((int)((a << 24) | (r << 16) | (g << 8) | b));
                        }
                    }
                    IntPtr dstRowPtr = new IntPtr(dstBase + (long)row * dstStride);
                    Marshal.Copy(line, 0, dstRowPtr, w);
                }
            }
            finally
            {
                srcArgb.UnlockBits(bd);
            }

            return BlitExistingDibSurface(w, h, screenX, screenY, masterAlpha);
        }

        public static Screen ResolveTargetScreenPublic(AppConfig cfg, string preferredDeviceName)
        {
            return ResolveTargetScreen(cfg, preferredDeviceName);
        }

        private static Screen ResolveTargetScreen(AppConfig cfg, string preferredDeviceName)
        {
            Screen[] all = Screen.AllScreens;
            string dev = (cfg != null && !string.IsNullOrEmpty(cfg.HudMonitorDevice)) ? cfg.HudMonitorDevice : preferredDeviceName;
            if (!string.IsNullOrEmpty(dev))
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (string.Equals(all[i].DeviceName, dev, StringComparison.OrdinalIgnoreCase))
                        return all[i];
                }
            }
            return Screen.PrimaryScreen;
        }

        private static Point ComputeTargetScreenPosition(Screen scr, AppConfig cfg, int w, int h, float dpiScale)
        {
            Rectangle wa = scr.WorkingArea;
            int margin = (int)Math.Round(14 * dpiScale);

            string anchor = (cfg != null && !string.IsNullOrEmpty(cfg.HudCorner)) ? cfg.HudCorner : "TopLeft";
            if (string.Equals(anchor, "Custom", StringComparison.OrdinalIgnoreCase) && cfg != null && cfg.HudHasCustomPos)
            {
                return ClampToAnyScreen(new Point(cfg.HudCustomX, cfg.HudCustomY), w, h, scr);
            }

            int x = wa.Left + margin;
            int y = wa.Top + margin;

            if (string.Equals(anchor, "TopCenter", StringComparison.OrdinalIgnoreCase))
            {
                x = wa.Left + (wa.Width - w) / 2;
                y = wa.Top + margin / 2;
            }
            else if (string.Equals(anchor, "TopRight", StringComparison.OrdinalIgnoreCase))
            {
                x = wa.Right - w - margin;
                y = wa.Top + margin;
            }
            else if (string.Equals(anchor, "BottomLeft", StringComparison.OrdinalIgnoreCase))
            {
                x = wa.Left + margin;
                y = wa.Bottom - h - margin;
            }
            else if (string.Equals(anchor, "BottomCenter", StringComparison.OrdinalIgnoreCase))
            {
                x = wa.Left + (wa.Width - w) / 2;
                y = wa.Bottom - h - margin / 2;
            }
            else if (string.Equals(anchor, "BottomRight", StringComparison.OrdinalIgnoreCase))
            {
                x = wa.Right - w - margin;
                y = wa.Bottom - h - margin;
            }

            return new Point(x, y);
        }

        private static Point ClampToAnyScreen(Point pt, int w, int h, Screen fallbackScreen)
        {
            Screen[] all = Screen.AllScreens;
            for (int i = 0; i < all.Length; i++)
            {
                Rectangle b = all[i].Bounds;
                if (pt.X + w > b.Left + 24 && pt.X < b.Right - 24 && pt.Y + h > b.Top + 16 && pt.Y < b.Bottom - 16)
                {
                    return pt;
                }
            }
            Rectangle pwa = (fallbackScreen ?? Screen.PrimaryScreen).WorkingArea;
            int cx = Math.Max(pwa.Left, Math.Min(pwa.Right - w, pt.X));
            int cy = Math.Max(pwa.Top, Math.Min(pwa.Bottom - h, pt.Y));
            return new Point(cx, cy);
        }

        // ==================== Drag-to-Move + Magnetic Snap + Quick Lock ====================
        private void LockDirectlyFromDesktopGesture()
        {
            _draggingWindow = false;
            Capture = false;

            AppConfig cfg = _lastCfg ?? (_payload != null ? _payload.Config : null);
            if (cfg != null)
            {
                cfg.HudLockedClickThrough = true;
            }
            SyncClickThroughStyle(true);
            _lastRenderSignature = "";
            UpdateHud(cfg, _payload);
            if (_onCustomPositionDragged != null) _onCustomPositionDragged();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (_appliedClickThrough) return;

            if (e.Button == MouseButtons.Right)
            {
                LockDirectlyFromDesktopGesture();
                return;
            }

            if (e.Button == MouseButtons.Left && e.Clicks == 1)
            {
                _draggingWindow = true;
                _dragStartMouseScreen = Control.MousePosition;
                _dragStartWinPos = Location;
                Capture = true;
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (!_appliedClickThrough && e.Button == MouseButtons.Left)
            {
                LockDirectlyFromDesktopGesture();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_draggingWindow)
            {
                Point cur = Control.MousePosition;
                int nx = _dragStartWinPos.X + (cur.X - _dragStartMouseScreen.X);
                int ny = _dragStartWinPos.Y + (cur.Y - _dragStartMouseScreen.Y);

                // Magnetic edge & center snapping (within ±16 px) for effortless alignment
                Screen curScr = Screen.FromPoint(cur);
                if (curScr != null)
                {
                    Rectangle wa = curScr.WorkingArea;
                    int margin = (int)Math.Round(14 * _lastDpiScale);
                    int snapDist = (int)Math.Round(16 * _lastDpiScale);

                    int leftEdge = wa.Left + margin;
                    int centerX = wa.Left + (wa.Width - Width) / 2;
                    int rightEdge = wa.Right - Width - margin;

                    if (Math.Abs(nx - centerX) <= snapDist) nx = centerX;
                    else if (Math.Abs(nx - leftEdge) <= snapDist) nx = leftEdge;
                    else if (Math.Abs(nx - rightEdge) <= snapDist) nx = rightEdge;

                    int topEdge = (nx == centerX) ? (wa.Top + margin / 2) : (wa.Top + margin);
                    int bottomEdge = (nx == centerX) ? (wa.Bottom - Height - margin / 2) : (wa.Bottom - Height - margin);

                    if (Math.Abs(ny - topEdge) <= snapDist) ny = topEdge;
                    else if (Math.Abs(ny - bottomEdge) <= snapDist) ny = bottomEdge;
                }

                Location = new Point(nx, ny);
                byte masterAlpha = ResolveMasterAlphaByte(_lastCfg);
                if (_dibBits != IntPtr.Zero && _dibDc != IntPtr.Zero)
                {
                    if (BlitExistingDibSurface(_dibW, _dibH, nx, ny, masterAlpha))
                    {
                        _lastPushedPos = new Point(nx, ny);
                        _lastPushedMasterAlpha = masterAlpha;
                    }
                }
            }
        }

        private void CommitDragPosition()
        {
            if (!_draggingWindow) return;
            _draggingWindow = false;
            Capture = false;

            AppConfig cfg = _lastCfg ?? (_payload != null ? _payload.Config : null);
            if (cfg != null)
            {
                Screen landed = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2));
                cfg.HudCorner = "Custom";
                cfg.HudHasCustomPos = true;
                cfg.HudMonitorDevice = landed != null ? landed.DeviceName : "";
                cfg.HudCustomX = Left;
                cfg.HudCustomY = Top;
            }
            if (_onCustomPositionDragged != null) _onCustomPositionDragged();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_draggingWindow) CommitDragPosition();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_draggingWindow && !Capture) CommitDragPosition();
        }

        // ==================== Dynamic Measurement & Rendering Engine ====================
        private static List<HudMetricDef> GetEnabledDefs(AppConfig cfg)
        {
            List<HudMetricDef> active = new List<HudMetricDef>();
            if (cfg == null || cfg.HudItems == null)
            {
                List<string> defaults = AppConfig.CreateDefaultHudItems();
                for (int i = 0; i < defaults.Count; i++)
                {
                    HudMetricDef d = FindMetric(defaults[i]);
                    if (d != null) active.Add(d);
                }
                return active;
            }

            for (int i = 0; i < cfg.HudItems.Count; i++)
            {
                HudMetricDef def = FindMetric(cfg.HudItems[i]);
                if (def != null) active.Add(def);
            }
            return active;
        }

        private sealed class CompactPairItem
        {
            public string ShortTag;
            public string ValText;
            public bool IsWarn;
            public bool IsSec;
        }

        private sealed class GroupedLine
        {
            public string GroupTag;
            public readonly List<CompactPairItem> Items = new List<CompactPairItem>();
        }

        private static readonly string[] HudGroupOrder = new string[] { "GPU", "CPU", "FAN", "RAM", "SSD", "NET", "SYS", "TIME" };

        private static List<GroupedLine> BuildGroupedLines(List<HudMetricDef> defs, DashboardPayload data, TelemetryPoint pt, bool singleRowPerGroup)
        {
            List<GroupedLine> lines = new List<GroupedLine>();
            for (int g = 0; g < HudGroupOrder.Length; g++)
            {
                string grp = HudGroupOrder[g];
                List<CompactPairItem> groupItems = new List<CompactPairItem>();
                for (int i = 0; i < defs.Count; i++)
                {
                    if (defs[i].Group != grp) continue;
                    string val = defs[i].CompactValueFormatter(data, pt);
                    if (string.IsNullOrEmpty(val)) continue;

                    CompactPairItem item = new CompactPairItem();
                    item.ShortTag = defs[i].ShortTag;
                    item.ValText = val;
                    item.IsWarn = defs[i].WarnCheck != null && defs[i].WarnCheck(data, pt);
                    item.IsSec = defs[i].IsSecondaryAccent;
                    groupItems.Add(item);
                }

                if (groupItems.Count == 0) continue;

                if (singleRowPerGroup || groupItems.Count <= 6)
                {
                    GroupedLine gl = new GroupedLine();
                    gl.GroupTag = grp;
                    for (int k = 0; k < groupItems.Count; k++) gl.Items.Add(groupItems[k]);
                    lines.Add(gl);
                }
                else
                {
                    int rowCount = (groupItems.Count + 5) / 6;
                    int perRow = (groupItems.Count + rowCount - 1) / rowCount;
                    int idx = 0;
                    for (int r = 0; r < rowCount && idx < groupItems.Count; r++)
                    {
                        GroupedLine gl = new GroupedLine();
                        gl.GroupTag = (r == 0) ? grp : "";
                        for (int c = 0; c < perRow && idx < groupItems.Count; c++, idx++)
                        {
                            gl.Items.Add(groupItems[idx]);
                        }
                        lines.Add(gl);
                    }
                }
            }
            return lines;
        }

        private static float MeasureInlineGroupTagAdvance(Graphics g, string grp, Font fVal, Font fLbl)
        {
            if (string.IsNullOrEmpty(grp)) return 0f;
            return MeasureWidth(g, grp, fLbl) + Math.Max(6f, fVal.Size * 0.46f);
        }

        private static float ComputeGroupPillColumnWidth(Graphics g, Font fVal, Font fBadge)
        {
            return MeasureWidth(g, "TIME", fBadge) + Math.Max(8f, fVal.Size * 0.56f);
        }

        private static List<GroupedLine> BuildWidthAwareGroupedLines(
            Graphics g,
            List<HudMetricDef> defs,
            DashboardPayload data,
            TelemetryPoint pt,
            Font fNum,
            Font fLbl,
            Font fSub,
            int padX,
            int maxWidthCap,
            out float maxRowTokensW)
        {
            maxRowTokensW = 80f;
            List<GroupedLine> lines = new List<GroupedLine>();
            float tagColW = ComputeGroupPillColumnWidth(g, fNum, fLbl);
            float availTokensW = Math.Max(64f, maxWidthCap - padX * 2 - tagColW - 10f);
            float gapW = Math.Max(9f, fNum.Size * 0.72f);

            for (int gi = 0; gi < HudGroupOrder.Length; gi++)
            {
                string grp = HudGroupOrder[gi];
                List<CompactPairItem> groupItems = new List<CompactPairItem>();
                for (int i = 0; i < defs.Count; i++)
                {
                    if (defs[i].Group != grp) continue;
                    string val = defs[i].CompactValueFormatter(data, pt);
                    if (string.IsNullOrEmpty(val)) continue;

                    CompactPairItem item = new CompactPairItem();
                    item.ShortTag = defs[i].ShortTag;
                    item.ValText = val;
                    item.IsWarn = defs[i].WarnCheck != null && defs[i].WarnCheck(data, pt);
                    item.IsSec = defs[i].IsSecondaryAccent;
                    groupItems.Add(item);
                }

                if (groupItems.Count == 0) continue;

                int targetMaxPerRow = 6;
                if (groupItems.Count > 6)
                {
                    int estRowCount = (groupItems.Count + 5) / 6;
                    targetMaxPerRow = (groupItems.Count + estRowCount - 1) / estRowCount;
                }

                GroupedLine cur = new GroupedLine();
                cur.GroupTag = grp;
                float curW = 0f;

                for (int k = 0; k < groupItems.Count; k++)
                {
                    float itemW = MeasureCompactPairWidth(g, groupItems[k], fNum, fLbl, fSub);
                    float nextW = (cur.Items.Count == 0) ? itemW : (curW + gapW + itemW);

                    if (cur.Items.Count > 0 && (cur.Items.Count >= targetMaxPerRow || nextW > availTokensW))
                    {
                        if (curW > maxRowTokensW) maxRowTokensW = curW;
                        lines.Add(cur);
                        cur = new GroupedLine();
                        cur.GroupTag = "";
                        curW = 0f;
                        nextW = itemW;
                    }

                    cur.Items.Add(groupItems[k]);
                    curW = nextW;
                }

                if (cur.Items.Count > 0)
                {
                    if (curW > maxRowTokensW) maxRowTokensW = curW;
                    lines.Add(cur);
                }
            }
            return lines;
        }

        private static float MeasureCompactPairWidth(Graphics g, CompactPairItem item, Font fNum, Font fBadge, Font fSub)
        {
            float pairInnerGap = Math.Max(3.5f, fNum.Size * 0.28f);
            float tagW = string.IsNullOrEmpty(item.ShortTag) ? 0f : (MeasureWidth(g, item.ShortTag, fSub) + pairInnerGap);
            return tagW + MeasureWidth(g, item.ValText, fNum);
        }

        private static float DrawCompactPair(
            Graphics g,
            CompactPairItem item,
            Font fNum,
            Font fBadge,
            Font fSub,
            int rowTop,
            int rowH,
            Color subCol,
            Color valCol,
            float x,
            bool withOutline)
        {
            float curX = x;
            Color lblC = item.IsWarn ? UiTheme.StatusWarn : subCol;
            Color valC = item.IsWarn ? UiTheme.StatusWarn : valCol;
            float pairInnerGap = Math.Max(3.5f, fNum.Size * 0.28f);

            int vy = rowTop + (int)Math.Round((rowH - fNum.Height) * 0.5f);
            if (!string.IsNullOrEmpty(item.ShortTag))
            {
                // Optical baseline alignment so smaller uppercase tag sits cleanly on the numeric baseline
                int sy = vy + Math.Max(0, (int)Math.Round((fNum.Height - fSub.Height) * 0.66f));
                DrawFloatingText(g, item.ShortTag, fSub, lblC, curX, sy, withOutline);
                curX += MeasureWidth(g, item.ShortTag, fSub) + pairInnerGap;
            }

            DrawFloatingText(g, item.ValText, fNum, valC, curX, vy, withOutline);
            curX += MeasureWidth(g, item.ValText, fNum);
            return curX - x;
        }

        private sealed class HorizontalBarSegment
        {
            public bool ShowPipeBefore;
            public string GroupTag;
            public CompactPairItem Item;
            public float SegmentWidth;
        }

        private static List<List<HorizontalBarSegment>> BuildHorizontalWrappedRows(
            Graphics g,
            List<GroupedLine> gLines,
            Font fNum,
            Font fLbl,
            Font fSub,
            int padX,
            int maxWidthCap,
            out float widestRowContentW)
        {
            widestRowContentW = 0f;
            List<List<HorizontalBarSegment>> rows = new List<List<HorizontalBarSegment>>();
            float availContentW = Math.Max(120f, maxWidthCap - padX * 2 - 8f);
            List<HorizontalBarSegment> curRow = new List<HorizontalBarSegment>();
            float curW = 0f;

            for (int i = 0; i < gLines.Count; i++)
            {
                string grp = gLines[i].GroupTag;
                float inlineTagAdv = MeasureInlineGroupTagAdvance(g, grp, fNum, fLbl);
                for (int t = 0; t < gLines[i].Items.Count; t++)
                {
                    bool firstInGroup = (t == 0);
                    float pipeW = (curRow.Count > 0 && firstInGroup) ? Math.Max(18f, fNum.Size * 1.56f) : 0f;
                    float itemGapW = (curRow.Count > 0 && !firstInGroup) ? Math.Max(8f, fNum.Size * 0.68f) : 0f;
                    float grpTagW = (firstInGroup && !string.IsNullOrEmpty(grp)) ? inlineTagAdv : 0f;
                    float pairW = MeasureCompactPairWidth(g, gLines[i].Items[t], fNum, fLbl, fSub);
                    float needed = pipeW + itemGapW + grpTagW + pairW;

                    if (curRow.Count > 0 && curW + needed > availContentW)
                    {
                        if (curW > widestRowContentW) widestRowContentW = curW;
                        rows.Add(curRow);
                        curRow = new List<HorizontalBarSegment>();
                        curW = 0f;

                        // On a fresh wrapped row, carry group label cleanly without leading pipe
                        pipeW = 0f;
                        itemGapW = 0f;
                        grpTagW = !string.IsNullOrEmpty(grp) ? inlineTagAdv : 0f;
                        needed = grpTagW + pairW;
                    }

                    HorizontalBarSegment seg = new HorizontalBarSegment();
                    seg.ShowPipeBefore = (curRow.Count > 0 && firstInGroup);
                    seg.GroupTag = (curRow.Count == 0 || firstInGroup) ? grp : "";
                    seg.Item = gLines[i].Items[t];
                    seg.SegmentWidth = needed;
                    curRow.Add(seg);
                    curW += needed;
                }
            }
            if (curRow.Count > 0)
            {
                if (curW > widestRowContentW) widestRowContentW = curW;
                rows.Add(curRow);
            }
            return rows;
        }

        private static void ComputeVerticalMultiColumnPlan(
            Graphics g,
            List<HudMetricDef> defs,
            DashboardPayload data,
            TelemetryPoint pt,
            Font fNum,
            Font fSub,
            int padX,
            int maxWidthCap,
            int maxVisibleRows,
            out int cols,
            out int rowsPerCol,
            out float singleColWidth,
            out float colGap)
        {
            float maxLbl = 54f, maxVal = 48f;
            for (int i = 0; i < defs.Count; i++)
            {
                maxLbl = Math.Max(maxLbl, MeasureWidth(g, defs[i].HudLabel, fSub));
                string vStr = defs[i].ValueFormatter(data, pt);
                maxVal = Math.Max(maxVal, MeasureWidth(g, vStr, fNum));
            }
            singleColWidth = maxLbl + Math.Max(14f, fNum.Size * 1.15f) + maxVal;
            colGap = Math.Max(14f, fNum.Size * 1.35f);

            if (defs.Count <= maxVisibleRows)
            {
                cols = 1;
                rowsPerCol = Math.Max(1, defs.Count);
                return;
            }

            int maxColsFit = Math.Max(1, Math.Min(4, (int)Math.Floor((maxWidthCap - padX * 2 + colGap) / Math.Max(120f, singleColWidth + colGap))));
            int neededCols = (defs.Count + maxVisibleRows - 1) / maxVisibleRows;
            cols = Math.Max(1, Math.Min(maxColsFit, neededCols));
            rowsPerCol = Math.Min(maxVisibleRows, (defs.Count + cols - 1) / cols);
        }

        public static Size MeasureHudSurfaceSize(
            AppConfig cfg,
            DashboardPayload data,
            Font fNum,
            Font fLbl,
            Font fSub,
            Font fHint,
            bool showDragBanner,
            int maxWidthCap = 3840,
            int maxHeightCap = 2160)
        {
            TelemetryPoint pt = data != null ? data.Latest : null;
            List<HudMetricDef> defs = GetEnabledDefs(cfg);
            string layout = (cfg != null && !string.IsNullOrEmpty(cfg.HudLayout)) ? cfg.HudLayout : "Horizontal";
            int padX = Math.Max(14, (int)Math.Round(fNum.Size * 1.00f));
            int padY = Math.Max(8, (int)Math.Round(fNum.Size * 0.56f));
            int rowH = Math.Max(21, (int)Math.Round(fNum.Size * 1.56f));
            int bannerH = showDragBanner ? (Math.Max(18, (int)Math.Round(fNum.Size * 1.24f)) + 4) : 0;
            int maxVisibleRows = Math.Max(1, (maxHeightCap - padY * 2 - bannerH) / rowH);

            using (Bitmap tmp = new Bitmap(16, 16, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(tmp))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                float minBannerW = showDragBanner ? (padX * 2 + MeasureWidth(g, DragBannerText, fHint) + 12f) : 0f;

                if (defs.Count == 0)
                {
                    int ew = (int)Math.Ceiling(Math.Max(180f, minBannerW));
                    return new Size(Math.Min(maxWidthCap, ew), Math.Min(maxHeightCap, padY * 2 + rowH + bannerH));
                }

                if (string.Equals(layout, "Horizontal", StringComparison.OrdinalIgnoreCase))
                {
                    List<GroupedLine> gLines = BuildGroupedLines(defs, data, pt, true);
                    float widestContent;
                    List<List<HorizontalBarSegment>> hRows = BuildHorizontalWrappedRows(g, gLines, fNum, fLbl, fSub, padX, maxWidthCap, out widestContent);
                    int visRows = Math.Max(1, Math.Min(maxVisibleRows, hRows.Count));
                    int hw = (int)Math.Ceiling(Math.Max(Math.Max(160f, minBannerW), padX * 2 + widestContent + 8f));
                    return new Size(Math.Min(maxWidthCap, hw), Math.Min(maxHeightCap, padY * 2 + visRows * rowH + bannerH));
                }

                if (string.Equals(layout, "CompactGrid", StringComparison.OrdinalIgnoreCase) && defs.Count >= 2)
                {
                    int rowsCnt = Math.Min(maxVisibleRows, (defs.Count + 1) / 2);
                    float lblW0 = 46f, valW0 = 46f;
                    float lblW1 = 46f, valW1 = 46f;
                    int totalRows = (defs.Count + 1) / 2;
                    for (int r = 0; r < totalRows; r++)
                    {
                        int i0 = r * 2;
                        lblW0 = Math.Max(lblW0, MeasureWidth(g, defs[i0].HudLabel, fSub));
                        valW0 = Math.Max(valW0, MeasureWidth(g, defs[i0].CompactValueFormatter(data, pt), fNum));

                        int i1 = r * 2 + 1;
                        if (i1 < defs.Count)
                        {
                            lblW1 = Math.Max(lblW1, MeasureWidth(g, defs[i1].HudLabel, fSub));
                            valW1 = Math.Max(valW1, MeasureWidth(g, defs[i1].CompactValueFormatter(data, pt), fNum));
                        }
                    }
                    float colGap = Math.Max(14f, fNum.Size * 1.40f);
                    float col0W = lblW0 + Math.Max(10f, fNum.Size * 0.90f) + valW0;
                    float col1W = lblW1 + Math.Max(10f, fNum.Size * 0.90f) + valW1;
                    float pairColW = Math.Max(col0W, col1W);
                    int cgw = (int)Math.Ceiling(Math.Max(minBannerW, padX * 2 + pairColW * 2f + colGap + 8f));
                    int cgh = padY * 2 + rowsCnt * rowH + bannerH;
                    return new Size(Math.Min(maxWidthCap, Math.Max(224, cgw)), Math.Min(maxHeightCap, cgh));
                }

                if (string.Equals(layout, "Vertical", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(layout, "CompactGrid", StringComparison.OrdinalIgnoreCase))
                {
                    int cols, rowsPerCol;
                    float singleColW, colGap;
                    ComputeVerticalMultiColumnPlan(g, defs, data, pt, fNum, fSub, padX, maxWidthCap, maxVisibleRows,
                        out cols, out rowsPerCol, out singleColW, out colGap);

                    int vw = (int)Math.Ceiling(Math.Max(minBannerW, padX * 2 + cols * singleColW + (cols - 1) * colGap + 8f));
                    int vh = padY * 2 + rowsPerCol * rowH + bannerH;
                    return new Size(Math.Min(maxWidthCap, Math.Max(164, vw)), Math.Min(maxHeightCap, vh));
                }

                float maxRowTokensW;
                List<GroupedLine> rows = BuildWidthAwareGroupedLines(g, defs, data, pt, fNum, fLbl, fSub, padX, maxWidthCap, out maxRowTokensW);
                float tagColW = ComputeGroupPillColumnWidth(g, fNum, fLbl);
                int visGroupRows = Math.Max(1, Math.Min(maxVisibleRows, rows.Count));
                int gw = (int)Math.Ceiling(Math.Max(minBannerW, padX * 2 + tagColW + maxRowTokensW + 10f));
                int gh = padY * 2 + visGroupRows * rowH + bannerH;
                return new Size(Math.Min(maxWidthCap, Math.Max(172, gw)), Math.Min(maxHeightCap, gh));
            }
        }

        private static float MeasureWidth(Graphics g, string s, Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            SizeF sz = g.MeasureString(s, f, 2000, SharedTypoFormat);
            return sz.Width + 2f;
        }

        public static void RenderCustomOsdToBitmap(
            Graphics g,
            Rectangle box,
            AppConfig cfg,
            DashboardPayload data,
            Font fNum,
            Font fLbl,
            Font fSub,
            Font fHint,
            bool showUnlockedGrip,
            bool clearTransparentFirst)
        {
            if (box.Width < 30 || box.Height < 16) return;

            int bgAlphaPct = (cfg != null) ? Math.Max(0, Math.Min(90, cfg.HudBgAlphaPct)) : 70;
            string layout = (cfg != null && !string.IsNullOrEmpty(cfg.HudLayout)) ? cfg.HudLayout : "Horizontal";
            string theme = (cfg != null && !string.IsNullOrEmpty(cfg.HudColorTheme)) ? cfg.HudColorTheme : "PureSilver";

            Color tagCol, valCol, secCol;
            ResolveThemeColors(theme, out tagCol, out valCol, out secCol);

            if (clearTransparentFirst)
            {
                g.Clear(Color.FromArgb(0, 0, 0, 0));
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            int radius = Math.Max(5, (int)Math.Round(fNum.Size * 0.42f));
            if (bgAlphaPct > 0)
            {
                int a = (int)Math.Round(bgAlphaPct * 2.55);
                Color bdrCol = Color.FromArgb(Math.Min(76, a / 3), 255, 255, 255);
                using (SolidBrush plate = new SolidBrush(Color.FromArgb(a, 0x05, 0x07, 0x0B)))
                using (Pen border = new Pen(bdrCol, 1.0f))
                {
                    UiTheme.FillAndStrokeRounded(g, box, radius, plate, bgAlphaPct >= 20 ? border : null);
                }
            }
            else if (showUnlockedGrip && clearTransparentFirst)
            {
                // Subtle hit-test film so clicks between characters are captured reliably while dragging
                using (SolidBrush hitFilm = new SolidBrush(Color.FromArgb(18, 8, 12, 18)))
                {
                    UiTheme.FillAndStrokeRounded(g, box, radius, hitFilm, null);
                }
            }

            int padX = Math.Max(14, (int)Math.Round(fNum.Size * 1.00f));
            int padY = Math.Max(8, (int)Math.Round(fNum.Size * 0.56f));
            int rowH = Math.Max(21, (int)Math.Round(fNum.Size * 1.56f));
            int curY = box.Y + padY;

            if (showUnlockedGrip)
            {
                using (Pen dashPen = new Pen(Color.FromArgb(220, UiTheme.AccentTeal), 1.3f))
                {
                    dashPen.DashPattern = new float[] { 4f, 3f };
                    g.DrawRectangle(dashPen, box.X + 1, box.Y + 1, box.Width - 3, box.Height - 3);
                }
                int bh = Math.Max(18, (int)Math.Round(fNum.Size * 1.24f));
                DrawFloatingText(g, DragBannerText, fHint, UiTheme.AccentTeal, box.X + padX, curY, true);
                curY += bh + 4;
            }

            TelemetryPoint pt = data != null ? data.Latest : null;
            List<HudMetricDef> defs = GetEnabledDefs(cfg);
            bool needStrongOutline = (bgAlphaPct < 55);

            if (defs.Count == 0)
            {
                DrawFloatingText(g, "NO METRICS SELECTED", fSub, Color.FromArgb(225, 180, 190, 204), box.X + padX, curY, needStrongOutline);
                return;
            }

            int maxVisibleRows = Math.Max(1, (box.Bottom - padY - curY) / rowH);
            float pillAdvance = ComputeGroupPillColumnWidth(g, fNum, fLbl);

            // Layout 1 (Default — Exact Image 2 Style): Clean Inline Pipe-Separated Strip ("GPU 92 % 58 °C 2685 MHz 173 W | CPU 36 %")
            if (string.Equals(layout, "Horizontal", StringComparison.OrdinalIgnoreCase))
            {
                List<GroupedLine> gLines = BuildGroupedLines(defs, data, pt, true);
                float widest;
                List<List<HorizontalBarSegment>> hRows = BuildHorizontalWrappedRows(g, gLines, fNum, fLbl, fSub, padX, box.Width, out widest);
                int visRows = Math.Min(maxVisibleRows, hRows.Count);
                int hiddenItems = 0;
                for (int hr = visRows; hr < hRows.Count; hr++) hiddenItems += hRows[hr].Count;

                for (int r = 0; r < visRows; r++)
                {
                    int rowTop = curY + r * rowH;
                    float cx = box.X + padX;
                    bool isLastVisRowWithOverflow = (r == visRows - 1 && hiddenItems > 0);
                    string ovfTag = isLastVisRowWithOverflow ? string.Format("+{0} MORE", hiddenItems) : "";
                    float ovfReserve = isLastVisRowWithOverflow ? (MeasureWidth(g, ovfTag, fSub) + fNum.Size * 0.6f) : 0f;

                    List<HorizontalBarSegment> segs = hRows[r];
                    for (int s = 0; s < segs.Count; s++)
                    {
                        HorizontalBarSegment seg = segs[s];
                        if (isLastVisRowWithOverflow && cx + seg.SegmentWidth > box.Right - padX - ovfReserve)
                        {
                            hiddenItems += (segs.Count - s);
                            ovfTag = string.Format("+{0} MORE", hiddenItems);
                            break;
                        }
                        if (seg.ShowPipeBefore)
                        {
                            float pipeGap = Math.Max(9f, fNum.Size * 0.78f);
                            cx += pipeGap;
                            float pipeTop = rowTop + (rowH - fNum.Size * 0.96f) * 0.5f;
                            float pipeBot = pipeTop + fNum.Size * 0.96f;
                            using (Pen pipePen = new Pen(Color.FromArgb(needStrongOutline ? 205 : 175, 0x78, 0x84, 0x96), Math.Max(1.2f, fNum.Size * 0.082f)))
                            {
                                g.DrawLine(pipePen, cx, pipeTop, cx, pipeBot);
                            }
                            cx += pipeGap;
                        }
                        else if (s > 0)
                        {
                            cx += Math.Max(8f, fNum.Size * 0.68f);
                        }

                        if (!string.IsNullOrEmpty(seg.GroupTag))
                        {
                            DrawGroupInlineTag(g, seg.GroupTag, fNum, fLbl, tagCol, cx, rowTop, rowH, needStrongOutline);
                            cx += MeasureInlineGroupTagAdvance(g, seg.GroupTag, fNum, fLbl);
                        }

                        cx += DrawCompactPair(g, seg.Item, fNum, fLbl, fSub, rowTop, rowH, secCol, valCol, cx, needStrongOutline);
                    }

                    if (isLastVisRowWithOverflow)
                    {
                        float ow = MeasureWidth(g, ovfTag, fSub);
                        int oy = rowTop + (int)Math.Round((rowH - fSub.Height) * 0.5f);
                        DrawFloatingText(g, ovfTag, fSub, UiTheme.StatusWarn, Math.Max(cx + 4f, box.Right - padX - ow), oy, needStrongOutline);
                    }
                }
                return;
            }

            // Layout 2: CompactGrid (Dual-Column All-English Abbreviations)
            if (string.Equals(layout, "CompactGrid", StringComparison.OrdinalIgnoreCase) && defs.Count >= 2)
            {
                int totalRows = (defs.Count + 1) / 2;
                int rowsCnt = Math.Min(maxVisibleRows, totalRows);
                int innerW = box.Width - padX * 2;
                int colGap = Math.Max(14, (int)Math.Round(fNum.Size * 1.40f));
                int colW = Math.Max(60, (innerW - colGap) / 2);
                int col0X = box.X + padX;
                int col1X = col0X + colW + colGap;
                int divX = col0X + colW + colGap / 2;

                using (Pen divPen = new Pen(Color.FromArgb(needStrongOutline ? 105 : 75, 140, 158, 180), 1f))
                {
                    UiTheme.DrawVLine(g, divPen, divX, curY + 3, curY + rowsCnt * rowH - 3);
                }

                for (int r = 0; r < rowsCnt; r++)
                {
                    int ry = curY + r * rowH;
                    DrawGridKeyValueCell(g, defs[r * 2], data, pt, new Rectangle(col0X, ry, colW, rowH), fNum, fLbl, fSub, tagCol, valCol, secCol, needStrongOutline);
                    int i1 = r * 2 + 1;
                    bool hasMoreRows = (r == rowsCnt - 1 && totalRows > rowsCnt);
                    if (hasMoreRows)
                    {
                        int remCnt = defs.Count - (r * 2 + 1);
                        DrawOverflowSummaryCell(g, new Rectangle(col1X, ry, colW, rowH), remCnt, fSub, fNum, UiTheme.StatusWarn, needStrongOutline);
                    }
                    else if (i1 < defs.Count)
                    {
                        DrawGridKeyValueCell(g, defs[i1], data, pt, new Rectangle(col1X, ry, colW, rowH), fNum, fLbl, fSub, tagCol, valCol, secCol, needStrongOutline);
                    }
                }
                return;
            }

            // Layout 3: Vertical List with Automatic Multi-Column Flow
            if (string.Equals(layout, "Vertical", StringComparison.OrdinalIgnoreCase)
                || string.Equals(layout, "CompactGrid", StringComparison.OrdinalIgnoreCase))
            {
                int cols, rowsPerCol;
                float singleColW, colGapF;
                ComputeVerticalMultiColumnPlan(g, defs, data, pt, fNum, fSub, padX, box.Width, maxVisibleRows,
                    out cols, out rowsPerCol, out singleColW, out colGapF);

                int colGapPx = (int)Math.Round(colGapF);
                int innerW = box.Width - padX * 2;
                int colW = (cols <= 1) ? innerW : Math.Max(80, (innerW - (cols - 1) * colGapPx) / cols);
                int maxSlots = cols * rowsPerCol;
                bool hasOverflow = defs.Count > maxSlots;

                for (int c = 1; c < cols; c++)
                {
                    int dvX = box.X + padX + c * colW + (c - 1) * colGapPx + colGapPx / 2;
                    using (Pen divPen = new Pen(Color.FromArgb(needStrongOutline ? 105 : 75, 140, 158, 180), 1f))
                    {
                        UiTheme.DrawVLine(g, divPen, dvX, curY + 3, curY + rowsPerCol * rowH - 3);
                    }
                }

                for (int idx = 0; idx < defs.Count && idx < maxSlots; idx++)
                {
                    int colIdx = idx / rowsPerCol;
                    int rowIdx = idx % rowsPerCol;
                    int cx = box.X + padX + colIdx * (colW + colGapPx);
                    int ry = curY + rowIdx * rowH;

                    if (hasOverflow && idx == maxSlots - 1)
                    {
                        DrawOverflowSummaryCell(g, new Rectangle(cx, ry, colW, rowH), defs.Count - idx, fSub, fNum, UiTheme.StatusWarn, needStrongOutline);
                        break;
                    }

                    if (bgAlphaPct >= 30 && (rowIdx % 2 == 1))
                    {
                        using (SolidBrush zebra = new SolidBrush(Color.FromArgb(18, 255, 255, 255)))
                        {
                            g.FillRectangle(zebra, cx, ry, colW, rowH);
                        }
                    }
                    string lbl = defs[idx].HudLabel;
                    string val = defs[idx].ValueFormatter(data, pt);
                    bool warn = defs[idx].WarnCheck != null && defs[idx].WarnCheck(data, pt);
                    Color vc = warn ? UiTheme.StatusWarn : (defs[idx].IsSecondaryAccent ? secCol : valCol);

                    int vy = ry + (int)Math.Round((rowH - fNum.Height) * 0.5f);
                    int lblY = vy + Math.Max(0, (int)Math.Round((fNum.Height - fSub.Height) * 0.62f));
                    DrawFloatingText(g, lbl, fSub, warn ? UiTheme.StatusWarn : tagCol, cx, lblY, needStrongOutline);

                    float vw = MeasureWidth(g, val, fNum);
                    DrawFloatingText(g, val, fNum, vc, Math.Max(cx + 50f, cx + colW - vw), vy, needStrongOutline);
                }
                return;
            }

            // Layout 4 (Default): Grouped Pro HUD with Uniform Group Pills & Optical Baseline Alignment
            float dummyMaxRowW;
            List<GroupedLine> rows = BuildWidthAwareGroupedLines(g, defs, data, pt, fNum, fLbl, fSub, padX, box.Width, out dummyMaxRowW);
            if (rows.Count == 0)
            {
                DrawFloatingText(g, "—", fNum, valCol, box.X + padX, curY, needStrongOutline);
                return;
            }

            int visGroupCnt = Math.Min(maxVisibleRows, rows.Count);
            int hiddenGroupItems = 0;
            for (int gr = visGroupCnt; gr < rows.Count; gr++) hiddenGroupItems += rows[gr].Items.Count;

            for (int r = 0; r < visGroupCnt; r++)
            {
                int ry = curY + r * rowH;
                string gTag = rows[r].GroupTag;
                if (!string.IsNullOrEmpty(gTag))
                {
                    DrawGroupInlineTag(g, gTag, fNum, fLbl, tagCol, box.X + padX, ry, rowH, needStrongOutline);
                }

                int rowSkipped = 0;
                bool isLastVisGroupRow = (r == visGroupCnt - 1);
                float tx = box.X + padX + pillAdvance;
                float stepGapBase = Math.Max(9f, fNum.Size * 0.72f);

                for (int t = 0; t < rows[r].Items.Count; t++)
                {
                    CompactPairItem it = rows[r].Items[t];
                    float itemW = MeasureCompactPairWidth(g, it, fNum, fLbl, fSub);
                    float stepGap = (t > 0) ? stepGapBase : 0f;

                    bool needOvfReserve = (isLastVisGroupRow && hiddenGroupItems > 0);
                    float ovfReserve = needOvfReserve
                        ? (MeasureWidth(g, string.Format("+{0} MORE", hiddenGroupItems + (rows[r].Items.Count - t)), fSub) + fNum.Size * 0.6f)
                        : 0f;

                    if (t > 0 && tx + stepGap + itemW > box.Right - padX - ovfReserve)
                    {
                        rowSkipped = rows[r].Items.Count - t;
                        break;
                    }
                    if (needOvfReserve && t == 0 && tx + itemW > box.Right - padX - ovfReserve)
                    {
                        rowSkipped = rows[r].Items.Count;
                        break;
                    }

                    tx += stepGap;
                    tx += DrawCompactPair(g, it, fNum, fLbl, fSub, ry, rowH, secCol, valCol, tx, needStrongOutline);
                }

                int badgeCount = isLastVisGroupRow ? (hiddenGroupItems + rowSkipped) : rowSkipped;
                if (badgeCount > 0)
                {
                    string ovfTag = string.Format("+{0} MORE", badgeCount);
                    float ow = MeasureWidth(g, ovfTag, fSub);
                    int oy = ry + (int)Math.Round((rowH - fSub.Height) * 0.5f);
                    DrawFloatingText(g, ovfTag, fSub, UiTheme.StatusWarn, Math.Max(box.X + padX, Math.Min(box.Right - padX - ow, tx + 6f)), oy, needStrongOutline);
                }
            }
        }

        private static void DrawOverflowSummaryCell(
            Graphics g,
            Rectangle cell,
            int remainingCount,
            Font fSub,
            Font fNum,
            Color accentCol,
            bool needStrongOutline)
        {
            int vy = cell.Y + (int)Math.Round((cell.Height - fNum.Height) * 0.5f);
            int ly = vy + Math.Max(0, (int)Math.Round((fNum.Height - fSub.Height) * 0.55f));
            DrawFloatingText(g, "MORE", fSub, accentCol, cell.X, ly, needStrongOutline);
            string tag = string.Format("+{0}", remainingCount);
            float tw = MeasureWidth(g, tag, fNum);
            DrawFloatingText(g, tag, fNum, accentCol, Math.Max(cell.X + 46f, cell.Right - tw), vy, needStrongOutline);
        }

        private static void DrawGroupInlineTag(
            Graphics g,
            string tag,
            Font fVal,
            Font fLbl,
            Color tagCol,
            float x,
            int rowTop,
            int rowH,
            bool needStrongOutline)
        {
            int vy = rowTop + (int)Math.Round((rowH - fVal.Height) * 0.5f);
            int ly = vy + (int)Math.Round((fVal.Height - fLbl.Height) * 0.5f);
            DrawFloatingText(g, tag, fLbl, tagCol, x, ly, needStrongOutline);
        }

        private static void DrawGridKeyValueCell(
            Graphics g,
            HudMetricDef def,
            DashboardPayload data,
            TelemetryPoint pt,
            Rectangle cell,
            Font fNum,
            Font fLbl,
            Font fSub,
            Color tagCol,
            Color valCol,
            Color secCol,
            bool needStrongOutline)
        {
            string val = def.CompactValueFormatter(data, pt);
            if (string.IsNullOrEmpty(val)) val = "—";
            bool warn = def.WarnCheck != null && def.WarnCheck(data, pt);
            Color lc = warn ? UiTheme.StatusWarn : secCol;
            Color vc = warn ? UiTheme.StatusWarn : (def.IsSecondaryAccent ? tagCol : valCol);

            int vy = cell.Y + (int)Math.Round((cell.Height - fNum.Height) * 0.5f);
            int ly = vy + Math.Max(0, (int)Math.Round((fNum.Height - fSub.Height) * 0.62f));
            DrawFloatingText(g, def.HudLabel, fSub, lc, cell.X, ly, needStrongOutline);

            float vw = MeasureWidth(g, val, fNum);
            DrawFloatingText(g, val, fNum, vc, Math.Max(cell.X + 46f, cell.Right - vw), vy, needStrongOutline);
        }

        private static void SplitLeadingCjk(string s, out string cjkPrefix, out string rest)
        {
            if (string.IsNullOrEmpty(s))
            {
                cjkPrefix = "";
                rest = "";
                return;
            }
            int split = 0;
            while (split < s.Length && s[split] > 0x2EFF)
            {
                split++;
            }
            if (split == 0)
            {
                cjkPrefix = "";
                rest = s;
            }
            else if (split == s.Length)
            {
                cjkPrefix = s;
                rest = "";
            }
            else
            {
                cjkPrefix = s.Substring(0, split);
                rest = s.Substring(split);
            }
        }

        private static float MeasureSmartTokenWidth(Graphics g, string tok, Font fNum, Font fCn)
        {
            if (string.IsNullOrEmpty(tok)) return 0f;
            string pfx, rest;
            SplitLeadingCjk(tok, out pfx, out rest);
            if (pfx.Length == 0)
            {
                Font f = NeedsChineseFont(rest) ? fCn : fNum;
                return MeasureWidth(g, rest, f);
            }
            if (rest.Length == 0)
            {
                return MeasureWidth(g, pfx, fCn);
            }
            Font rf = NeedsChineseFont(rest) ? fCn : fNum;
            return MeasureWidth(g, pfx, fCn) + 1.5f + MeasureWidth(g, rest, rf);
        }

        private static float DrawSmartToken(Graphics g, string tok, Font fNum, Font fCn, int rowTop, int rowH, Color color, float x, bool withOutline)
        {
            if (string.IsNullOrEmpty(tok)) return 0f;
            string pfx, rest;
            SplitLeadingCjk(tok, out pfx, out rest);
            if (pfx.Length == 0)
            {
                Font f = NeedsChineseFont(rest) ? fCn : fNum;
                int ty = rowTop + (int)Math.Round((rowH - f.Height) * 0.5f);
                DrawFloatingText(g, rest, f, color, x, ty, withOutline);
                return MeasureWidth(g, rest, f);
            }

            int py = rowTop + (int)Math.Round((rowH - fCn.Height) * 0.5f);
            DrawFloatingText(g, pfx, fCn, color, x, py, withOutline);
            float pw = MeasureWidth(g, pfx, fCn);
            if (rest.Length == 0) return pw;

            Font rf = NeedsChineseFont(rest) ? fCn : fNum;
            int ry = rowTop + (int)Math.Round((rowH - rf.Height) * 0.5f);
            DrawFloatingText(g, rest, rf, color, x + pw + 1.5f, ry, withOutline);
            return pw + 1.5f + MeasureWidth(g, rest, rf);
        }

        private static bool NeedsChineseFont(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] > 0x2EFF) return true;
            }
            return false;
        }

        private static void DrawFloatingText(Graphics g, string text, Font font, Color color, float x, float y, bool withOutline)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (withOutline)
            {
                TextRenderingHint prevHint = g.TextRenderingHint;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                float d = Math.Max(0.75f, Math.Min(1.25f, font.Size * 0.062f));
                float diag = d * 0.76f;
                // Outer soft drop-shadow + 8-direction proportional dark stroke guarantees high contrast on pure white snow/sky!
                using (SolidBrush drop = new SolidBrush(Color.FromArgb(145, 4, 6, 10)))
                {
                    g.DrawString(text, font, drop, x + d * 1.35f, y + d * 1.45f, SharedTypoFormat);
                }
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(215, 6, 8, 13)))
                {
                    g.DrawString(text, font, halo, x - d, y, SharedTypoFormat);
                    g.DrawString(text, font, halo, x + d, y, SharedTypoFormat);
                    g.DrawString(text, font, halo, x, y - d, SharedTypoFormat);
                    g.DrawString(text, font, halo, x, y + d, SharedTypoFormat);
                    g.DrawString(text, font, halo, x - diag, y - diag, SharedTypoFormat);
                    g.DrawString(text, font, halo, x + diag, y - diag, SharedTypoFormat);
                    g.DrawString(text, font, halo, x - diag, y + diag, SharedTypoFormat);
                    g.DrawString(text, font, halo, x + diag, y + diag, SharedTypoFormat);
                }
                g.TextRenderingHint = prevHint;
            }
            using (SolidBrush fg = new SolidBrush(Color.FromArgb(255, color.R, color.G, color.B)))
            {
                g.DrawString(text, font, fg, x, y, SharedTypoFormat);
            }
        }

        // ==================== Studio Scene Backdrop & DPI-True Dual-Mode Preview ====================
        public static void RenderSceneBackdrop(Graphics g, Rectangle canvas, int sceneIndex)
        {
            if (canvas.Width <= 4 || canvas.Height <= 4) return;
            SmoothingMode prevSm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (sceneIndex == 1)
            {
                // Scene 1: Bright Daylight Sky & Snowfield (specifically tests 0% frameless text contrast on white/sky!)
                using (LinearGradientBrush sky = new LinearGradientBrush(
                    canvas,
                    Color.FromArgb(0xB8, 0xDC, 0xFA),
                    Color.FromArgb(0xFA, 0xFC, 0xFF),
                    LinearGradientMode.Vertical))
                {
                    g.FillRectangle(sky, canvas);
                }
                // Sun glow + distant snow ridge
                int sunR = Math.Min(canvas.Width, canvas.Height) / 3;
                using (SolidBrush sunGlow = new SolidBrush(Color.FromArgb(95, 255, 255, 255)))
                {
                    g.FillEllipse(sunGlow, canvas.Right - sunR * 2, canvas.Y - sunR / 2, sunR * 2, sunR * 2);
                }
                PointF[] ridge = new PointF[]
                {
                    new PointF(canvas.Left, canvas.Bottom),
                    new PointF(canvas.Left, canvas.Bottom - canvas.Height * 0.28f),
                    new PointF(canvas.Left + canvas.Width * 0.34f, canvas.Bottom - canvas.Height * 0.42f),
                    new PointF(canvas.Left + canvas.Width * 0.68f, canvas.Bottom - canvas.Height * 0.22f),
                    new PointF(canvas.Right, canvas.Bottom - canvas.Height * 0.36f),
                    new PointF(canvas.Right, canvas.Bottom)
                };
                using (SolidBrush snowBr = new SolidBrush(Color.FromArgb(210, 0xE4, 0xEE, 0xF8)))
                {
                    g.FillPolygon(snowBr, ridge);
                }
            }
            else if (sceneIndex == 2)
            {
                // Scene 2: Neutral Tactical Calibration Grid
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(0x22, 0x2B, 0x35)))
                {
                    g.FillRectangle(bg, canvas);
                }
                using (Pen gridPen = new Pen(Color.FromArgb(26, 255, 255, 255), 1f))
                {
                    int step = 24;
                    for (int x = canvas.Left + step; x < canvas.Right; x += step)
                        UiTheme.DrawVLine(g, gridPen, x, canvas.Top, canvas.Bottom);
                    for (int y = canvas.Top + step; y < canvas.Bottom; y += step)
                        UiTheme.DrawHLine(g, gridPen, canvas.Left, canvas.Right, y);
                }
            }
            else
            {
                // Scene 0 (Default): Dark Night Combat / Dungeon Scene
                using (LinearGradientBrush darkScene = new LinearGradientBrush(
                    canvas,
                    Color.FromArgb(0x11, 0x1B, 0x28),
                    Color.FromArgb(0x23, 0x1D, 0x33),
                    LinearGradientMode.ForwardDiagonal))
                {
                    g.FillRectangle(darkScene, canvas);
                }
                using (SolidBrush ambientTeal = new SolidBrush(Color.FromArgb(24, 0x38, 0xD4, 0xBC)))
                {
                    g.FillEllipse(ambientTeal, canvas.Left - 30, canvas.Bottom - canvas.Height * 0.7f, canvas.Width * 0.55f, canvas.Height * 1.1f);
                }
                using (Pen horizon = new Pen(Color.FromArgb(32, 0x94, 0xA3, 0xB8), 1f))
                {
                    int hy = canvas.Top + (int)(canvas.Height * 0.68f);
                    UiTheme.DrawHLine(g, horizon, canvas.Left + 12, canvas.Right - 12, hy);
                }
            }
            g.SmoothingMode = prevSm;
        }

        private static Bitmap GetOrRenderCachedPreviewLayer(
            int rw,
            int rh,
            AppConfig effCfg,
            DashboardPayload payload,
            List<HudMetricDef> defs,
            Font fNum,
            Font fLbl,
            Font fSub,
            Font fHint,
            int realFontPx)
        {
            string sig = realFontPx.ToString() + "|" + BuildRenderSignature(effCfg, payload, defs, rw, rh, !effCfg.HudLockedClickThrough);
            if (_previewCacheBmp != null && _previewCacheBmp.Width == rw && _previewCacheBmp.Height == rh && _previewCacheSig == sig)
            {
                return _previewCacheBmp;
            }
            if (_previewCacheBmp == null || _previewCacheBmp.Width != rw || _previewCacheBmp.Height != rh)
            {
                if (_previewCacheBmp != null)
                {
                    _previewCacheBmp.Dispose();
                    _previewCacheBmp = null;
                }
                _previewCacheBmp = new Bitmap(rw, rh, PixelFormat.Format32bppArgb);
            }
            using (Graphics lg = Graphics.FromImage(_previewCacheBmp))
            {
                RenderCustomOsdToBitmap(lg, new Rectangle(0, 0, rw, rh), effCfg, payload, fNum, fLbl, fSub, fHint, !effCfg.HudLockedClickThrough, true);
            }
            _previewCacheSig = sig;
            return _previewCacheBmp;
        }

        public static void RenderPreviewToCanvas(
            Graphics g,
            Rectangle previewScreenBox,
            AppConfig cfg,
            DashboardPayload payload,
            float uiDpiScale,
            bool fullMonitorAspect,
            out Rectangle monitorFrameOut)
        {
            AppConfig effCfg = cfg ?? AppConfig.CreateDefault();
            float dpi = Math.Max(1.0f, uiDpiScale);
            int basePx = (effCfg.HudFontSizePx >= 11 && effCfg.HudFontSizePx <= 30) ? effCfg.HudFontSizePx : 15;
            Screen targetScr = ResolveTargetScreen(effCfg, "");
            Rectangle scrBounds = targetScr != null ? targetScr.Bounds : new Rectangle(0, 0, 2560, 1440);
            Rectangle scrWork = targetScr != null ? targetScr.WorkingArea : new Rectangle(0, 0, 2560, 1400);
            int masterPct = (effCfg.HudMasterOpacityPct >= 40 && effCfg.HudMasterOpacityPct <= 100)
                ? effCfg.HudMasterOpacityPct
                : 100;

            int realFontPx = Math.Max(11, (int)Math.Round(basePx * dpi));
            List<HudMetricDef> defs = GetEnabledDefs(effCfg);

            if (fullMonitorAspect)
            {
                // Fit an accurate proportional monitor frame (e.g. 16:9) inside previewScreenBox
                double scrAspect = (scrBounds.Height > 0) ? ((double)scrBounds.Width / scrBounds.Height) : (16.0 / 9.0);
                int availW = Math.Max(80, previewScreenBox.Width - (int)Math.Round(24 * dpi));
                int availH = Math.Max(60, previewScreenBox.Height - (int)Math.Round(12 * dpi));
                int fw = availW;
                int fh = (int)Math.Round(fw / scrAspect);
                if (fh > availH)
                {
                    fh = availH;
                    fw = (int)Math.Round(fh * scrAspect);
                }
                int fx = previewScreenBox.X + (previewScreenBox.Width - fw) / 2;
                int fy = previewScreenBox.Y + (previewScreenBox.Height - fh) / 2;
                Rectangle monRect = new Rectangle(fx, fy, fw, fh);
                monitorFrameOut = monRect;

                RenderSceneBackdrop(g, monRect, effCfg.HudPreviewScene);

                // Subtle 3x2 anchor guide grid inside the 16:9 mini-monitor
                using (Pen guidePen = new Pen(Color.FromArgb(36, 148, 163, 184), 1f))
                {
                    guidePen.DashPattern = new float[] { 3f, 3f };
                    UiTheme.DrawVLine(g, guidePen, monRect.X + monRect.Width / 3, monRect.Top + 2, monRect.Bottom - 2);
                    UiTheme.DrawVLine(g, guidePen, monRect.X + (monRect.Width * 2) / 3, monRect.Top + 2, monRect.Bottom - 2);
                    UiTheme.DrawHLine(g, guidePen, monRect.Left + 2, monRect.Right - 2, monRect.Y + monRect.Height / 2);
                }

                // Render into reusable cached layer at native desktop resolution, then bicubic-scale proportionally!
                Font fNum, fLbl, fSub, fHint;
                CreateHudFontSet(realFontPx, out fNum, out fLbl, out fSub, out fHint);
                try
                {
                    int maxRealW = Math.Min(MaxHudPixelWidth, Math.Max(240, scrWork.Width - 16));
                    int maxRealH = Math.Min(MaxHudPixelHeight, Math.Max(180, scrWork.Height - 20));
                    Size natSz = MeasureHudSurfaceSize(effCfg, payload, fNum, fLbl, fSub, fHint, !effCfg.HudLockedClickThrough, maxRealW, maxRealH);
                    int rw = Math.Max(64, Math.Min(maxRealW, natSz.Width));
                    int rh = Math.Max(26, Math.Min(maxRealH, natSz.Height));

                    Bitmap cachedHud = GetOrRenderCachedPreviewLayer(rw, rh, effCfg, payload, defs, fNum, fLbl, fSub, fHint, realFontPx);

                    // True screen ratio with gentle 1.35x legibility boost, strictly clamped inside monRect
                    double scale = ((double)monRect.Width / Math.Max(1280.0, scrBounds.Width)) * 1.35;
                    int dw = Math.Max(36, (int)Math.Round(rw * scale));
                    int dh = Math.Max(14, (int)Math.Round(rh * scale));
                    int pad = Math.Max(4, (int)Math.Round(5 * dpi));
                    if (dw > monRect.Width - pad * 2)
                    {
                        double fit = (double)(monRect.Width - pad * 2) / dw;
                        dw = Math.Max(32, monRect.Width - pad * 2);
                        dh = Math.Max(12, (int)Math.Round(dh * fit));
                    }
                    if (dh > monRect.Height - pad * 2)
                    {
                        double fitY = (double)(monRect.Height - pad * 2) / dh;
                        dh = Math.Max(12, monRect.Height - pad * 2);
                        dw = Math.Max(32, (int)Math.Round(dw * fitY));
                    }

                    int mx = monRect.X + pad;
                    int my = monRect.Y + pad;
                    string corner = effCfg.HudCorner ?? "TopLeft";
                    if (string.Equals(corner, "TopCenter", StringComparison.OrdinalIgnoreCase))
                    {
                        mx = monRect.X + (monRect.Width - dw) / 2;
                    }
                    else if (string.Equals(corner, "TopRight", StringComparison.OrdinalIgnoreCase))
                    {
                        mx = monRect.Right - dw - pad;
                    }
                    else if (string.Equals(corner, "BottomLeft", StringComparison.OrdinalIgnoreCase))
                    {
                        my = monRect.Bottom - dh - pad;
                    }
                    else if (string.Equals(corner, "BottomCenter", StringComparison.OrdinalIgnoreCase))
                    {
                        mx = monRect.X + (monRect.Width - dw) / 2;
                        my = monRect.Bottom - dh - pad;
                    }
                    else if (string.Equals(corner, "BottomRight", StringComparison.OrdinalIgnoreCase))
                    {
                        mx = monRect.Right - dw - pad;
                        my = monRect.Bottom - dh - pad;
                    }
                    else if (string.Equals(corner, "Custom", StringComparison.OrdinalIgnoreCase) && effCfg.HudHasCustomPos)
                    {
                        Point realPos = ComputeTargetScreenPosition(targetScr, effCfg, rw, rh, dpi);
                        double rx = Math.Max(0.0, Math.Min(1.0, (double)(realPos.X - scrBounds.Left) / Math.Max(1, scrBounds.Width - rw)));
                        double ry = Math.Max(0.0, Math.Min(1.0, (double)(realPos.Y - scrBounds.Top) / Math.Max(1, scrBounds.Height - rh)));
                        mx = monRect.X + pad + (int)Math.Round(rx * Math.Max(0, monRect.Width - dw - pad * 2));
                        my = monRect.Y + pad + (int)Math.Round(ry * Math.Max(0, monRect.Height - dh - pad * 2));
                    }

                    mx = Math.Max(monRect.X + 2, Math.Min(monRect.Right - dw - 2, mx));
                    my = Math.Max(monRect.Y + 2, Math.Min(monRect.Bottom - dh - 2, my));

                    GraphicsState st = g.Save();
                    g.SetClip(monRect);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    if (masterPct >= 99)
                    {
                        g.DrawImage(cachedHud, new Rectangle(mx, my, dw, dh));
                    }
                    else
                    {
                        ColorMatrix cm = new ColorMatrix();
                        cm.Matrix33 = masterPct / 100.0f;
                        using (ImageAttributes ia = new ImageAttributes())
                        {
                            ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                            g.DrawImage(cachedHud, new Rectangle(mx, my, dw, dh), 0, 0, rw, rh, GraphicsUnit.Pixel, ia);
                        }
                    }
                    g.Restore(st);
                }
                finally
                {
                    fNum.Dispose();
                    fLbl.Dispose();
                    fSub.Dispose();
                    fHint.Dispose();
                }

                using (Pen bezel = new Pen(Color.FromArgb(200, 0x64, 0x74, 0x8B), Math.Max(1.4f, 1.6f * dpi)))
                {
                    UiTheme.DrawCrispRect(g, bezel, monRect);
                }
                return;
            }

            // 1:1 True Desktop Physical Pixel Font Size (reusing cached layer -> zero per-tick / per-drag Bitmap churn!)
            RenderSceneBackdrop(g, previewScreenBox, effCfg.HudPreviewScene);
            monitorFrameOut = previewScreenBox;

            Font fn1, fl1, fs1, fh1;
            CreateHudFontSet(realFontPx, out fn1, out fl1, out fs1, out fh1);
            try
            {
                int pad = Math.Max(8, (int)Math.Round(11 * dpi));
                int maxW = Math.Max(60, previewScreenBox.Width - pad * 2);
                int maxH = Math.Max(28, previewScreenBox.Height - pad * 2);
                Size natSz = MeasureHudSurfaceSize(effCfg, payload, fn1, fl1, fs1, fh1, !effCfg.HudLockedClickThrough, maxW, maxH);
                int mw = Math.Max(40, Math.Min(maxW, natSz.Width));
                int mh = Math.Max(22, Math.Min(maxH, natSz.Height));

                int mx = previewScreenBox.X + pad;
                int my = previewScreenBox.Y + pad;
                string corner = effCfg.HudCorner ?? "TopLeft";

                if (string.Equals(corner, "TopCenter", StringComparison.OrdinalIgnoreCase))
                {
                    mx = previewScreenBox.X + (previewScreenBox.Width - mw) / 2;
                }
                else if (string.Equals(corner, "TopRight", StringComparison.OrdinalIgnoreCase))
                {
                    mx = previewScreenBox.Right - mw - pad;
                }
                else if (string.Equals(corner, "BottomLeft", StringComparison.OrdinalIgnoreCase))
                {
                    my = previewScreenBox.Bottom - mh - pad;
                }
                else if (string.Equals(corner, "BottomCenter", StringComparison.OrdinalIgnoreCase))
                {
                    mx = previewScreenBox.X + (previewScreenBox.Width - mw) / 2;
                    my = previewScreenBox.Bottom - mh - pad;
                }
                else if (string.Equals(corner, "BottomRight", StringComparison.OrdinalIgnoreCase))
                {
                    mx = previewScreenBox.Right - mw - pad;
                    my = previewScreenBox.Bottom - mh - pad;
                }
                else if (string.Equals(corner, "Custom", StringComparison.OrdinalIgnoreCase) && effCfg.HudHasCustomPos)
                {
                    Point realPos = ComputeTargetScreenPosition(targetScr, effCfg, natSz.Width, natSz.Height, dpi);
                    double rx = Math.Max(0.0, Math.Min(1.0, (double)(realPos.X - scrBounds.Left) / Math.Max(1, scrBounds.Width - natSz.Width)));
                    double ry = Math.Max(0.0, Math.Min(1.0, (double)(realPos.Y - scrBounds.Top) / Math.Max(1, scrBounds.Height - natSz.Height)));
                    mx = previewScreenBox.X + pad + (int)Math.Round(rx * Math.Max(0, previewScreenBox.Width - mw - pad * 2));
                    my = previewScreenBox.Y + pad + (int)Math.Round(ry * Math.Max(0, previewScreenBox.Height - mh - pad * 2));
                }

                Bitmap cached1To1 = GetOrRenderCachedPreviewLayer(mw, mh, effCfg, payload, defs, fn1, fl1, fs1, fh1, realFontPx);

                GraphicsState st = g.Save();
                g.SetClip(previewScreenBox);
                if (masterPct >= 99)
                {
                    g.DrawImageUnscaled(cached1To1, mx, my);
                }
                else
                {
                    ColorMatrix cm = new ColorMatrix();
                    cm.Matrix33 = masterPct / 100.0f;
                    using (ImageAttributes ia = new ImageAttributes())
                    {
                        ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                        g.DrawImage(cached1To1, new Rectangle(mx, my, mw, mh), 0, 0, mw, mh, GraphicsUnit.Pixel, ia);
                    }
                }
                g.Restore(st);
            }
            finally
            {
                fn1.Dispose();
                fl1.Dispose();
                fs1.Dispose();
                fh1.Dispose();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.DisplaySettingsChanged -= HandleDisplaySettingsChanged;
                DisposeFonts();
                ReleaseStagingBitmap();
                _rowScratch = null;
            }
            ReleaseDibResources();
            base.Dispose(disposing);
        }
    }
}
