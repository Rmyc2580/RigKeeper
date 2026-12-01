using System;
using System.Collections.Generic;

namespace PulseGuard
{
    internal static class UiI18n
    {
        public static bool IsEn(AppConfig cfg)
        {
            if (cfg == null || string.IsNullOrEmpty(cfg.Language)) return false;
            return cfg.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsEn(DashboardPayload d)
        {
            return d != null && IsEn(d.Config);
        }

        public static string NormalizeLang(string raw)
        {
            if (!string.IsNullOrEmpty(raw) && raw.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase))
                return "en-US";
            return "zh-CN";
        }

        public static string Pick(bool en, string zh, string enText)
        {
            return en ? enText : zh;
        }

        public static string ThemeShortName(string key, bool en)
        {
            if (!en) return UiTheme.GetThemeShortName(key);
            return UiTheme.IsLightTheme(key) ? "Light" : "Dark";
        }

        public static string ThemeFullLabel(string key, bool en)
        {
            if (!en) return UiTheme.GetThemeFullLabel(key);
            return UiTheme.IsLightTheme(key) ? "Light Mode · Vector Suite" : "Dark Mode · Vector Suite";
        }

        public static string FormatUptime(string rawUptime, bool en)
        {
            if (string.IsNullOrEmpty(rawUptime)) return "";
            if (!en) return rawUptime;
            string s = rawUptime
                .Replace("天 ", "d ")
                .Replace("天", "d ")
                .Replace("小时 ", "h ")
                .Replace("小时", "h ")
                .Replace("分钟", "m")
                .Replace("分 ", "m ")
                .Replace("分", "m")
                .Replace("秒", "s");
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s.Trim();
        }

        public static string FormatHotkeyStatus(string raw, bool en)
        {
            if (string.IsNullOrEmpty(raw) || !en) return raw ?? "";
            if (raw.IndexOf("已就绪") >= 0 || raw.IndexOf("已注册") >= 0) return "Hotkey Ctrl+Shift+O Ready";
            if (raw.IndexOf("被占用") >= 0 || raw.IndexOf("冲突") >= 0) return "Ctrl+Shift+O Occupied";
            if (raw.IndexOf("已关闭") >= 0 || raw.IndexOf("未启用") >= 0) return "Hotkey Off";
            return "Hotkey Ready";
        }

        public static string FormatWindowLabel(string raw, bool en)
        {
            if (string.IsNullOrEmpty(raw)) return en ? "vs prev" : "较上次";
            if (!en) return raw;
            string s = raw
                .Replace("近 ", "Last ")
                .Replace("近", "Last ")
                .Replace(" 天", "d")
                .Replace("天", "d")
                .Replace(" 小时", "h")
                .Replace("小时", "h")
                .Replace("较上次", "vs prev");
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s.Trim();
        }

        public static string FormatTempLiveState(string raw, bool en)
        {
            if (string.IsNullOrEmpty(raw)) return en ? "Live Temp" : "实时监测";
            if (!en) return raw;
            if (raw.IndexOf("休眠") >= 0) return "Sleep Hold";
            if (raw.IndexOf("定检") >= 0 || raw.IndexOf("保持") >= 0) return "Scheduled Hold";
            return "Live Temp";
        }

