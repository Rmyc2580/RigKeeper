using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;

namespace PulseGuard
{
    /// <summary>
    /// Passive hardware model discovery + user-editable Rig Profile store (`logs\hardware_profile.json`).
    /// Strictly zero physical disk handle opens, zero ATA SMART probes, and zero volume reads on sleeping drives.
    /// </summary>
    public sealed class HardwareProfileCollector
    {
        private const int DefaultPsuWatts = 850;
        private readonly string _profilePath;
        private readonly string _logsDir;
        private readonly object _sync = new object();

        private bool _loadedOverrides;
        private readonly Dictionary<string, HardwareSpecOverride> _overrides = new Dictionary<string, HardwareSpecOverride>(StringComparer.OrdinalIgnoreCase);

        private bool _scannedOnce;
        private string _lastScannedAt = "";
        private readonly Dictionary<string, HardwareSpecItem> _detectedByKey = new Dictionary<string, HardwareSpecItem>(StringComparer.OrdinalIgnoreCase);
        private HardwareProfilePayload _cachedSnapshot;
        private string _cachedTelemetryHintSig = "";

        // Clean single-line records for MSI-Center-style flat hardware profile view
        private string _rawOsLine = "";
        private string _rawBoardModel = "";
        private string _rawBiosVer = "";
        private string _rawBiosDate = "";
        private string _rawCpuFull = "";
        private readonly List<string> _rawRamSticks = new List<string>();
        private readonly List<KeyValuePair<int, string>> _rawDiskDrives = new List<KeyValuePair<int, string>>();
        private readonly List<string> _rawGpuAdapters = new List<string>();
        private string _rawDisplayLine = "";
        private string _rawNetLine = "";

        public static readonly string[] OrderedSlotKeys = new string[]
        {
            "cpu", "mobo", "gpu", "ram", "storage", "display_net",
            "cooler", "psu", "chassis"
        };

        public static bool IsEditableManualSlotKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string k = key.Trim();
            return string.Equals(k, "cooler", StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, "psu", StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, "chassis", StringComparison.OrdinalIgnoreCase);
        }

        public HardwareProfileCollector(string logsDir)
        {
            _logsDir = logsDir ?? "";
            _profilePath = !string.IsNullOrEmpty(_logsDir) ? Path.Combine(_logsDir, "hardware_profile.json") : "";
        }

        private static ManagementObjectSearcher CreateBoundedWmiSearcher(string scopePath, string wql)
        {
            EnumerationOptions opts = new EnumerationOptions();
            opts.Timeout = TimeSpan.FromSeconds(4);
            opts.ReturnImmediately = true;
            opts.Rewindable = false;
            return new ManagementObjectSearcher(new ManagementScope(scopePath), new ObjectQuery(wql), opts);
        }

        private void EnsureOverridesLoadedUnderLock()
        {
            if (_loadedOverrides) return;
            _loadedOverrides = true;
            if (string.IsNullOrEmpty(_profilePath) || !File.Exists(_profilePath)) return;

            try
            {
                FileInfo fi = new FileInfo(_profilePath);
                if (fi.Length <= 0 || fi.Length > 256 * 1024) return;
                string raw = File.ReadAllText(_profilePath, Encoding.UTF8);
                HardwareProfileStore store = LiteJson.Deserialize<HardwareProfileStore>(raw);
                if (store == null || store.SchemaVersion != 1 || store.Overrides == null) return;

                for (int i = 0; i < store.Overrides.Count && i < 16; i++)
                {
                    HardwareSpecOverride ov = store.Overrides[i];
                    if (ov == null || string.IsNullOrEmpty(ov.SlotKey) || !IsEditableManualSlotKey(ov.SlotKey)) continue;
                    HardwareSpecOverride clean = new HardwareSpecOverride();
                    clean.SlotKey = ov.SlotKey.Trim();
                    clean.CustomModel = SanitizeText(ov.CustomModel, 160);
                    clean.CustomNote = SanitizeText(ov.CustomNote, 240);
                    clean.RatedWatts = NormalizeWatts(ov.RatedWatts);
                    clean.UpdatedAt = SanitizeText(ov.UpdatedAt, 32);
                    if (!string.IsNullOrEmpty(clean.CustomModel) || !string.IsNullOrEmpty(clean.CustomNote) || clean.RatedWatts > 0)
                    {
                        _overrides[clean.SlotKey] = clean;
                    }
                }
            }
            catch { }
        }

