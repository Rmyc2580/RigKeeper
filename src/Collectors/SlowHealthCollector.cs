using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PulseGuard
{
    /// <summary>
    /// CrystalDiskInfo-Style Non-Waking Storage Health, Period-Delta & Real-Time Temperature Collector:
    /// 1) Queries MSFT_Disk + MSFT_PhysicalDisk + MSFT_Partition in memory (zero filesystem/volume I/O, zero sleeping-HDD wakeups).
    /// 2) Strictly checks kernel GetDevicePowerState (opened with dwDesiredAccess = 0, zero SATA/bus commands) BEFORE touching any SATA HDD:
    ///    - Sleeping HDDs (D3 standby) are 100% untouched and hydrated from logs\disk_health_history.json.
    ///    - Awake HDDs are queried via IOCTL_STORAGE_PREDICT_FAILURE ONLY on initial baseline, fixed >=1-day periodic schedule,
    ///      explicit manual refresh, or opportunistic piggyback during active OS I/O (>=120s cooldown) so RigKeeper NEVER causes 0xC1 head-park cycling!
    /// 3) Refreshes NVMe temperatures in real time (retaining RAE = 1) while preserving >=1-day persisted history snapshots for multi-day deltas.
    /// </summary>
    public class SlowHealthCollector
    {
        private const int MaxHistoryEntriesPerDisk = 90;
        private const long ManualCooldownSeconds = 120L; // 2 minutes cooldown for manual refresh on Disk page

        private class StaticDiskMeta
        {
            public int DiskNumber;
            public string UniqueId;
            public string Serial;
            public string DiskKind; // "NVMe", "SataSsd", "Hdd", "ExternalOrUnknown"
            public string Model;
            public string Firmware;
            public string MediaType;
            public string DefaultInterface;
            public double TotalCapacityGB;
            public string RotationRateText;
            public List<string> DriveLetters;
        }

        private class PhysicalMediaAttr
        {
            public string UniqueId;
            public string FriendlyName;
            public string Serial;
            public int MediaType;     // 3 = HDD, 4 = SSD, 5 = SCM, 0 = Unspecified
            public int BusType;       // 17 = NVMe, 11 = SATA, 7 = USB
            public long SpindleSpeed; // 1..99999 = rotational RPM, 0 = non-rotational
        }

        private class LiveTempCacheItem
        {
            public int TemperatureC;
            public long UpdatedUtcSec;
            public long LastPiggybackLoadCycles;
        }

        private readonly object _sync = new object();
        private readonly string _historyPath;
        private readonly Dictionary<string, DiskHistoryTrack> _tracksByUniqueId = new Dictionary<string, DiskHistoryTrack>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, LiveTempCacheItem> _liveTempByUniqueId = new Dictionary<string, LiveTempCacheItem>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _serialByUniqueId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private bool _historyLoaded;
        private long _lastManualPullUtcSec;

        public SlowHealthCollector() : this("")
        {
        }

        public SlowHealthCollector(string logsDir)
        {
            if (!string.IsNullOrEmpty(logsDir))
            {
                _historyPath = Path.Combine(logsDir, "disk_health_history.json");
            }
            else
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                DirectoryInfo parent = Directory.GetParent(baseDir.TrimEnd('\\'));
                string root = (parent != null && string.Equals(Path.GetFileName(baseDir.TrimEnd('\\')), "dist", StringComparison.OrdinalIgnoreCase))
                    ? parent.FullName
                    : baseDir;
                _historyPath = Path.Combine(Path.Combine(root, "logs"), "disk_health_history.json");
            }
        }

        public static int NormalizeIntervalDays(int days)
        {
            if (days >= 7) return 7;
            if (days >= 3) return 3;
            return 1;
        }

        private static long GetUtcUnixSecondsNow()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        private static DateTime UtcUnixSecToLocal(long utcSec)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(utcSec).ToLocalTime();
        }

        private static List<AtaSmartAttrRecord> CloneAttrs(List<AtaSmartAttrRecord> src)
        {
            if (src == null) return null;
            List<AtaSmartAttrRecord> dst = new List<AtaSmartAttrRecord>(src.Count);
            for (int i = 0; i < src.Count; i++)
            {
                if (src[i] != null) dst.Add(src[i].Clone());
            }
            return dst;
        }

        private void EnsureHistoryLoadedUnderLock()
        {
            if (_historyLoaded) return;
            _historyLoaded = true;
            if (string.IsNullOrEmpty(_historyPath) || !File.Exists(_historyPath)) return;

            try
            {
                FileInfo hFi = new FileInfo(_historyPath);
                if (hFi.Length <= 0 || hFi.Length > 4 * 1024 * 1024) return;
                string raw = File.ReadAllText(_historyPath, Encoding.UTF8);
                DiskHistoryStoreModel store = LiteJson.Deserialize<DiskHistoryStoreModel>(raw);
                if (store == null || store.SchemaVersion != 1 || store.Tracks == null) return;
                long maxAllowedUtc = GetUtcUnixSecondsNow() + 3600L;
                for (int i = 0; i < store.Tracks.Count && i < 32; i++)
                {
                    DiskHistoryTrack tr = store.Tracks[i];
                    if (tr == null || string.IsNullOrEmpty(tr.UniqueId) || tr.UniqueId.Length > 160) continue;
                    List<DiskHistoryEntry> validEntries = new List<DiskHistoryEntry>();
                    if (tr.Entries != null)
                    {
                        int startIdx = tr.Entries.Count > 180 ? (tr.Entries.Count - 180) : 0;
                        for (int e = startIdx; e < tr.Entries.Count; e++)
                        {
                            DiskHistoryEntry ent = tr.Entries[e];
                            if (ent == null) continue;
                            if (ent.UtcUnixSec < 1577836800L || ent.UtcUnixSec > maxAllowedUtc) continue;
                            if (ent.HostWritesGiB < 0L || ent.HostReadsGiB < 0L || ent.PowerOnHours < 0L || ent.MediaErrors < 0L || ent.UnsafeShutdowns < 0L) continue;
                            if (ent.PercentageUsed < -1 || ent.PercentageUsed > 255) continue;
                            if (ent.AvailableSparePct < 0 || ent.AvailableSparePct > 100) continue;
                            if (ent.HasTemperature && (ent.TemperatureC < -40 || ent.TemperatureC > 150)) ent.HasTemperature = false;
                            if (ent.AtaAttrs != null && ent.AtaAttrs.Count > 40)
                            {
                                ent.AtaAttrs.RemoveRange(40, ent.AtaAttrs.Count - 40);
                            }
                            validEntries.Add(ent);
                        }
                    }
                    validEntries.Sort(delegate(DiskHistoryEntry a, DiskHistoryEntry b) { return a.UtcUnixSec.CompareTo(b.UtcUnixSec); });
                    if (validEntries.Count > MaxHistoryEntriesPerDisk)
                    {
                        validEntries.RemoveRange(0, validEntries.Count - MaxHistoryEntriesPerDisk);
                    }
                    tr.Entries = validEntries;
                    if (tr.Entries.Count > 0)
                    {
                        _tracksByUniqueId[tr.UniqueId] = tr;
                    }
                }
            }
            catch { }
        }

        private void SaveHistoryUnderLock()
        {
            if (string.IsNullOrEmpty(_historyPath)) return;
            try
            {
                string dir = Path.GetDirectoryName(_historyPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                DiskHistoryStoreModel store = new DiskHistoryStoreModel();
                store.SchemaVersion = 1;
                store.Tracks = new List<DiskHistoryTrack>(_tracksByUniqueId.Count);
                foreach (KeyValuePair<string, DiskHistoryTrack> kv in _tracksByUniqueId)
                {
                    store.Tracks.Add(kv.Value);
                }

                string json = LiteJson.Serialize(store);
                string tmp = _historyPath + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                if (File.Exists(_historyPath))
                {
                    string bak = _historyPath + ".bak";
                    File.Replace(tmp, _historyPath, bak, true);
                    try { if (File.Exists(bak)) File.Delete(bak); } catch { }
                }
                else
                {
                    File.Move(tmp, _historyPath);
                }
            }
            catch { }
        }

        public bool CheckManualPullCooldown(out int remainingMinutes)
        {
            remainingMinutes = 0;
            long nowSec = GetUtcUnixSecondsNow();
            lock (_sync)
            {
                if (_lastManualPullUtcSec > 0L && (nowSec - _lastManualPullUtcSec) < ManualCooldownSeconds)
                {
                    long remSec = ManualCooldownSeconds - (nowSec - _lastManualPullUtcSec);
                    remainingMinutes = Math.Max(1, (int)Math.Ceiling(remSec / 60.0));
                    return false;
                }
            }
            return true;
        }

        public List<DiskHealthInfo> SampleDisks(
            Dictionary<string, double> readLatMs,
            Dictionary<string, double> writeLatMs,
            bool forceManualPull = false,
            int configuredIntervalDays = 1)
        {
            int intervalDays = NormalizeIntervalDays(configuredIntervalDays);
            long intervalSeconds = (long)intervalDays * 86400L;
            long nowUtcSec = GetUtcUnixSecondsNow();
            string nowLocalStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm");

            if (forceManualPull)
            {
                lock (_sync)
                {
                    _lastManualPullUtcSec = nowUtcSec;
                }
            }

            List<StaticDiskMeta> topo = QueryCurrentTopologySafe();
            List<DiskHealthInfo> list = new List<DiskHealthInfo>(topo.Count);
            bool anyHistoryAppended = false;

            lock (_sync)
            {
                EnsureHistoryLoadedUnderLock();
                for (int i = 0; i < topo.Count; i++)
                {
                    if (!string.IsNullOrEmpty(topo[i].UniqueId) && !string.IsNullOrEmpty(topo[i].Serial))
                    {
                        _serialByUniqueId[topo[i].UniqueId] = topo[i].Serial;
                    }
                }
            }

            for (int i = 0; i < topo.Count; i++)
            {
                StaticDiskMeta meta = topo[i];
                bool isVerifiedNvme = string.Equals(meta.DiskKind, "NVMe", StringComparison.Ordinal)
                                   && !string.IsNullOrEmpty(meta.UniqueId);
                bool isSataSsd = string.Equals(meta.DiskKind, "SataSsd", StringComparison.Ordinal)
                              && !string.IsNullOrEmpty(meta.UniqueId);
                bool isHdd = string.Equals(meta.DiskKind, "Hdd", StringComparison.Ordinal)
                          && !string.IsNullOrEmpty(meta.UniqueId);

                double curRLat = 0.0, curWLat = 0.0;
                MatchDiskLatency(meta.DiskNumber, readLatMs, writeLatMs, out curRLat, out curWLat);

                DiskHealthInfo info = new DiskHealthInfo();
                info.DiskNumber = meta.DiskNumber;
                info.UniqueId = meta.UniqueId;
                info.DiskKind = meta.DiskKind;
                info.IsFreshPullThisPass = false;
                info.IsScheduledHold = false;
                info.IsCachedFallback = false;
                info.Model = meta.Model;
                info.TotalCapacityGB = meta.TotalCapacityGB;
                info.RotationRateText = meta.RotationRateText;
                info.Firmware = meta.Firmware;
                info.MediaType = meta.MediaType;
                info.InterfaceMode = meta.DefaultInterface;
                info.HealthStatus = "Unknown";
                info.LifeRemainingPct = -1;
                info.PercentageUsed = -1;
                info.LoadCycleNormalized = -1;
                info.HasTemperature = false;
                info.TemperatureC = 0;
                info.TempLiveStateText = "";
                info.PowerStateKnown = false;
                info.IsSleeping = false;
                info.ReadLatencyMs = curRLat;
                info.WriteLatencyMs = curWLat;
                info.LastCheckedTime = DateTime.Now.ToString("HH:mm:ss");
                info.PrimaryVolumeLetter = (meta.DriveLetters != null && meta.DriveLetters.Count > 0) ? meta.DriveLetters[0] : "";

                string lettersJoined = (meta.DriveLetters != null && meta.DriveLetters.Count > 0)
                    ? string.Join(" ", meta.DriveLetters.ToArray())
                    : "无盘符";
                string lettersComma = (meta.DriveLetters != null && meta.DriveLetters.Count > 0)
                    ? string.Join(", ", meta.DriveLetters.ToArray())
                    : "无盘符";
                info.DriveLettersJoined = lettersJoined;

                DiskHistoryEntry latestPersisted = null;
                if (!string.IsNullOrEmpty(meta.UniqueId))
                {
                    lock (_sync)
                    {
                        DiskHistoryTrack tr;
                        if (_tracksByUniqueId.TryGetValue(meta.UniqueId, out tr) && tr != null && tr.Entries != null && tr.Entries.Count > 0)
                        {
                            latestPersisted = tr.Entries[tr.Entries.Count - 1];
                        }
                    }
                }

                if (isVerifiedNvme)
                {
                    bool isDueForSmartPull = forceManualPull
                        || (latestPersisted == null)
                        || ((nowUtcSec - latestPersisted.UtcUnixSec) >= intervalSeconds);

                    if (isDueForSmartPull)
                    {
                        if (TryQueryNvmeHealthLog(info.DiskNumber, meta.Serial, info))
                        {
                            info.HasValidSmartRead = true;
                            info.IsFreshPullThisPass = true;
                            info.IsScheduledHold = false;
                            info.IsCachedFallback = false;
                            if (info.HasTemperature) info.LastLiveTempMonoMs = NativeInterop.GetTickCount64();
                            info.TempLiveStateText = "实时监测";
                            info.LastPullUtcSec = nowUtcSec;
                            info.LastCheckedTime = nowLocalStr;
                            info.LastPullAgeHours = 0.0;
                            info.NextDueTimeText = UtcUnixSecToLocal(nowUtcSec + intervalSeconds).ToString("MM-dd HH:mm");

                            lock (_sync)
                            {
                                DiskHistoryTrack tr = GetOrCreateTrackUnderLock(meta.UniqueId, meta.Model);
                                DiskHistoryEntry entry = BuildHistoryEntryFromInfo(info, nowUtcSec, nowLocalStr);
                                AppendOrMergeHistoryEntryUnderLock(tr, entry, nowUtcSec);
                                anyHistoryAppended = true;

                                UpdateLiveTempCacheUnderLock(meta.UniqueId, info.HasTemperature, info.TemperatureC, nowUtcSec, 0L);
                                PopulateDiskHistoryDeltasUnderLock(tr, info, intervalDays);
                            }
                        }
                        else if (latestPersisted != null)
                        {
                            lock (_sync)
                            {
                                DiskHistoryTrack tr = _tracksByUniqueId[meta.UniqueId];
                                HydrateFromPersistedEntryUnderLock(tr, latestPersisted, info, nowUtcSec, intervalSeconds, intervalDays, true);
                            }
                        }
                        else
                        {
                            info.SmartSource = "NVMe 待管理员提权建立基线";
                            info.PeriodSummaryText = "待管理员权限拉取首条记录";
                        }
                    }
                    else
                    {
                        lock (_sync)
                        {
                            DiskHistoryTrack tr = _tracksByUniqueId[meta.UniqueId];
                            HydrateFromPersistedEntryUnderLock(tr, latestPersisted, info, nowUtcSec, intervalSeconds, intervalDays, false);
                        }
                        // Refresh real-time temperature & live metadata in memory without overwriting persisted multi-day baseline!
                        DiskHealthInfo liveProbe = new DiskHealthInfo();
                        if (TryQueryNvmeHealthLog(info.DiskNumber, meta.Serial, liveProbe))
                        {
                            if (liveProbe.HasTemperature)
                            {
                                info.HasTemperature = true;
                                info.TemperatureC = liveProbe.TemperatureC;
                                info.LastLiveTempMonoMs = NativeInterop.GetTickCount64();
                                info.TempLiveStateText = "实时监测";
                                lock (_sync)
                                {
                                    UpdateLiveTempCacheUnderLock(meta.UniqueId, true, liveProbe.TemperatureC, nowUtcSec, 0L);
                                }
                            }
                            else
                            {
                                info.LastLiveTempMonoMs = 0UL;
                                info.TempLiveStateText = "快照缓存保持";
                            }
                            CopyLiveNvmeExtendedFields(liveProbe, info);
                        }
                        else
                        {
                            info.LastLiveTempMonoMs = 0UL;
                            info.TempLiveStateText = "快照缓存保持";
                        }
                    }

                    info.VolumesSummary = "固态分区 (" + lettersComma + ")";
                }
                else if (isHdd || isSataSsd)
                {
                    bool isPoweredOn;
                    bool powerKnown = TryCheckDevicePoweredOnOnly(info.DiskNumber, out isPoweredOn);
                    info.PowerStateKnown = powerKnown;
                    info.IsSleeping = powerKnown && !isPoweredOn;

                    bool activeIoNow = (curRLat > 0.05 || curWLat > 0.05);
                    bool isScheduleElapsed = (latestPersisted == null)
                        || ((nowUtcSec - latestPersisted.UtcUnixSec) >= intervalSeconds);
                    // For mechanical HDDs: NEVER issue unsolicited background SMART reads while idle!
                    // Automatic pulls require active OS/user I/O right now; manual refresh requires explicit user click (forceManualPull).
                    bool allowAutoSmartPullNow = forceManualPull || (isScheduleElapsed && (!isHdd || activeIoNow));

                    if (powerKnown && isPoweredOn && allowAutoSmartPullNow)
                    {
                        if (TryQueryAtaSmartWhenAwake(info.DiskNumber, meta.Serial, info, out isPoweredOn))
                        {
                            info.HasValidSmartRead = true;
                            info.IsFreshPullThisPass = true;
                            info.IsScheduledHold = false;
                            info.IsCachedFallback = false;
                            info.PowerStateKnown = true;
                            info.IsSleeping = false;
                            if (info.HasTemperature) info.LastLiveTempMonoMs = NativeInterop.GetTickCount64();
                            info.TempLiveStateText = isHdd ? "实时采样 · 防C1护航" : "实时监测";
                            info.LastPullUtcSec = nowUtcSec;
                            info.LastCheckedTime = nowLocalStr;
                            info.LastPullAgeHours = 0.0;
                            info.NextDueTimeText = UtcUnixSecToLocal(nowUtcSec + intervalSeconds).ToString("MM-dd HH:mm");

                            lock (_sync)
                            {
                                DiskHistoryTrack tr = GetOrCreateTrackUnderLock(meta.UniqueId, meta.Model);
                                DiskHistoryEntry entry = BuildHistoryEntryFromInfo(info, nowUtcSec, nowLocalStr);
                                AppendOrMergeHistoryEntryUnderLock(tr, entry, nowUtcSec);
                                anyHistoryAppended = true;

                                UpdateLiveTempCacheUnderLock(meta.UniqueId, info.HasTemperature, info.TemperatureC, nowUtcSec, info.LoadCycleCount);
                                PopulateDiskHistoryDeltasUnderLock(tr, info, intervalDays);
                            }
                        }
                        else if (latestPersisted != null)
                        {
                            lock (_sync)
                            {
                                DiskHistoryTrack tr = _tracksByUniqueId[meta.UniqueId];
                                HydrateFromPersistedEntryUnderLock(tr, latestPersisted, info, nowUtcSec, intervalSeconds, intervalDays, true);
                            }
                        }
                        else
                        {
                            info.HealthStatus = isHdd ? "PassiveGuard" : "OK";
                            info.SmartSource = "待建立 SMART 基线";
                            info.PeriodSummaryText = "待读取首条 SMART 记录";
                        }
                    }
                    else if (latestPersisted != null)
                    {
                        lock (_sync)
                        {
                            DiskHistoryTrack tr = _tracksByUniqueId[meta.UniqueId];
                            HydrateFromPersistedEntryUnderLock(tr, latestPersisted, info, nowUtcSec, intervalSeconds, intervalDays, false);
                            ApplyCachedLiveTempIfNewerUnderLock(meta.UniqueId, info);
                        }
                        if (info.IsSleeping)
                        {
                            info.TempLiveStateText = "休眠保持 (免唤醒)";
                            info.SmartSource = string.Format("盘体休眠免唤醒保持 (快照 {0})", info.LastCheckedTime);
                        }
                        else
                        {
                            info.TempLiveStateText = isHdd ? "防C1零轮询保持" : "实时监测";
                        }
                    }
                    else
                    {
                        // Drive is currently sleeping and has no prior persisted snapshot: NEVER wake it!
                        info.HealthStatus = info.IsSleeping ? "SleepingGuard" : "PassiveGuard";
                        info.TempLiveStateText = info.IsSleeping ? "休眠免唤醒" : "待机保护";
                        info.SmartSource = info.IsSleeping
                            ? "盘体当前休眠 · 免唤醒保护中（待自然唤醒后自动建立 C1 基线）"
                            : "零唤醒被动保护";
                        info.PeriodSummaryText = "待盘体自然唤醒时自动采集首条基线";
                    }

                    info.VolumesSummary = isHdd
                        ? ("机械分区 (" + lettersComma + ")")
                        : ("SATA 固态 (" + lettersComma + ")");
                }
                else
                {
                    info.HealthStatus = "ExternalGuard";
                    info.SmartSource = "外置/未知介质免探测保护";
                    info.PeriodSummaryText = "免发探测指令";
                    info.VolumesSummary = "外置存储 (" + lettersComma + ")";
                }

                list.Add(info.Clone());
            }

            if (anyHistoryAppended)
            {
                lock (_sync)
                {
                    SaveHistoryUnderLock();
                }
            }

            list.Sort(delegate(DiskHealthInfo a, DiskHealthInfo b) { return a.DiskNumber.CompareTo(b.DiskNumber); });
            return list;
        }

        /// <summary>
        /// Lightweight real-time temperature & power-state refresher invoked every ~10s off-UI thread:
        /// - Updates NVMe temperatures in real time (zero moving parts, RAE=1 preserved).
        /// - Updates SATA/HDD sleep state via kernel GetDevicePowerState (zero SATA commands, 0% wakeup!).
        /// - For mechanical HDDs: NEVER polls idle drives (preventing 0xC1 head load/unload cycles);
        ///   only piggybacks a temperature & C1 read (>=120s cooldown) when OS/user I/O is ALREADY active!
        /// </summary>
        public List<DiskHealthInfo> RefreshLiveTemperaturesSafe(
            List<DiskHealthInfo> currentDisks,
            Dictionary<string, double> readLatMs,
            Dictionary<string, double> writeLatMs,
            int configuredIntervalDays = 1)
        {
            if (currentDisks == null || currentDisks.Count == 0) return currentDisks;
            int intervalDays = NormalizeIntervalDays(configuredIntervalDays);
            long intervalSeconds = (long)intervalDays * 86400L;
            long nowUtcSec = GetUtcUnixSecondsNow();
            string nowLocalStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            bool anyHistoryAppended = false;
            List<DiskHealthInfo> updated = new List<DiskHealthInfo>(currentDisks.Count);

            for (int i = 0; i < currentDisks.Count; i++)
            {
                DiskHealthInfo dk = currentDisks[i].Clone();
                dk.IsFreshPullThisPass = false;
                dk.LastLiveTempMonoMs = 0UL; // Cleared unconditionally; only stamped if a hardware temperature read succeeds in THIS pass!
                double rLat, wLat;
                MatchDiskLatency(dk.DiskNumber, readLatMs, writeLatMs, out rLat, out wLat);
                dk.ReadLatencyMs = rLat;
                dk.WriteLatencyMs = wLat;

                string expectedSerial = "";
                if (!string.IsNullOrEmpty(dk.UniqueId))
                {
                    lock (_sync)
                    {
                        _serialByUniqueId.TryGetValue(dk.UniqueId, out expectedSerial);
                    }
                }

                if (string.Equals(dk.DiskKind, "NVMe", StringComparison.Ordinal))
                {
                    DiskHealthInfo nvProbe = new DiskHealthInfo();
                    if (!string.IsNullOrEmpty(expectedSerial) && TryQueryNvmeHealthLog(dk.DiskNumber, expectedSerial, nvProbe) && nvProbe.HasTemperature)
                    {
                        dk.HasTemperature = true;
                        dk.TemperatureC = nvProbe.TemperatureC;
                        CopyLiveNvmeExtendedFields(nvProbe, dk);
                        dk.LastLiveTempMonoMs = NativeInterop.GetTickCount64();
                        dk.TempLiveStateText = "实时监测";
                        lock (_sync)
                        {
                            UpdateLiveTempCacheUnderLock(dk.UniqueId, true, nvProbe.TemperatureC, nowUtcSec, 0L);
                        }
                    }
                    else
                    {
                        dk.LastLiveTempMonoMs = 0UL;
                        dk.TempLiveStateText = "快照缓存保持";
                    }
                }
                else if (string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal)
                      || string.Equals(dk.DiskKind, "SataSsd", StringComparison.Ordinal))
                {
                    bool isHdd = string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal);
                    bool isPoweredOn;
                    if (TryCheckDevicePoweredOnOnly(dk.DiskNumber, out isPoweredOn))
                    {
                        dk.PowerStateKnown = true;
                        dk.IsSleeping = !isPoweredOn;
                        if (!isPoweredOn)
                        {
                            dk.LastLiveTempMonoMs = 0UL;
                            dk.TempLiveStateText = "休眠保持 (免唤醒)";
                        }
                        else
                        {
                            bool activeIoNow = (rLat > 0.05 || wLat > 0.05);
                            bool allowPiggyback = false;
                            lock (_sync)
                            {
                                LiveTempCacheItem cached;
                                bool hasRecent = _liveTempByUniqueId.TryGetValue(dk.UniqueId ?? "", out cached) && cached != null;
                                long minCooldown = isHdd ? 120L : 30L;
                                if (!isHdd || activeIoNow)
                                {
                                    if (!hasRecent || (nowUtcSec - cached.UpdatedUtcSec) >= minCooldown)
                                    {
                                        allowPiggyback = true;
                                    }
                                }
                            }

                            if (allowPiggyback)
                            {
                                DiskHealthInfo probe = dk.Clone();
                                probe.IsFreshPullThisPass = false;
                                probe.HasTemperature = false;
                                probe.TemperatureC = 0;
                                probe.LastLiveTempMonoMs = 0UL;
                                bool awakeCheck;
                                if (TryQueryAtaSmartWhenAwake(dk.DiskNumber, expectedSerial, probe, out awakeCheck) && awakeCheck)
                                {
                                    ulong measuredMono = probe.HasTemperature ? NativeInterop.GetTickCount64() : 0UL;
                                    if (probe.HasTemperature)
                                    {
                                        dk.HasTemperature = true;
                                        dk.TemperatureC = probe.TemperatureC;
                                        dk.LastLiveTempMonoMs = measuredMono;
                                        probe.LastLiveTempMonoMs = measuredMono;
                                    }
                                    else
                                    {
                                        dk.LastLiveTempMonoMs = 0UL;
                                        probe.LastLiveTempMonoMs = 0UL;
                                    }
                                    if (probe.HasAtaSmart)
                                    {
                                        dk.LoadCycleCount = probe.LoadCycleCount;
                                        dk.LoadCycleNormalized = probe.LoadCycleNormalized;
                                        dk.AtaAttrs = probe.AtaAttrs;
                                    }
                                    dk.TempLiveStateText = isHdd ? "活跃顺带实测" : "实时监测";
                                    lock (_sync)
                                    {
                                        EnsureHistoryLoadedUnderLock();
                                        UpdateLiveTempCacheUnderLock(dk.UniqueId, dk.HasTemperature, dk.TemperatureC, nowUtcSec, dk.LoadCycleCount);

                                        // If this HDD/SATA disk was also due for its >=1-day persisted snapshot, piggyback persistence during active I/O!
                                        if (!string.IsNullOrEmpty(dk.UniqueId) && probe.HasAtaSmart)
                                        {
                                            DiskHistoryTrack tr;
                                            DiskHistoryEntry lastEnt = null;
                                            if (_tracksByUniqueId.TryGetValue(dk.UniqueId, out tr) && tr != null && tr.Entries != null && tr.Entries.Count > 0)
                                            {
                                                lastEnt = tr.Entries[tr.Entries.Count - 1];
                                            }
                                            if (lastEnt == null || (nowUtcSec - lastEnt.UtcUnixSec) >= intervalSeconds)
                                            {
                                                probe.HasValidSmartRead = true;
                                                probe.LastPullUtcSec = nowUtcSec;
                                                probe.LastCheckedTime = nowLocalStr;
                                                probe.LastPullAgeHours = 0.0;
                                                probe.NextDueTimeText = UtcUnixSecToLocal(nowUtcSec + intervalSeconds).ToString("MM-dd HH:mm");
                                                DiskHistoryTrack targetTr = GetOrCreateTrackUnderLock(dk.UniqueId, dk.Model);
                                                DiskHistoryEntry ent = BuildHistoryEntryFromInfo(probe, nowUtcSec, nowLocalStr);
                                                AppendOrMergeHistoryEntryUnderLock(targetTr, ent, nowUtcSec);
                                                PopulateDiskHistoryDeltasUnderLock(targetTr, probe, intervalDays);
                                                dk = probe;
                                                dk.TempLiveStateText = isHdd ? "活跃顺带实测" : "实时监测";
                                                anyHistoryAppended = true;
                                            }
                                        }
                                    }
                                }
                                else
                                {
                                    dk.LastLiveTempMonoMs = 0UL;
                                    dk.TempLiveStateText = isHdd ? "防C1零轮询保持" : "快照缓存保持";
                                }
                            }
                            else if (isHdd)
                            {
                                dk.TempLiveStateText = "防C1零轮询保持";
                            }
                        }
                    }
                    else
                    {
                        dk.LastLiveTempMonoMs = 0UL;
                        dk.TempLiveStateText = "快照缓存保持";
                    }
                }

                updated.Add(dk);
            }

            if (anyHistoryAppended)
            {
                lock (_sync)
                {
                    SaveHistoryUnderLock();
                }
            }

            return updated;
        }

        private DiskHistoryTrack GetOrCreateTrackUnderLock(string uniqueId, string model)
        {
            DiskHistoryTrack tr;
            if (!_tracksByUniqueId.TryGetValue(uniqueId, out tr) || tr == null)
            {
                tr = new DiskHistoryTrack();
                tr.UniqueId = uniqueId;
                tr.Model = model;
                tr.Entries = new List<DiskHistoryEntry>();
                _tracksByUniqueId[uniqueId] = tr;
            }
            tr.Model = model;
            return tr;
        }

        private static void CopyLiveNvmeExtendedFields(DiskHealthInfo src, DiskHealthInfo dst)
        {
            if (src == null || dst == null) return;
            dst.CriticalWarningMask = src.CriticalWarningMask;
            if (src.AvailableSparePct > 0) dst.AvailableSparePct = src.AvailableSparePct;
            if (src.AvailableSpareThresholdPct > 0) dst.AvailableSpareThresholdPct = src.AvailableSpareThresholdPct;
            if (src.PercentageUsed >= 0)
            {
                dst.PercentageUsed = src.PercentageUsed;
                dst.LifeRemainingPct = Math.Max(0, 100 - src.PercentageUsed);
            }
            if (src.PowerOnCount > 0) dst.PowerOnCount = src.PowerOnCount;
            if (src.PowerOnHours > dst.PowerOnHours) dst.PowerOnHours = src.PowerOnHours;
            if (src.HostReadsGiB > dst.HostReadsGiB)
            {
                dst.HostReadsGiB = src.HostReadsGiB;
                dst.HostReadsGB = src.HostReadsGB;
            }
            if (src.HostWritesGiB > dst.HostWritesGiB)
            {
                dst.HostWritesGiB = src.HostWritesGiB;
                dst.HostWritesGB = src.HostWritesGB;
            }
            if (src.UnsafeShutdowns > dst.UnsafeShutdowns) dst.UnsafeShutdowns = src.UnsafeShutdowns;
            if (src.MediaErrors > dst.MediaErrors) dst.MediaErrors = src.MediaErrors;
            if (src.NvmeDataUnitsRead > 0) dst.NvmeDataUnitsRead = src.NvmeDataUnitsRead;
            if (src.NvmeDataUnitsWritten > 0) dst.NvmeDataUnitsWritten = src.NvmeDataUnitsWritten;
            if (src.NvmeHostReadCommands > 0) dst.NvmeHostReadCommands = src.NvmeHostReadCommands;
            if (src.NvmeHostWriteCommands > 0) dst.NvmeHostWriteCommands = src.NvmeHostWriteCommands;
            if (src.NvmeControllerBusyMinutes > 0) dst.NvmeControllerBusyMinutes = src.NvmeControllerBusyMinutes;
            dst.NvmeErrorLogEntries = src.NvmeErrorLogEntries;
            dst.NvmeWarnTempMinutes = src.NvmeWarnTempMinutes;
            dst.NvmeCritTempMinutes = src.NvmeCritTempMinutes;
            if (src.NvmeTempSensorKelvin != null) dst.NvmeTempSensorKelvin = new List<int>(src.NvmeTempSensorKelvin);
            dst.NvmeTmt1Transitions = src.NvmeTmt1Transitions;
            dst.NvmeTmt2Transitions = src.NvmeTmt2Transitions;
            dst.NvmeTmt1TotalSeconds = src.NvmeTmt1TotalSeconds;
            dst.NvmeTmt2TotalSeconds = src.NvmeTmt2TotalSeconds;
        }

        private static DiskHistoryEntry BuildHistoryEntryFromInfo(DiskHealthInfo info, long nowUtcSec, string nowLocalStr)
        {
            DiskHistoryEntry entry = new DiskHistoryEntry();
            entry.UtcUnixSec = nowUtcSec;
            entry.LocalTime = nowLocalStr;
            entry.HostWritesGiB = info.HostWritesGiB;
            entry.HostReadsGiB = info.HostReadsGiB;
            entry.PowerOnHours = info.PowerOnHours;
            entry.PowerOnCount = info.PowerOnCount;
            entry.PercentageUsed = info.PercentageUsed;
            entry.AvailableSparePct = info.AvailableSparePct;
            entry.AvailableSpareThresholdPct = info.AvailableSpareThresholdPct;
            entry.MediaErrors = info.MediaErrors;
            entry.UnsafeShutdowns = info.UnsafeShutdowns;
            entry.NvmeDataUnitsRead = info.NvmeDataUnitsRead;
            entry.NvmeDataUnitsWritten = info.NvmeDataUnitsWritten;
            entry.NvmeHostReadCommands = info.NvmeHostReadCommands;
            entry.NvmeHostWriteCommands = info.NvmeHostWriteCommands;
            entry.NvmeControllerBusyMinutes = info.NvmeControllerBusyMinutes;
            entry.NvmeErrorLogEntries = info.NvmeErrorLogEntries;
            entry.NvmeWarnTempMinutes = info.NvmeWarnTempMinutes;
            entry.NvmeCritTempMinutes = info.NvmeCritTempMinutes;
            if (info.NvmeTempSensorKelvin != null) entry.NvmeTempSensorKelvin = new List<int>(info.NvmeTempSensorKelvin);
            entry.NvmeTmt1Transitions = info.NvmeTmt1Transitions;
            entry.NvmeTmt2Transitions = info.NvmeTmt2Transitions;
            entry.NvmeTmt1TotalSeconds = info.NvmeTmt1TotalSeconds;
            entry.NvmeTmt2TotalSeconds = info.NvmeTmt2TotalSeconds;
            entry.HasTemperature = info.HasTemperature;
            entry.TemperatureC = info.TemperatureC;

            entry.HasAtaSmart = info.HasAtaSmart;
            entry.PredictFailure = info.PredictFailure;
            entry.LoadCycleCount = info.LoadCycleCount;
            entry.LoadCycleNormalized = info.LoadCycleNormalized;
            entry.StartStopCount = info.StartStopCount;
            entry.ReallocatedSectors = info.ReallocatedSectors;
            entry.PendingSectors = info.PendingSectors;
            entry.UncorrectableSectors = info.UncorrectableSectors;
            entry.UdmaCrcErrors = info.UdmaCrcErrors;
            entry.PowerOffRetracts = info.PowerOffRetracts;
            entry.HeadFlyingHours = info.HeadFlyingHours;
            entry.AtaAttrs = CloneAttrs(info.AtaAttrs);
            return entry;
        }

        private static void AppendOrMergeHistoryEntryUnderLock(DiskHistoryTrack tr, DiskHistoryEntry entry, long nowUtcSec)
        {
            if (tr.Entries.Count > 0 && (nowUtcSec - tr.Entries[tr.Entries.Count - 1].UtcUnixSec) < 120L)
            {
                tr.Entries[tr.Entries.Count - 1] = entry;
            }
            else
            {
                tr.Entries.Add(entry);
                if (tr.Entries.Count > MaxHistoryEntriesPerDisk)
                {
                    tr.Entries.RemoveRange(0, tr.Entries.Count - MaxHistoryEntriesPerDisk);
                }
            }
        }

        private void UpdateLiveTempCacheUnderLock(string uniqueId, bool hasTemp, int tempC, long nowUtcSec, long loadCycles)
        {
            if (string.IsNullOrEmpty(uniqueId) || !hasTemp) return;
            LiveTempCacheItem item;
            if (!_liveTempByUniqueId.TryGetValue(uniqueId, out item) || item == null)
            {
                item = new LiveTempCacheItem();
                _liveTempByUniqueId[uniqueId] = item;
            }
            item.TemperatureC = tempC;
            item.UpdatedUtcSec = nowUtcSec;
            if (loadCycles > 0L) item.LastPiggybackLoadCycles = loadCycles;
        }

        private void ApplyCachedLiveTempIfNewerUnderLock(string uniqueId, DiskHealthInfo info)
        {
            if (string.IsNullOrEmpty(uniqueId) || info == null) return;
            LiveTempCacheItem item;
            if (_liveTempByUniqueId.TryGetValue(uniqueId, out item) && item != null && item.UpdatedUtcSec >= info.LastPullUtcSec)
            {
                info.HasTemperature = true;
                info.TemperatureC = item.TemperatureC;
                if (info.HasAtaSmart && item.LastPiggybackLoadCycles > info.LoadCycleCount)
                {
                    info.LoadCycleCount = item.LastPiggybackLoadCycles;
                }
            }
        }

        public static bool IsHddC1Concern(DiskHealthInfo info, out bool isActiveStorm, out bool isNearEndOfLife, out double activeHourlyRate)
        {
            isActiveStorm = false;
            isNearEndOfLife = false;
            activeHourlyRate = 0.0;
            if (info == null || !string.Equals(info.DiskKind, "Hdd", StringComparison.Ordinal) || !info.HasAtaSmart)
                return false;

            DiskWindowDelta best = null;
            if (info.PrevDelta != null && info.PrevDelta.Available && !info.PrevDelta.CounterResetDetected
                && info.PrevDelta.HasAtaDeltas && (info.PrevDelta.DeltaPowerOnHours >= 1 || info.PrevDelta.ElapsedDays >= 0.03))
            {
                best = info.PrevDelta;
            }
            else if (info.SevenDayDelta != null && info.SevenDayDelta.Available && !info.SevenDayDelta.CounterResetDetected
                && info.SevenDayDelta.HasAtaDeltas && (info.SevenDayDelta.DeltaPowerOnHours >= 1 || info.SevenDayDelta.ElapsedDays >= 0.03))
            {
                best = info.SevenDayDelta;
            }

            if (best != null)
            {
                activeHourlyRate = best.HourlyLoadCycles;
                if (activeHourlyRate >= 12.0 && best.DeltaLoadCycles >= 6)
                {
                    isActiveStorm = true;
                }
            }

            // Consumer/surveillance HDDs are rated for 300,000~600,000 load/unload cycles (SMART threshold = 0).
            // Only flag lifetime wear when approaching mechanical end-of-life (>=250,000 cycles or normalized <= 10).
            if (info.LoadCycleCount >= 250000L || (info.LoadCycleNormalized > 0 && info.LoadCycleNormalized <= 10))
            {
                isNearEndOfLife = true;
            }

            return isActiveStorm || isNearEndOfLife;
        }

        private static string EvaluateAtaHealthStatus(DiskHealthInfo info)
        {
            if (info.PredictFailure || info.ReallocatedSectors > 0 || info.PendingSectors > 0 || info.UncorrectableSectors > 0)
                return "Warning (HDD)";
            bool storm, eol;
            double rate;
            if (IsHddC1Concern(info, out storm, out eol, out rate))
                return "Caution (C1)";
            return "OK";
        }

        private static void HydrateFromPersistedEntryUnderLock(
            DiskHistoryTrack tr,
            DiskHistoryEntry latest,
            DiskHealthInfo info,
            long nowUtcSec,
            long intervalSeconds,
            int intervalDays,
            bool isFallbackAfterReadMiss)
        {
            info.HasValidSmartRead = true;
            info.IsFreshPullThisPass = false;
            info.IsScheduledHold = !isFallbackAfterReadMiss;
            info.IsCachedFallback = isFallbackAfterReadMiss;
            info.HostWritesGiB = latest.HostWritesGiB;
            info.HostReadsGiB = latest.HostReadsGiB;
            info.HostWritesGB = (int)Math.Min((long)int.MaxValue, latest.HostWritesGiB);
            info.HostReadsGB = (int)Math.Min((long)int.MaxValue, latest.HostReadsGiB);
            info.PowerOnHours = latest.PowerOnHours;
            info.PowerOnCount = latest.PowerOnCount;
            info.PercentageUsed = latest.PercentageUsed;
            info.LifeRemainingPct = latest.PercentageUsed >= 0 ? Math.Max(0, 100 - latest.PercentageUsed) : -1;
            info.AvailableSparePct = latest.AvailableSparePct;
            info.AvailableSpareThresholdPct = latest.AvailableSpareThresholdPct;
            info.MediaErrors = latest.MediaErrors;
            info.UncorrectableSectors = (int)Math.Min((long)int.MaxValue, latest.MediaErrors);
            info.UnsafeShutdowns = latest.UnsafeShutdowns;
            info.NvmeDataUnitsRead = latest.NvmeDataUnitsRead;
            info.NvmeDataUnitsWritten = latest.NvmeDataUnitsWritten;
            info.NvmeHostReadCommands = latest.NvmeHostReadCommands;
            info.NvmeHostWriteCommands = latest.NvmeHostWriteCommands;
            info.NvmeControllerBusyMinutes = latest.NvmeControllerBusyMinutes;
            info.NvmeErrorLogEntries = latest.NvmeErrorLogEntries;
            info.NvmeWarnTempMinutes = latest.NvmeWarnTempMinutes;
            info.NvmeCritTempMinutes = latest.NvmeCritTempMinutes;
            if (latest.NvmeTempSensorKelvin != null) info.NvmeTempSensorKelvin = new List<int>(latest.NvmeTempSensorKelvin);
            info.NvmeTmt1Transitions = latest.NvmeTmt1Transitions;
            info.NvmeTmt2Transitions = latest.NvmeTmt2Transitions;
            info.NvmeTmt1TotalSeconds = latest.NvmeTmt1TotalSeconds;
            info.NvmeTmt2TotalSeconds = latest.NvmeTmt2TotalSeconds;
            info.HasTemperature = latest.HasTemperature;
            info.TemperatureC = latest.TemperatureC;

            if (latest.HasAtaSmart)
            {
                info.HasAtaSmart = true;
                info.PredictFailure = latest.PredictFailure;
                info.LoadCycleCount = latest.LoadCycleCount;
                info.LoadCycleNormalized = latest.LoadCycleNormalized;
                info.StartStopCount = latest.StartStopCount;
                info.ReallocatedSectors = latest.ReallocatedSectors;
                info.PendingSectors = latest.PendingSectors;
                info.UncorrectableSectors = latest.UncorrectableSectors;
                info.UdmaCrcErrors = latest.UdmaCrcErrors;
                info.PowerOffRetracts = latest.PowerOffRetracts;
                info.HeadFlyingHours = latest.HeadFlyingHours;
                info.AtaAttrs = CloneAttrs(latest.AtaAttrs);
                info.HealthStatus = EvaluateAtaHealthStatus(info);
            }
            else
            {
                info.HealthStatus = latest.MediaErrors > 0 ? "Warning (NVMe)" : "OK";
            }

            info.LastPullUtcSec = latest.UtcUnixSec;
            info.LastCheckedTime = latest.LocalTime ?? "";
            info.LastPullAgeHours = Math.Max(0.0, (nowUtcSec - latest.UtcUnixSec) / 3600.0);
            long nextDueSec = latest.UtcUnixSec + intervalSeconds;
            info.NextDueTimeText = nextDueSec > nowUtcSec
                ? UtcUnixSecToLocal(nextDueSec).ToString("MM-dd HH:mm")
                : "待下次唤醒/提权";
            info.SmartSource = isFallbackAfterReadMiss
                ? string.Format("历史快照回退 ({0})", info.LastCheckedTime)
                : string.Format("周期定检保持 (上次 {0} · 间隔 {1}天)", info.LastCheckedTime, intervalDays);

            PopulateDiskHistoryDeltasUnderLock(tr, info, intervalDays);
        }

        private static void PopulateDiskHistoryDeltasUnderLock(DiskHistoryTrack tr, DiskHealthInfo info, int intervalDays)
        {
            if (tr == null || tr.Entries == null || tr.Entries.Count == 0)
            {
                info.HistoryRecordCount = 0;
                info.PeriodSummaryText = "暂无历史记录";
                return;
            }

            int n = tr.Entries.Count;
            info.HistoryRecordCount = n;
            DiskHistoryEntry cur = tr.Entries[n - 1];

            if (n < 2)
            {
                info.PrevDelta = new DiskWindowDelta { Available = false, WindowLabel = "首条基线" };
                info.SevenDayDelta = new DiskWindowDelta { Available = false, WindowLabel = "近7天" };
                info.ThirtyDayDelta = new DiskWindowDelta { Available = false, WindowLabel = "近30天" };
                info.PrevAtaAttrs = null;
                info.SevenDayAtaAttrs = null;
                if (info.HasAtaSmart)
                {
                    info.PeriodSummaryText = string.Format("首条基线已建 (C1={0} 次 · 0 异常扇区，满 {1} 天对比变化)", info.LoadCycleCount, intervalDays);
                }
                else
                {
                    info.PeriodSummaryText = string.Format("首条基线已建 (满 {0} 天后生成变化率)", intervalDays);
                }
                return;
            }

            DiskHistoryEntry prev = tr.Entries[n - 2];
            info.PrevDelta = ComputeDeltaBetween(prev, cur, "较上次");
            info.PrevAtaAttrs = CloneAttrs(prev.AtaAttrs);

            DiskHistoryEntry ref7 = FindReferenceEntryForWindow(tr.Entries, cur.UtcUnixSec, 7.0);
            info.SevenDayDelta = ref7 != null ? ComputeDeltaBetween(ref7, cur, "近7天") : new DiskWindowDelta { Available = false, WindowLabel = "近7天" };
            info.SevenDayAtaAttrs = ref7 != null ? CloneAttrs(ref7.AtaAttrs) : null;

            DiskHistoryEntry ref30 = FindReferenceEntryForWindow(tr.Entries, cur.UtcUnixSec, 30.0);
            info.ThirtyDayDelta = ref30 != null ? ComputeDeltaBetween(ref30, cur, "近30天") : new DiskWindowDelta { Available = false, WindowLabel = "近30天" };

            DiskWindowDelta best = (info.SevenDayDelta != null && info.SevenDayDelta.Available) ? info.SevenDayDelta : info.PrevDelta;
            if (best != null && best.Available)
            {
                if (best.CounterResetDetected)
                {
                    info.PeriodSummaryText = "检测到计数器回退/固件重置，已重建基线";
                }
                else if (info.HasAtaSmart)
                {
                    int secDelta = best.DeltaReallocated + best.DeltaPending + best.DeltaUncorrectable;
                    if (best.ElapsedDays >= 0.04)
                    {
                        info.PeriodSummaryText = string.Format("{0}: ΔC1 +{1} 次 ({2:0.0} 次/h) · Δ异常扇区 +{3}",
                            best.WindowLabel, best.DeltaLoadCycles, best.HourlyLoadCycles, secDelta);
                    }
                    else
                    {
                        info.PeriodSummaryText = string.Format("近 {0:0} 分钟 ΔC1 +{1} 次 · Δ异常扇区 +{2}",
                            Math.Max(1.0, best.ElapsedDays * 1440.0), best.DeltaLoadCycles, secDelta);
                    }
                }
                else if (best.ElapsedDays >= 0.04)
                {
                    info.PeriodSummaryText = string.Format("+{0} GiB ({1:0.0} GiB/天) · 磨损 +{2}%",
                        best.DeltaWritesGiB, best.DailyWriteGiB, best.DeltaWearPctPoints);
                }
                else
                {
                    info.PeriodSummaryText = string.Format("近 {0:0} 分钟 Δ写 +{1} GiB · 磨损 +{2}%",
                        Math.Max(1.0, best.ElapsedDays * 1440.0), best.DeltaWritesGiB, best.DeltaWearPctPoints);
                }
            }
            else
            {
                info.PeriodSummaryText = "基线积累中";
            }

            if (info.HasAtaSmart)
            {
                info.HealthStatus = EvaluateAtaHealthStatus(info);
            }
        }

        private static DiskHistoryEntry FindReferenceEntryForWindow(List<DiskHistoryEntry> entries, long curUtcSec, double targetDays)
        {
            if (entries == null || entries.Count < 2) return null;
            long targetUtc = curUtcSec - (long)Math.Round(targetDays * 86400.0);
            DiskHistoryEntry atOrBefore = null;
            for (int i = entries.Count - 2; i >= 0; i--)
            {
                if (entries[i].UtcUnixSec <= targetUtc)
                {
                    atOrBefore = entries[i];
                    break;
                }
            }
            if (atOrBefore != null) return atOrBefore;
            if (targetDays <= 7.1 && (curUtcSec - entries[0].UtcUnixSec) >= 43200L)
            {
                return entries[0];
            }
            return null;
        }

        private static DiskWindowDelta ComputeDeltaBetween(DiskHistoryEntry older, DiskHistoryEntry newer, string labelPrefix)
        {
            DiskWindowDelta d = new DiskWindowDelta();
            if (older == null || newer == null || newer.UtcUnixSec <= older.UtcUnixSec)
            {
                d.Available = false;
                d.WindowLabel = labelPrefix;
                return d;
            }

            double days = (newer.UtcUnixSec - older.UtcUnixSec) / 86400.0;
            d.Available = true;
            d.ElapsedDays = days;
            d.WindowLabel = days >= 1.0
                ? string.Format("{0} ({1:0.0}天)", labelPrefix, days)
                : string.Format("{0} ({1:0.0}h)", labelPrefix, days * 24.0);

            if (newer.HostWritesGiB < older.HostWritesGiB
                || newer.HostReadsGiB < older.HostReadsGiB
                || newer.PowerOnHours < older.PowerOnHours
                || newer.MediaErrors < older.MediaErrors
                || (older.HasAtaSmart && newer.HasAtaSmart && newer.LoadCycleCount < older.LoadCycleCount))
            {
                d.CounterResetDetected = true;
                return d;
            }

            d.DeltaWritesGiB = newer.HostWritesGiB - older.HostWritesGiB;
            d.DeltaReadsGiB = newer.HostReadsGiB - older.HostReadsGiB;
            d.DeltaPowerOnHours = newer.PowerOnHours - older.PowerOnHours;
            if (older.PowerOnCount > 0 && newer.PowerOnCount >= older.PowerOnCount)
            {
                d.HasDeltaPowerOnCount = true;
                d.DeltaPowerOnCount = newer.PowerOnCount - older.PowerOnCount;
            }
            d.DeltaWearPctPoints = (newer.PercentageUsed >= 0 && older.PercentageUsed >= 0) ? (newer.PercentageUsed - older.PercentageUsed) : 0;
            d.DeltaSparePctPoints = newer.AvailableSparePct - older.AvailableSparePct;
            d.DeltaMediaErrors = newer.MediaErrors - older.MediaErrors;
            d.DeltaUnsafeShutdowns = newer.UnsafeShutdowns - older.UnsafeShutdowns;
            if (newer.HasTemperature && older.HasTemperature)
            {
                d.HasDeltaTemp = true;
                d.DeltaTempC = newer.TemperatureC - older.TemperatureC;
            }

            if (older.HasAtaSmart && newer.HasAtaSmart)
            {
                d.HasAtaDeltas = true;
                d.DeltaLoadCycles = newer.LoadCycleCount - older.LoadCycleCount;
                d.DeltaStartStops = Math.Max(0L, newer.StartStopCount - older.StartStopCount);
                d.DeltaReallocated = newer.ReallocatedSectors - older.ReallocatedSectors;
                d.DeltaPending = newer.PendingSectors - older.PendingSectors;
                d.DeltaUncorrectable = newer.UncorrectableSectors - older.UncorrectableSectors;
                d.DeltaUdmaCrc = Math.Max(0L, newer.UdmaCrcErrors - older.UdmaCrcErrors);
                d.DeltaPowerOffRetracts = Math.Max(0L, newer.PowerOffRetracts - older.PowerOffRetracts);
                if (days >= 0.02 || d.DeltaPowerOnHours >= 1)
                {
                    double activePoh;
                    if (d.DeltaPowerOnHours >= 2)
                    {
                        activePoh = (double)d.DeltaPowerOnHours;
                    }
                    else if (d.DeltaPowerOnHours == 1)
                    {
                        activePoh = (days * 24.0 < 2.2 && d.DeltaPowerOnCount == 0)
                            ? Math.Max(0.5, days * 24.0)
                            : 1.0;
                    }
                    else if (d.DeltaPowerOnCount == 0)
                    {
                        activePoh = Math.Max(0.2, days * 24.0);
                    }
                    else
                    {
                        activePoh = Math.Max(0.5, Math.Min(1.0, days * 24.0));
                    }
                    d.HourlyLoadCycles = Math.Round(d.DeltaLoadCycles / Math.Max(0.2, activePoh), 2);
                    d.DailyLoadCycles = days >= 0.02 ? Math.Round(d.DeltaLoadCycles / days, 1) : 0.0;
                }
            }

            if (days >= 0.04)
            {
                d.DailyWriteGiB = Math.Round(d.DeltaWritesGiB / days, 1);
                d.DailyReadGiB = Math.Round(d.DeltaReadsGiB / days, 1);
            }
            return d;
        }

        private static void MatchDiskLatency(
            int diskNum,
            Dictionary<string, double> readLatMs,
            Dictionary<string, double> writeLatMs,
            out double rLat,
            out double wLat)
        {
            rLat = 0.0;
            wLat = 0.0;
            string prefix = diskNum.ToString() + " ";
            string exact = diskNum.ToString();
            if (readLatMs != null)
            {
                foreach (KeyValuePair<string, double> kv in readLatMs)
                {
                    if (string.Equals(kv.Key, exact, StringComparison.Ordinal) || kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        rLat = kv.Value;
                        if (writeLatMs != null) writeLatMs.TryGetValue(kv.Key, out wLat);
                        return;
                    }
                }
            }
            if (writeLatMs != null)
            {
                foreach (KeyValuePair<string, double> kv in writeLatMs)
                {
                    if (string.Equals(kv.Key, exact, StringComparison.Ordinal) || kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        wLat = kv.Value;
                        return;
                    }
                }
            }
        }

        private static string NormalizeSerial(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Trim().Trim('.').Replace(" ", "").ToUpperInvariant();
        }

        private static ManagementObjectSearcher CreateBoundedStorageSearcher(string wql)
        {
            EnumerationOptions opts = new EnumerationOptions();
            opts.Timeout = TimeSpan.FromSeconds(4);
            opts.ReturnImmediately = true;
            opts.Rewindable = false;
            return new ManagementObjectSearcher(new ManagementScope(@"root\Microsoft\Windows\Storage"), new ObjectQuery(wql), opts);
        }

        private static List<StaticDiskMeta> QueryCurrentTopologySafe()
        {
            List<StaticDiskMeta> metas = new List<StaticDiskMeta>();
            List<PhysicalMediaAttr> physList = new List<PhysicalMediaAttr>();
            Dictionary<int, List<string>> diskPartitions = new Dictionary<int, List<string>>();

            try
            {
                using (ManagementObjectSearcher partSearcher = CreateBoundedStorageSearcher("SELECT DiskNumber, DriveLetter FROM MSFT_Partition"))
                using (ManagementObjectCollection partCol = partSearcher.Get())
                {
                    foreach (ManagementObject pt in partCol)
                    {
                        using (pt)
                        {
                            if (pt["DiskNumber"] == null || pt["DriveLetter"] == null) continue;
                            int dNum = Convert.ToInt32(pt["DiskNumber"]);
                            char dl = Convert.ToChar(pt["DriveLetter"]);
                            if (char.IsLetter(dl))
                            {
                                string letter = char.ToUpperInvariant(dl) + ":";
                                List<string> list;
                                if (!diskPartitions.TryGetValue(dNum, out list))
                                {
                                    list = new List<string>();
                                    diskPartitions[dNum] = list;
                                }
                                if (!list.Contains(letter)) list.Add(letter);
                            }
                        }
                    }
                }
            }
            catch { }

            try
            {
                using (ManagementObjectSearcher physSearcher = CreateBoundedStorageSearcher("SELECT UniqueId, FriendlyName, SerialNumber, MediaType, BusType, SpindleSpeed FROM MSFT_PhysicalDisk"))
                using (ManagementObjectCollection physCol = physSearcher.Get())
                {
                    foreach (ManagementObject pd in physCol)
                    {
                        using (pd)
                        {
                            try
                            {
                                PhysicalMediaAttr attr = new PhysicalMediaAttr();
                                attr.UniqueId = pd["UniqueId"] != null ? pd["UniqueId"].ToString().Trim() : "";
                                attr.FriendlyName = pd["FriendlyName"] != null ? pd["FriendlyName"].ToString().Trim() : "";
                                attr.Serial = NormalizeSerial(pd["SerialNumber"] != null ? pd["SerialNumber"].ToString() : "");
                                attr.MediaType = pd["MediaType"] != null ? Convert.ToInt32(pd["MediaType"]) : 0;
                                attr.BusType = pd["BusType"] != null ? Convert.ToInt32(pd["BusType"]) : 0;
                                attr.SpindleSpeed = pd["SpindleSpeed"] != null ? Convert.ToInt64(pd["SpindleSpeed"]) : -1L;
                                physList.Add(attr);
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            try
            {
                using (ManagementObjectSearcher diskSearcher = CreateBoundedStorageSearcher("SELECT Number, UniqueId, FriendlyName, Model, SerialNumber, FirmwareVersion, BusType, Size, Path FROM MSFT_Disk"))
                using (ManagementObjectCollection diskCol = diskSearcher.Get())
                {
                    foreach (ManagementObject d in diskCol)
                    {
                        using (d)
                        {
                            if (d["Number"] == null) continue;
                            StaticDiskMeta m = new StaticDiskMeta();
                            m.DiskNumber = Convert.ToInt32(d["Number"]);
                            m.UniqueId = d["UniqueId"] != null ? d["UniqueId"].ToString().Trim() : "";
                            string friendly = d["FriendlyName"] != null ? d["FriendlyName"].ToString().Trim() : "";
                            string model = d["Model"] != null ? d["Model"].ToString().Trim() : "";
                            m.Model = !string.IsNullOrEmpty(friendly) ? friendly : (!string.IsNullOrEmpty(model) ? model : ("Disk " + m.DiskNumber));
                            string serial = NormalizeSerial(d["SerialNumber"] != null ? d["SerialNumber"].ToString() : "");
                            m.Serial = serial;
                            m.Firmware = d["FirmwareVersion"] != null ? d["FirmwareVersion"].ToString().Trim() : "";
                            int diskBusType = d["BusType"] != null ? Convert.ToInt32(d["BusType"]) : 0;
                            string devPath = d["Path"] != null ? d["Path"].ToString() : "";
                            if (d["Size"] != null)
                            {
                                try
                                {
                                    ulong szBytes = Convert.ToUInt64(d["Size"]);
                                    if (szBytes > 0UL) m.TotalCapacityGB = Math.Round(szBytes / 1000000000.0, 1);
                                }
                                catch { }
                            }

                            int mediaType = 0;
                            long spindle = -1L;
                            PhysicalMediaAttr matchedPhys = MatchPhysicalAttrStrict(physList, m.UniqueId, serial);
                            if (matchedPhys != null)
                            {
                                mediaType = matchedPhys.MediaType;
                                spindle = matchedPhys.SpindleSpeed;
                            }

                            ClassifyDiskKindStrict(diskBusType, mediaType, spindle, devPath, m.UniqueId, out m.DiskKind, out m.MediaType, out m.DefaultInterface);
                            if (string.Equals(m.DiskKind, "NVMe", StringComparison.Ordinal))
                                m.RotationRateText = "NVM Express (SSD)";
                            else if (string.Equals(m.DiskKind, "SataSsd", StringComparison.Ordinal))
                                m.RotationRateText = "SSD (无机械部件)";
                            else if (spindle >= 3600L && spindle <= 20000L)
                                m.RotationRateText = spindle + " RPM";
                            else if (string.Equals(m.DiskKind, "Hdd", StringComparison.Ordinal))
                                m.RotationRateText = "机械硬盘";
                            else
                                m.RotationRateText = "—";

                            List<string> letters;
                            if (!diskPartitions.TryGetValue(m.DiskNumber, out letters)) letters = new List<string>();
                            letters.Sort(StringComparer.OrdinalIgnoreCase);
                            m.DriveLetters = letters;
                            metas.Add(m);
                        }
                    }
                }
            }
            catch { }

            return metas;
        }

        private static PhysicalMediaAttr MatchPhysicalAttrStrict(List<PhysicalMediaAttr> list, string uniqueId, string serial)
        {
            if (list == null || list.Count == 0) return null;
            if (!string.IsNullOrEmpty(uniqueId))
            {
                PhysicalMediaAttr hit = null;
                int count = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (!string.IsNullOrEmpty(list[i].UniqueId) && string.Equals(list[i].UniqueId, uniqueId, StringComparison.OrdinalIgnoreCase))
                    {
                        hit = list[i];
                        count++;
                    }
                }
                if (count == 1) return hit;
                if (count > 1) return null;
            }

            if (!string.IsNullOrEmpty(serial) && serial.Length >= 6)
            {
                PhysicalMediaAttr hit = null;
                int count = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (!string.IsNullOrEmpty(list[i].Serial) && string.Equals(list[i].Serial, serial, StringComparison.OrdinalIgnoreCase))
                    {
                        hit = list[i];
                        count++;
                    }
                }
                if (count == 1) return hit;
            }
            return null;
        }

        private static void ClassifyDiskKindStrict(
            int diskBusType,
            int mediaType,
            long spindleSpeed,
            string devicePath,
            string uniqueId,
            out string diskKind,
            out string mediaDisplay,
            out string defaultIf)
        {
            bool isUsbPath = !string.IsNullOrEmpty(devicePath)
                && (devicePath.IndexOf("#usb", StringComparison.OrdinalIgnoreCase) >= 0
                 || devicePath.IndexOf("usbstor", StringComparison.OrdinalIgnoreCase) >= 0
                 || devicePath.IndexOf("uaspstor", StringComparison.OrdinalIgnoreCase) >= 0);

            if (diskBusType == 7 || diskBusType == 12 || diskBusType == 13 || isUsbPath)
            {
                diskKind = "ExternalOrUnknown";
                mediaDisplay = "外置存储 (免探测)";
                defaultIf = "USB / External";
                return;
            }

            if (diskBusType == 17 && !string.IsNullOrEmpty(uniqueId) && mediaType != 3)
            {
                diskKind = "NVMe";
                mediaDisplay = "NVMe SSD";
                defaultIf = "PCIe NVMe";
                return;
            }

            if (mediaType == 3 || (spindleSpeed > 0L && spindleSpeed < 100000L))
            {
                diskKind = "Hdd";
                mediaDisplay = "SATA HDD";
                defaultIf = "SATA/600";
                return;
            }

            if (mediaType == 4 && (diskBusType == 11 || diskBusType == 3 || diskBusType == 8))
            {
                diskKind = "SataSsd";
                mediaDisplay = "SATA SSD";
                defaultIf = "SATA/600";
                return;
            }

            diskKind = "ExternalOrUnknown";
            mediaDisplay = "未知介质 (被动保护)";
            defaultIf = "Storage";
        }

        /// <summary>
        /// Pure kernel power-manager check (dwDesiredAccess = 0, zero DeviceIoControl, zero disk/bus I/O).
        /// Guaranteed 0% wakeup on spun-down D3 mechanical HDDs.
        /// </summary>
        private static bool TryCheckDevicePoweredOnOnly(int diskNumber, out bool isPoweredOn)
        {
            isPoweredOn = false;
            if (diskNumber < 0) return false;
            string path = string.Format("\\\\.\\PhysicalDrive{0}", diskNumber);
            try
            {
                using (SafeFileHandle hDev = NativeInterop.CreateFileSafe(
                    path,
                    0u,
                    NativeInterop.FILE_SHARE_READ | NativeInterop.FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    NativeInterop.OPEN_EXISTING,
                    0u,
                    IntPtr.Zero))
                {
                    if (hDev == null || hDev.IsInvalid) return false;
                    return NativeInterop.GetDevicePowerState(hDev, out isPoweredOn);
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool VerifyOpenedHandleIsExpectedAtaDisk(SafeFileHandle hDev, string expectedSerial)
        {
            if (string.IsNullOrEmpty(expectedSerial) || expectedSerial.Length < 4)
                return false;

            const int descCap = 512;
            IntPtr qBuf = Marshal.AllocHGlobal(descCap);
            try
            {
                for (int i = 0; i < descCap; i++) Marshal.WriteByte(qBuf, i, 0);
                Marshal.WriteInt32(qBuf, 0, 0);
                Marshal.WriteInt32(qBuf, 4, 0);

                uint ret;
                if (!NativeInterop.DeviceIoControl(hDev, NativeInterop.IOCTL_STORAGE_QUERY_PROPERTY, qBuf, 12u, qBuf, (uint)descCap, out ret, IntPtr.Zero))
                    return false;
                if (ret < 32u) return false;

                int cap = (int)Math.Min((uint)descCap, ret);
                int busType = Marshal.ReadByte(qBuf, 28);
                // Strictly require internal ATA (3), RAID (8), or SATA (11) bus; fail closed on everything else!
                if (busType != 11 && busType != 3 && busType != 8)
                    return false;

                int serOff = Marshal.ReadInt32(qBuf, 24);
                if (serOff <= 0 || serOff >= cap)
                    return false;

                string handleSerial = NormalizeSerial(ReadNullTerminatedAscii(qBuf, serOff, cap));
                if (string.IsNullOrEmpty(handleSerial) || handleSerial.Length < 4)
                    return false;

                return string.Equals(handleSerial, expectedSerial, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(qBuf);
            }
        }

        /// <summary>
        /// Reads ATA/SATA SMART attributes via IOCTL_STORAGE_PREDICT_FAILURE (dwDesiredAccess = 0, zero raw pass-through!)
        /// ONLY after GetDevicePowerState confirms the drive is already powered on in D0!
        /// </summary>
        private static bool TryQueryAtaSmartWhenAwake(int diskNumber, string expectedSerial, DiskHealthInfo info, out bool confirmedPoweredOn)
        {
            confirmedPoweredOn = false;
            if (diskNumber < 0) return false;
            string path = string.Format("\\\\.\\PhysicalDrive{0}", diskNumber);

            using (SafeFileHandle hDev = NativeInterop.CreateFileSafe(
                path,
                0u,
                NativeInterop.FILE_SHARE_READ | NativeInterop.FILE_SHARE_WRITE,
                IntPtr.Zero,
                NativeInterop.OPEN_EXISTING,
                0u,
                IntPtr.Zero))
            {
                if (hDev == null || hDev.IsInvalid) return false;

                // Gate 1: Verify kernel power state BEFORE issuing any IOCTL
                bool isOn;
                if (!NativeInterop.GetDevicePowerState(hDev, out isOn) || !isOn)
                {
                    confirmedPoweredOn = false;
                    return false;
                }
                confirmedPoweredOn = true;

                // Gate 2: Verify bus & serial identity
                if (!VerifyOpenedHandleIsExpectedAtaDisk(hDev, expectedSerial))
                    return false;

                const int outSz = 516; // ULONG PredictFailure (4) + UCHAR VendorSpecific[512]
                IntPtr buf = Marshal.AllocHGlobal(outSz);
                try
                {
                    for (int i = 0; i < outSz; i++) Marshal.WriteByte(buf, i, 0);
                    uint ret;
                    if (!NativeInterop.DeviceIoControl(
                        hDev,
                        NativeInterop.IOCTL_STORAGE_PREDICT_FAILURE,
                        IntPtr.Zero,
                        0u,
                        buf,
                        (uint)outSz,
                        out ret,
                        IntPtr.Zero))
                    {
                        return false;
                    }
                    if (ret < 366u) return false;

                    bool predFail = Marshal.ReadInt32(buf, 0) != 0;
                    List<AtaSmartAttrRecord> attrs = new List<AtaSmartAttrRecord>(28);
                    bool foundC2Temp = false;
                    int tempC = 0;
                    bool hasTemp = false;

                    for (int slot = 0; slot < 30; slot++)
                    {
                        int off = 4 + 2 + slot * 12;
                        if (off + 12 > (int)Math.Min((uint)outSz, ret)) break;
                        int attrId = Marshal.ReadByte(buf, off);
                        if (attrId == 0 || attrId == 0xFF) continue;

                        int curNorm = Marshal.ReadByte(buf, off + 3);
                        int wstNorm = Marshal.ReadByte(buf, off + 4);
                        ulong r0 = Marshal.ReadByte(buf, off + 5);
                        ulong r1 = Marshal.ReadByte(buf, off + 6);
                        ulong r2 = Marshal.ReadByte(buf, off + 7);
                        ulong r3 = Marshal.ReadByte(buf, off + 8);
                        ulong r4 = Marshal.ReadByte(buf, off + 9);
                        ulong r5 = Marshal.ReadByte(buf, off + 10);
                        ulong raw48u = r0 | (r1 << 8) | (r2 << 16) | (r3 << 24) | (r4 << 32) | (r5 << 40);
                        long raw48 = (long)raw48u;

                        AtaSmartAttrRecord rec = new AtaSmartAttrRecord();
                        rec.Id = attrId;
                        rec.Current = curNorm;
                        rec.Worst = wstNorm;
                        rec.RawValue = raw48;
                        attrs.Add(rec);

                        if (attrId == 0x04)
                        {
                            info.StartStopCount = (long)(raw48u & 0xFFFFFFFFUL);
                        }
                        else if (attrId == 0x05)
                        {
                            info.ReallocatedSectors = (int)Math.Min((ulong)int.MaxValue, raw48u & 0xFFFFFFFFUL);
                        }
                        else if (attrId == 0x09)
                        {
                            // Mask low 24 bits (up to 16.7 million hours) because some drives store sub-hour ticks in bytes 3..5
                            info.PowerOnHours = (long)(raw48u & 0x00FFFFFFUL);
                        }
                        else if (attrId == 0x0C)
                        {
                            info.PowerOnCount = (long)(raw48u & 0xFFFFFFFFUL);
                        }
                        else if (attrId == 0xBE && !foundC2Temp)
                        {
                            int tBe = (sbyte)Marshal.ReadByte(buf, off + 5);
                            if (tBe >= -20 && tBe <= 105)
                            {
                                tempC = tBe;
                                hasTemp = true;
                            }
                        }
                        else if (attrId == 0xC2)
                        {
                            int tC2 = (sbyte)Marshal.ReadByte(buf, off + 5);
                            if (tC2 >= -20 && tC2 <= 105)
                            {
                                tempC = tC2;
                                hasTemp = true;
                                foundC2Temp = true;
                            }
                        }
                        else if (attrId == 0xC0)
                        {
                            info.PowerOffRetracts = (long)(raw48u & 0xFFFFFFFFUL);
                        }
                        else if (attrId == 0xC1)
                        {
                            info.LoadCycleCount = (long)(raw48u & 0xFFFFFFFFFFFFUL);
                            info.LoadCycleNormalized = curNorm;
                        }
                        else if (attrId == 0xC5)
                        {
                            info.PendingSectors = (int)Math.Min((ulong)int.MaxValue, raw48u & 0xFFFFFFFFUL);
                        }
                        else if (attrId == 0xC6)
                        {
                            info.UncorrectableSectors = (int)Math.Min((ulong)int.MaxValue, raw48u & 0xFFFFFFFFUL);
                        }
                        else if (attrId == 0xC7)
                        {
                            info.UdmaCrcErrors = (long)(raw48u & 0xFFFFFFFFUL);
                        }
                        else if (attrId == 0xF0)
                        {
                            info.HeadFlyingHours = (long)(raw48u & 0x00FFFFFFUL);
                        }
                        else if (attrId == 0xF1)
                        {
                            info.HostWritesGiB = (long)Math.Round((double)raw48u * 512.0 / 1073741824.0);
                            info.HostWritesGB = (int)Math.Min((long)int.MaxValue, info.HostWritesGiB);
                        }
                        else if (attrId == 0xF2)
                        {
                            info.HostReadsGiB = (long)Math.Round((double)raw48u * 512.0 / 1073741824.0);
                            info.HostReadsGB = (int)Math.Min((long)int.MaxValue, info.HostReadsGiB);
                        }
                    }

                    if (attrs.Count == 0) return false;

                    info.HasAtaSmart = true;
                    info.PredictFailure = predFail;
                    info.MediaErrors = (long)info.ReallocatedSectors + (long)info.PendingSectors + (long)info.UncorrectableSectors;
                    info.HasTemperature = hasTemp;
                    info.TemperatureC = hasTemp ? tempC : 0;
                    info.AtaAttrs = attrs;
                    info.HealthStatus = EvaluateAtaHealthStatus(info);
                    info.SmartSource = "ATA SMART 唤醒态直读";
                    return true;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }

        private static void InitNvmeHealthQuery(IntPtr buf, int totalSz, int propertyId)
        {
            for (int i = 0; i < totalSz; i++) Marshal.WriteByte(buf, i, 0);
            Marshal.WriteInt32(buf, 0, propertyId);
            Marshal.WriteInt32(buf, 4, 0);
            Marshal.WriteInt32(buf, 8, 3);
            Marshal.WriteInt32(buf, 12, 2);
            Marshal.WriteInt32(buf, 16, 2);
            Marshal.WriteInt32(buf, 20, 0);
            Marshal.WriteInt32(buf, 24, 40);
            Marshal.WriteInt32(buf, 28, 512);
            Marshal.WriteInt32(buf, 32, 0);
            Marshal.WriteInt32(buf, 36, 0);
            Marshal.WriteInt32(buf, 40, 0);
            Marshal.WriteInt32(buf, 44, 1); // Always preserve RetainAsynchronousEvent (RAE = 1)!
        }

        private static ulong ReadUInt64LE(IntPtr basePtr, int byteOffset)
        {
            return unchecked((ulong)Marshal.ReadInt64(basePtr, byteOffset));
        }

        private static long SaturateUInt128ToInt64(ulong low, ulong high)
        {
            if (high > 0UL || low > (ulong)long.MaxValue) return long.MaxValue;
            return (long)low;
        }

        private static long ConvertDataUnits128ToGiBSaturated(ulong low, ulong high)
        {
            const double bytesPerUnit = 512000.0;
            const double bytesPerGiB = 1073741824.0;
            const double twoPow64 = 18446744073709551616.0;
            double totalGiB = ((double)high * twoPow64 + (double)low) * (bytesPerUnit / bytesPerGiB);
            if (double.IsNaN(totalGiB) || double.IsInfinity(totalGiB) || totalGiB >= (double)long.MaxValue)
                return long.MaxValue;
            return (long)Math.Round(totalGiB);
        }

        private static string ReadNullTerminatedAscii(IntPtr basePtr, int offset, int maxCap)
        {
            if (offset <= 0 || offset >= maxCap) return "";
            int len = 0;
            while (offset + len < maxCap && len < 128)
            {
                byte b = Marshal.ReadByte(basePtr, offset + len);
                if (b == 0) break;
                len++;
            }
            if (len <= 0) return "";
            byte[] arr = new byte[len];
            Marshal.Copy(new IntPtr(basePtr.ToInt64() + offset), arr, 0, len);
            return Encoding.ASCII.GetString(arr);
        }

        private static bool VerifyOpenedHandleIsExpectedNvme(SafeFileHandle hDev, string expectedSerial)
        {
            const int descCap = 512;
            IntPtr qBuf = Marshal.AllocHGlobal(descCap);
            try
            {
                for (int i = 0; i < descCap; i++) Marshal.WriteByte(qBuf, i, 0);
                Marshal.WriteInt32(qBuf, 0, 0);
                Marshal.WriteInt32(qBuf, 4, 0);

                uint ret;
                if (!NativeInterop.DeviceIoControl(hDev, NativeInterop.IOCTL_STORAGE_QUERY_PROPERTY, qBuf, 12u, qBuf, (uint)descCap, out ret, IntPtr.Zero))
                    return false;
                if (ret < 32u) return false;

                int cap = (int)Math.Min((uint)descCap, ret);
                int busType = Marshal.ReadByte(qBuf, 28);
                if (busType != 17) return false;
                if (string.IsNullOrEmpty(expectedSerial) || expectedSerial.Length < 4) return false;

                int serOff = Marshal.ReadInt32(qBuf, 24);
                if (serOff <= 0 || serOff >= cap) return false;
                string handleSerial = NormalizeSerial(ReadNullTerminatedAscii(qBuf, serOff, cap));
                if (string.IsNullOrEmpty(handleSerial) || handleSerial.Length < 4) return false;
                return string.Equals(handleSerial, expectedSerial, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(qBuf);
            }
        }

        private static bool TryQueryNvmeLiveTempAndCrit(int diskNumber, string expectedSerial, out int tempC, out byte critMask)
        {
            tempC = 0;
            critMask = 0;
            DiskHealthInfo probe = new DiskHealthInfo();
            if (TryQueryNvmeHealthLog(diskNumber, expectedSerial, probe) && probe.HasTemperature)
            {
                tempC = probe.TemperatureC;
                critMask = probe.CriticalWarningMask;
                return true;
            }
            return false;
        }

        private static bool TryQueryNvmeHealthLog(int diskNumber, string expectedSerial, DiskHealthInfo info)
        {
            if (diskNumber < 0) return false;
            string path = string.Format("\\\\.\\PhysicalDrive{0}", diskNumber);

            using (SafeFileHandle hDev = NativeInterop.CreateFileSafe(
                path,
                0u,
                NativeInterop.FILE_SHARE_READ | NativeInterop.FILE_SHARE_WRITE,
                IntPtr.Zero,
                NativeInterop.OPEN_EXISTING,
                0u,
                IntPtr.Zero))
            {
                if (hDev == null || hDev.IsInvalid) return false;
                if (!VerifyOpenedHandleIsExpectedNvme(hDev, expectedSerial)) return false;

                const int totalSz = 8 + 40 + 512;
                IntPtr buf = Marshal.AllocHGlobal(totalSz);
                try
                {
                    InitNvmeHealthQuery(buf, totalSz, 49);
                    uint ret;
                    bool ok = NativeInterop.DeviceIoControl(hDev, NativeInterop.IOCTL_STORAGE_QUERY_PROPERTY, buf, (uint)totalSz, buf, (uint)totalSz, out ret, IntPtr.Zero);
                    if (!ok)
                    {
                        InitNvmeHealthQuery(buf, totalSz, 50);
                        ok = NativeInterop.DeviceIoControl(hDev, NativeInterop.IOCTL_STORAGE_QUERY_PROPERTY, buf, (uint)totalSz, buf, (uint)totalSz, out ret, IntPtr.Zero);
                    }

                    if (ok && ret >= 48u)
                    {
                        int descVer = Marshal.ReadInt32(buf, 0);
                        int descSize = Marshal.ReadInt32(buf, 4);
                        int protoType = Marshal.ReadInt32(buf, 8);
                        int dataType = Marshal.ReadInt32(buf, 12);
                        uint protoOffset = unchecked((uint)Marshal.ReadInt32(buf, 24));
                        uint protoLen = unchecked((uint)Marshal.ReadInt32(buf, 28));

                        long logOff64 = 8L + (long)protoOffset;
                        long validCap64 = Math.Min((long)ret, (long)totalSz);

                        if (descVer == 48 && descSize == 48 && protoType == 3 && dataType == 2
                            && protoOffset >= 40u && protoLen >= 512u
                            && logOff64 >= 48L && (logOff64 + 512L) <= validCap64)
                        {
                            int logOff = (int)logOff64;
                            byte critWarn = Marshal.ReadByte(buf, logOff + 0);
                            ushort tempK = (ushort)(Marshal.ReadByte(buf, logOff + 1) | (Marshal.ReadByte(buf, logOff + 2) << 8));
                            byte availSpare = Marshal.ReadByte(buf, logOff + 3);
                            byte spareThresh = Marshal.ReadByte(buf, logOff + 4);
                            byte pctUsed = Marshal.ReadByte(buf, logOff + 5);

                            ulong readLo = ReadUInt64LE(buf, logOff + 32);
                            ulong readHi = ReadUInt64LE(buf, logOff + 40);
                            ulong writeLo = ReadUInt64LE(buf, logOff + 48);
                            ulong writeHi = ReadUInt64LE(buf, logOff + 56);
                            ulong rCmdLo = ReadUInt64LE(buf, logOff + 64);
                            ulong rCmdHi = ReadUInt64LE(buf, logOff + 72);
                            ulong wCmdLo = ReadUInt64LE(buf, logOff + 80);
                            ulong wCmdHi = ReadUInt64LE(buf, logOff + 88);
                            ulong busyLo = ReadUInt64LE(buf, logOff + 96);
                            ulong busyHi = ReadUInt64LE(buf, logOff + 104);
                            ulong pwrLo = ReadUInt64LE(buf, logOff + 112);
                            ulong pwrHi = ReadUInt64LE(buf, logOff + 120);
                            ulong pohLo = ReadUInt64LE(buf, logOff + 128);
                            ulong pohHi = ReadUInt64LE(buf, logOff + 136);
                            ulong unsafeLo = ReadUInt64LE(buf, logOff + 144);
                            ulong unsafeHi = ReadUInt64LE(buf, logOff + 152);
                            ulong mediaLo = ReadUInt64LE(buf, logOff + 160);
                            ulong mediaHi = ReadUInt64LE(buf, logOff + 168);
                            ulong errLogLo = ReadUInt64LE(buf, logOff + 176);
                            ulong errLogHi = ReadUInt64LE(buf, logOff + 184);
                            uint warnTempMin = unchecked((uint)Marshal.ReadInt32(buf, logOff + 192));
                            uint critTempMin = unchecked((uint)Marshal.ReadInt32(buf, logOff + 196));

                            List<int> tempSensorsK = new List<int>(8);
                            for (int s = 0; s < 8; s++)
                            {
                                int sOff = logOff + 200 + s * 2;
                                ushort sk = (ushort)(Marshal.ReadByte(buf, sOff) | (Marshal.ReadByte(buf, sOff + 1) << 8));
                                tempSensorsK.Add((int)sk);
                            }

                            uint tmt1Cnt = unchecked((uint)Marshal.ReadInt32(buf, logOff + 216));
                            uint tmt2Cnt = unchecked((uint)Marshal.ReadInt32(buf, logOff + 220));
                            uint tmt1Sec = unchecked((uint)Marshal.ReadInt32(buf, logOff + 224));
                            uint tmt2Sec = unchecked((uint)Marshal.ReadInt32(buf, logOff + 228));

                            info.CriticalWarningMask = critWarn;
                            if (tempK >= 233 && tempK <= 423)
                            {
                                info.TemperatureC = (int)Math.Round(tempK - 273.15);
                                info.HasTemperature = true;
                            }
                            info.AvailableSparePct = availSpare;
                            info.AvailableSpareThresholdPct = spareThresh;
                            info.PercentageUsed = pctUsed;
                            info.LifeRemainingPct = Math.Max(0, 100 - (int)pctUsed);

                            info.HostReadsGiB = ConvertDataUnits128ToGiBSaturated(readLo, readHi);
                            info.HostWritesGiB = ConvertDataUnits128ToGiBSaturated(writeLo, writeHi);
                            info.HostReadsGB = (int)Math.Min((long)int.MaxValue, info.HostReadsGiB);
                            info.HostWritesGB = (int)Math.Min((long)int.MaxValue, info.HostWritesGiB);
                            info.NvmeDataUnitsRead = SaturateUInt128ToInt64(readLo, readHi);
                            info.NvmeDataUnitsWritten = SaturateUInt128ToInt64(writeLo, writeHi);
                            info.NvmeHostReadCommands = SaturateUInt128ToInt64(rCmdLo, rCmdHi);
                            info.NvmeHostWriteCommands = SaturateUInt128ToInt64(wCmdLo, wCmdHi);
                            info.NvmeControllerBusyMinutes = SaturateUInt128ToInt64(busyLo, busyHi);
                            info.PowerOnCount = SaturateUInt128ToInt64(pwrLo, pwrHi);
                            info.PowerOnHours = SaturateUInt128ToInt64(pohLo, pohHi);
                            info.UnsafeShutdowns = SaturateUInt128ToInt64(unsafeLo, unsafeHi);
                            info.MediaErrors = SaturateUInt128ToInt64(mediaLo, mediaHi);
                            info.UncorrectableSectors = (int)Math.Min((long)int.MaxValue, info.MediaErrors);
                            info.NvmeErrorLogEntries = SaturateUInt128ToInt64(errLogLo, errLogHi);
                            info.NvmeWarnTempMinutes = (long)warnTempMin;
                            info.NvmeCritTempMinutes = (long)critTempMin;
                            info.NvmeTempSensorKelvin = tempSensorsK;
                            info.NvmeTmt1Transitions = (long)tmt1Cnt;
                            info.NvmeTmt2Transitions = (long)tmt2Cnt;
                            info.NvmeTmt1TotalSeconds = (long)tmt1Sec;
                            info.NvmeTmt2TotalSeconds = (long)tmt2Sec;

                            bool spareLow = (spareThresh > 0 && availSpare < spareThresh) || ((critWarn & 0x01) != 0);
                            bool mediaWarn = (info.MediaErrors > 0) || ((critWarn & 0x04) != 0) || ((critWarn & 0x08) != 0);
                            info.HealthStatus = (critWarn != 0 || spareLow || mediaWarn) ? "Warning (NVMe)" : "OK";
                            info.SmartSource = "NVMe 健康日志本次直读";
                            return true;
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
            return false;
        }
    }
}