        public static string SensorName(string key, string zhFallback, bool en)
        {
            if (!en) return zhFallback ?? key;
            switch (key)
            {
                // Tab 2: CPU
                case "cpu_temp": return "CPU Package Temp (Tctl/Tdie)";
                case "cpu_ccd1_temp": return "CPU CCD1 Temp (Tccd1)";
                case "cpu_ccd2_temp": return "CPU CCD2 Temp (Tccd2)";
                case "cpu_power": return "CPU Package Power";
                case "cpu_ccd0_w": return "CPU CCD0 Core Power";
                case "cpu_ccd1_w": return "CPU CCD1 Core Power";
                case "cpu_clock": return "CPU Peak Effective Clock";
                case "cpu_util": return "CPU Total Usage";
                case "cpu_utility": return "CPU Boost Utility";
                case "cpu_vcore": return "CPU Core Voltage (Vcore)";
                case "cpu_vsoc": return "CPU SoC Voltage";

                // Tab 3: GPU
                case "gpu_temp": return "GPU Core Temperature";
                case "gpu_hotspot": return "GPU HotSpot Temperature";
                case "gpu_mem_temp": return "GPU Memory Junction Temp";
                case "gpu_delta": return "GPU HotSpot Delta (ΔT)";
                case "gpu_power": return "GPU Board Power";
                case "gpu_16pin_w": return "16-Pin Input Power";
                case "gpu_pcie_w": return "PCIe Slot Power";
                case "gpu_vddc": return "GPU Core Voltage (VDDC)";
                case "gpu_16pin_v": return "16-Pin Voltage (12V-2x6)";
                case "gpu_util": return "GPU Core Usage";
                case "gpu_mem_util": return "GPU Memory Controller Load";
                case "gpu_clock": return "GPU Core Clock";
                case "gpu_mem_clock": return "GPU Memory Clock";
                case "gpu_vram": return "GPU VRAM Used (Total)";
                case "gpu_vram_app": return "GPU VRAM Dedicated";
                case "gpu_fan1": return "GPU Fan #1 Speed";
                case "gpu_fan2": return "GPU Fan #2 Speed";
                case "gpu_fan3": return "GPU Fan #3 Speed";

                // Tab 4: Cooling & Thermal
                case "aio_pump": return "AIO Pump Speed";
                case "aio_pump_duty": return "AIO Pump Duty";
                case "cpu_fan": return "CPU Radiator Fan Speed";
                case "cpu_fan_duty": return "CPU Radiator Fan Duty";
                case "sys_fan1": return "System Case Fan Speed";
                case "cpu_socket_temp": return "CPU Socket Temperature";
                case "mobo_mos_temp": return "Motherboard VRM Temp (MOS)";
                case "mobo_sys_temp": return "Motherboard System Temp";
                case "mobo_pch_temp": return "Chipset Temperature (PCH)";

                // Tab 5: Memory
                case "ram_used": return "Physical Memory Used";
                case "ram_avail": return "Physical Memory Available";
                case "ram_pct": return "Physical Memory Usage";
                case "dram_vdd": return "DRAM Voltage (VDD)";
                case "smu_mclk": return "DRAM Clock (MCLK)";
                case "smu_uclk": return "Memory Controller Clock (UCLK)";
                case "smu_fclk": return "Infinity Fabric Clock (FCLK)";

                // Tab 7: Power
                case "mobo_12v": return "Motherboard +12V Rail";
                case "mobo_5v": return "Motherboard +5V Rail";
                case "mobo_3v3": return "Motherboard +3.3V Rail";
                case "pwr_vcore": return "CPU Core Voltage (Vcore)";
                case "pwr_vsoc": return "CPU SoC Voltage";
                case "pwr_dram_vdd": return "DRAM Voltage (VDD)";
                case "pwr_gpu_16v": return "GPU 16-Pin Voltage (12V-2x6)";
                case "pwr_cpu_w": return "CPU Package Power";
                case "pwr_gpu_w": return "GPU Board Power";
                case "pwr_gpu_16w": return "GPU 16-Pin Input Power";
                case "sys_dual_pwr": return "CPU + GPU Combined Power";
                case "bat_pct": return "Laptop Battery Charge";
                case "bat_rate_w": return "Battery Charge / Discharge Rate";
                case "bat_cap_wh": return "Battery Full Charge Capacity";

                // Tab 11: Network
                case "net_rx": return "Total Download Rate";
                case "net_tx": return "Total Upload Rate";
                default: return zhFallback ?? key;
            }
        }