        private bool SaveOverridesUnderLock()
        {
            if (string.IsNullOrEmpty(_profilePath)) return false;
            try
            {
                Program.EnsureRestrictedLogsDirectoryAcl(_logsDir);
                HardwareProfileStore store = new HardwareProfileStore();
                store.SchemaVersion = 1;
                store.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                store.Overrides = new List<HardwareSpecOverride>();
                for (int i = 0; i < OrderedSlotKeys.Length; i++)
                {
                    HardwareSpecOverride ov;
                    if (_overrides.TryGetValue(OrderedSlotKeys[i], out ov) && ov != null)
                    {
                        store.Overrides.Add(ov);
                    }
                }

                string json = LiteJson.Serialize(store);
                string tmp = _profilePath + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                if (File.Exists(_profilePath))
                {
                    string bak = _profilePath + ".bak";
                    File.Replace(tmp, _profilePath, bak, true);
                    try { if (File.Exists(bak)) File.Delete(bak); } catch { }
                }
                else
                {
                    File.Move(tmp, _profilePath);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsKnownSlotKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < OrderedSlotKeys.Length; i++)
            {
                if (string.Equals(OrderedSlotKeys[i], key.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string SanitizeText(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string clean = s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
            if (clean.Length > maxLen) clean = clean.Substring(0, maxLen).Trim();
            return clean;
        }

        private static int NormalizeWatts(int w)
        {
            if (w <= 0) return 0;
            if (w < 250) return 250;
            if (w > 2500) return 2500;
            return w;
        }

        public bool SaveSlotOverride(string slotKey, string customModel, string customNote, int ratedWatts)
        {
            // Auto-detectable items and removed legacy slots are strictly read-only
            if (!IsEditableManualSlotKey(slotKey)) return false;
            lock (_sync)
            {
                EnsureOverridesLoadedUnderLock();
                HardwareSpecOverride prevOv;
                bool hadPrev = _overrides.TryGetValue(slotKey, out prevOv);

                string cleanModel = SanitizeText(customModel, 160);
                string cleanNote = SanitizeText(customNote, 240);
                int cleanWatts = string.Equals(slotKey, "psu", StringComparison.OrdinalIgnoreCase) ? NormalizeWatts(ratedWatts) : 0;

                if (string.IsNullOrEmpty(cleanModel) && string.IsNullOrEmpty(cleanNote) && cleanWatts <= 0)
                {
                    _overrides.Remove(slotKey);
                }
                else
                {
                    HardwareSpecOverride ov = new HardwareSpecOverride();
                    ov.SlotKey = slotKey;
                    ov.CustomModel = cleanModel;
                    ov.CustomNote = cleanNote;
                    ov.RatedWatts = cleanWatts;
                    ov.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                    _overrides[slotKey] = ov;
                }

                if (!SaveOverridesUnderLock())
                {
                    // Roll back in-memory mutation if disk persistence failed!
                    if (hadPrev && prevOv != null) _overrides[slotKey] = prevOv;
                    else _overrides.Remove(slotKey);
                    return false;
                }
                _cachedSnapshot = null;
                return true;
            }
        }

        public void RefreshAutoDetection(TelemetryPoint latestPt)
        {
            Dictionary<string, HardwareSpecItem> next = new Dictionary<string, HardwareSpecItem>(StringComparer.OrdinalIgnoreCase);

            string osLine = DetectOsSummaryLine();
            string cpuFull;
            next["cpu"] = DetectCpuSlot(out cpuFull);
            string boardMdl, biosV, biosD;
            next["mobo"] = DetectMotherboardSlot(latestPt, out boardMdl, out biosV, out biosD);
            List<string> gpuLines;
            next["gpu"] = DetectGpuSlot(latestPt, out gpuLines);
            List<string> ramLines;
            next["ram"] = DetectRamSlot(out ramLines);
            List<KeyValuePair<int, string>> diskLines;
            next["storage"] = DetectStorageSlot(out diskLines);
            string dispLine, netLine;
            next["display_net"] = DetectDisplayAndNetSlot(out dispLine, out netLine);

            // Manual DIY slots with live passive telemetry hints (strictly non-chip items only; case fans are not listed separately)
            next["cooler"] = BuildManualSlot("cooler", "散热", "CPU 散热器", BuildCoolerHint(latestPt));
            next["psu"] = BuildManualSlot("psu", "电源", "电源 (PSU)", BuildPsuHint(latestPt));
            next["chassis"] = BuildManualSlot("chassis", "机箱", "机箱箱体", "机箱无电子识别芯片，点击右侧按钮补充具体箱体型号与风道布局");

            string ts = DateTime.Now.ToString("HH:mm:ss");
            lock (_sync)
            {
                EnsureOverridesLoadedUnderLock();
                _detectedByKey.Clear();
                foreach (KeyValuePair<string, HardwareSpecItem> kv in next)
                {
                    _detectedByKey[kv.Key] = kv.Value;
                }
                _rawOsLine = osLine;
                _rawCpuFull = cpuFull;
                _rawBoardModel = boardMdl;
                _rawBiosVer = biosV;
                _rawBiosDate = biosD;
                _rawGpuAdapters.Clear();
                _rawGpuAdapters.AddRange(gpuLines);
                _rawRamSticks.Clear();
                _rawRamSticks.AddRange(ramLines);
                _rawDiskDrives.Clear();
                _rawDiskDrives.AddRange(diskLines);
                _rawDisplayLine = dispLine;
                _rawNetLine = netLine;
                _lastScannedAt = ts;
                _scannedOnce = true;
                _cachedSnapshot = null;
            }
        }

        private static string ComputeTelemetryHintSignature(TelemetryPoint pt, bool scannedOnce)
        {
            if (pt == null) return scannedOnce ? "1:null" : "0:null";
            // Include every exact live value rendered in BuildCoolerHint / BuildPsuHint / BuildCaseFanHint / FlatRows so cached snapshots can never go stale
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}:{2}|{3}:{4}|{5}:{6}:{7}|{8}:{9:0.000}|{10}:{11:0.00}|{12}:{13:0.00}",
                scannedOnce ? 1 : 0,
                pt.HasAioPump ? 1 : 0, pt.AioPumpRpm,
                pt.HasCpuFan ? 1 : 0, pt.CpuFanRpm,
                pt.HasSuperIo ? 1 : 0, pt.ActiveSysFanCount, pt.SysFanMaxRpm,
                pt.HasMobo12V ? 1 : 0, pt.Mobo12V,
                pt.HasMobo5V ? 1 : 0, pt.Mobo5V,
                pt.HasMobo3V3 ? 1 : 0, pt.Mobo3V3);
        }

        public HardwareProfilePayload GetSnapshot(TelemetryPoint latestPt)
        {
            lock (_sync)
            {
                EnsureOverridesLoadedUnderLock();
                string curHintSig = ComputeTelemetryHintSignature(latestPt, _scannedOnce);
                if (_cachedSnapshot != null && _cachedTelemetryHintSig == curHintSig)
                {
                    return _cachedSnapshot;
                }
                if (!_scannedOnce && _detectedByKey.Count == 0)
                {
                    // Populate lightweight placeholders until background WMI scan completes
                    _detectedByKey["cpu"] = BuildPlaceholder("cpu", "CPU", "中央处理器", Program.GetCpuDisplayName());
                    _detectedByKey["mobo"] = BuildPlaceholder("mobo", "主板", "主板与固件", "正在识别 SMBIOS 主板信息...");
                    _detectedByKey["gpu"] = BuildPlaceholder("gpu", "显卡", "独立显卡", latestPt != null ? latestPt.GpuName : "正在识别显卡信息...");
                    _detectedByKey["ram"] = BuildPlaceholder("ram", "内存", "系统内存", "正在识别内存条槽位与料号...");
                    _detectedByKey["storage"] = BuildPlaceholder("storage", "硬盘", "存储设备", "正在被动读取存储拓扑...");
                    _detectedByKey["display_net"] = BuildPlaceholder("display_net", "外设", "显示器与网络", "正在读取 EDID 与网卡信息...");
                    _detectedByKey["cooler"] = BuildManualSlot("cooler", "散热", "CPU 散热器", BuildCoolerHint(latestPt));
                    _detectedByKey["psu"] = BuildManualSlot("psu", "电源", "电源 (PSU)", BuildPsuHint(latestPt));
                    _detectedByKey["chassis"] = BuildManualSlot("chassis", "机箱", "机箱箱体", "机箱无电子识别芯片，点击右侧按钮补充具体箱体型号");
                }

                if (latestPt != null)
                {
                    // Keep dynamic telemetry hints on manual slots fresh in memory both before and after WMI scan completes
                    HardwareSpecItem cItem;
                    if (_detectedByKey.TryGetValue("cooler", out cItem) && cItem != null) cItem.AutoDetail = BuildCoolerHint(latestPt);
                    HardwareSpecItem pItem;
                    if (_detectedByKey.TryGetValue("psu", out pItem) && pItem != null) pItem.AutoDetail = BuildPsuHint(latestPt);
                }

                HardwareProfilePayload res = new HardwareProfilePayload();
                res.LastScannedAt = _lastScannedAt;
                res.EffectivePsuWatts = DefaultPsuWatts;
                res.HasUserPsuWatts = false;
                res.Items = new List<HardwareSpecItem>(OrderedSlotKeys.Length);

                for (int i = 0; i < OrderedSlotKeys.Length; i++)
                {
                    string key = OrderedSlotKeys[i];
                    HardwareSpecItem baseItem;
                    if (!_detectedByKey.TryGetValue(key, out baseItem) || baseItem == null) continue;
                    HardwareSpecItem merged = baseItem.Clone();
                    HardwareSpecOverride ov;
                    if (_overrides.TryGetValue(key, out ov) && ov != null)
                    {
                        merged.HasUserOverride = !string.IsNullOrEmpty(ov.CustomModel) || !string.IsNullOrEmpty(ov.CustomNote) || ov.RatedWatts > 0;
                        merged.UserModel = ov.CustomModel ?? "";
                        merged.UserNote = ov.CustomNote ?? "";
                        merged.RatedWatts = ov.RatedWatts;
                        if (merged.HasUserOverride && !merged.IsAutoDetectable && !string.IsNullOrEmpty(merged.AutoDetail))
                        {
                            merged.AutoDetail = merged.AutoDetail
                                .Replace(" · 无型号芯片，可手动补充", "")
                                .Replace(" · 可补充电源型号与额定瓦数", "")
                                .Replace(" · 可补充风扇型号与进排风数量", "")
                                .Replace("机箱无电子识别芯片，点击右侧按钮补充具体箱体型号", "")
                                .Trim();
                        }
                        if (string.Equals(key, "psu", StringComparison.OrdinalIgnoreCase) && ov.RatedWatts >= 250)
                        {
                            res.EffectivePsuWatts = ov.RatedWatts;
                            res.HasUserPsuWatts = true;
                        }
                    }
                    res.Items.Add(merged);
                }

                res.FlatRows = BuildFlatRowsUnderLock(res.Items, latestPt);
                _cachedTelemetryHintSig = curHintSig;
                _cachedSnapshot = res;
                return res;
            }
        }

        private List<HardwareLineEntry> BuildFlatRowsUnderLock(List<HardwareSpecItem> mergedItems, TelemetryPoint latestPt)
        {
            Dictionary<string, HardwareSpecItem> byKey = new Dictionary<string, HardwareSpecItem>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < mergedItems.Count; i++)
            {
                byKey[mergedItems[i].SlotKey] = mergedItems[i];
            }

            List<HardwareLineEntry> rows = new List<HardwareLineEntry>(20);
            AddFlatRow(rows, "操作系统", !string.IsNullOrEmpty(_rawOsLine) ? _rawOsLine : DetectOsSummaryLine(), "display_net", "", false);

            HardwareSpecItem moboIt;
            byKey.TryGetValue("mobo", out moboIt);
            string boardVal = !string.IsNullOrEmpty(_rawBoardModel) ? _rawBoardModel : (moboIt != null ? moboIt.AutoModel : "识别中...");
            AddFlatRow(rows, "主板型号", boardVal, "mobo", "", false);

            if (!string.IsNullOrEmpty(_rawBiosVer))
                AddFlatRow(rows, "BIOS 版本", _rawBiosVer, "mobo", "", false);
            if (!string.IsNullOrEmpty(_rawBiosDate))
                AddFlatRow(rows, "BIOS 发布日期", _rawBiosDate, "mobo", "", false);

            HardwareSpecItem cpuIt;
            byKey.TryGetValue("cpu", out cpuIt);
            string cpuVal = !string.IsNullOrEmpty(_rawCpuFull) ? _rawCpuFull : (cpuIt != null && !string.IsNullOrEmpty(cpuIt.AutoModel) ? cpuIt.AutoModel : Program.GetCpuDisplayName());
            AddFlatRow(rows, "CPU", cpuVal, "cpu", "", false);

            if (_rawRamSticks.Count > 0)
            {
                for (int i = 0; i < _rawRamSticks.Count; i++)
                {
                    AddFlatRow(rows, "内存 " + (i + 1), _rawRamSticks[i], "ram", "", false);
                }
            }
            else
            {
                HardwareSpecItem ramIt;
                byKey.TryGetValue("ram", out ramIt);
                AddFlatRow(rows, "内存", ramIt != null && !string.IsNullOrEmpty(ramIt.AutoModel) ? ramIt.AutoModel : "识别中...", "ram", "", false);
            }

            if (_rawDiskDrives.Count > 0)
            {
                for (int i = 0; i < _rawDiskDrives.Count; i++)
                {
                    AddFlatRow(rows, "磁盘 " + _rawDiskDrives[i].Key, _rawDiskDrives[i].Value, "storage", "", false);
                }
            }
            else
            {
                HardwareSpecItem stoIt;
                byKey.TryGetValue("storage", out stoIt);
                AddFlatRow(rows, "存储磁盘", stoIt != null && !string.IsNullOrEmpty(stoIt.AutoModel) ? stoIt.AutoModel : "识别中...", "storage", "", false);
            }

            HardwareSpecItem gpuIt;
            byKey.TryGetValue("gpu", out gpuIt);
            if (_rawGpuAdapters.Count > 0)
            {
                for (int i = 0; i < _rawGpuAdapters.Count; i++)
                {
                    string lbl = _rawGpuAdapters.Count == 1 ? "GPU" : ("GPU " + (i + 1));
                    AddFlatRow(rows, lbl, _rawGpuAdapters[i], "gpu", "", false);
                }
            }
            else
            {
                AddFlatRow(rows, "GPU", gpuIt != null && !string.IsNullOrEmpty(gpuIt.AutoModel) ? gpuIt.AutoModel : "识别中...", "gpu", "", false);
            }

            if (!string.IsNullOrEmpty(_rawDisplayLine))
                AddFlatRow(rows, "显示器", _rawDisplayLine, "display_net", "", false);
            if (!string.IsNullOrEmpty(_rawNetLine))
                AddFlatRow(rows, "网络适配器", _rawNetLine, "nic", "", false);

            // 3 Non-Detectable Manual DIY Slots Only (Cooler, PSU, Chassis — Case Fans no longer listed separately)
            string[] diyKeys = new string[] { "cooler", "psu", "chassis" };
            string[] diyLabels = new string[] { "CPU 散热器", "电源 (PSU)", "机箱型号" };
            for (int i = 0; i < diyKeys.Length; i++)
            {
                HardwareSpecItem diy;
                if (!byKey.TryGetValue(diyKeys[i], out diy) || diy == null) continue;
                bool missing = !diy.HasUserOverride || string.IsNullOrEmpty(diy.EffectiveModel);
                string val = diy.EffectiveModel;
                if (diyKeys[i] == "psu" && diy.RatedWatts >= 250 && !string.IsNullOrEmpty(val) && val.IndexOf(diy.RatedWatts.ToString(), StringComparison.OrdinalIgnoreCase) < 0)
                {
                    val += " (" + diy.RatedWatts + "W)";
                }
                if (!string.IsNullOrEmpty(diy.UserNote) && !string.IsNullOrEmpty(val))
                {
                    val += "  ·  " + diy.UserNote;
                }
                if (string.IsNullOrEmpty(val))
                {
                    if (diyKeys[i] == "cooler" && latestPt != null && latestPt.HasAioPump)
                        val = string.Format("未填写具体型号（水泵 {0} RPM 在线）", latestPt.AioPumpRpm);
                    else
                        val = "未填写（无电子芯片，点击右侧补充）";
                }
                AddFlatRow(rows, diyLabels[i], val, diyKeys[i], diyKeys[i], missing);
            }

            return rows;
        }

        private static void AddFlatRow(List<HardwareLineEntry> list, string label, string val, string iconSlot, string editKey, bool missingManual)
        {
            HardwareLineEntry e = new HardwareLineEntry();
            e.Label = label;
            e.Value = val ?? "";
            e.IconSlot = iconSlot ?? "cpu";
            e.EditSlotKey = editKey ?? "";
            e.IsMissingManual = missingManual;
            list.Add(e);
        }

        private static string DetectOsSummaryLine()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey rk = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (rk != null)
                    {
                        string prod = rk.GetValue("ProductName") as string ?? "Microsoft Windows";
                        string dispVer = rk.GetValue("DisplayVersion") as string ?? "";
                        string buildStr = rk.GetValue("CurrentBuildNumber") as string ?? "";
                        int buildNum;
                        if (int.TryParse(buildStr, out buildNum) && buildNum >= 22000)
                        {
                            prod = prod.Replace("Windows 10", "Windows 11");
                        }
                        prod = prod.Replace(" Pro", " 专业版").Replace(" Home", " 家庭版").Replace(" Enterprise", " 企业版");
                        if (!prod.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase))
                            prod = "Microsoft " + prod;
                        string arch = Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit";
                        return !string.IsNullOrEmpty(dispVer)
                            ? string.Format("{0} {1} ({2})", prod, arch, dispVer)
                            : string.Format("{0} {1}", prod, arch);
                    }
                }
            }
            catch { }
            return Environment.OSVersion.VersionString;
        }

        public string ExportProfileMarkdown(TelemetryPoint latestPt)
        {
            try
            {
                Program.EnsureRestrictedLogsDirectoryAcl(_logsDir);
                HardwareProfilePayload snap = GetSnapshot(latestPt);
                string fileName = "整机硬件档案_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".md";
                string fullPath = Path.Combine(_logsDir, fileName);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# RigKeeper 整机硬件型号档案");
                sb.AppendLine();
                sb.AppendLine("- **导出时间**：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine();
                sb.AppendLine("| 类别 | 部件名称 | 型号规格 | 详细参数 / 备注 | 来源状态 |");
                sb.AppendLine("| :---: | :--- | :--- | :--- | :---: |");
                if (snap.Items != null)
                {
                    for (int i = 0; i < snap.Items.Count; i++)
                    {
                        HardwareSpecItem it = snap.Items[i];
                        string model = !string.IsNullOrEmpty(it.EffectiveModel) ? it.EffectiveModel : "*(未补充)*";
                        if (it.SlotKey == "psu" && it.RatedWatts > 0 && model.IndexOf("W", StringComparison.OrdinalIgnoreCase) < 0)
                            model += " (" + it.RatedWatts + "W)";
                        string detail = !string.IsNullOrEmpty(it.UserNote)
                            ? (it.AutoDetail + " | 备注: " + it.UserNote)
                            : (it.AutoDetail ?? "");
                        string src = it.HasUserOverride ? "用户补充/修订" : it.AutoConfidence;
                        sb.AppendLine(string.Format("| {0} | {1} | {2} | {3} | {4} |",
                            it.CategoryTag, it.Title, model.Replace("|", "/"), detail.Replace("|", "/"), src));
                    }
                }
                File.WriteAllText(fullPath, sb.ToString(), Encoding.UTF8);
                return fullPath;
            }
            catch
            {
                return "";
            }
        }

        private static HardwareSpecItem BuildPlaceholder(string key, string tag, string title, string model)
        {
            HardwareSpecItem it = new HardwareSpecItem();
            it.SlotKey = key;
            it.CategoryTag = tag;
            it.Title = title;
            it.IsAutoDetectable = true;
            it.HasAutoValue = !string.IsNullOrEmpty(model);
            it.AutoModel = model ?? "";
            it.AutoDetail = "";
            it.AutoConfidence = "自动识别";
            return it;
        }

        private static HardwareSpecItem BuildManualSlot(string key, string tag, string title, string liveHint)
        {
            HardwareSpecItem it = new HardwareSpecItem();
            it.SlotKey = key;
            it.CategoryTag = tag;
            it.Title = title;
            it.IsAutoDetectable = false;
            it.HasAutoValue = false;
            it.AutoModel = "";
            it.AutoDetail = liveHint ?? "";
            it.AutoConfidence = "待手动补充";
            return it;
        }

        private static string BuildCoolerHint(TelemetryPoint pt)
        {
            if (pt != null && pt.HasAioPump)
                return string.Format("实时感知水冷水泵 PUMP_SYS1 ({0} RPM) 与 CPU_FAN1 ({1} RPM) 在线 · 无型号芯片，可手动补充", pt.AioPumpRpm, pt.CpuFanRpm);
            if (pt != null && pt.HasCpuFan)
                return string.Format("实时感知散热风扇 CPU_FAN1 ({0} RPM) 在线 · 无型号芯片，可手动补充", pt.CpuFanRpm);
            return "散热器无电子识别芯片，点击右侧按钮补充具体水冷或风冷型号";
        }

        private static string BuildPsuHint(TelemetryPoint pt)
        {
            if (pt != null && pt.HasMobo12V)
                return string.Format("板载监测点 +12V={0:0.000}V / +5V={1:0.00}V / +3.3V={2:0.00}V · 可补充电源型号与额定瓦数", pt.Mobo12V, pt.Mobo5V, pt.Mobo3V3);
            return "消费级电源无 SMBus 识别接口，点击补充电源型号与额定瓦数（用于首页功耗标尺参考）";
        }

        private static string BuildCaseFanHint(TelemetryPoint pt)
        {
            if (pt != null && pt.HasSuperIo && pt.ActiveSysFanCount > 0)
                return string.Format("实时感知 {0} 路 SYS_FAN 风道测速信号 ({1} RPM) · 可补充风扇型号与进排风数量", pt.ActiveSysFanCount, pt.SysFanMaxRpm);
            return "风扇无电子识别芯片，点击补充风扇型号、尺寸与进排风数量";
        }

        private static HardwareSpecItem DetectCpuSlot(out string cpuFullLine)
        {
            cpuFullLine = Program.GetCpuDisplayName();
            HardwareSpecItem it = BuildPlaceholder("cpu", "CPU", "中央处理器", Program.GetCpuDisplayName());
            try
            {
                using (ManagementObjectSearcher s = CreateBoundedWmiSearcher(@"root\CIMV2",
                    "SELECT Name, SocketDesignation, NumberOfCores, NumberOfLogicalProcessors, L2CacheSize, L3CacheSize FROM Win32_Processor"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            string origName = m["Name"] != null ? m["Name"].ToString().Trim() : Program.GetCpuDisplayName();
                            while (origName.Contains("  ")) origName = origName.Replace("  ", " ");
                            cpuFullLine = origName;
                            string rawName = origName.Replace("(R)", "").Replace("(TM)", "").Replace("16-Core Processor", "").Replace("12-Core Processor", "").Replace("8-Core Processor", "").Trim();
                            while (rawName.Contains("  ")) rawName = rawName.Replace("  ", " ");
                            int cores = m["NumberOfCores"] != null ? Convert.ToInt32(m["NumberOfCores"]) : 0;
                            int threads = m["NumberOfLogicalProcessors"] != null ? Convert.ToInt32(m["NumberOfLogicalProcessors"]) : 0;
                            int l2KB = m["L2CacheSize"] != null ? Convert.ToInt32(m["L2CacheSize"]) : 0;
                            int l3KB = m["L3CacheSize"] != null ? Convert.ToInt32(m["L3CacheSize"]) : 0;
                            string sock = m["SocketDesignation"] != null ? m["SocketDesignation"].ToString().Trim() : "";

                            it.AutoModel = rawName;
                            it.HasAutoValue = true;
                            List<string> parts = new List<string>();
                            if (!string.IsNullOrEmpty(sock)) parts.Add("接口 " + sock);
                            if (cores > 0 && threads > 0) parts.Add(string.Format("{0} 核 {1} 线程", cores, threads));
                            if (l2KB > 0 && l3KB > 0) parts.Add(string.Format("L2 {0} MB + L3 {1} MB", l2KB / 1024, l3KB / 1024));
                            it.AutoDetail = string.Join(" · ", parts.ToArray());
                            it.AutoConfidence = "SMBIOS 实测";
                            break;
                        }
                    }
                }
            }
            catch { }
            return it;
        }

        private static HardwareSpecItem DetectMotherboardSlot(TelemetryPoint pt, out string boardModelLine, out string biosVerLine, out string biosDateLine)
        {
            boardModelLine = "";
            biosVerLine = "";
            biosDateLine = "";
            HardwareSpecItem it = BuildPlaceholder("mobo", "主板", "主板与固件", "");
            string mfg = "", prod = "", ver = "", biosVer = "", biosDate = "";
            try
            {
                using (ManagementObjectSearcher s = CreateBoundedWmiSearcher(@"root\CIMV2",
                    "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            mfg = m["Manufacturer"] != null ? m["Manufacturer"].ToString().Trim() : "";
                            prod = m["Product"] != null ? m["Product"].ToString().Trim() : "";
                            ver = m["Version"] != null ? m["Version"].ToString().Trim() : "";
                            break;
                        }
                    }
                }
            }
            catch { }

            try
            {
                using (ManagementObjectSearcher s = CreateBoundedWmiSearcher(@"root\CIMV2",
                    "SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            biosVer = m["SMBIOSBIOSVersion"] != null ? m["SMBIOSBIOSVersion"].ToString().Trim() : "";
                            string rawDt = m["ReleaseDate"] != null ? m["ReleaseDate"].ToString().Trim() : "";
                            if (rawDt.Length >= 8)
                            {
                                biosDate = rawDt.Substring(4, 2) + "/" + rawDt.Substring(6, 2) + "/" + rawDt.Substring(0, 4);
                            }
                            break;
                        }
                    }
                }
            }
            catch { }

            string shortMfg = ShortenBoardVendor(mfg);
            string fullBoard = prod;
            if (!string.IsNullOrEmpty(shortMfg) && !string.IsNullOrEmpty(prod) && prod.IndexOf(shortMfg, StringComparison.OrdinalIgnoreCase) < 0)
            {
                fullBoard = shortMfg + " " + prod;
            }
            boardModelLine = !string.IsNullOrEmpty(prod) ? prod : fullBoard;
            biosVerLine = biosVer;
            biosDateLine = biosDate;

            it.AutoModel = !string.IsNullOrEmpty(fullBoard) ? fullBoard : "标准桌面主板";
            it.HasAutoValue = !string.IsNullOrEmpty(fullBoard);

            List<string> det = new List<string>();
            if (!string.IsNullOrEmpty(ver) && ver != "Default string") det.Add("PCB Ver " + ver);
            if (!string.IsNullOrEmpty(biosVer)) det.Add("BIOS " + biosVer + (!string.IsNullOrEmpty(biosDate) ? (" (" + biosDate + ")") : ""));
            if (pt != null && pt.HasSuperIo && !string.IsNullOrEmpty(pt.SuperIoChipName)) det.Add("监控芯片 " + pt.SuperIoChipName);
            it.AutoDetail = string.Join(" · ", det.ToArray());
            it.AutoConfidence = "SMBIOS 实测";
            return it;
        }

        private static HardwareSpecItem DetectGpuSlot(TelemetryPoint pt, out List<string> gpuLines)
        {
            gpuLines = new List<string>();
            HardwareSpecItem it = BuildPlaceholder("gpu", "显卡", "独立显卡", pt != null ? pt.GpuName : "");
            try
            {
                using (ManagementObjectSearcher s = CreateBoundedWmiSearcher(@"root\CIMV2",
                    "SELECT Name, DriverVersion, PNPDeviceID, VideoModeDescription, CurrentRefreshRate FROM Win32_VideoController"))
                using (ManagementObjectCollection col = s.Get())
                {
                    string bestName = "";
                    string bestDrv = "";
                    string bestPnp = "";
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            string nm = m["Name"] != null ? m["Name"].ToString().Trim() : "";
                            string pnp = m["PNPDeviceID"] != null ? m["PNPDeviceID"].ToString().Trim() : "";
                            if (string.IsNullOrEmpty(nm)) continue;
                            bool isPhysicalPci = pnp.StartsWith("PCI\\VEN_", StringComparison.OrdinalIgnoreCase);
                            if (isPhysicalPci)
                            {
                                string subTmp;
                                string bnd = LookupPciSubsysBrand(pnp, out subTmp);
                                string dispGpu = (!string.IsNullOrEmpty(bnd) && nm.IndexOf(bnd, StringComparison.OrdinalIgnoreCase) < 0)
                                    ? (bnd + " " + nm)
                                    : nm;
                                if (pt != null && pt.GpuVramTotalMB >= 512 && (pnp.IndexOf("VEN_10DE", StringComparison.OrdinalIgnoreCase) >= 0 || pnp.IndexOf("VEN_1002", StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    dispGpu += string.Format(" ({0:0} GB)", Math.Round(pt.GpuVramTotalMB / 1024.0));
                                }
                                if (!gpuLines.Contains(dispGpu)) gpuLines.Add(dispGpu);
                            }
                            if (!isPhysicalPci && !string.IsNullOrEmpty(bestName)) continue;
                            bestName = nm;
                            bestDrv = m["DriverVersion"] != null ? m["DriverVersion"].ToString().Trim() : "";
                            bestPnp = pnp;
                        }
                    }

                    if (!string.IsNullOrEmpty(bestName))
                    {
                        string subsysRaw;
                        string aicBrand = LookupPciSubsysBrand(bestPnp, out subsysRaw);
                        string modelTitle = bestName;
                        if (!string.IsNullOrEmpty(aicBrand) && modelTitle.IndexOf(aicBrand, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            modelTitle = aicBrand + " " + modelTitle;
                        }
                        it.AutoModel = modelTitle;
                        it.HasAutoValue = true;

                        List<string> det = new List<string>();
                        if (pt != null && pt.GpuVramTotalMB >= 512)
                            det.Add(string.Format("显存 {0:0} GB", Math.Round(pt.GpuVramTotalMB / 1024.0)));
                        if (!string.IsNullOrEmpty(subsysRaw))
                            det.Add("PCI SUBSYS " + subsysRaw);
                        if (!string.IsNullOrEmpty(bestDrv))
                            det.Add("驱动 " + FormatNvidiaOrGenericDriver(bestName, bestDrv));
                        if (pt != null && pt.GpuPcieGen > 0 && pt.GpuMaxPcieWidth > 0)
                            det.Add(string.Format("接口支持 ×{0} (当前 Gen{1}×{2})", pt.GpuMaxPcieWidth, pt.GpuPcieGen, pt.GpuPcieWidth));

                        it.AutoDetail = string.Join(" · ", det.ToArray());
                        it.AutoConfidence = !string.IsNullOrEmpty(aicBrand) ? "PCI 子系统实测" : "驱动实测";
                    }
                }
            }
            catch { }
            return it;
        }

        private static HardwareSpecItem DetectRamSlot(out List<string> ramLines)
        {
            ramLines = new List<string>();
            HardwareSpecItem it = BuildPlaceholder("ram", "内存", "系统内存", "");
            long totalBytes = 0;
            int count = 0;
            int speed = 0;
            string ddrType = Program.GetRamTypeName();
            List<string> slots = new List<string>();
            string firstPart = "";
            string firstMfg = "";

            try
            {
                using (ManagementObjectSearcher s = CreateBoundedWmiSearcher(@"root\CIMV2",
                    "SELECT DeviceLocator, Manufacturer, PartNumber, Capacity, ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            count++;
                            long cap = m["Capacity"] != null ? Convert.ToInt64(m["Capacity"]) : 0L;
                            totalBytes += cap;
                            int clk = m["ConfiguredClockSpeed"] != null ? Convert.ToInt32(m["ConfiguredClockSpeed"]) : 0;
                            if (clk <= 0 && m["Speed"] != null) clk = Convert.ToInt32(m["Speed"]);
                            if (clk > speed) speed = clk;

                            string loc = m["DeviceLocator"] != null ? m["DeviceLocator"].ToString().Trim() : ("Slot#" + count);
                            string pn = m["PartNumber"] != null ? m["PartNumber"].ToString().Trim() : "";
                            string mfg = m["Manufacturer"] != null ? m["Manufacturer"].ToString().Trim() : "";
                            if (string.IsNullOrEmpty(firstPart) && !string.IsNullOrEmpty(pn)) firstPart = pn;
                            if (string.IsNullOrEmpty(firstMfg) && !string.IsNullOrEmpty(mfg) && !string.Equals(mfg, "Unknown", StringComparison.OrdinalIgnoreCase))
                                firstMfg = mfg;

                            string stickBrand = (!string.IsNullOrEmpty(mfg) && !string.Equals(mfg, "Unknown", StringComparison.OrdinalIgnoreCase))
                                ? mfg
                                : InferRamBrandFromPartNumber(pn).Replace("(料号识别)", "").Replace(" 阿斯加特", "").Trim();
                            double stickGiB = cap / 1073741824.0;
                            string stickLine = string.Format("{0}{1}{2}{3} {4:0}GB",
                                !string.IsNullOrEmpty(stickBrand) ? (stickBrand + " ") : "",
                                !string.IsNullOrEmpty(pn) ? (pn + " ") : "",
                                ddrType,
                                clk > 0 ? ("-" + clk) : "",
                                stickGiB).Trim();
                            ramLines.Add(stickLine);
                            slots.Add(string.Format("{0} ({1:0}GB)", loc, stickGiB));
                        }
                    }
                }
            }
            catch { }

            if (count > 0 && totalBytes > 0)
            {
                double totalGiB = totalBytes / 1073741824.0;
                string vendorLabel = !string.IsNullOrEmpty(firstMfg)
                    ? firstMfg
                    : InferRamBrandFromPartNumber(firstPart).Replace("(料号识别)", "").Trim();
                string prefix = !string.IsNullOrEmpty(vendorLabel) ? (vendorLabel + " ") : "";
                string pnMid = !string.IsNullOrEmpty(firstPart) ? (firstPart + " ") : "";
                string speedStr = speed > 0 ? ("-" + speed) : "";
                it.AutoModel = string.Format("{0}{1}{2}{3} {4:0} GB ({5} 条装)", prefix, pnMid, ddrType, speedStr, totalGiB, count);
                it.HasAutoValue = true;

                List<string> det = new List<string>();
                det.Add("槽位: " + string.Join(" + ", slots.ToArray()));
                if (!string.IsNullOrEmpty(firstPart)) det.Add("SMBIOS 料号: " + firstPart);
                it.AutoDetail = string.Join(" · ", det.ToArray());
                it.AutoConfidence = !string.IsNullOrEmpty(firstMfg) ? "SMBIOS 实测" : (!string.IsNullOrEmpty(vendorLabel) ? "SMBIOS + 料号识别" : "SMBIOS 实测");
            }
            return it;
        }

        private sealed class OrderedDiskSlotEntry
        {
            public int DiskNumber;
            public string FlatLine;
            public string DetailToken;
        }

        private static HardwareSpecItem DetectStorageSlot(out List<KeyValuePair<int, string>> diskLines)
        {
            diskLines = new List<KeyValuePair<int, string>>();
            HardwareSpecItem it = BuildPlaceholder("storage", "硬盘", "存储设备阵列", "");
            int nvmeCnt = 0;
            int sataCnt = 0;
            int otherCnt = 0;
            double totalTB = 0.0;
            List<OrderedDiskSlotEntry> ordered = new List<OrderedDiskSlotEntry>();

            // Map UniqueId / FriendlyName -> MediaType from MSFT_PhysicalDisk (3 = HDD, 4 = SSD)
            Dictionary<string, ushort> mediaByUid = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, ushort> mediaByName = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (ManagementObjectSearcher ps = CreateBoundedWmiSearcher(@"root\Microsoft\Windows\Storage",
                    "SELECT UniqueId, FriendlyName, MediaType FROM MSFT_PhysicalDisk"))
                using (ManagementObjectCollection pcol = ps.Get())
                {
                    foreach (ManagementObject pm in pcol)
                    {
                        using (pm)
                        {
                            ushort mt = pm["MediaType"] != null ? Convert.ToUInt16(pm["MediaType"]) : (ushort)0;
                            string uid = pm["UniqueId"] != null ? pm["UniqueId"].ToString().Trim() : "";
                            string fn = pm["FriendlyName"] != null ? pm["FriendlyName"].ToString().Trim() : "";
                            if (!string.IsNullOrEmpty(uid)) mediaByUid[uid] = mt;
                            if (!string.IsNullOrEmpty(fn) && !mediaByName.ContainsKey(fn)) mediaByName[fn] = mt;
                        }
                    }
                }
            }
            catch { }

            // Query MSFT_Disk so DiskNumber matches Windows Disk Management (diskmgmt.msc) 100%
            try
            {
                using (ManagementObjectSearcher s = CreateBoundedWmiSearcher(@"root\Microsoft\Windows\Storage",
                    "SELECT Number, UniqueId, FriendlyName, Model, BusType, Size, FirmwareVersion FROM MSFT_Disk"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            if (m["Number"] == null) continue;
                            int dNum = Convert.ToInt32(m["Number"]);
                            string uid = m["UniqueId"] != null ? m["UniqueId"].ToString().Trim() : "";
                            string friendly = m["FriendlyName"] != null ? m["FriendlyName"].ToString().Trim() : "";
                            string mdl = m["Model"] != null ? m["Model"].ToString().Trim() : "";
                            string model = !string.IsNullOrEmpty(friendly) ? friendly : (!string.IsNullOrEmpty(mdl) ? mdl : ("物理磁盘 " + dNum));
                            ushort bus = m["BusType"] != null ? Convert.ToUInt16(m["BusType"]) : (ushort)0;
                            ulong szBytes = m["Size"] != null ? Convert.ToUInt64(m["Size"]) : 0UL;
                            string fw = m["FirmwareVersion"] != null ? m["FirmwareVersion"].ToString().Trim() : "";

                            ushort media = 0;
                            if (!string.IsNullOrEmpty(uid) && mediaByUid.ContainsKey(uid)) media = mediaByUid[uid];
                            else if (!string.IsNullOrEmpty(model) && mediaByName.ContainsKey(model)) media = mediaByName[model];
                            else if (bus == 17) media = 4;

                            double driveTB = szBytes >= 1000000000000UL
                                ? Math.Round(szBytes / 1000000000000.0, 1)
                                : (szBytes / 1000000000000.0);
                            if (szBytes >= 1000000000000UL && Math.Abs(driveTB - Math.Round(driveTB)) <= 0.12)
                            {
                                driveTB = Math.Round(driveTB);
                            }
                            totalTB += driveTB;
                            string capTxt = szBytes >= 1000000000000UL
                                ? string.Format("{0:0.#}TB", driveTB)
                                : string.Format("{0:0}GB", szBytes / 1000000000.0);
                            string busTxt = (bus == 17) ? "NVMe" : ((bus == 11) ? (media == 3 ? "SATA HDD" : "SATA") : "外置");

                            if (bus == 17) nvmeCnt++;
                            else if (bus == 11) sataCnt++;
                            else otherCnt++;

                            string kindPfx = (media == 3) ? "HDD_" : "SSD_";
                            string lineStr = kindPfx + model;
                            if (model.IndexOf(capTxt, StringComparison.OrdinalIgnoreCase) < 0)
                                lineStr += " (" + capTxt + ")";

                            string shortModel = model.Replace("-3CV104", "").Trim();
                            string modelWithCap = (shortModel.IndexOf(capTxt, StringComparison.OrdinalIgnoreCase) >= 0)
                                ? shortModel
                                : (shortModel + " " + capTxt);
                            string busFw = (bus == 11 && media == 3)
                                ? (!string.IsNullOrEmpty(fw) ? ("SATA FW " + fw) : "SATA 机械盘")
                                : (busTxt + (!string.IsNullOrEmpty(fw) ? (" FW " + fw) : ""));

                            OrderedDiskSlotEntry ent = new OrderedDiskSlotEntry();
                            ent.DiskNumber = dNum;
                            ent.FlatLine = lineStr;
                            ent.DetailToken = string.Format("磁盘{0}: {1} ({2})", dNum, modelWithCap, busFw);
                            ordered.Add(ent);
                        }
                    }
                }
            }
            catch { }

            ordered.Sort(delegate(OrderedDiskSlotEntry a, OrderedDiskSlotEntry b) { return a.DiskNumber.CompareTo(b.DiskNumber); });
            List<string> detailList = new List<string>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                diskLines.Add(new KeyValuePair<int, string>(ordered[i].DiskNumber, ordered[i].FlatLine));
                detailList.Add(ordered[i].DetailToken);
            }

            int totalDrives = nvmeCnt + sataCnt + otherCnt;
            if (totalDrives > 0)
            {
                List<string> mix = new List<string>();
                if (nvmeCnt > 0) mix.Add(nvmeCnt + " × NVMe 固态");
                if (sataCnt > 0) mix.Add(sataCnt + " × SATA 磁盘");
                if (otherCnt > 0) mix.Add(otherCnt + " × 外置存储");
                it.AutoModel = string.Format("共 {0} 块物理盘 ({1} · 总计 {2:0.#} TB)", totalDrives, string.Join(" + ", mix.ToArray()), totalTB);
                it.HasAutoValue = true;
                it.AutoDetail = string.Join("  ·  ", detailList.ToArray());
                it.AutoConfidence = "被动拓扑实测 (零唤醒)";
            }
            return it;
        }

        private static HardwareSpecItem DetectDisplayAndNetSlot(out string dispLine, out string netLine)
        {
            dispLine = "";
            netLine = "";
            HardwareSpecItem it = BuildPlaceholder("display_net", "外设", "显示器与网络", "");
            List<string> monNames = new List<string>();
            string modeStr = "";

            try
            {
                using (ManagementObjectSearcher s = CreateBoundedWmiSearcher(@"root\wmi",
                    "SELECT ManufacturerName, UserFriendlyName, ProductCodeID, YearOfManufacture FROM WmiMonitorID WHERE Active=True"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            string mfg = DecodeUshortAscii(m["ManufacturerName"] as ushort[]);
                            string name = DecodeUshortAscii(m["UserFriendlyName"] as ushort[]);
                            string code = DecodeUshortAscii(m["ProductCodeID"] as ushort[]);
                            string label = (!string.IsNullOrEmpty(mfg) && !string.IsNullOrEmpty(name))
                                ? (mfg + " " + name)
                                : (!string.IsNullOrEmpty(name) ? name : (mfg + " " + code).Trim());
                            if (!string.IsNullOrEmpty(label) && !monNames.Contains(label)) monNames.Add(label);
                        }
                    }
                }
            }
            catch { }

            try
            {
                using (ManagementObjectSearcher s = CreateBoundedWmiSearcher(@"root\CIMV2",
                    "SELECT PNPDeviceID, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            string pnp = m["PNPDeviceID"] != null ? m["PNPDeviceID"].ToString() : "";
                            if (!pnp.StartsWith("PCI\\VEN_", StringComparison.OrdinalIgnoreCase)) continue;
                            int w = m["CurrentHorizontalResolution"] != null ? Convert.ToInt32(m["CurrentHorizontalResolution"]) : 0;
                            int h = m["CurrentVerticalResolution"] != null ? Convert.ToInt32(m["CurrentVerticalResolution"]) : 0;
                            int hz = m["CurrentRefreshRate"] != null ? Convert.ToInt32(m["CurrentRefreshRate"]) : 0;
                            if (w > 0 && h > 0)
                            {
                                modeStr = hz > 0 ? string.Format("{0}×{1} @ {2}Hz", w, h, hz) : string.Format("{0}×{1}", w, h);
                                break;
                            }
                        }
                    }
                }
            }
            catch { }

            List<string> nics = new List<string>();
            try
            {
                using (ManagementObjectSearcher s = CreateBoundedWmiSearcher(@"root\CIMV2",
                    "SELECT Name FROM Win32_NetworkAdapter WHERE PhysicalAdapter=True"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            string n = m["Name"] != null ? m["Name"].ToString().Trim() : "";
                            if (string.IsNullOrEmpty(n) || n.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            n = n.Replace("Family Controller", "").Replace("High Band Simultaneous (HBS) Network Adapter", "").Replace("Network Adapter", "").Trim();
                            while (n.Contains("  ")) n = n.Replace("  ", " ");
                            if (!nics.Contains(n)) nics.Add(n);
                        }
                    }
                }
            }
            catch { }

            string monPart = monNames.Count > 0 ? string.Join(" + ", monNames.ToArray()) : "桌面显示器";
            if (!string.IsNullOrEmpty(modeStr)) monPart += " (" + modeStr + ")";
            dispLine = monPart;
            netLine = nics.Count > 0 ? string.Join(" · ", nics.ToArray()) : "";
            it.AutoModel = monPart;
            it.HasAutoValue = monNames.Count > 0 || !string.IsNullOrEmpty(modeStr);
            it.AutoDetail = nics.Count > 0 ? ("板载/物理网卡: " + netLine) : "";
            it.AutoConfidence = monNames.Count > 0 ? "EDID + 网卡实测" : "系统实测";
            return it;
        }

        private static string DecodeUshortAscii(ushort[] arr)
        {
            if (arr == null || arr.Length == 0) return "";
            StringBuilder sb = new StringBuilder(arr.Length);
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] == 0) break;
                if (arr[i] >= 32 && arr[i] <= 126) sb.Append((char)arr[i]);
            }
            return sb.ToString().Trim();
        }

        private static string ShortenBoardVendor(string mfg)
        {
            if (string.IsNullOrEmpty(mfg)) return "";
            if (mfg.IndexOf("Micro-Star", StringComparison.OrdinalIgnoreCase) >= 0 || string.Equals(mfg, "MSI", StringComparison.OrdinalIgnoreCase)) return "MSI 微星";
            if (mfg.IndexOf("ASUSTeK", StringComparison.OrdinalIgnoreCase) >= 0 || mfg.IndexOf("ASUS", StringComparison.OrdinalIgnoreCase) >= 0) return "ASUS 华硕";
            if (mfg.IndexOf("Gigabyte", StringComparison.OrdinalIgnoreCase) >= 0) return "GIGABYTE 技嘉";
            if (mfg.IndexOf("ASRock", StringComparison.OrdinalIgnoreCase) >= 0) return "ASRock 华擎";
            if (mfg.IndexOf("Colorful", StringComparison.OrdinalIgnoreCase) >= 0) return "Colorful 七彩虹";
            if (mfg.IndexOf("Maxsun", StringComparison.OrdinalIgnoreCase) >= 0) return "MAXSUN 铭瑄";
            return mfg;
        }

        private static string LookupPciSubsysBrand(string pnpId, out string subsysFormatted)
        {
            subsysFormatted = "";
            if (string.IsNullOrEmpty(pnpId)) return "";
            int idx = pnpId.IndexOf("SUBSYS_", StringComparison.OrdinalIgnoreCase);
            if (idx < 0 || idx + 15 > pnpId.Length) return "";
            string hex8 = pnpId.Substring(idx + 7, 8).ToUpperInvariant();
            // Windows PNP SUBSYS_ddddvvvv: last 4 hex chars = PCI Subsystem Vendor ID, first 4 = Subsystem Device ID
            string subDev = hex8.Substring(0, 4);
            string subVen = hex8.Substring(4, 4);
            subsysFormatted = subVen + ":" + subDev;

            switch (subVen)
            {
                case "1458": return "GIGABYTE 技嘉";
                case "1043": return "ASUS 华硕";
                case "1462": return "MSI 微星";
                case "7377": return "Colorful 七彩虹";
                case "1B4C": return "GALAX 影驰";
                case "19DA": return "ZOTAC 索泰";
                case "1297": return "Inno3D 映众";
                case "1569": return "Palit 同德";
                case "1DA2": return "Sapphire 蓝宝石";
                case "148C": return "PowerColor 撼讯";
                case "1682": return "XFX 讯景";
                case "1849": return "ASRock 华擎";
                case "3842": return "EVGA";
                case "10DE": return "NVIDIA Founders";
                case "1002": return "AMD Reference";
                default: return "";
            }
        }

        private static string FormatNvidiaOrGenericDriver(string gpuName, string rawVer)
        {
            if (string.IsNullOrEmpty(rawVer)) return "";
            if (gpuName != null && gpuName.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string digits = rawVer.Replace(".", "");
                if (digits.Length >= 5)
                {
                    string tail5 = digits.Substring(digits.Length - 5);
                    int major3, minor2;
                    if (int.TryParse(tail5.Substring(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out major3)
                        && int.TryParse(tail5.Substring(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out minor2))
                    {
                        return string.Format("{0}.{1:D2} ({2})", major3, minor2, rawVer);
                    }
                }
            }
            return rawVer;
        }

        private static string InferRamBrandFromPartNumber(string part)
        {
            if (string.IsNullOrEmpty(part)) return "";
            string u = part.Trim().ToUpperInvariant();
            if (u.StartsWith("VAM5") || u.StartsWith("VMA5")) return "Asgard 阿斯加特(料号识别)";
            if (u.StartsWith("KF5") || u.StartsWith("KF4")) return "Kingston FURY(料号识别)";
            if (u.StartsWith("F5-") || u.StartsWith("F4-")) return "G.SKILL 芝奇(料号识别)";
            if (u.StartsWith("CMK") || u.StartsWith("CMH") || u.StartsWith("CMP")) return "Corsair 海盗船(料号识别)";
            if (u.StartsWith("NMUD") || u.StartsWith("LD5")) return "Lexar 雷克沙(料号识别)";
            if (u.StartsWith("CP") || u.StartsWith("BL") || u.StartsWith("CT")) return "Crucial 英睿达(料号识别)";
            if (u.StartsWith("FF") || u.StartsWith("TLZ")) return "TeamGroup 十铨(料号识别)";
            return "";
        }
    }
}
