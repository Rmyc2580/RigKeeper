using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.AccessControl;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace PulseGuard
{
    public class ComponentCheckupCard
    {
        public string SlotKey { get; set; }        // "cpu", "gpu", "cooler", "ram", "psu", "storage"
        public string Title { get; set; }
        public string ModelSummary { get; set; }
        public string Grade { get; set; }          // "优良", "关注", "异常", "数据不足"
        public int Score { get; set; }             // 0..100 or -1 when insufficient data
        public string EvidenceLine { get; set; }
        public string AdviceLine { get; set; }
    }

    public class HardwareCheckupReport
    {
        public bool HasRun { get; set; }
        public string Timestamp { get; set; }
        public string ScenarioLabel { get; set; }
        public int OverallScore { get; set; }
        public string OverallVerdict { get; set; }
        public string ConfidenceNote { get; set; }
        public List<ComponentCheckupCard> Cards { get; set; }
        public string SummaryParagraph { get; set; }
    }

    public class DeepSeekLocalSettings
    {
        public int SchemaVersion { get; set; }
        public string ModelName { get; set; }
        public bool RememberKeyOnDisk { get; set; }
        public string SavedApiKey { get; set; }
        public string UpdatedAt { get; set; }
    }

    public class AiAnalysisState
    {
        public bool HasApiKeyConfigured { get; set; }
        public bool IsRememberedOnDisk { get; set; }
        public string ModelName { get; set; }
        public bool IsRunning { get; set; }
        public string StatusText { get; set; }
        public string LastCompletedAt { get; set; }
        public string LastCompletedUtcIso { get; set; }
        public string ReportText { get; set; }
        public string ReasoningText { get; set; }
        public string LastSentPrompt { get; set; }
        public int LastLatencyMs { get; set; }
        public int LastPromptTokens { get; set; }
        public int LastCompletionTokens { get; set; }
        public int LastReasoningTokens { get; set; }
        public string FocusMode { get; set; }
    }

    /// <summary>
    /// Combines detected/supplemented hardware models with live telemetry & scenario to produce a concise
    /// per-component health evaluation, plus an optional user-keyed DeepSeek API advisor.
    /// Uses zero CryptUnprotectData / DPAPI / Clipboard APIs to remain 100% friendly to AV behavioral engines.
    /// Keys default to in-memory session storage (or DEEPSEEK_API_KEY env var), with optional ACL-restricted local file storage.
    /// </summary>
    public sealed class HardwareAssessmentEngine
    {
        private const string DefaultEndpoint = "https://api.deepseek.com/chat/completions";

        private readonly string _aiCfgPath;
        private readonly string _logsDir;
        private readonly object _sync = new object();

        private HardwareCheckupReport _latestLocalReport;
        private string _sessionApiKey = "";
        private bool _rememberOnDisk;
        private string _modelName = "deepseek-reasoner";
        private string _focusMode = "all"; // "all", "game", "thermal", "power_storage"
        private bool _isAiRunning;
        private bool _cancelRequested;
        private long _requestGeneration;
        private string _aiStatus = "支持配置自有 DeepSeek API Key（默认仅驻留当前会话内存，零落盘风险）";
        private string _aiCompletedAt = "";
        private string _aiCompletedUtcIso = "";
        private string _aiReportText = "";
        private string _aiReasoningText = "";
        private string _lastSentPrompt = "";
        private int _lastLatencyMs;
        private int _lastPromptTokens;
        private int _lastCompletionTokens;
        private int _lastReasoningTokens;
        private HttpWebRequest _activeRequest;

        public event Action OnStateUpdated;

        public HardwareAssessmentEngine(string logsDir)
        {
            _logsDir = logsDir ?? "";
            _aiCfgPath = !string.IsNullOrEmpty(_logsDir) ? Path.Combine(_logsDir, "ai_settings.json") : "";
            LoadAiConfigSafe();
        }

        private void NotifyUpdated()
        {
            Action h = OnStateUpdated;
            if (h != null) h();
        }

        private void LoadAiConfigSafe()
        {
            // Check DEEPSEEK_API_KEY environment variable first (zero file footprint)
            try
            {
                string envKey = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
                if (!string.IsNullOrEmpty(envKey) && envKey.Trim().Length >= 12)
                {
                    _sessionApiKey = envKey.Trim();
                    _aiStatus = "已从环境变量 DEEPSEEK_API_KEY 载入密钥 · 点击「AI 深度分析」即可解读";
                }
            }
            catch { }

            if (string.IsNullOrEmpty(_aiCfgPath) || !File.Exists(_aiCfgPath)) return;
            try
            {
                FileInfo fi = new FileInfo(_aiCfgPath);
                if (fi.Length <= 0 || fi.Length > 64 * 1024) return;
                DeepSeekLocalSettings cfg = LiteJson.Deserialize<DeepSeekLocalSettings>(File.ReadAllText(_aiCfgPath, Encoding.UTF8));
                if (cfg != null && cfg.SchemaVersion == 1)
                {
                    _modelName = "deepseek-reasoner";
                    _rememberOnDisk = cfg.RememberKeyOnDisk;
                    if (cfg.RememberKeyOnDisk && !string.IsNullOrEmpty(cfg.SavedApiKey) && cfg.SavedApiKey.Trim().Length >= 12)
                    {
                        _sessionApiKey = cfg.SavedApiKey.Trim();
                        _aiStatus = "已载入本机受限目录 DeepSeek 密钥 (deepseek-reasoner) · 可随时执行分析或清除";
                    }
                }
            }
            catch { }
        }

        public bool SaveApiKeyAndModel(string plainApiKey, string modelName, bool rememberOnDisk, bool clearKey, out string message)
        {
            lock (_sync)
            {
                string nextModel = "deepseek-reasoner";
                string nextKey = _sessionApiKey;
                bool nextRemember = rememberOnDisk;

                if (clearKey)
                {
                    nextKey = "";
                    nextRemember = false;
                }
                else if (!string.IsNullOrEmpty(plainApiKey))
                {
                    string trimmed = plainApiKey.Trim();
                    if (trimmed.Length < 12 || trimmed.Length > 256)
                    {
                        message = "API Key 长度无效，请核对后重新输入";
                        return false;
                    }
                    nextKey = trimmed;
                }

                try
                {
                    bool wantDiskKey = nextRemember && !string.IsNullOrEmpty(nextKey);
                    if (!string.IsNullOrEmpty(_aiCfgPath))
                    {
                        string tmp = _aiCfgPath + ".tmp";
                        string legacyBak = _aiCfgPath + ".bak";

                        // Fail closed if any legacy backup or stale temp file exists and cannot be securely removed first
                        if (File.Exists(legacyBak))
                        {
                            try { File.Delete(legacyBak); } catch { }
                            if (File.Exists(legacyBak))
                            {
                                message = "检测到残留备份文件无法清除，已拒绝执行密钥落盘";
                                return false;
                            }
                        }
                        if (File.Exists(tmp))
                        {
                            try { File.Delete(tmp); } catch { }
                            if (File.Exists(tmp))
                            {
                                message = "检测到残留临时文件无法清除，已拒绝执行密钥落盘";
                                return false;
                            }
                        }

                        if (!wantDiskKey)
                        {
                            // Clearing key or switching to session-only: ensure any persisted key on disk is removed or sanitized
                            if (!Program.TryEnsureAndVerifyRestrictedAcl(_logsDir, null))
                            {
                                if (File.Exists(_aiCfgPath))
                                {
                                    try { File.Delete(_aiCfgPath); } catch { }
                                    if (File.Exists(_aiCfgPath))
                                    {
                                        message = "无法清除磁盘旧密钥文件，请检查目录权限";
                                        return false;
                                    }
                                }
                            }
                            else
                            {
                                DeepSeekLocalSettings scrubStore = new DeepSeekLocalSettings();
                                scrubStore.SchemaVersion = 1;
                                scrubStore.ModelName = nextModel;
                                scrubStore.RememberKeyOnDisk = false;
                                scrubStore.SavedApiKey = "";
                                scrubStore.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                                if (!WriteSettingsZeroByteAclFirst(tmp, _aiCfgPath, scrubStore))
                                {
                                    if (File.Exists(_aiCfgPath))
                                    {
                                        try { File.Delete(_aiCfgPath); } catch { }
                                        if (File.Exists(_aiCfgPath))
                                        {
                                            message = "无法擦除磁盘旧密钥文件，已中止变更";
                                            return false;
                                        }
                                    }
                                }
                            }
                        }
                        else
                        {
                            if (!Program.TryEnsureAndVerifyRestrictedAcl(_logsDir, null))
                            {
                                _modelName = nextModel;
                                _sessionApiKey = nextKey;
                                _rememberOnDisk = false;
                                _aiStatus = "受限目录 ACL 权限校验未通过，密钥未写入磁盘（仅保留在当前会话内存）";
                                message = _aiStatus;
                                return false;
                            }

                            DeepSeekLocalSettings store = new DeepSeekLocalSettings();
                            store.SchemaVersion = 1;
                            store.ModelName = nextModel;
                            store.RememberKeyOnDisk = true;
                            store.SavedApiKey = nextKey;
                            store.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

                            if (!WriteSettingsZeroByteAclFirst(tmp, _aiCfgPath, store))
                            {
                                _modelName = nextModel;
                                _sessionApiKey = nextKey;
                                _rememberOnDisk = false;
                                _aiStatus = "临时文件零字节阶段 ACL 保护校验未通过，密钥零字节落盘已中止（仅驻留内存）";
                                message = _aiStatus;
                                return false;
                            }
                        }
                    }

                    _modelName = nextModel;
                    _sessionApiKey = nextKey;
                    _rememberOnDisk = wantDiskKey;

                    if (string.IsNullOrEmpty(_sessionApiKey))
                    {
                        _aiStatus = "已清除 DeepSeek API 密钥";
                    }
                    else if (_rememberOnDisk)
                    {
                        _aiStatus = "已保存 DeepSeek 密钥至本机受限目录 (模型: " + _modelName + ")";
                    }
                    else
                    {
                        _aiStatus = "DeepSeek 密钥已载入当前会话内存（关闭软件即销毁 · 模型: " + _modelName + "）";
                    }
                    message = _aiStatus;
                    return true;
                }
                catch
                {
                    message = "更新 AI 设置失败（原状态未变更）";
                    return false;
                }
            }
        }

        private bool WriteSettingsZeroByteAclFirst(string tmpPath, string destPath, DeepSeekLocalSettings store)
        {
            bool secOk;
            FileSecurity fileSec = Program.BuildRestrictedFileSecurity(out secOk);
            if (!secOk || fileSec == null) return false;

            byte[] jsonBytes = Encoding.UTF8.GetBytes(LiteJson.Serialize(store));

            try
            {
                // 1. Create 0-byte temporary file WITH explicit protected DACL & exclusive FileShare.None
                using (FileStream fs = new FileStream(
                    tmpPath,
                    FileMode.CreateNew,
                    FileSystemRights.Write | FileSystemRights.ReadPermissions,
                    FileShare.None,
                    4096,
                    FileOptions.None,
                    fileSec))
                {
                    // 2. Verify live kernel DACL on the 0-byte handle BEFORE writing a single byte of payload!
                    if (!Program.VerifyRestrictedFileSecurity(fs.GetAccessControl())
                        || !Program.TryEnsureAndVerifyRestrictedAcl(_logsDir, null))
                    {
                        fs.Close();
                        try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                        return false;
                    }

                    // 3. Only after 0-byte DACL verification succeeds, write serialized payload bytes
                    fs.Write(jsonBytes, 0, jsonBytes.Length);
                    fs.Flush(true);
                }

                // 4. Replace destination WITHOUT creating any .bak file (destinationBackupFileName: null)
                if (File.Exists(destPath))
                {
                    // ReplaceFileW preserves destination DACL, so enforce & verify destination DACL BEFORE replacing
                    if (!Program.TryEnsureAndVerifyRestrictedAcl(_logsDir, destPath))
                    {
                        try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                        return false;
                    }
                    File.Replace(tmpPath, destPath, null, true);
                }
                else
                {
                    File.Move(tmpPath, destPath);
                }

                // 5. Final read-back DACL verification on destination; fail closed if invalid
                if (!Program.TryEnsureAndVerifyRestrictedAcl(_logsDir, destPath))
                {
                    try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
                    return false;
                }
                return true;
            }
            catch
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                return false;
            }
        }

        public HardwareCheckupReport GetLatestLocalReport()
        {
            lock (_sync) { return _latestLocalReport; }
        }

        public AiAnalysisState GetAiStateSnapshot()
        {
            lock (_sync)
            {
                AiAnalysisState st = new AiAnalysisState();
                st.HasApiKeyConfigured = !string.IsNullOrEmpty(_sessionApiKey);
                st.IsRememberedOnDisk = _rememberOnDisk;
                st.ModelName = _modelName;
                st.IsRunning = _isAiRunning;
                st.StatusText = _aiStatus;
                st.LastCompletedAt = _aiCompletedAt;
                st.LastCompletedUtcIso = _aiCompletedUtcIso;
                st.ReportText = _aiReportText;
                st.ReasoningText = _aiReasoningText;
                st.LastSentPrompt = _lastSentPrompt;
                st.LastLatencyMs = _lastLatencyMs;
                st.LastPromptTokens = _lastPromptTokens;
                st.LastCompletionTokens = _lastCompletionTokens;
                st.LastReasoningTokens = _lastReasoningTokens;
                st.FocusMode = _focusMode;
                return st;
            }
        }

        public string SetDiagnosticFocus(string mode, bool en = false)
        {
            string norm = "all";
            if (string.Equals(mode, "game", StringComparison.OrdinalIgnoreCase)) norm = "game";
            else if (string.Equals(mode, "thermal", StringComparison.OrdinalIgnoreCase)) norm = "thermal";
            else if (string.Equals(mode, "power_storage", StringComparison.OrdinalIgnoreCase)) norm = "power_storage";

            lock (_sync)
            {
                _focusMode = norm;
            }
            NotifyUpdated();

            if (norm == "game") return en ? "AI focus: Gaming FPS & Stutter" : "已切换 AI 诊断侧重点：游戏帧率与瞬态卡顿";
            if (norm == "thermal") return en ? "AI focus: Thermals & Fan Noise" : "已切换 AI 诊断侧重点：核心散热与风道噪音";
            if (norm == "power_storage") return en ? "AI focus: Power Rails & Storage" : "已切换 AI 诊断侧重点：供电稳压与磁盘寿命";
            return en ? "AI focus: Comprehensive System Audit" : "已切换 AI 诊断侧重点：整机全面巡检";
        }

        // ==================== Instant Local Model-Aware Checkup ====================
        public HardwareCheckupReport RunLocalCheckup(DashboardPayload data)
        {
            TelemetryPoint pt = data != null ? data.Latest : null;
            AmdSmuInfo smu = data != null ? data.AmdSmu : null;
            HardwareProfilePayload prof = data != null ? data.HardwareProfile : null;

            HardwareCheckupReport rep = new HardwareCheckupReport();
            rep.HasRun = true;
            rep.Timestamp = DateTime.Now.ToString("HH:mm:ss");
            rep.ScenarioLabel = ClassifyScenarioSanitized(pt);
            rep.Cards = new List<ComponentCheckupCard>(6);

            string cpuModel = FindSlotModel(prof, "cpu", data != null ? data.CpuName : "桌面处理器");
            string gpuModel = FindSlotModel(prof, "gpu", pt != null ? pt.GpuName : "独立显卡");
            string coolModel = FindSlotModel(prof, "cooler", "CPU 散热器(未补充型号)");
            string ramModel = FindSlotModel(prof, "ram", (data != null ? data.RamTypeName : "DDR") + " 系统内存");
            string psuModel = FindSlotModel(prof, "psu", "整机电源(未补充型号)");
            string stoModel = FindSlotModel(prof, "storage", "本地存储阵列");

            // 1. CPU Checkup
            ComponentCheckupCard cCpu = new ComponentCheckupCard { SlotKey = "cpu", Title = "处理器状态", ModelSummary = cpuModel };
            if (pt != null && (pt.CpuTempC > 0 || pt.HasCpuPower))
            {
                bool isZen5Or4 = cpuModel.IndexOf("9950", StringComparison.OrdinalIgnoreCase) >= 0
                              || cpuModel.IndexOf("9900", StringComparison.OrdinalIgnoreCase) >= 0
                              || cpuModel.IndexOf("7950", StringComparison.OrdinalIgnoreCase) >= 0
                              || cpuModel.IndexOf("Ryzen", StringComparison.OrdinalIgnoreCase) >= 0;
                double warnT = isZen5Or4 ? 85.0 : 82.0;
                double critT = isZen5Or4 ? 93.0 : 90.0;

                if (pt.CpuTempC <= 0)
                {
                    cCpu.Grade = "数据不足";
                    cCpu.Score = -1;
                    cCpu.EvidenceLine = string.Format("功耗 {0:0.0} W · 峰值 {1:0} MHz（标准模式未开启核心结温直读）", pt.CpuPkgPowerW, pt.CpuMaxClockMHz);
                    cCpu.AdviceLine = "功耗与频率响应正常；以管理员模式运行可读取核心结温。";
                }
                else if (pt.CpuTempC >= critT)
                {
                    cCpu.Grade = "异常";
                    cCpu.Score = 58;
                    cCpu.EvidenceLine = string.Format("封装 {0:0.0}°C 逼近上限 · 功耗 {1:0.0}W · 频率 {2:0}MHz", pt.CpuTempC, pt.CpuPkgPowerW, pt.CpuMaxClockMHz);
                    cCpu.AdviceLine = "温度偏高，建议核查冷头扣具贴合度、硅脂状态或 BIOS PBO 温度墙。";
                }
                else if (pt.CpuTempC >= warnT)
                {
                    cCpu.Grade = "关注";
                    cCpu.Score = 80;
                    cCpu.EvidenceLine = string.Format("封装 {0:0.0}°C · 功耗 {1:0.0}W{2}", pt.CpuTempC, pt.CpuPkgPowerW,
                        (smu != null && smu.PptLimitW > 0) ? string.Format(" (PPT上限 {0:0}W)", smu.PptLimitW) : "");
                    cCpu.AdviceLine = "高负载温区运行正常，持续重负载可适度拉高高温度段冷排风扇曲线。";
                }
                else
                {
                    cCpu.Grade = "优良";
                    cCpu.Score = 98;
                    string pptNote = (smu != null && smu.PptLimitW > 0) ? string.Format("/{0:0}W PPT", smu.PptLimitW) : "";
                    cCpu.EvidenceLine = string.Format("封装 {0:0.0}°C · 功耗 {1:0.0}W{2} · 峰值 {3:0}MHz", pt.CpuTempC, pt.CpuPkgPowerW, pptNote, pt.CpuMaxClockMHz);
                    cCpu.AdviceLine = isZen5Or4 ? "Zen 架构热裕度充足，睿频与功耗释放正常。" : "核心温度与频率响应处于理想区间。";
                }
            }
            else
            {
                cCpu.Grade = "数据不足"; cCpu.Score = -1;
                cCpu.EvidenceLine = "尚未采集到有效处理器功耗与温度样本";
                cCpu.AdviceLine = "请稍候 1–2 秒完成首轮采样后再试。";
            }
            rep.Cards.Add(cCpu);

            // 2. GPU Checkup
            ComponentCheckupCard cGpu = new ComponentCheckupCard { SlotKey = "gpu", Title = "显卡与显存", ModelSummary = gpuModel };
            if (pt != null && pt.GpuTempC > 0)
            {
                bool hsMeasured = (pt.GpuHotSpotState == HotSpotMeasurementState.Measured && pt.GpuHotSpotTempC > 0);
                double delta = hsMeasured ? pt.GpuHotSpotDeltaC : 0.0;
                bool highTemp = pt.GpuTempC >= 83.0 || (hsMeasured && pt.GpuHotSpotTempC >= 98.0) || pt.GpuMemTempC >= 94.0;
                bool wideDelta = hsMeasured && delta >= 20.0 && pt.GpuTempC >= 58.0;

                if (highTemp || wideDelta)
                {
                    cGpu.Grade = (pt.GpuTempC >= 88.0 || (hsMeasured && pt.GpuHotSpotTempC >= 104.0)) ? "异常" : "关注";
                    cGpu.Score = cGpu.Grade == "异常" ? 60 : 78;
                    cGpu.EvidenceLine = string.Format("核心 {0:0.0}°C · 热点 {1:0.0}°C (ΔT {2:0.0}°C) · 显存 {3:0}°C",
                        pt.GpuTempC, pt.GpuHotSpotTempC, delta, pt.GpuMemTempC);
                    cGpu.AdviceLine = wideDelta ? "核心与热点温差偏大，建议关注散热器均热板接触或机箱进风。" : "显卡温度偏高，建议优化显卡风扇策略与机箱排风。";
                }
                else
                {
                    cGpu.Grade = "优良";
                    cGpu.Score = 98;
                    string hsPart = hsMeasured
                        ? string.Format("实测热点 {0:0.0}°C (ΔT +{1:0.0}°C)", pt.GpuHotSpotTempC, delta)
                        : string.Format("估算热点 ≈{0:0.0}°C", pt.GpuHotSpotTempC);
                    cGpu.EvidenceLine = string.Format("核心 {0:0.0}°C · {1} · 功耗 {2:0.0}W", pt.GpuTempC, hsPart, pt.GpuPowerW);
                    cGpu.AdviceLine = string.Format("温差控制优秀，PCIe Gen{0}×{1} 链路重传计数 {2}。", pt.GpuPcieGen, pt.GpuPcieWidth, pt.GpuPcieReplayDelta);
                }
            }
            else
            {
                cGpu.Grade = "数据不足"; cGpu.Score = -1;
                cGpu.EvidenceLine = "未检出 NVIDIA NVML 独立显卡实时温度样本";
                cGpu.AdviceLine = "请确认显卡驱动已正常加载。";
            }
            rep.Cards.Add(cGpu);

            // 3. Cooling & Motherboard VRM Checkup
            ComponentCheckupCard cCool = new ComponentCheckupCard { SlotKey = "cooler", Title = "散热与风道", ModelSummary = coolModel };
            if (pt != null && pt.HasSuperIo && (pt.HasAioPump || pt.HasCpuFan))
            {
                bool pumpLow = pt.HasAioPump && pt.AioPumpRpm < 1200;
                bool mosHot = pt.HasMoboMosTemp && pt.MoboMosTempC >= 90.0;
                if ((pt.HasAioPump && pt.AioPumpRpm < 800) || mosHot)
                {
                    cCool.Grade = "异常"; cCool.Score = 55;
                    cCool.EvidenceLine = string.Format("水泵 {0} RPM · 冷排 {1} RPM · 供电 VRM {2:0.0}°C", pt.AioPumpRpm, pt.CpuFanRpm, pt.MoboMosTempC);
                    cCool.AdviceLine = mosHot ? "主板 VRM 供电温度偏高，请加强机箱顶部与前部气流。" : "水冷水泵转速异常偏低，请立即检查 PUMP_SYS1 供电与冷头状态！";
                }
                else if (pumpLow)
                {
                    cCool.Grade = "关注"; cCool.Score = 82;
                    cCool.EvidenceLine = string.Format("水泵 {0} RPM · 冷排 {1} RPM · 风道 {2} RPM", pt.AioPumpRpm, pt.CpuFanRpm, pt.SysFanMaxRpm);
                    cCool.AdviceLine = "水泵当前处于低占空比区间，建议在 BIOS 将水泵维持在 ≥75% 稳定转速。";
                }
                else
                {
                    cCool.Grade = "优良"; cCool.Score = 97;
                    cCool.EvidenceLine = string.Format("水泵 {0} RPM · 冷排 {1} RPM · 风道 {2} RPM · VRM {3:0.0}°C",
                        pt.AioPumpRpm, pt.CpuFanRpm, pt.SysFanMaxRpm, pt.MoboMosTempC);
                    cCool.AdviceLine = "水泵恒流循环与机箱风道协同平稳，主板供电散热良好。";
                }
            }
            else
            {
                cCool.Grade = "数据不足"; cCool.Score = -1;
                cCool.EvidenceLine = "尚未读取到主板 Super I/O 水泵与风扇监测寄存器";
                cCool.AdviceLine = "需管理员权限与支持的主板监测芯片方可评估风扇水泵转速。";
            }
            rep.Cards.Add(cCool);

            // 4. Memory & Platform Checkup
            ComponentCheckupCard cRam = new ComponentCheckupCard { SlotKey = "ram", Title = "内存与总线", ModelSummary = ramModel };
            if (pt != null && pt.RamTotalGB > 0)
            {
                bool twoToOne = (smu != null && smu.Available && smu.UclkMHz > 0 && !smu.IsUclkOneToOne);
                if (pt.RamUsedPct >= 92.0)
                {
                    cRam.Grade = "关注"; cRam.Score = 78;
                    cRam.EvidenceLine = string.Format("占用 {0:0.0}% ({1:0.0}/{2:0} GiB) · {3} MT/s", pt.RamUsedPct, pt.RamUsedGB, pt.RamTotalGB, data != null ? data.RamSpeedMTs : 0);
                    cRam.AdviceLine = "物理内存余量较少，建议关闭闲置高内存后台应用避免页面交换卡顿。";
                }
                else if (twoToOne)
                {
                    cRam.Grade = "关注"; cRam.Score = 86;
                    cRam.EvidenceLine = string.Format("{0:0.0}/{1:0} GiB · {2} · VDD {3:0.000}V", pt.RamUsedGB, pt.RamTotalGB, smu.UclkRatioText, pt.DramVddV);
                    cRam.AdviceLine = "当前内存控制器处于分频模式，DDR5-6000 甜点档位启用 1:1 同频可降低访存延迟与待机功耗。";
                }
                else
                {
                    cRam.Grade = "优良"; cRam.Score = 99;
                    string syncStr = (smu != null && smu.Available && smu.IsUclkOneToOne) ? "UCLK 1:1 同频" : (data != null ? data.RamChannelSummary : "在线");
                    cRam.EvidenceLine = string.Format("已用 {0:0.0}/{1:0} GiB ({2:0}%) · {3}{4}",
                        pt.RamUsedGB, pt.RamTotalGB, pt.RamUsedPct, syncStr, pt.HasDramVdd ? string.Format(" · {0:0.00}V", pt.DramVddV) : "");
                    cRam.AdviceLine = "内存容量余量充裕，频率与通道配比处于良好状态。";
                }
            }
            else
            {
                cRam.Grade = "数据不足"; cRam.Score = -1;
                cRam.EvidenceLine = "未读取到内存状态"; cRam.AdviceLine = "—";
            }
            rep.Cards.Add(cRam);

            // 5. Power & Voltage Rails Checkup
            ComponentCheckupCard cPsu = new ComponentCheckupCard { SlotKey = "psu", Title = "供电与稳压", ModelSummary = psuModel };
            if (pt != null && pt.HasMobo12V && pt.Mobo12V > 1.0)
            {
                double err12 = Math.Abs(pt.Mobo12V - 12.0) / 12.0 * 100.0;
                double err5 = pt.HasMobo5V ? (Math.Abs(pt.Mobo5V - 5.0) / 5.0 * 100.0) : 0.0;
                double err33 = pt.HasMobo3V3 ? (Math.Abs(pt.Mobo3V3 - 3.3) / 3.3 * 100.0) : 0.0;
                double maxErr = Math.Max(err12, Math.Max(err5, err33));

                if (maxErr > 5.0)
                {
                    cPsu.Grade = "异常"; cPsu.Score = 52;
                    cPsu.EvidenceLine = string.Format("+12V={0:0.000}V · +5V={1:0.000}V · +3.3V={2:0.000}V", pt.Mobo12V, pt.Mobo5V, pt.Mobo3V3);
                    cPsu.AdviceLine = "板载监测轨偏离 ATX ±5% 规范，请检查主板 24-Pin 插接及电源带载稳压！";
                }
                else if (maxErr > 3.2)
                {
                    cPsu.Grade = "关注"; cPsu.Score = 84;
                    cPsu.EvidenceLine = string.Format("+12V={0:0.000}V · +5V={1:0.000}V · Vcore={2:0.000}V", pt.Mobo12V, pt.Mobo5V, pt.CpuCoreVoltV);
                    cPsu.AdviceLine = "供电轨仍在 ATX ±5% 安全范围内，重负载下可留意 +12V 压降幅度。";
                }
                else
                {
                    cPsu.Grade = "优良"; cPsu.Score = 98;
                    cPsu.EvidenceLine = string.Format("板载 +12V={0:0.000}V · +5V={1:0.000}V · +3.3V={2:0.000}V (最大偏差 {3:0.0}%)",
                        pt.Mobo12V, pt.Mobo5V, pt.Mobo3V3, maxErr);
                    cPsu.AdviceLine = "各路供电稳压精度控制在 ±2% 窄带内，核心供电平稳。";
                }
            }
            else
            {
                cPsu.Grade = "数据不足"; cPsu.Score = -1;
                cPsu.EvidenceLine = "尚未读取到板载 ATX 三轨电压采样点";
                cPsu.AdviceLine = "需管理员权限读取板载电压监测通道（消费级电源本体无直连遥测）。";
            }
            rep.Cards.Add(cPsu);

            // 6. Storage Health Checkup (strictly non-waking; covers both NVMe and awake-verified HDD C1/sectors!)
            ComponentCheckupCard cSto = new ComponentCheckupCard { SlotKey = "storage", Title = "存储与寿命", ModelSummary = stoModel };
            List<DiskHealthInfo> disks = data != null ? data.Disks : null;
            int validNvme = 0;
            int validHdd = 0;
            int minLife = 100;
            int maxNvTemp = 0;
            long totalMediaErr = 0;
            long hddSectorErr = 0;
            long maxHddC1 = 0;
            bool anyHddC1Concern = false;
            bool anyHddC1Storm = false;
            double maxHddC1Rate = 0.0;
            int unassessedHddCount = 0;
            double maxNvmeAgeHours = 0.0;
            bool anyHeldCache = false;
            if (disks != null)
            {
                for (int i = 0; i < disks.Count; i++)
                {
                    DiskHealthInfo d = disks[i];
                    if (string.Equals(d.DiskKind, "Hdd", StringComparison.Ordinal))
                    {
                        if (!d.HasValidSmartRead)
                        {
                            unassessedHddCount++;
                        }
                        else
                        {
                            validHdd++;
                            hddSectorErr += (long)d.ReallocatedSectors + (long)d.PendingSectors + (long)d.UncorrectableSectors;
                            if (d.LoadCycleCount > maxHddC1) maxHddC1 = d.LoadCycleCount;
                            bool dStorm, dEol;
                            double dRate;
                            if (SlowHealthCollector.IsHddC1Concern(d, out dStorm, out dEol, out dRate))
                            {
                                anyHddC1Concern = true;
                                if (dStorm) anyHddC1Storm = true;
                            }
                            if (dRate > maxHddC1Rate) maxHddC1Rate = dRate;
                        }
                    }
                    else if (string.Equals(d.DiskKind, "NVMe", StringComparison.Ordinal) && d.HasValidSmartRead)
                    {
                        validNvme++;
                        if (d.LifeRemainingPct >= 0 && d.LifeRemainingPct < minLife) minLife = d.LifeRemainingPct;
                        if (d.HasTemperature && d.TemperatureC > maxNvTemp) maxNvTemp = d.TemperatureC;
                        if (d.LastPullAgeHours > maxNvmeAgeHours) maxNvmeAgeHours = d.LastPullAgeHours;
                        if (d.IsScheduledHold || d.IsCachedFallback || d.LastPullAgeHours >= 0.25) anyHeldCache = true;
                        totalMediaErr += d.MediaErrors;
                    }
                }
            }
            string nvAgeLabel = anyHeldCache
                ? (maxNvmeAgeHours >= 1.0 ? string.Format("{0:0.0}h前定检", maxNvmeAgeHours) : "定检保持")
                : "本次实测";
            if (validNvme > 0 || validHdd > 0)
            {
                if (totalMediaErr > 0 || hddSectorErr > 0 || minLife < 20)
                {
                    cSto.Grade = "异常"; cSto.Score = 55;
                    cSto.EvidenceLine = string.Format("NVMe寿命 {0}% · 介质/扇区异常 {1}", minLife, totalMediaErr + hddSectorErr);
                    cSto.AdviceLine = "检测到非零介质错误或异常物理扇区，请及时备份重要数据！";
                }
                else if (maxNvTemp >= 66 || minLife < 75 || anyHddC1Concern)
                {
                    cSto.Grade = "关注";
                    cSto.Score = (maxNvTemp >= 66 || minLife < 75) ? 82 : 85;
                    cSto.EvidenceLine = validHdd > 0
                        ? string.Format("{0}块NVMe寿命{1}%/≤{2}°C · 机械盘C1={3:N0}次(实测{4:0.0}次/h)", validNvme, minLife, maxNvTemp, maxHddC1, maxHddC1Rate)
                        : string.Format("最高温 {0}°C · 寿命 {1}% · 0错误 ({2})", maxNvTemp, minLife, nvAgeLabel);
                    cSto.AdviceLine = anyHddC1Concern
                        ? (anyHddC1Storm
                            ? string.Format("机械盘近期 C1 磁头卸载增速偏快 ({0:0.0} 次/通电小时)，建议关闭第三方磁盘轮询工具并检查电源休眠策略。", maxHddC1Rate)
                            : "机械盘历史 C1 循环累计接近设计上限，虽当前 0 坏道，建议定期备份冷数据。")
                        : "固态盘健康正常，大文件连续读写时留意 M.2 散热装甲导热。";
                }
                else if (unassessedHddCount > 0)
                {
                    cSto.Grade = "部分覆盖";
                    cSto.Score = anyHeldCache ? 91 : 94;
                    cSto.EvidenceLine = string.Format("{0}块NVMe寿命{1}%/≤{2}°C ({3}) · {4}块休眠盘待唤醒建档",
                        validNvme, minLife, maxNvTemp, nvAgeLabel, unassessedHddCount);
                    cSto.AdviceLine = "固态定检指标正常；休眠机械盘遵循免唤醒保护，待自然唤醒后自动建档。";
                }
                else
                {
                    cSto.Grade = anyHeldCache ? "优良(定检)" : "优良";
                    cSto.Score = anyHeldCache ? 97 : 99;
                    cSto.EvidenceLine = validHdd > 0
                        ? string.Format("{0}块NVMe寿命{1}% · 机械盘0坏道/C1增速{2:0.0}次/h", validNvme, minLife, maxHddC1Rate)
                        : string.Format("{0}块NVMe寿命 {1}% · 温度 ≤{2}°C · 0错误 ({3})", validNvme, minLife, maxNvTemp, nvAgeLabel);
                    cSto.AdviceLine = "全盘 0 坏道与 0 介质错误，机械盘 C1 停泊频率平稳正常，长周期定检运行良好。";
                }
            }
            else
            {
                cSto.Grade = "数据不足"; cSto.Score = -1;
                cSto.EvidenceLine = unassessedHddCount > 0
                    ? string.Format("未建立NVMe定检基线 · {0}块机械盘免唤醒未测", unassessedHddCount)
                    : "尚未获取 NVMe 定检快照基线";
                cSto.AdviceLine = "可在「细则」页点击「立即拉取」建立首条固态盘健康基线。";
            }
            rep.Cards.Add(cSto);

            // Incorporate recent hardware root-cause incidents
            int activeIncWarn = 0;
            int activeIncCrit = 0;
            string latestIncTitle = "";
            if (data != null && data.Incidents != null)
            {
                for (int i = 0; i < data.Incidents.Count; i++)
                {
                    AnomalyIncident inc = data.Incidents[i];
                    if (string.Equals(inc.Severity, "Critical", StringComparison.OrdinalIgnoreCase))
                    {
                        activeIncCrit++;
                        if (string.IsNullOrEmpty(latestIncTitle)) latestIncTitle = inc.Title;
                    }
                    else if (string.Equals(inc.Severity, "Warning", StringComparison.OrdinalIgnoreCase))
                    {
                        activeIncWarn++;
                        if (string.IsNullOrEmpty(latestIncTitle)) latestIncTitle = inc.Title;
                    }
                }
            }

            // Weighted overall score across measured cards (CPU 22%, GPU 22%, Cooling 16%, RAM 14%, Power 14%, Storage 12%)
            int[] weights = new int[] { 22, 22, 16, 14, 14, 12 };
            double weightedSum = 0.0;
            int weightTotal = 0;
            int validCards = 0;
            int warnCount = 0;
            int critCount = 0;
            for (int i = 0; i < rep.Cards.Count; i++)
            {
                int w = i < weights.Length ? weights[i] : 15;
                if (rep.Cards[i].Score >= 0)
                {
                    weightedSum += rep.Cards[i].Score * w;
                    weightTotal += w;
                    validCards++;
                }
                if (rep.Cards[i].Grade != null && rep.Cards[i].Grade.IndexOf("关注", StringComparison.Ordinal) >= 0) warnCount++;
                if (rep.Cards[i].Grade == "异常") critCount++;
            }

            int rawScore = weightTotal > 0 ? (int)Math.Round(weightedSum / weightTotal) : 0;
            if (activeIncCrit > 0) rawScore = Math.Min(rawScore, 65);
            else if (activeIncWarn > 0) rawScore = Math.Min(rawScore, 86);
            rep.OverallScore = rawScore;

            if (validCards == 0) rep.OverallVerdict = "待采集硬件直读数据";
            else if (critCount > 0 || activeIncCrit > 0)
                rep.OverallVerdict = string.Format("发现 {0} 项异常风险 · 请优先核查", critCount + activeIncCrit);
            else if (warnCount > 0 || activeIncWarn > 0)
                rep.OverallVerdict = string.Format("整体良好 · 含 {0} 项建议关注项", warnCount + activeIncWarn);
            else rep.OverallVerdict = "整机硬件运行状态极佳";

            string sampleAge = (pt != null && !string.IsNullOrEmpty(pt.Timestamp)) ? ("采样 " + pt.Timestamp) : "初始化快照";
            int liveDirectCards = (validNvme > 0 && (anyHeldCache || unassessedHddCount > 0)) ? Math.Max(0, validCards - 1) : validCards;
            string stoCaveat = "";
            if (validNvme > 0 && (anyHeldCache || unassessedHddCount > 0))
            {
                stoCaveat = string.Format("；存储含 {0}{1}",
                    nvAgeLabel,
                    unassessedHddCount > 0 ? string.Format("及 {0}块免扰未测机械盘", unassessedHddCount) : "");
            }
            rep.ConfidenceNote = string.Format("实时直测 {0}/6 子系统（共评估 {1}/6{2}）· {3}",
                liveDirectCards, validCards, stoCaveat, sampleAge);
            string incTail = !string.IsNullOrEmpty(latestIncTitle) ? ("（近期归因提示: " + SanitizeAndRedactText(latestIncTitle, 48) + "）") : "";
            rep.SummaryParagraph = string.Format("[{0} · {1}] 综合评分 {2} 分：{3}{4}。",
                rep.Timestamp, rep.ScenarioLabel, rep.OverallScore, rep.OverallVerdict, incTail);

            lock (_sync)
            {
                _latestLocalReport = rep;
            }
            NotifyUpdated();
            return rep;
        }

        private static string ClassifyScenarioSanitized(TelemetryPoint pt)
        {
            if (pt == null) return "系统初始化采样";
            if (pt.IsGameRunning || (pt.GpuUtilPct >= 45 && pt.GpuPowerW >= 85.0))
                return "3D 游戏 / 图形活跃负载";
            if (pt.CpuTotalUtilityPct >= 45.0 || pt.CpuPkgPowerW >= 110.0)
                return "CPU 多核高强度运算负载";
            return "桌面常规轻载 / 待机场景";
        }

        private static string FindSlotModel(HardwareProfilePayload prof, string key, string fallback)
        {
            if (prof != null && prof.Items != null)
            {
                for (int i = 0; i < prof.Items.Count; i++)
                {
                    if (string.Equals(prof.Items[i].SlotKey, key, StringComparison.OrdinalIgnoreCase))
                    {
                        string eff = prof.Items[i].EffectiveModel;
                        if (!string.IsNullOrEmpty(eff)) return eff;
                    }
                }
            }
            return fallback ?? "";
        }

        // ==================== Privacy-Sanitized Forensic Log Builder & Async DeepSeek Client ====================
        private static string FormatExtremeBand(Dictionary<string, MetricValue> extremes, string key, string fmt, string unit)
        {
            if (extremes == null || string.IsNullOrEmpty(key)) return "";
            MetricValue mv;
            if (!extremes.TryGetValue(key, out mv) || mv == null || !mv.HasValue) return "";
            return string.Format("[极值 {0} ~ {1}{2}]", mv.Min.ToString(fmt), mv.Max.ToString(fmt), unit);
        }

        public string BuildSanitizedPromptPreview(DashboardPayload data, List<TelemetryPoint> recentRing = null)
        {
            RunLocalCheckup(data);
            string focus;
            lock (_sync) { focus = _focusMode ?? "all"; }

            TelemetryPoint pt = data != null ? data.Latest : null;
            AmdSmuInfo smu = data != null ? data.AmdSmu : null;
            HardwareProfilePayload prof = data != null ? data.HardwareProfile : null;
            Dictionary<string, MetricValue> ext = data != null ? data.Extremes : null;
            MsiHubStatus msi = data != null ? data.MsiHub : null;

            string focusDesc = "整机全子系统深度体检（均衡审视 CPU/GPU 温控、水冷风道、供电稳压、内存同频及磁盘健康）";
            if (focus == "game")
                focusDesc = "游戏帧率波动与瞬态卡顿专项排查（重点核查双 CCD 跨核调度偏斜、NVML 限频掩码、PCIe 链路重传、显存占用溢出及磁盘 I/O 延迟尖峰）";
            else if (focus == "thermal")
                focusDesc = "核心积热、温差与风扇噪音专项排查（重点核查 CPU Tctl 与 CCD 偏移、GPU 核心-热点 ΔT 均热表现、水泵/冷排/SYS_FAN 转速配比及主板环温/VRM 热量堆积）";
            else if (focus == "power_storage")
                focusDesc = "供电稳压与存储寿命专项排查（重点核查 ATX 三轨偏差、显卡 16-Pin 负载最低电压压降、NVMe 备用空间/错误计数、机械盘坏道与真实通电 ΔC1 停泊增速）";

            StringBuilder sb = new StringBuilder(6600);
            sb.AppendLine("请作为资深 PC 硬件故障诊断与热电分析工程师，独立审计以下【全量脱敏本机硬件遥测日志】（含装机型号、实时读数、本次会话 Min~Max 极值、SMU/NVML 限频标志、磁盘周期增量、网卡误码、异常事件簿及 60 秒黑匣子轨迹），严禁空洞套话：");
            sb.AppendLine("- 用户本次诊断侧重点: " + focusDesc);
            sb.AppendLine();

            // -------------------- Section 1: Runtime Context & Power Policy --------------------
            string osText = "Windows";
            if (prof != null && prof.FlatRows != null)
            {
                for (int i = 0; i < prof.FlatRows.Count; i++)
                {
                    if (prof.FlatRows[i].Label == "操作系统" && !string.IsNullOrEmpty(prof.FlatRows[i].Value))
                    {
                        osText = SanitizeAndRedactText(prof.FlatRows[i].Value, 64);
                        break;
                    }
                }
            }
            sb.AppendLine("【1. 系统运行上下文与电源策略】");
            sb.AppendLine(string.Format("- 操作系统: {0} | 系统连续运行: {1} | 传感器权限: {2}",
                osText,
                SanitizeAndRedactText(data != null ? (data.UptimeText ?? "未知") : "未知", 36),
                (data != null && data.IsElevated) ? "管理员 Ring-0 直读 (SMN/BAR0/SuperIO/NVMe 就绪)" : "标准受限模式"));
            sb.AppendLine(string.Format("- 当前负载场景: {0} (3D游戏标志={1}, 全屏图形标志={2}) | 电源策略: {3} ({4})",
                ClassifyScenarioSanitized(pt),
                (pt != null && pt.IsGameRunning) ? "是" : "否",
                (pt != null && pt.IsFullscreen3DLoad) ? "是" : "否",
                msi != null ? SanitizeAndRedactText(msi.ActivePowerSchemeName ?? "默认", 32) : "未知",
                msi != null ? SanitizeAndRedactText((msi.ActiveScenario ?? "Balanced") + " · " + (msi.ControlMode ?? ""), 48) : "标准"));
            sb.AppendLine();

            // -------------------- Section 2: Detailed Hardware, Firmware & Airflow Profile --------------------
            sb.AppendLine("【2. 详细硬件配置、固件版本与装机风道档案（已自动过滤主机名/用户名/序列号/路径/IP/MAC）】");
            if (prof != null && prof.Items != null)
            {
                for (int i = 0; i < prof.Items.Count; i++)
                {
                    HardwareSpecItem it = prof.Items[i];
                    string rawModel = !string.IsNullOrEmpty(it.EffectiveModel) ? it.EffectiveModel : "未补充具体型号";
                    string m = SanitizeAndRedactText(rawModel, 96);
                    if (it.SlotKey == "psu" && it.RatedWatts >= 250 && m.IndexOf(it.RatedWatts.ToString(), StringComparison.Ordinal) < 0)
                        m += " (额定 " + it.RatedWatts + "W)";

                    List<string> extras = new List<string>();
                    if (!string.IsNullOrEmpty(it.AutoDetail) && (it.IsAutoDetectable || it.SlotKey != "chassis"))
                        extras.Add(SanitizeAndRedactText(it.AutoDetail, 220));
                    if (!string.IsNullOrEmpty(it.UserNote))
                        extras.Add("装机备注: " + SanitizeAndRedactText(it.UserNote, 120));

                    string extraTail = extras.Count > 0 ? (" | " + string.Join(" · ", extras.ToArray())) : "";
                    sb.AppendLine(string.Format("- {0}: {1}{2}", SanitizeAndRedactText(it.Title, 28), m, extraTail));
                }
            }
            sb.AppendLine();

            if (pt != null)
            {
                // -------------------- Section 3: CPU, Dual-CCD, SMU Limits & Per-Core Skew --------------------
                sb.AppendLine("【3. 处理器 (CPU) 实时状态、双 CCD 分布、单核偏斜与会话极值】");
                string ccdTempPart = pt.HasCpuCcdTemp
                    ? string.Format(" | CCD1={0:0.0}°C, CCD2={1:0.0}°C, CCD峰值={2:0.0}°C {3}",
                        pt.CpuCcd1TempC, pt.CpuCcd2TempC, pt.CpuCcdMaxTempC, FormatExtremeBand(ext, "CpuCcdMaxTempC", "0.0", "°C"))
                    : "";
                string sockTempPart = pt.HasCpuSocketTemp ? string.Format(" | CPU底座={0:0.0}°C", pt.CpuSocketTempC) : "";
                sb.AppendLine(string.Format("- 温度分布: 封装 Tctl/Tdie={0:0.0}°C {1} (来源:{2}){3}{4}",
                    pt.CpuTempC, FormatExtremeBand(ext, "CpuTempC", "0.0", "°C"),
                    SanitizeAndRedactText(pt.CpuTempSource ?? "未知", 32), ccdTempPart, sockTempPart));

                string ccdPwrPart = pt.CpuHasDualCcd
                    ? string.Format(" | 双CCD功耗: CCD0={0:0.0}W {1}, CCD1={2:0.0}W {3}, 核心总和={4:0.0}W",
                        pt.CpuCcd0PowerW, FormatExtremeBand(ext, "CpuCcd0PowerW", "0.0", "W"),
                        pt.CpuCcd1PowerW, FormatExtremeBand(ext, "CpuCcd1PowerW", "0.0", "W"),
                        pt.CpuCoresSumPowerW)
                    : "";
                string smuLimPart = (smu != null && (smu.PptLimitW > 0 || smu.TdcLimitA > 0 || smu.EdcLimitA > 0))
                    ? string.Format(" | SMU限值: PPT={0:0.0}/{1:0}W, TDC={2:0.0}/{3:0}A, EDC={4:0.0}/{5:0}A",
                        smu.PptValueW, smu.PptLimitW, smu.TdcValueA, smu.TdcLimitA, smu.EdcValueA, smu.EdcLimitA)
                    : "";
                sb.AppendLine(string.Format("- 功耗与电流墙: 封装功耗={0:0.0}W {1}{2}{3}",
                    pt.CpuPkgPowerW, FormatExtremeBand(ext, "CpuPkgPowerW", "0.0", "W"), ccdPwrPart, smuLimPart));

                sb.AppendLine(string.Format("- 频率、负载与电压: 峰值频率={0:0}MHz {1} | 有效占用={2:0.0}% {3} (任务管理器口径={4:0.0}% {5}) | 活跃核 CCD0={6}, CCD1={7} | Vcore={8:0.000}V {9}, VSoC={10:0.000}V {11}",
                    pt.CpuMaxClockMHz, FormatExtremeBand(ext, "CpuMaxClockMHz", "0", "MHz"),
                    pt.CpuTotalUtilityPct, FormatExtremeBand(ext, "CpuTotalUtilityPct", "0.0", "%"),
                    pt.CpuTaskMgrUtilityPct, FormatExtremeBand(ext, "CpuTaskMgrUtilityPct", "0.0", "%"),
                    pt.ActiveCoresCcd0, pt.ActiveCoresCcd1,
                    pt.CpuCoreVoltV, FormatExtremeBand(ext, "CpuCoreVoltV", "0.000", "V"),
                    pt.CpuSocVoltV, FormatExtremeBand(ext, "CpuSocVoltV", "0.000", "V")));

                if (data != null && data.Cores != null && data.Cores.Count > 0)
                {
                    int parkedCnt = 0;
                    double minCoreClk = double.MaxValue, maxCoreClk = 0.0, sumActiveClk = 0.0;
                    int activeClkCnt = 0;
                    List<CoreTelemetry> sortedCores = new List<CoreTelemetry>(data.Cores);
                    for (int ci = 0; ci < sortedCores.Count; ci++)
                    {
                        CoreTelemetry c = sortedCores[ci];
                        if (c.IsParked) parkedCnt++;
                        if (c.ClockMHz > 0)
                        {
                            if (c.ClockMHz < minCoreClk) minCoreClk = c.ClockMHz;
                            if (c.ClockMHz > maxCoreClk) maxCoreClk = c.ClockMHz;
                            if (!c.IsParked) { sumActiveClk += c.ClockMHz; activeClkCnt++; }
                        }
                    }
                    sortedCores.Sort(delegate(CoreTelemetry a, CoreTelemetry b) { return b.PowerW.CompareTo(a.PowerW); });
                    StringBuilder topCoreSb = new StringBuilder();
                    for (int k = 0; k < Math.Min(4, sortedCores.Count); k++)
                    {
                        CoreTelemetry tc = sortedCores[k];
                        if (k > 0) topCoreSb.Append(", ");
                        topCoreSb.AppendFormat("C{0}(CCD{1})={2:0.0}W/{3:0}MHz/{4:0}%", tc.CoreIndex, tc.CcdIndex, tc.PowerW, tc.ClockMHz, tc.UtilityPct);
                    }
                    sb.AppendLine(string.Format("- 单核调度偏斜: 共 {0} 核 (Parked休眠={1} 核, 活跃均频={2:0}MHz, 核频跨度={3:0}~{4:0}MHz) | 功耗最高单核: {5}",
                        sortedCores.Count, parkedCnt,
                        activeClkCnt > 0 ? (sumActiveClk / activeClkCnt) : 0.0,
                        minCoreClk < double.MaxValue ? minCoreClk : 0.0, maxCoreClk,
                        topCoreSb.ToString()));
                }
                sb.AppendLine();

                // -------------------- Section 4: GPU Silicon, Throttle Mask, 16-Pin & PCIe Link --------------------
                sb.AppendLine("【4. 独立显卡 (GPU) 结温、NVML 限频掩码、供电轨与 PCIe 链路健康】");
                string hsMode = pt.GpuHotSpotState == HotSpotMeasurementState.Measured ? "物理实测"
                              : (pt.GpuHotSpotState == HotSpotMeasurementState.HeldShort ? "短时保持" : "热阻估算");
                sb.AppendLine(string.Format("- 温度与热阻温差: 核心={0:0.0}°C {1} | 热点={2}{3:0.0}°C {4} (ΔT={5:0.0}°C {6}, 模式:{7}/{8}) | 显存结温={9:0}°C {10}",
                    pt.GpuTempC, FormatExtremeBand(ext, "GpuTempC", "0.0", "°C"),
                    pt.GpuHotSpotState == HotSpotMeasurementState.Estimated ? "≈" : "",
                    pt.GpuHotSpotTempC, FormatExtremeBand(ext, "GpuHotSpotTempC", "0.0", "°C"),
                    pt.GpuHotSpotDeltaC, FormatExtremeBand(ext, "GpuHotSpotDeltaC", "0.0", "°C"),
                    hsMode, SanitizeAndRedactText(pt.GpuHotSpotSource ?? "未知", 28),
                    pt.GpuMemTempC, FormatExtremeBand(ext, "GpuMemTempC", "0", "°C")));

                string pin16Part = pt.HasGpu16PinVolt
                    ? string.Format("16-Pin(12V-2x6)={0:0.000}V {1}{2}",
                        pt.Gpu16PinVoltV,
                        FormatExtremeBand(ext, "Gpu16PinVoltV", "0.000", "V"),
                        pt.HasGpu16PinPower ? string.Format(" / {0:0.0}W {1}", pt.Gpu16PinPowerW, FormatExtremeBand(ext, "Gpu16PinPowerW", "0.0", "W")) : "")
                    : "16-Pin传感器未开放直读";
                string vddcPart = pt.HasGpuCoreVolt ? string.Format("GPU核心电压={0:0.000}V {1}", pt.GpuCoreVoltV, FormatExtremeBand(ext, "GpuCoreVoltV", "0.000", "V")) : "VDDC未开放";
                sb.AppendLine(string.Format("- 功耗、供电与限频标志: 整板功耗={0:0.0}/{1:0}W {2} | {3} | {4} | NVML限频掩码=0x{5:X} ({6})",
                    pt.GpuPowerW, pt.GpuPowerLimitW, FormatExtremeBand(ext, "GpuPowerW", "0.0", "W"),
                    pin16Part, vddcPart,
                    pt.GpuThrottleMask, SanitizeAndRedactText(pt.GpuThrottleText ?? "未报告", 64)));

                string fanDetail = string.Format("目标占空比={0}% {1}, Fan1={2}RPM {3}{4}{5}",
                    pt.GpuFanPct, FormatExtremeBand(ext, "GpuFanPct", "0", "%"),
                    pt.GpuFan1Rpm, FormatExtremeBand(ext, "GpuFan1Rpm", "0", "RPM"),
                    pt.GpuFan2Valid ? string.Format(", Fan2={0}RPM", pt.GpuFan2Rpm) : "",
                    pt.GpuFan3Valid ? string.Format(", Fan3={0}RPM", pt.GpuFan3Rpm) : "");
                sb.AppendLine(string.Format("- 频率、显存、风扇与PCIe链路: 核心频率={0}MHz {1}, 显存频率={2}MHz {3} | 核心占用={4}% {5}, 总线负载={6}% {7}, 视频引擎={8}% | 显存已用={9:0}/{10:0}MB (应用独占={11:0}MB, 驱动保留={12:0}MB) {13} | 风扇: {14} | PCIe=Gen{15}×{16} (最大支持×{17}, 链路重传累计={18}, 本秒增量=+{19})",
                    pt.GpuCoreClockMHz, FormatExtremeBand(ext, "GpuCoreClockMHz", "0", "MHz"),
                    pt.GpuMemClockMHz, FormatExtremeBand(ext, "GpuMemClockMHz", "0", "MHz"),
                    pt.GpuUtilPct, FormatExtremeBand(ext, "GpuUtilPct", "0", "%"),
                    pt.GpuBusLoadPct, FormatExtremeBand(ext, "GpuBusLoadPct", "0", "%"),
                    pt.GpuVideoLoadPct,
                    pt.GpuVramUsedMB, pt.GpuVramTotalMB, pt.GpuVramAppUsedMB, pt.GpuVramReservedMB,
                    FormatExtremeBand(ext, "GpuVramUsedMB", "0", "MB"),
                    fanDetail,
                    pt.GpuPcieGen, pt.GpuPcieWidth, pt.GpuMaxPcieWidth > 0 ? pt.GpuMaxPcieWidth : pt.GpuPcieWidth,
                    pt.GpuPcieReplays, pt.GpuPcieReplayDelta));
                sb.AppendLine();

                // -------------------- Section 5: Cooling Channels, Board Thermal & ATX Voltage Rails --------------------
                sb.AppendLine("【5. 水冷风道各通道转速、主板热敏分布与 ATX 供电轨极值】");
                List<string> sysFans = new List<string>();
                int[] sfArr = new int[] { pt.SysFan1Rpm, pt.SysFan2Rpm, pt.SysFan3Rpm, pt.SysFan4Rpm, pt.SysFan5Rpm, pt.SysFan6Rpm };
                for (int sfi = 0; sfi < sfArr.Length; sfi++)
                {
                    if (sfArr[sfi] >= 0) sysFans.Add(string.Format("SYS_FAN{0}={1}RPM", sfi + 1, sfArr[sfi]));
                }
                if (pt.HasEzConnFan) sysFans.Add(string.Format("EZ_CONN={0}RPM", pt.EzConnFanRpm));
                string sysFanText = sysFans.Count > 0 ? string.Join(", ", sysFans.ToArray()) : "无活跃SYS_FAN测速";

                sb.AppendLine(string.Format("- 散热测速 ({0}): 水冷水泵={1}RPM (占空比{2}%) {3} | CPU冷排风扇={4}RPM (占空比{5}%) {6} | 机箱风道: {7} {8}",
                    SanitizeAndRedactText(pt.SuperIoChipName ?? "Super I/O", 32),
                    pt.AioPumpRpm, pt.AioPumpDutyPct, FormatExtremeBand(ext, "AioPumpRpm", "0", "RPM"),
                    pt.CpuFanRpm, pt.CpuFanDutyPct, FormatExtremeBand(ext, "CpuFanRpm", "0", "RPM"),
                    sysFanText, FormatExtremeBand(ext, "SysFanMaxRpm", "0", "RPM")));

                sb.AppendLine(string.Format("- 主板热敏点: 主板环温(System)={0:0.0}°C {1} | 供电VRM(MOS)={2:0.0}°C {3} | 芯片组(PCH)={4:0.0}°C {5}",
                    pt.MoboSysTempC, FormatExtremeBand(ext, "MoboSysTempC", "0.0", "°C"),
                    pt.MoboMosTempC, FormatExtremeBand(ext, "MoboMosTempC", "0.0", "°C"),
                    pt.MoboPchTempC, FormatExtremeBand(ext, "MoboPchTempC", "0.0", "°C")));

                double dev12 = pt.HasMobo12V ? (Math.Abs(pt.Mobo12V - 12.0) / 12.0 * 100.0) : 0.0;
                double dev5 = pt.HasMobo5V ? (Math.Abs(pt.Mobo5V - 5.0) / 5.0 * 100.0) : 0.0;
                double dev33 = pt.HasMobo3V3 ? (Math.Abs(pt.Mobo3V3 - 3.3) / 3.3 * 100.0) : 0.0;
                sb.AppendLine(string.Format("- 板载稳压轨 (ATX规范±5%): +12V={0:0.000}V (偏差{1:0.00}%) {2} | +5V={3:0.000}V (偏差{4:0.00}%) {5} | +3.3V={6:0.000}V (偏差{7:0.00}%) {8} | DRAM VDD={9:0.000}V {10}",
                    pt.Mobo12V, dev12, FormatExtremeBand(ext, "Mobo12V", "0.000", "V"),
                    pt.Mobo5V, dev5, FormatExtremeBand(ext, "Mobo5V", "0.000", "V"),
                    pt.Mobo3V3, dev33, FormatExtremeBand(ext, "Mobo3V3", "0.000", "V"),
                    pt.DramVddV, FormatExtremeBand(ext, "DramVddV", "0.000", "V")));
                sb.AppendLine();

                // -------------------- Section 6: Memory Subsystem, UCLK/FCLK & Cache Latency --------------------
                sb.AppendLine("【6. 内存子系统、控制器同频/分频与缓存延迟阶梯】");
                string uclkInfo = (smu != null && (smu.Available || smu.UclkMHz > 0 || !string.IsNullOrEmpty(smu.UclkRatioText)))
                    ? string.Format("MCLK={0:0}MHz, UCLK={1:0}MHz, FCLK={2:0}MHz ({3})",
                        smu.MemClkMHz, smu.UclkMHz, smu.FclkMHz, SanitizeAndRedactText(smu.UclkRatioText ?? "", 36))
                    : "UCLK/FCLK未读";
                string timingsInfo = (smu != null && !string.IsNullOrEmpty(smu.TimingsSummary))
                    ? (" | 时序: " + SanitizeAndRedactText(smu.TimingsSummary, 64))
                    : "";
                string latInfo = (data != null && data.LatencyBench != null && data.LatencyBench.DramNs > 0)
                    ? string.Format(" | 实测访存延迟阶梯({0}): L1={1:0.0}ns, L2={2:0.0}ns, L3={3:0.0}ns, DRAM={4:0.0}ns",
                        SanitizeAndRedactText(data.LatencyBench.Timestamp ?? "", 20),
                        data.LatencyBench.L1Ns, data.LatencyBench.L2Ns, data.LatencyBench.L3Ns, data.LatencyBench.DramNs)
                    : " | 访存延迟阶梯: 未按需触发(可随时在本软件「内存」页点击「测试延迟」一键实测L1/L2/L3/DRAM)";
                sb.AppendLine(string.Format("- 容量与频率: 已用={0:0.0}/{1:0.0}GiB ({2:0.0}%) {3} | 标称速率={4} {5}MT/s ({6}) | {7}{8}{9}",
                    pt.RamUsedGB, pt.RamTotalGB, pt.RamUsedPct, FormatExtremeBand(ext, "RamUsedPct", "0.0", "%"),
                    data != null ? SanitizeAndRedactText(data.RamTypeName ?? "DDR", 12) : "DDR",
                    data != null ? data.RamSpeedMTs : 0,
                    data != null ? SanitizeAndRedactText(data.RamChannelSummary ?? "", 24) : "",
                    uclkInfo, timingsInfo, latInfo));
                sb.AppendLine();
            }

            // -------------------- Section 7: Storage SMART, Multi-Day Deltas & I/O Latency --------------------
            sb.AppendLine("【7. 存储阵列 SMART 健康、周期写入增量与实时 I/O 延迟尖峰】");
            if (pt != null)
            {
                sb.AppendLine(string.Format("- 全局磁盘I/O延迟监测: 当前最大读延迟={0:0.00}ms {1}, 当前最大写延迟={2:0.00}ms {3}, 近期最高延迟盘={4}",
                    pt.MaxDiskReadLatencyMs, FormatExtremeBand(ext, "MaxDiskReadLatencyMs", "0.00", "ms"),
                    pt.MaxDiskWriteLatencyMs, FormatExtremeBand(ext, "MaxDiskWriteLatencyMs", "0.00", "ms"),
                    SanitizeAndRedactText(string.IsNullOrEmpty(pt.HighestLatencyDisk) ? "无显著延迟" : pt.HighestLatencyDisk, 24)));
            }
            if (data != null && data.Disks != null)
            {
                for (int i = 0; i < data.Disks.Count; i++)
                {
                    DiskHealthInfo dk = data.Disks[i];
                    if (string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal))
                    {
                        if (dk.HasValidSmartRead && dk.HasAtaSmart)
                        {
                            bool c1Storm, c1Eol;
                            double c1Rate;
                            SlowHealthCollector.IsHddC1Concern(dk, out c1Storm, out c1Eol, out c1Rate);
                            DiskWindowDelta refD = (dk.SevenDayDelta != null && dk.SevenDayDelta.Available && dk.SevenDayDelta.HasAtaDeltas && dk.SevenDayDelta.DeltaPowerOnHours >= 1)
                                ? dk.SevenDayDelta
                                : ((dk.PrevDelta != null && dk.PrevDelta.Available && dk.PrevDelta.HasAtaDeltas) ? dk.PrevDelta : null);
                            string hddDelta = refD != null
                                ? string.Format(" | 实测通电增量({0}): ΔC1=+{1}次 / Δ通电={2}h → 真实通电增速={3:0.0}次/通电小时 ({4}), Δ坏道(05/C5/C6)=+{5}",
                                    SanitizeAndRedactText(refD.WindowLabel ?? "近期", 24),
                                    refD.DeltaLoadCycles, refD.DeltaPowerOnHours, refD.HourlyLoadCycles,
                                    c1Storm ? "增速偏快≥12次/h需排查轮询" : "安全线<12次/h，属固件EPC正常停泊",
                                    refD.DeltaReallocated + refD.DeltaPending + refD.DeltaUncorrectable)
                                : "";
                            sb.AppendLine(string.Format("- 盘 #{0} [SATA机械盘 · {1} · FW:{2}]: 卷={3} | 电源状态={4} | 温度={5}°C | 0xC1磁头加载循环累计={6}次 (归一化={7}/100, 机械设计寿命≥300000次, SMART故障阈值=0) | 05重映射={8}, C5待映射={9}, C6不可纠正={10}, C7_CRC={11} | 通电={12}h ({13}次), 04启停={14}次, C0断电缩回={15}次 | 累计读={16}GiB, 写={17}GiB{18}",
                                dk.DiskNumber, SanitizeAndRedactText(dk.Model, 48), SanitizeAndRedactText(dk.Firmware ?? "-", 20),
                                SanitizeAndRedactText(dk.VolumesSummary ?? "", 28),
                                dk.IsSleeping ? "当前休眠待机(免唤醒快照)" : "活跃在线(防C1零轮询保护)",
                                dk.HasTemperature ? dk.TemperatureC.ToString() : "-",
                                dk.LoadCycleCount, dk.LoadCycleNormalized,
                                dk.ReallocatedSectors, dk.PendingSectors, dk.UncorrectableSectors, dk.UdmaCrcErrors,
                                dk.PowerOnHours, dk.PowerOnCount, dk.StartStopCount, dk.PowerOffRetracts,
                                dk.HostReadsGiB, dk.HostWritesGiB, hddDelta));
                        }
                        else
                        {
                            sb.AppendLine(string.Format("- 盘 #{0} [SATA机械盘 · {1}]: 卷={2} | 当前休眠免唤醒保护中(待自然唤醒后采集SMART)",
                                dk.DiskNumber, SanitizeAndRedactText(dk.Model, 48),
                                SanitizeAndRedactText(dk.VolumesSummary ?? "", 28)));
                        }
                    }
                    else if (dk.HasValidSmartRead)
                    {
                        string deltaPart = (dk.PrevDelta != null && dk.PrevDelta.Available)
                            ? string.Format(" | 周期增量({0}): 写+{1}GiB(折合{2:0.0}GiB/天), 读+{3}GiB, 磨损+{4}%, 新增非安全关机+{5}, 新增介质错误+{6}",
                                SanitizeAndRedactText(dk.PrevDelta.WindowLabel ?? "较上次", 24),
                                dk.PrevDelta.DeltaWritesGiB, dk.PrevDelta.DailyWriteGiB, dk.PrevDelta.DeltaReadsGiB,
                                dk.PrevDelta.DeltaWearPctPoints, dk.PrevDelta.DeltaUnsafeShutdowns, dk.PrevDelta.DeltaMediaErrors)
                            : "";
                        sb.AppendLine(string.Format("- 盘 #{0} [{1} · {2} · FW:{3}]: 卷={4} | 实时综合温度={5}°C | CriticalWarning=0x{6:X2} | 剩余寿命={7}% (已用{8}%, 备用空间={9}%/阈值{10}%) | 通电={11}h ({12}次), 控制器忙={13}min | 累计读={14}GiB, 累计写={15}GiB | 0E介质错误={16}, 0F错误日志={17}, 0D非安全关机累计={18} | 实时读延迟={19:0.00}ms, 写延迟={20:0.00}ms{21}",
                            dk.DiskNumber, SanitizeAndRedactText(dk.DiskKind, 12), SanitizeAndRedactText(dk.Model, 48), SanitizeAndRedactText(dk.Firmware ?? "-", 20),
                            SanitizeAndRedactText(dk.VolumesSummary ?? "", 28),
                            dk.TemperatureC, dk.CriticalWarningMask,
                            dk.LifeRemainingPct, dk.PercentageUsed, dk.AvailableSparePct, dk.AvailableSpareThresholdPct,
                            dk.PowerOnHours, dk.PowerOnCount, dk.NvmeControllerBusyMinutes,
                            dk.HostReadsGiB, dk.HostWritesGiB,
                            dk.MediaErrors, dk.NvmeErrorLogEntries, dk.UnsafeShutdowns,
                            dk.ReadLatencyMs, dk.WriteLatencyMs, deltaPart));
                    }
                }
            }
            sb.AppendLine();

            // -------------------- Section 8: Physical Network Interfaces & Error Counters --------------------
            sb.AppendLine("【8. 物理网络适配器协商速率、吞吐极值与错包/丢包计数】");
            if (pt != null)
            {
                sb.AppendLine(string.Format("- 总吞吐率: 当前下行={0:0.0}KB/s {1}, 当前上行={2:0.0}KB/s {3}",
                    pt.NetRxKBps, FormatExtremeBand(ext, "NetRxKBps", "0.0", "KB/s"),
                    pt.NetTxKBps, FormatExtremeBand(ext, "NetTxKBps", "0.0", "KB/s")));
            }
            if (data != null && data.Nics != null)
            {
                int printedNics = 0;
                for (int i = 0; i < data.Nics.Count; i++)
                {
                    NicTelemetry nic = data.Nics[i];
                    if (!nic.IsPhysical) continue;
                    bool isUp = string.Equals(nic.Status, "Up", StringComparison.OrdinalIgnoreCase);
                    if (!isUp && nic.PacketErrors == 0 && nic.Discards == 0 && printedNics >= 2) continue;
                    printedNics++;
                    sb.AppendLine(string.Format("- 网卡 [{0}]: 状态={1} | 协商速率={2}Mbps (观测最高={3}Mbps) | 累计收={4}MB, 发={5}MB | 错包累计={6} (本秒+{7}), 丢包(Discards)={8}",
                        SanitizeAndRedactText(nic.Description ?? nic.Name ?? "网卡", 56),
                        SanitizeAndRedactText(nic.Status ?? "-", 12),
                        nic.LinkSpeedMbps, nic.MaxObservedSpeedMbps,
                        nic.TotalRxMB, nic.TotalTxMB, nic.PacketErrors, nic.PacketErrorDelta, nic.Discards));
                }
            }
            sb.AppendLine();

            // -------------------- Section 9: Anomaly Attribution Event Log & 60s Rolling Trajectory --------------------
            sb.AppendLine("【9. 硬件异常归因事件簿 & 最近 60 秒黑匣子遥测轨迹】");
            int addedInc = 0;
            if (data != null && data.Incidents != null)
            {
                for (int i = 0; i < data.Incidents.Count && addedInc < 8; i++)
                {
                    AnomalyIncident inc = data.Incidents[i];
                    if (inc == null) continue;
                    // Skip static startup capability banner, but keep all Critical/Warning AND diagnostic observations (e.g. SUSPECT_IDLE_HIGH_POWER / NVME_UNSAFE_SHUTDOWN_DELTA)
                    if (string.Equals(inc.Key, "GPU_HOTSPOT_MODE_INFO", StringComparison.OrdinalIgnoreCase)) continue;

                    addedInc++;
                    sb.AppendLine(string.Format("- 事件 #{0} [{1} | {2}/{3}] {4}",
                        addedInc,
                        SanitizeAndRedactText(inc.Timestamp ?? inc.TimeShort ?? "", 24),
                        SanitizeAndRedactText(inc.Severity ?? "Info", 12),
                        SanitizeAndRedactText(inc.Category ?? "HW", 16),
                        SanitizeAndRedactText(inc.Title ?? "", 80)));
                    if (!string.IsNullOrEmpty(inc.Symptom))
                        sb.AppendLine("    现象指标: " + SanitizeAndRedactText(inc.Symptom, 140));
                    if (!string.IsNullOrEmpty(inc.RootCause))
                        sb.AppendLine("    归因链路: " + SanitizeAndRedactText(inc.RootCause, 140));
                    if (inc.EvidenceSamples != null && inc.EvidenceSamples.Count > 0)
                    {
                        int sampleStart = Math.Max(0, inc.EvidenceSamples.Count - 4);
                        for (int sIdx = sampleStart; sIdx < inc.EvidenceSamples.Count; sIdx++)
                        {
                            sb.AppendLine("    事发轨迹: " + SanitizeAndRedactText(inc.EvidenceSamples[sIdx], 130));
                        }
                    }
                }
            }
            if (addedInc == 0)
            {
                sb.AppendLine("- 异常归因事件簿: 本次运行期间无任何温度越限、16-Pin掉压、水泵停转、ATX偏离、NVMe告警或WHEA/TDR内核重置事件记录。");
            }

            if (recentRing != null && recentRing.Count >= 2)
            {
                List<TelemetryPoint> nonNullRing = new List<TelemetryPoint>(recentRing.Count);
                for (int ri = 0; ri < recentRing.Count; ri++)
                {
                    if (recentRing[ri] != null) nonNullRing.Add(recentRing[ri]);
                }

                List<TelemetryPoint> winPts = new List<TelemetryPoint>(nonNullRing.Count);
                if (nonNullRing.Count > 0)
                {
                    ulong newestMono = nonNullRing[nonNullRing.Count - 1].MonotonicMs;
                    if (newestMono > 0UL)
                    {
                        for (int ri = 0; ri < nonNullRing.Count; ri++)
                        {
                            TelemetryPoint cand = nonNullRing[ri];
                            if (cand.MonotonicMs > 0UL && newestMono >= cand.MonotonicMs && (newestMono - cand.MonotonicMs) <= 60000UL)
                            {
                                winPts.Add(cand);
                            }
                        }
                    }
                }

                if (winPts.Count >= 2)
                {
                    double minCpuW = double.MaxValue, maxCpuW = 0, sumCpuW = 0;
                    double minCpuT = double.MaxValue, maxCpuT = 0, sumCpuT = 0;
                    double minGpuW = double.MaxValue, maxGpuW = 0, sumGpuW = 0;
                    double maxGpuHs = 0, maxDiskLat = 0;
                    int stallCount = 0;
                    double maxStallSec = 0;
                    ulong prevMono = 0UL;

                    for (int ri = 0; ri < winPts.Count; ri++)
                    {
                        TelemetryPoint rp = winPts[ri];
                        if (prevMono > 0UL && rp.MonotonicMs > prevMono && (rp.MonotonicMs - prevMono) > 3500UL)
                        {
                            stallCount++;
                            double gapS = (rp.MonotonicMs - prevMono) / 1000.0;
                            if (gapS > maxStallSec) maxStallSec = gapS;
                        }
                        prevMono = rp.MonotonicMs;

                        if (rp.CpuPkgPowerW < minCpuW) minCpuW = rp.CpuPkgPowerW;
                        if (rp.CpuPkgPowerW > maxCpuW) maxCpuW = rp.CpuPkgPowerW;
                        sumCpuW += rp.CpuPkgPowerW;

                        if (rp.CpuTempC > 0 && rp.CpuTempC < minCpuT) minCpuT = rp.CpuTempC;
                        if (rp.CpuTempC > maxCpuT) maxCpuT = rp.CpuTempC;
                        sumCpuT += rp.CpuTempC;

                        if (rp.GpuPowerW < minGpuW) minGpuW = rp.GpuPowerW;
                        if (rp.GpuPowerW > maxGpuW) maxGpuW = rp.GpuPowerW;
                        sumGpuW += rp.GpuPowerW;

                        if (rp.GpuHotSpotTempC > maxGpuHs) maxGpuHs = rp.GpuHotSpotTempC;
                        double dLat = Math.Max(rp.MaxDiskReadLatencyMs, rp.MaxDiskWriteLatencyMs);
                        if (dLat > maxDiskLat) maxDiskLat = dLat;
                    }

                    int cnt = winPts.Count;
                    ulong firstMono = winPts[0].MonotonicMs;
                    ulong lastMono = winPts[cnt - 1].MonotonicMs;
                    double actualSpanSec = (lastMono >= firstMono && firstMono > 0UL)
                        ? ((lastMono - firstMono) / 1000.0)
                        : (double)Math.Max(0, cnt - 1);

                    sb.AppendLine(string.Format("- 最近 60 秒单调时钟窗口统计 (实跨 {0:0.0}s · 采样 {1} 点): CPU功耗 {2:0.0}~{3:0.0}W (均值{4:0.0}W), CPU温度 {5:0.0}~{6:0.0}°C (均值{7:0.0}°C) | GPU功耗 {8:0.0}~{9:0.0}W (均值{10:0.0}W), GPU热点峰值 {11:0.0}°C | 窗口最大磁盘延迟 {12:0.00}ms | 采样调度缺口(>3.5s)={13}次{14}",
                        actualSpanSec, cnt,
                        minCpuW < double.MaxValue ? minCpuW : 0, maxCpuW, sumCpuW / cnt,
                        minCpuT < double.MaxValue ? minCpuT : 0, maxCpuT, sumCpuT / cnt,
                        minGpuW < double.MaxValue ? minGpuW : 0, maxGpuW, sumGpuW / cnt,
                        maxGpuHs, maxDiskLat, stallCount,
                        stallCount > 0 ? string.Format("(最长缺口{0:0.0}s)", maxStallSec) : ""));

                    sb.AppendLine("- 最近窗口关键时间点抽样序列:");
                    int step = Math.Max(1, (cnt - 1) / 7);
                    for (int si = 0; si < cnt; si += step)
                    {
                        TelemetryPoint sp = winPts[si];
                        sb.AppendLine(string.Format("    [{0}] CPU={1:0.0}W/{2:0.0}°C/{3:0}% | GPU={4:0.0}W/核心{5:0.0}°C/热点{6:0.0}°C/{7}%/限频0x{8:X} | 水泵={9}R | +12V={10:0.000}V | 盘延迟={11:0.00}ms",
                            SanitizeAndRedactText(sp.Timestamp ?? "-", 12),
                            sp.CpuPkgPowerW, sp.CpuTempC, sp.CpuTotalUtilityPct,
                            sp.GpuPowerW, sp.GpuTempC, sp.GpuHotSpotTempC, sp.GpuUtilPct, sp.GpuThrottleMask,
                            sp.AioPumpRpm, sp.Mobo12V, Math.Max(sp.MaxDiskReadLatencyMs, sp.MaxDiskWriteLatencyMs)));
                        if (si + step >= cnt && si != cnt - 1)
                        {
                            TelemetryPoint lp = winPts[cnt - 1];
                            sb.AppendLine(string.Format("    [{0} 最新] CPU={1:0.0}W/{2:0.0}°C/{3:0}% | GPU={4:0.0}W/核心{5:0.0}°C/热点{6:0.0}°C/{7}%/限频0x{8:X} | 水泵={9}R | +12V={10:0.000}V | 盘延迟={11:0.00}ms",
                                SanitizeAndRedactText(lp.Timestamp ?? "-", 12),
                                lp.CpuPkgPowerW, lp.CpuTempC, lp.CpuTotalUtilityPct,
                                lp.GpuPowerW, lp.GpuTempC, lp.GpuHotSpotTempC, lp.GpuUtilPct, lp.GpuThrottleMask,
                                lp.AioPumpRpm, lp.Mobo12V, Math.Max(lp.MaxDiskReadLatencyMs, lp.MaxDiskWriteLatencyMs)));
                        }
                    }
                }
            }
            sb.AppendLine();
            sb.AppendLine("【审计要求】：请完全独立审计上述原始遥测数据与极值，不盲从默认假设；明确区分「真实硬件故障隐患」、「非故障的可选设置微调」与「硬件架构正常物理特性」，并给出带具体指标和具体调节入口的可执行结论。");

            string finalPrompt = sb.ToString();
            // Scrub any dynamic extensionless foreground process name captured in live telemetry points
            HashSet<string> dynProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (pt != null && !string.IsNullOrEmpty(pt.ActiveGameName) && pt.ActiveGameName != "全屏 3D 负载" && pt.ActiveGameName.Length >= 2)
                dynProcs.Add(pt.ActiveGameName.Trim());
            if (recentRing != null)
            {
                for (int ri = 0; ri < recentRing.Count; ri++)
                {
                    TelemetryPoint rp = recentRing[ri];
                    if (rp != null && !string.IsNullOrEmpty(rp.ActiveGameName) && rp.ActiveGameName != "全屏 3D 负载" && rp.ActiveGameName.Length >= 2)
                        dynProcs.Add(rp.ActiveGameName.Trim());
                }
            }
            foreach (string procTok in dynProcs)
            {
                finalPrompt = Regex.Replace(finalPrompt, @"(?<![A-Za-z0-9])" + Regex.Escape(procTok) + @"(?![A-Za-z0-9])", "[前台游戏进程已脱敏]", RegexOptions.IgnoreCase);
            }
            return finalPrompt;
        }

        internal static string SanitizeAndRedactText(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "未知";
            string clean = s.Replace("\r", " ").Replace("\n", " ").Trim();

            try
            {
                string host = Environment.MachineName;
                if (!string.IsNullOrEmpty(host) && host.Length >= 2)
                    clean = Regex.Replace(clean, Regex.Escape(host), "[主机已脱敏]", RegexOptions.IgnoreCase);
                string usr = Environment.UserName;
                if (!string.IsNullOrEmpty(usr) && usr.Length >= 2)
                    clean = Regex.Replace(clean, Regex.Escape(usr), "[用户已脱敏]", RegexOptions.IgnoreCase);
            }
            catch { }

            // Redact quoted & unquoted Windows drive paths and UNC paths (including internal spaces in folder/file names!)
            clean = Regex.Replace(clean, "\"(?:[A-Za-z]:[\\\\/]|\\\\\\\\[^\"\\\\/]+[\\\\/])[^\"]*\"", "\"[路径已脱敏]\"");
            clean = Regex.Replace(clean, "'(?:[A-Za-z]:[\\\\/]|\\\\\\\\[^'\\\\/]+[\\\\/])[^']*'", "'[路径已脱敏]'");
            clean = Regex.Replace(clean, @"(?:[A-Za-z]:[\\/]|\\\\[^\s\\/,;:|]+[\\/])(?:[^\r\n\\/:*?""<>|,;，；|]+[\\/])*[^\r\n\\/:*?""<>|,;，；|]{1,80}?\.[A-Za-z0-9]{1,8}(?=$|[\s,;，；|。)）\]])", "[路径已脱敏]");
            clean = Regex.Replace(clean, @"(?:[A-Za-z]:[\\/]|\\\\[^\s\\/,;:|]+[\\/])(?:[^\r\n\\/:*?""<>|,;，；|）)\]]+[\\/])*(?:[^\s\r\n\\/:*?""<>|,;，；|。)）\]]+(?: [A-Za-z0-9_.\-()~@#$%^&+=!\[\]{}]+)*)?", "[路径已脱敏]");
            clean = Regex.Replace(clean, @"https?://[^\s,;)\]]+", "[链接已脱敏]", RegexOptions.IgnoreCase);
            clean = Regex.Replace(clean, @"\b[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}\b", "[邮箱已脱敏]");

            // Redact IPv6 (full, IPv4-mapped/embedded, and :: compressed with optional %zone) BEFORE IPv4 & MAC
            clean = Regex.Replace(clean, @"(?<![0-9A-Fa-f:])(?:[0-9A-Fa-f]{1,4}:){7}[0-9A-Fa-f]{1,4}(?:%[0-9A-Za-z_.\-]+)?(?![0-9A-Fa-f:])", "[IP已脱敏]");
            clean = Regex.Replace(clean, @"(?<![0-9A-Fa-f:])(?:(?:[0-9A-Fa-f]{1,4}:){6}|::(?:[0-9A-Fa-f]{1,4}:){0,5}|(?:[0-9A-Fa-f]{1,4}:){1,5}:(?:[0-9A-Fa-f]{1,4}:){0,4})(?:\d{1,3}\.){3}\d{1,3}(?:%[0-9A-Za-z_.\-]+)?", "[IP已脱敏]");
            clean = Regex.Replace(clean, @"(?<![0-9A-Fa-f:])(?:(?:[0-9A-Fa-f]{1,4}:){1,7}:|(?:[0-9A-Fa-f]{1,4}:){1,6}:[0-9A-Fa-f]{1,4}|(?:[0-9A-Fa-f]{1,4}:){1,5}(?::[0-9A-Fa-f]{1,4}){1,2}|(?:[0-9A-Fa-f]{1,4}:){1,4}(?::[0-9A-Fa-f]{1,4}){1,3}|(?:[0-9A-Fa-f]{1,4}:){1,3}(?::[0-9A-Fa-f]{1,4}){1,4}|(?:[0-9A-Fa-f]{1,4}:){1,2}(?::[0-9A-Fa-f]{1,4}){1,5}|[0-9A-Fa-f]{1,4}:(?::[0-9A-Fa-f]{1,4}){1,6}|:(?::[0-9A-Fa-f]{1,4}){1,7}|::)(?:%[0-9A-Za-z_.\-]+)?(?![0-9A-Fa-f:])", "[IP已脱敏]");
            clean = Regex.Replace(clean, @"\b(?:\d{1,3}\.){3}\d{1,3}\b", "[IP已脱敏]");
            clean = Regex.Replace(clean, @"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", "[MAC已脱敏]");

            // Redact executable / script / process file names AND extensionless process names in incident titles/symptoms/causes
            clean = Regex.Replace(clean, @"\b[\w\-.]+\.(?:exe|dll|sys|bat|cmd|ps1|vbs|msi)\b", "[进程已脱敏]", RegexOptions.IgnoreCase);
            clean = Regex.Replace(clean, @"游戏期间双 CCD 同时活跃\s*\([^)]+\)", "游戏期间双 CCD 同时活跃 ([前台游戏进程已脱敏])");
            clean = Regex.Replace(clean, @"最高进程:\s*(?!未定名高负载进程)[^|，,；;\r\n）)]+", "最高进程: [高负载进程已脱敏]");
            clean = Regex.Replace(clean, @"(?<=(?:后台或)?桌面进程\s+).+?(?=\s*持续满载运行)", "[高负载进程已脱敏]");

            // Redact explicit S/N labels, API keys, UUIDs, NVMe EUI/WWN hex IDs, barcodes, and >=24-char serial-like tokens (preserving public SKU/part models!)
            clean = Regex.Replace(clean, @"\bsk-[A-Za-z0-9\-_]{8,}\b", "[密钥已脱敏]", RegexOptions.IgnoreCase);
            clean = Regex.Replace(clean, @"(?i)\b(?:S/?N|Serial|序列号)\s*[:=#]?\s*[A-Za-z0-9\-_]{4,}\b", "[序列号已脱敏]");
            clean = Regex.Replace(clean, @"\beui\.[0-9A-Fa-f]{12,}\b", "[盘EUI已脱敏]", RegexOptions.IgnoreCase);
            clean = Regex.Replace(clean, @"\b[0-9A-Fa-f]{16,}\b", "[硬件ID已脱敏]");
            clean = Regex.Replace(clean, @"\b[0-9A-Fa-f]{8}-(?:[0-9A-Fa-f]{4}-){3}[0-9A-Fa-f]{12}\b", "[UUID已脱敏]");
            clean = Regex.Replace(clean, @"\b[0-9A-Z]{6,}_[0-9A-Z]{8,}\b", "[条码已脱敏]");
            clean = Regex.Replace(clean, @"\b(?=[A-Za-z0-9\-_]{24,}\b)(?=.*\d)(?=.*[A-Za-z])[A-Za-z0-9\-_]+\b", "[长编号已脱敏]");

            while (clean.Contains("  ")) clean = clean.Replace("  ", " ");
            if (maxLen > 4 && clean.Length > maxLen) clean = clean.Substring(0, maxLen - 1) + "…";
            return clean;
        }

        public string StartDeepSeekAnalysisAsync(DashboardPayload snapshot, List<TelemetryPoint> recentRing = null)
        {
            bool en = UiI18n.IsEn(snapshot);
            string apiKey;
            string model;
            long myGen;
            lock (_sync)
            {
                if (_isAiRunning) return en ? "AI deep diagnostics is already running..." : "AI 深度分析正在请求中，请稍候或点击取消...";
                apiKey = _sessionApiKey;
                model = _modelName;
                if (string.IsNullOrEmpty(apiKey))
                {
                    return en
                        ? "DeepSeek API Key not configured. Click 'API Key' to enter your key first."
                        : "尚未配置 DeepSeek API 密钥，请先点击「配置密钥」录入后再发起分析";
                }
                myGen = ++_requestGeneration;
                _cancelRequested = false;
                _isAiRunning = true;
                _aiStatus = en
                    ? "Running DeepSeek Reasoner hardware diagnostics (16K quota, ~5–25s)..."
                    : (model == "deepseek-reasoner"
                        ? "正在调用 DeepSeek Reasoner 深度排障推理 (配额 16384 tokens，请稍候 5~25 秒)..."
                        : "正在请求 DeepSeek Chat 快速硬件诊断 (配额 4096 tokens)...");
            }

            string sanitizedUserPrompt = BuildSanitizedPromptPreview(snapshot, recentRing);
            lock (_sync)
            {
                if (_requestGeneration == myGen) _lastSentPrompt = sanitizedUserPrompt;
            }
            NotifyUpdated();

            ThreadPool.QueueUserWorkItem(delegate
            {
                HttpWebRequest req = null;
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    lock (_sync)
                    {
                        if (_cancelRequested || _requestGeneration != myGen)
                        {
                            if (_requestGeneration == myGen)
                            {
                                _aiStatus = "已手动取消 DeepSeek 请求";
                            }
                            return;
                        }
                    }

                    try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }

                    bool isReasoner = string.Equals(model, "deepseek-reasoner", StringComparison.OrdinalIgnoreCase);
                    int maxTokens = isReasoner ? 16384 : 4096;
                    int timeoutMs = isReasoner ? 120000 : 60000;

                    Dictionary<string, object> body = new Dictionary<string, object>();
                    body["model"] = model;
                    body["stream"] = false;
                    body["max_tokens"] = maxTokens;
                    if (!isReasoner) body["temperature"] = 0.25;

                    List<Dictionary<string, string>> msgs = new List<Dictionary<string, string>>();
                    Dictionary<string, string> sysMsg = new Dictionary<string, string>();
                    sysMsg["role"] = "system";
                    sysMsg["content"] = en
                        ? ("You are a senior PC hardware diagnostics engineer. Audit the user's hardware SKUs, live telemetry, session Min~Max extremes, 60s trajectory, and SMART deltas.\n" +
                           "Strict output rules:\n" +
                           "1. NEVER write prose paragraphs and NEVER count characters. Separate key numbers from plain-English conclusions so the UI renders a clean aligned table.\n" +
                           "2. Distinguish genuine faults (WARN/CRIT), optional non-fault tuning (TUNE), and normal hardware physics (OK/INFO, e.g. Ryzen Tctl offset, idle 0-RPM GPU fan, HDD <12/h normal EPC parking).\n" +
                           "3. Output EXACTLY 7 pipe-delimited ('|') single lines with NO markdown (#, **, bullets) and NO extra text:\n" +
                           "VERDICT | <OK or TUNE or WARN or CRIT> | <Clean 1-sentence overall summary without cramming numbers, <= 16 words>\n" +
                           "ITEM | Core & Thermal | <OK/INFO/TUNE/WARN/CRIT> | <2 key numbers only, <= 26 chars, e.g. CPU 60°C · GPU ΔT 2.9°C> | <Plain conclusion without repeating numbers, <= 14 words>\n" +
                           "ITEM | Cooling & Airflow | <OK/INFO/TUNE/WARN/CRIT> | <2 key numbers only, <= 26 chars, e.g. Pump 3100R · VRM 47.5°C> | <Plain conclusion on loop & board airflow, <= 14 words>\n" +
                           "ITEM | Power & Memory | <OK/INFO/TUNE/WARN/CRIT> | <2 key numbers only, <= 26 chars, e.g. 16Pin 12.05V · DDR5 1:1> | <Plain conclusion on rail stability & sync, <= 14 words>\n" +
                           "ITEM | Storage & Link | <OK/INFO/TUNE/WARN/CRIT> | <2 key numbers only, <= 26 chars, e.g. SSD 100% · C1 3.1/h> | <Plain conclusion on drives, PCIe & NIC, <= 14 words>\n" +
                           "ACTION | <Optional Tune / Priority Check / No Change> | <Short target <= 3 words> | <Concrete BIOS/OS path & target value, or why no change is needed, <= 22 words>\n" +
                           "ACTION | <Peak Re-Test / Routine Care> | <Short target <= 3 words> | <Concise verification tip, e.g. play a 3D game for 10m then click Re-Analyze, <= 22 words>")
                        : ("你是资深 PC 硬件故障诊断工程师。请独立审计本机硬件型号、实时读数、会话极值(Min~Max)、60秒轨迹与磁盘增量。\n" +
                           "输出铁律：\n" +
                           "1. 严禁输出大段密集文字，严禁在思考时逐字数格子！必须将「核心实测数值」与「简明定论」分列输出，供界面渲染为对齐清爽的体检表格。\n" +
                           "2. 严格区分：真实故障(WARN/CRIT)、非故障可选微调(TUNE)、硬件正常物理设计(OK/INFO，如 Zen5 轻载 Tctl 偏移、显卡低载 0RPM 停转、机械盘通电增速<12次/h 属固件 EPC 正常停泊)。\n" +
                           "3. 请严格只输出以下 7 行以竖线 `|` 分隔的单行记录（禁止任何井号、星号、序号或多余解释）：\n" +
                           "VERDICT | <填 OK 或 TUNE 或 WARN 或 CRIT> | <一句清爽直白的总体定性，不堆砌零碎数字，28字以内>\n" +
                           "ITEM | 核心温控 | <填 OK/INFO/TUNE/WARN/CRIT> | <仅写2个关键实测值，如 CPU 59.8°C · 热点ΔT 2.9°C> | <一句简明定论，不重复左侧数字，24字以内>\n" +
                           "ITEM | 水冷风道 | <填 OK/INFO/TUNE/WARN/CRIT> | <仅写2个关键实测值，如 水泵 3100RPM · VRM 47.5°C> | <一句简明定论，24字以内>\n" +
                           "ITEM | 供电内存 | <填 OK/INFO/TUNE/WARN/CRIT> | <仅写2个关键实测值，如 16Pin 12.05V · 6000同频> | <一句简明定论，24字以内>\n" +
                           "ITEM | 存储链路 | <填 OK/INFO/TUNE/WARN/CRIT> | <仅写2个关键实测值，如 固态100% · C1 3.1次/h> | <一句简明定论，24字以内>\n" +
                           "ACTION | <填 无需改动 或 可选微调 或 优先排查> | <简短对象≤8字，如 5GbE网卡速率> | <清晰可执行步骤（写明具体设置入口与目标值，非故障须注明），38字以内>\n" +
                           "ACTION | <填 满载复测 或 日常巡检> | <简短对象≤8字，如 高负载峰值复测> | <清晰验证指引（如运行3D游戏10分钟保留后台极值后再点重新诊断），38字以内>");
                    msgs.Add(sysMsg);

                    Dictionary<string, string> usrMsg = new Dictionary<string, string>();
                    usrMsg["role"] = "user";
                    usrMsg["content"] = sanitizedUserPrompt;
                    msgs.Add(usrMsg);
                    body["messages"] = msgs;

                    byte[] payloadBytes = Encoding.UTF8.GetBytes(LiteJson.Serialize(body));

                    req = (HttpWebRequest)WebRequest.Create(DefaultEndpoint);
                    req.Method = "POST";
                    req.ContentType = "application/json; charset=utf-8";
                    req.Accept = "application/json";
                    req.Headers["Authorization"] = "Bearer " + apiKey;
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    req.AllowAutoRedirect = false;
                    req.ContentLength = payloadBytes.Length;

                    bool shouldAbortNow = false;
                    lock (_sync)
                    {
                        if (_cancelRequested || _requestGeneration != myGen)
                        {
                            shouldAbortNow = true;
                        }
                        else
                        {
                            _activeRequest = req;
                        }
                    }
                    if (shouldAbortNow)
                    {
                        try { req.Abort(); } catch { }
                        lock (_sync)
                        {
                            if (_requestGeneration == myGen)
                            {
                                _aiStatus = "已手动取消 DeepSeek 请求";
                            }
                        }
                        return;
                    }

                    using (Stream reqStream = req.GetRequestStream())
                    {
                        reqStream.Write(payloadBytes, 0, payloadBytes.Length);
                    }

                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream respStream = resp.GetResponseStream())
                    {
                        string rawResp = ReadBoundedUtf8(respStream, 1048576);
                        sw.Stop();
                        string content, reasoning, finishReason;
                        int pTok, cTok, rTok;
                        ExtractChatCompletionPayload(rawResp, out content, out reasoning, out finishReason, out pTok, out cTok, out rTok);
                        TryPublishCompletedResponse(myGen, model, content, reasoning, finishReason, (int)sw.ElapsedMilliseconds, pTok, cTok, rTok);
                    }
                }
                catch (WebException wex)
                {
                    string errDetail = "网络请求超时或中断";
                    if (wex.Status == WebExceptionStatus.RequestCanceled)
                    {
                        errDetail = "已手动取消 DeepSeek 请求";
                    }
                    else if (wex.Response is HttpWebResponse)
                    {
                        HttpWebResponse hr = (HttpWebResponse)wex.Response;
                        int code = (int)hr.StatusCode;
                        if (code == 401) errDetail = "API 密钥认证失败 (HTTP 401)，请核对密钥是否正确";
                        else if (code == 402) errDetail = "DeepSeek 账户余额不足 (HTTP 402)";
                        else if (code == 429) errDetail = "请求过于频繁触发限流 (HTTP 429)，请稍后再试";
                        else errDetail = "服务端返回 HTTP " + code;
                    }
                    lock (_sync)
                    {
                        if (_requestGeneration == myGen)
                        {
                            _aiStatus = _cancelRequested ? "已手动取消 DeepSeek 请求" : errDetail;
                        }
                    }
                }
                catch
                {
                    lock (_sync)
                    {
                        if (_requestGeneration == myGen)
                        {
                            _aiStatus = _cancelRequested ? "已手动取消 DeepSeek 请求" : "调用 DeepSeek 接口时发生异常，请检查网络连接";
                        }
                    }
                }
                finally
                {
                    apiKey = "";
                    lock (_sync)
                    {
                        if (_requestGeneration == myGen)
                        {
                            _activeRequest = null;
                            _isAiRunning = false;
                        }
                    }
                    NotifyUpdated();
                }
            });

            return en
                ? "Started DeepSeek Reasoner deep diagnostics..."
                : "已发起异步 DeepSeek 全量日志排障分析（本地体检报告保持实时可用）...";
        }

        private bool TryPublishCompletedResponse(
            long myGen,
            string model,
            string content,
            string reasoning,
            string finishReason,
            int latencyMs,
            int promptTok,
            int completionTok,
            int reasoningTok)
        {
            lock (_sync)
            {
                if (_cancelRequested || _requestGeneration != myGen)
                {
                    if (_requestGeneration == myGen)
                    {
                        _aiStatus = "已手动取消 DeepSeek 请求";
                    }
                    return false;
                }

                _aiCompletedAt = DateTime.Now.ToString("HH:mm:ss");
                _aiCompletedUtcIso = DateTime.UtcNow.ToString("o");
                _lastLatencyMs = latencyMs;
                _lastPromptTokens = promptTok;
                _lastCompletionTokens = completionTok;
                _lastReasoningTokens = reasoningTok;
                _aiReasoningText = !string.IsNullOrEmpty(reasoning) ? reasoning.Trim() : "";

                if (!string.IsNullOrEmpty(content))
                {
                    _aiReportText = content.Trim();
                    string tokPart = reasoningTok > 0
                        ? string.Format(" · 耗时 {0:0.0}s · 思维链 {1} tok", latencyMs / 1000.0, reasoningTok)
                        : string.Format(" · 耗时 {0:0.0}s", latencyMs / 1000.0);
                    _aiStatus = string.Format("DeepSeek ({0}) 分析完成于 {1}{2}", model, _aiCompletedAt, tokPart);
                }
                else if (string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase))
                {
                    _aiStatus = "DeepSeek 推理超出输出配额上限 (finish_reason=length)，请重试或切换 Chat 快速模式";
                }
                else
                {
                    _aiStatus = "DeepSeek 返回内容为空，请稍后重试";
                }
                return true;
            }
        }

        public string CancelActiveRequest()
        {
            HttpWebRequest req;
            lock (_sync)
            {
                if (!_isAiRunning) return "当前无运行中的 AI 请求";
                _cancelRequested = true;
                _requestGeneration++;
                _isAiRunning = false;
                _aiStatus = "已手动取消 DeepSeek 请求";
                req = _activeRequest;
                _activeRequest = null;
            }
            if (req != null)
            {
                try { req.Abort(); } catch { }
            }
            NotifyUpdated();
            return "已取消 DeepSeek 分析请求";
        }

        public Dictionary<string, object> RunSecurityAndCancellationSelfTest(string baseLogsDir)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            string testDir = Path.Combine(baseLogsDir, "verify_acl_selftest");
            try
            {
                if (Directory.Exists(testDir)) Directory.Delete(testDir, true);
                Directory.CreateDirectory(testDir);
                Program.EnsureRestrictedLogsDirectoryAcl(testDir);

                HardwareAssessmentEngine iso = new HardwareAssessmentEngine(testDir);
                string msg1;
                bool save1 = iso.SaveApiKeyAndModel("sk-selftest-dummy-00000000", "deepseek-chat", true, false, out msg1);
                string cfgFile = Path.Combine(testDir, "ai_settings.json");
                string bakFile = cfgFile + ".bak";
                string tmpFile = cfgFile + ".tmp";

                bool msg2Ok = iso.SaveApiKeyAndModel("sk-selftest-dummy-11111111", "deepseek-reasoner", true, false, out msg1);
                bool aclValidAfterReplace = File.Exists(cfgFile) && Program.VerifyRestrictedFileSecurity(new FileInfo(cfgFile).GetAccessControl());
                bool zeroBakCreated = !File.Exists(bakFile) && !File.Exists(tmpFile);

                string clearMsg;
                bool cleared = iso.SaveApiKeyAndModel("", "deepseek-chat", false, true, out clearMsg);
                string postClearJson = File.Exists(cfgFile) ? File.ReadAllText(cfgFile, Encoding.UTF8) : "";
                bool keyScrubbedOnClear = cleared && postClearJson.IndexOf("sk-selftest-dummy", StringComparison.Ordinal) < 0;

                // Verify cancellation beats late response publication
                long simulatedGen;
                lock (iso._sync)
                {
                    simulatedGen = ++iso._requestGeneration;
                    iso._cancelRequested = false;
                    iso._isAiRunning = true;
                    iso._aiReportText = "";
                }
                iso.CancelActiveRequest();
                bool latePublishAccepted = iso.TryPublishCompletedResponse(simulatedGen, "deepseek-chat", "不应写入的迟到响应", "", "stop", 100, 10, 10, 0);
                AiAnalysisState postCancel = iso.GetAiStateSnapshot();

                res["ZeroBytePreWriteAclSaveSucceeded"] = save1 && msg2Ok;
                res["DestinationFileAclProtected"] = aclValidAfterReplace;
                res["ZeroBakOrTmpResidual"] = zeroBakCreated;
                res["DiskKeyScrubbedOnClear"] = keyScrubbedOnClear;
                res["LateResponseBlockedAfterCancel"] = (!latePublishAccepted)
                    && string.IsNullOrEmpty(postCancel.ReportText)
                    && !postCancel.IsRunning
                    && postCancel.StatusText == "已手动取消 DeepSeek 请求";

                // Verify privacy redaction across extensionless incident process names, spaced Windows/UNC paths, and IPv6 variants
                DashboardPayload mockData = new DashboardPayload();
                mockData.Latest = new TelemetryPoint { Timestamp = "13:10:13", MonotonicMs = 95000UL, IsGameRunning = true, ActiveGameName = "SampleGame", CpuTempC = 72.5, CpuPkgPowerW = 115.0, GpuTempC = 60.0, GpuHotSpotTempC = 68.0, GpuPowerW = 180.0 };
                mockData.HardwareProfile = new HardwareProfilePayload();
                mockData.HardwareProfile.Items = new List<HardwareSpecItem>
                {
                    new HardwareSpecItem
                    {
                        SlotKey = "gpu",
                        Title = "独立显卡",
                        AutoModel = "RTX 5070 Ti",
                        AutoDetail = "PCI SUBSYS 1458:4181",
                        UserNote = "日志在 C:\\Private Folder\\My Secret.txt 及 \\\\CorpNas\\Team Share\\keys.pem 网关 fe80::1ff:fe23:4567:890a%eth0 与 2001:0db8:85a3::8a2e:0370:7334 及 ::ffff:10.0.0.5 和 ::1 请核查"
                    }
                };
                mockData.Incidents = new List<AnomalyIncident>
                {
                    new AnomalyIncident
                    {
                        Id = "inc1",
                        Key = "CPU_DUAL_CCD_SPILL",
                        Timestamp = "2026-11-28 13:10:05",
                        Severity = "Info",
                        Category = "CPU",
                        Title = "游戏期间双 CCD 同时活跃 (SampleGame)",
                        Symptom = "未检测到前台全屏 3D 游戏 · 15 秒窗口内 CPU 增量最高进程: SecretWorker Studio",
                        RootCause = "后台或桌面进程 SecretWorker Studio 持续满载运行，使处理器或显卡功耗维持高位",
                        EvidenceSamples = new List<string> { "13:10:04 | CPU=118.2W | 路径 D:\\My Games\\SampleGame\\crash dump.log" }
                    }
                };

                // Simulate 64 ring samples where early samples occurred at t=5s..20s, followed by a 30s sleep gap, and recent samples up to t=95s
                List<TelemetryPoint> gapRing = new List<TelemetryPoint>();
                gapRing.Add(new TelemetryPoint { Timestamp = "13:08:40", MonotonicMs = 5000UL, CpuPkgPowerW = 199.0, CpuTempC = 89.0, GpuPowerW = 290.0 });
                gapRing.Add(new TelemetryPoint { Timestamp = "13:08:55", MonotonicMs = 20000UL, CpuPkgPowerW = 195.0, CpuTempC = 88.0, GpuPowerW = 285.0 });
                gapRing.Add(new TelemetryPoint { Timestamp = "13:09:15", MonotonicMs = 40000UL, CpuPkgPowerW = 90.0, CpuTempC = 62.0, GpuPowerW = 150.0 });
                gapRing.Add(new TelemetryPoint { Timestamp = "13:09:45", MonotonicMs = 70000UL, CpuPkgPowerW = 92.0, CpuTempC = 63.0, GpuPowerW = 152.0 });
                gapRing.Add(new TelemetryPoint { Timestamp = "13:10:13", MonotonicMs = 95000UL, CpuPkgPowerW = 95.0, CpuTempC = 64.0, GpuPowerW = 155.0 });

                string builtPrompt = iso.BuildSanitizedPromptPreview(mockData, gapRing);
                bool procRedacted = builtPrompt.IndexOf("SampleGame", StringComparison.OrdinalIgnoreCase) < 0
                    && builtPrompt.IndexOf("SecretWorker", StringComparison.OrdinalIgnoreCase) < 0;
                bool spacedPathsRedacted = builtPrompt.IndexOf("Private Folder", StringComparison.OrdinalIgnoreCase) < 0
                    && builtPrompt.IndexOf("My Secret", StringComparison.OrdinalIgnoreCase) < 0
                    && builtPrompt.IndexOf("Team Share", StringComparison.OrdinalIgnoreCase) < 0
                    && builtPrompt.IndexOf("keys.pem", StringComparison.OrdinalIgnoreCase) < 0
                    && builtPrompt.IndexOf("crash dump", StringComparison.OrdinalIgnoreCase) < 0;
                bool ipv6RedactedAndSafe = builtPrompt.IndexOf("fe80:", StringComparison.OrdinalIgnoreCase) < 0
                    && builtPrompt.IndexOf("2001:0db8", StringComparison.OrdinalIgnoreCase) < 0
                    && builtPrompt.IndexOf("10.0.0.5", StringComparison.OrdinalIgnoreCase) < 0
                    && builtPrompt.IndexOf("::1", StringComparison.OrdinalIgnoreCase) < 0
                    && builtPrompt.IndexOf("1458:4181", StringComparison.Ordinal) >= 0
                    && builtPrompt.IndexOf("13:10:13", StringComparison.Ordinal) >= 0;
                bool mono60sAccurate = builtPrompt.IndexOf("实跨 55.0s · 采样 3 点", StringComparison.Ordinal) >= 0
                    && builtPrompt.IndexOf("采样调度缺口(>3.5s)=2次(最长缺口30.0s)", StringComparison.Ordinal) >= 0
                    && builtPrompt.IndexOf("13:08:40", StringComparison.Ordinal) < 0
                    && builtPrompt.IndexOf("199.0", StringComparison.Ordinal) < 0;

                // Also verify that un-timestamped (MonotonicMs == 0) samples are strictly rejected rather than mislabeled as a 60s monotonic window
                List<TelemetryPoint> zeroMonoRing = new List<TelemetryPoint>
                {
                    new TelemetryPoint { Timestamp = "13:00:01", MonotonicMs = 0UL, CpuPkgPowerW = 88.0, CpuTempC = 60.0 },
                    new TelemetryPoint { Timestamp = "13:02:30", MonotonicMs = 0UL, CpuPkgPowerW = 92.0, CpuTempC = 62.0 }
                };
                string zeroMonoPrompt = iso.BuildSanitizedPromptPreview(mockData, zeroMonoRing);
                bool zeroMonoRejected = zeroMonoPrompt.IndexOf("最近 60 秒单调时钟窗口统计", StringComparison.Ordinal) < 0;

                res["IncidentProcessNameRedacted"] = procRedacted;
                res["SpacedPathsAndUncRedacted"] = spacedPathsRedacted;
                res["Ipv6RedactedPreservingPciAndTime"] = ipv6RedactedAndSafe;
                res["Monotonic60sWindowAndGapVerified"] = mono60sAccurate && zeroMonoRejected;
            }
            catch (Exception ex)
            {
                res["SelfTestError"] = ex.Message;
            }
            finally
            {
                try { if (Directory.Exists(testDir)) Directory.Delete(testDir, true); } catch { }
            }
            return res;
        }

        private static string ReadBoundedUtf8(Stream s, int maxBytes)
        {
            if (s == null) return "";
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[4096];
                int total = 0;
                int read;
                while ((read = s.Read(buf, 0, buf.Length)) > 0)
                {
                    int keep = Math.Min(read, maxBytes - total);
                    if (keep > 0) ms.Write(buf, 0, keep);
                    total += read;
                    if (total >= maxBytes) break;
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static void ExtractChatCompletionPayload(
            string json,
            out string content,
            out string reasoningContent,
            out string finishReason,
            out int promptTokens,
            out int completionTokens,
            out int reasoningTokens)
        {
            content = "";
            reasoningContent = "";
            finishReason = "";
            promptTokens = 0;
            completionTokens = 0;
            reasoningTokens = 0;
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                Dictionary<string, object> root = LiteJson.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return;

                if (root.ContainsKey("usage") && root["usage"] is Dictionary<string, object>)
                {
                    Dictionary<string, object> usage = (Dictionary<string, object>)root["usage"];
                    if (usage.ContainsKey("prompt_tokens") && usage["prompt_tokens"] != null)
                        promptTokens = Convert.ToInt32(usage["prompt_tokens"]);
                    if (usage.ContainsKey("completion_tokens") && usage["completion_tokens"] != null)
                        completionTokens = Convert.ToInt32(usage["completion_tokens"]);
                    if (usage.ContainsKey("completion_tokens_details") && usage["completion_tokens_details"] is Dictionary<string, object>)
                    {
                        Dictionary<string, object> det = (Dictionary<string, object>)usage["completion_tokens_details"];
                        if (det.ContainsKey("reasoning_tokens") && det["reasoning_tokens"] != null)
                            reasoningTokens = Convert.ToInt32(det["reasoning_tokens"]);
                    }
                }

                if (!root.ContainsKey("choices")) return;
                object[] choices = root["choices"] as object[];
                if (choices == null || choices.Length == 0) return;
                Dictionary<string, object> first = choices[0] as Dictionary<string, object>;
                if (first == null) return;
                if (first.ContainsKey("finish_reason") && first["finish_reason"] != null)
                    finishReason = first["finish_reason"].ToString();
                if (!first.ContainsKey("message")) return;
                Dictionary<string, object> msg = first["message"] as Dictionary<string, object>;
                if (msg == null) return;
                if (msg.ContainsKey("content") && msg["content"] != null)
                    content = msg["content"].ToString();
                if (msg.ContainsKey("reasoning_content") && msg["reasoning_content"] != null)
                    reasoningContent = msg["reasoning_content"].ToString();
            }
            catch { }
        }
    }
}