        public static string ProfileRowLabel(string rawLabel, bool en)
        {
            if (string.IsNullOrEmpty(rawLabel) || !en) return rawLabel ?? "";
            string s = rawLabel.Trim();
            if (s == "操作系统") return "Operating System";
            if (s == "处理器 (CPU)" || s == "中央处理器") return "Processor (CPU)";
            if (s == "主板型号" || s == "主板") return "Motherboard";
            if (s == "BIOS 版本") return "BIOS Version";
            if (s == "BIOS 发布日期") return "BIOS Date";
            if (s == "独立显卡 (GPU)" || s == "显卡 (GPU)" || s == "独立显卡") return "Graphics (GPU)";
            if (s == "物理内存" || s == "内存") return "Memory";
            if (s.StartsWith("内存 ", StringComparison.Ordinal)) return "Memory " + s.Substring(3).Trim();
            if (s.StartsWith("内存", StringComparison.Ordinal)) return "Memory " + s.Substring(2).Trim();
            if (s.StartsWith("磁盘 ", StringComparison.Ordinal)) return "Disk " + s.Substring(3).Trim();
            if (s.StartsWith("磁盘", StringComparison.Ordinal)) return "Disk " + s.Substring(2).Trim();
            if (s == "显示器") return "Display";
            if (s.StartsWith("显示器 ", StringComparison.Ordinal)) return "Display " + s.Substring(4).Trim();
            if (s == "网络适配器") return "Network";
            if (s.StartsWith("网络适配器 ", StringComparison.Ordinal)) return "Network " + s.Substring(6).Trim();
            if (s == "CPU 散热器" || s.IndexOf("散热器") >= 0) return "CPU Cooler";
            if (s == "电源 (PSU)" || s.IndexOf("电源") >= 0) return "Power Supply";
            if (s == "机箱型号" || s.IndexOf("机箱") >= 0) return "PC Case";
            return s;
        }

        public static string CleanModelForLang(string raw, bool en)
        {
            if (string.IsNullOrEmpty(raw) || !en) return raw ?? "";
            string s = raw;
            if (s.StartsWith("未填写", StringComparison.Ordinal))
            {
                if (s.IndexOf("散热") >= 0 || s.IndexOf("水冷") >= 0) return "Not specified (Click Edit to enter cooler model)";
                if (s.IndexOf("电源") >= 0 || s.IndexOf("瓦数") >= 0) return "Not specified (Click Edit to enter PSU model & wattage)";
                if (s.IndexOf("机箱") >= 0) return "Not specified (Click Edit to enter PC case model)";
                return "Not specified (Click Edit)";
            }

            s = s.Replace("GIGABYTE 技嘉 ", "GIGABYTE ")
                 .Replace("MSI 微星 ", "MSI ")
                 .Replace("微星 MSI ", "MSI ")
                 .Replace("ASUS 华硕 ", "ASUS ")
                 .Replace("ASRock 华擎 ", "ASRock ")
                 .Replace("COLORFUL 七彩虹 ", "COLORFUL ")
                 .Replace("GALAX 影驰 ", "GALAX ")
                 .Replace("ZOTAC 索泰 ", "ZOTAC ")
                 .Replace("SAPPHIRE 蓝宝石 ", "SAPPHIRE ")
                 .Replace("Asgard 阿斯加特 ", "Asgard ")
                 .Replace("KingBank 金百达 ", "KingBank ")
                 .Replace("Kingston 金士顿 ", "Kingston ")
                 .Replace("G.SKILL 芝奇 ", "G.SKILL ")
                 .Replace("Corsair 海盗船 ", "Corsair ")
                 .Replace("九州风神 DeepCool ", "DeepCool ")
                 .Replace("利民 Thermalright ", "Thermalright ")
                 .Replace("瓦尔基里 Valkyrie ", "Valkyrie ")
                 .Replace("海韵 Seasonic ", "Seasonic ")
                 .Replace("振华 SuperFlower ", "SuperFlower ")
                 .Replace("长城 GreatWall ", "Great Wall ")
                 .Replace("联力 Lian Li ", "Lian Li ")
                 .Replace("先马 SAMA ", "SAMA ")
                 .Replace("爱国者 aigo ", "aigo ")
                 .Replace("刀锋钛", "EDGE TI")
                 .Replace("刀锋", "")
                 .Replace("迫击炮", "MORTAR")
                 .Replace("战斧导弹", "TOMAHAWK")
                 .Replace("暗黑", "CARBON")
                 .Replace("(料号识别)", "")
                 .Replace("(2 条装)", "(2 DIMMs)")
                 .Replace("(4 条装)", "(4 DIMMs)")
                 .Replace(" 条装)", " DIMMs)")
                 .Replace("双通道", "Dual-Channel")
                 .Replace("四通道", "Quad-Channel")
                 .Replace("单通道", "Single-Channel")
                 .Replace("Microsoft Windows 11 专业工作站版", "Microsoft Windows 11 Pro for Workstations")
                 .Replace("Microsoft Windows 11 专业版", "Microsoft Windows 11 Pro")
                 .Replace("Microsoft Windows 11 家庭中文版", "Microsoft Windows 11 Home")
                 .Replace("Microsoft Windows 11 家庭版", "Microsoft Windows 11 Home")
                 .Replace("Microsoft Windows 11 企业版", "Microsoft Windows 11 Enterprise")
                 .Replace("Microsoft Windows 10 专业版", "Microsoft Windows 10 Pro")
                 .Replace("Microsoft Windows 10 家庭中文版", "Microsoft Windows 10 Home")
                 .Replace("Microsoft Windows 10 家庭版", "Microsoft Windows 10 Home")
                 .Replace("一体式水冷", "AIO Liquid Cooler")
                 .Replace("风冷散热器", "Air Cooler")
                 .Replace("顶部冷排排风", "Top Radiator Exhaust")
                 .Replace("前部冷排进风", "Front Radiator Intake")
                 .Replace("金牌全模组", "80+ Gold Modular")
                 .Replace("白金全模组", "80+ Platinum Modular")
                 .Replace("钛金全模组", "80+ Titanium Modular")
                 .Replace("(额定 ", "(Rated ")
                 .Replace("中塔风道机箱", "Mid-Tower Airflow Case")
                 .Replace("全塔机箱", "Full-Tower Case")
                 .Replace("前3进后1排", "3x Front Intake / 1x Rear Exhaust")
                 .Replace("无盘符", "Unmounted")
                 .Replace("机械盘", "HDD")
                 .Replace("机械硬盘", "HDD")
                 .Replace("固态盘", "SSD")
                 .Replace("固态硬盘", "SSD")
                 .Replace("已连接", "Connected")
                 .Replace("未连接", "Disconnected");

            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s.Trim();
        }

        public static string TranslateSpecSlotTitle(HardwareSpecItem item, bool en)
        {
            if (item == null) return en ? "Component" : "硬件配件";
            if (!en) return item.Title ?? "硬件配件";
            string k = item.SlotKey ?? "";
            if (string.Equals(k, "cooler", StringComparison.OrdinalIgnoreCase)) return "CPU Cooler";
            if (string.Equals(k, "psu", StringComparison.OrdinalIgnoreCase)) return "Power Supply (PSU)";
            if (string.Equals(k, "chassis", StringComparison.OrdinalIgnoreCase)) return "PC Case";
            return ProfileRowLabel(item.Title, true);
        }

        public static string FormatGpuHudLimitToken(TelemetryPoint pt)
        {
            if (pt == null || (!pt.HasGpuThrottleMask && string.IsNullOrEmpty(pt.GpuThrottleText)))
                return "—";
            ulong m = pt.GpuThrottleMask;
            // NVML bitmask checks (strictly pure English uppercase abbreviations)
            if ((m & 0x0000000000000040UL) != 0UL || (m & 0x0000000000000080UL) != 0UL) return "THRM";
            if ((m & 0x0000000000000004UL) != 0UL || (m & 0x0000000000000010UL) != 0UL) return "PWR";
            if ((m & 0x0000000000000008UL) != 0UL || (m & 0x0000000000000020UL) != 0UL) return "VOLT";
            if ((m & 0x0000000000000100UL) != 0UL) return "SYNC";

            string raw = pt.GpuThrottleText ?? pt.GpuLimitShortToken ?? "";
            if (raw.IndexOf("温度") >= 0 || raw.IndexOf("过热") >= 0 || raw.IndexOf("Therm", StringComparison.OrdinalIgnoreCase) >= 0) return "THRM";
            if (raw.IndexOf("功耗") >= 0 || raw.IndexOf("Power", StringComparison.OrdinalIgnoreCase) >= 0 || raw.IndexOf("Pwr", StringComparison.OrdinalIgnoreCase) >= 0) return "PWR";
            if (raw.IndexOf("电压") >= 0 || raw.IndexOf("Volt", StringComparison.OrdinalIgnoreCase) >= 0) return "VOLT";
            return "OK";
        }
    }
}
