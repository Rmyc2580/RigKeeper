using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Management;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;

namespace PulseGuard
{
    internal sealed class HotkeyMessageControl : Control
    {
        public const int HotkeyIdToggleHud = 0x524B;
        private bool _registered;
        public event Action OnToggleHudHotkey;

        public bool IsHotkeyRegistered
        {
            get { return _registered; }
        }

        public bool TryRegisterDefaultHudHotkey()
        {
            if (_registered) return true;
            if (!IsHandleCreated) CreateHandle();
            uint mods = NativeInterop.MOD_CONTROL | NativeInterop.MOD_SHIFT | NativeInterop.MOD_NOREPEAT;
            _registered = NativeInterop.RegisterHotKey(Handle, HotkeyIdToggleHud, mods, (uint)Keys.O);
            return _registered;
        }

        public void UnregisterHudHotkey()
        {
            if (_registered && IsHandleCreated)
            {
                try { NativeInterop.UnregisterHotKey(Handle, HotkeyIdToggleHud); } catch { }
            }
            _registered = false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeInterop.WM_HOTKEY && m.WParam.ToInt64() == HotkeyIdToggleHud)
            {
                Action h = OnToggleHudHotkey;
                if (h != null) h();
                return;
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            UnregisterHudHotkey();
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        public const string PrimaryScheduledTaskName = "RigKeeper_AutoStart";
        public const string LegacyScheduledTaskName = "PulseGuard_AutoStart";

        public const string SingleInstanceMutexName = "Local\\RigKeeper_HardwareSteward_SingleInstance";
        public const string ShowWindowEventName = "Local\\RigKeeper_ShowMainWindow_Event";
        public const string GracefulExitEventName = "Local\\RigKeeper_GracefulExit_Event";
        public const string ExportLiveDiagEventName = "Local\\RigKeeper_ExportLiveDiag_Event";
        public const string TriggerAiDiagEventName = "Local\\RigKeeper_TriggerAiDiag_Event";
        public const string LegacyGracefulExitEventName = "Local\\PulseGuard_GracefulExit_Event";

        private static readonly object _hwMetaLock = new object();
        private static bool _ramDiscoveryCompleted;
        private static int _cachedRamSpeedMTs;
        private static string _cachedRamType = "系统内存";
        private static string _cachedRamChannels = "";
        private static string _cachedCpuName;

        public static string FindBundledPawnIoInstaller()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory ?? "";
                string parentDir = "";
                try
                {
                    DirectoryInfo di = Directory.GetParent(baseDir.TrimEnd('\\', '/'));
                    if (di != null) parentDir = di.FullName;
                }
                catch { }

                List<string> candidates = new List<string>(5);
                if (!string.IsNullOrEmpty(baseDir))
                {
                    candidates.Add(Path.Combine(baseDir, "PawnIO_setup.exe"));
                    candidates.Add(Path.Combine(baseDir, @"tools\PawnIO_setup.exe"));
                }
                if (!string.IsNullOrEmpty(parentDir))
                {
                    candidates.Add(Path.Combine(parentDir, "PawnIO_setup.exe"));
                    candidates.Add(Path.Combine(parentDir, @"tools\PawnIO_setup.exe"));
                    candidates.Add(Path.Combine(parentDir, @"dist\PawnIO_setup.exe"));
                }

                for (int i = 0; i < candidates.Count; i++)
                {
                    string p = Path.GetFullPath(candidates[i]);
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
            return "";
        }

        public static string GetCpuDisplayName()
        {
            lock (_hwMetaLock)
            {
                if (_cachedCpuName != null) return _cachedCpuName;
            }
            string resolved = "桌面中央处理器";
            try
            {
                using (Microsoft.Win32.RegistryKey rk = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (rk != null)
                    {
                        string raw = rk.GetValue("ProcessorNameString") as string;
                        if (!string.IsNullOrEmpty(raw))
                        {
                            string s = raw.Trim();
                            int idxProc = s.IndexOf("-Core Processor", StringComparison.OrdinalIgnoreCase);
                            if (idxProc > 0)
                            {
                                int sp = s.LastIndexOf(' ', idxProc);
                                if (sp > 0) s = s.Substring(0, sp).Trim();
                            }
                            s = s.Replace("(R)", "").Replace("(TM)", "").Replace("13th Gen ", "").Replace("14th Gen ", "").Trim();
                            while (s.Contains("  ")) s = s.Replace("  ", " ");
                            if (!string.IsNullOrEmpty(s)) resolved = s;
                        }
                    }
                }
            }
            catch { }
            lock (_hwMetaLock)
            {
                _cachedCpuName = resolved;
                return _cachedCpuName;
            }
        }

        public static void EnsureRamMetadataDiscovered()
        {
            lock (_hwMetaLock)
            {
                if (_ramDiscoveryCompleted) return;
            }

            string foundType = "";
            int minCfgSpeed = int.MaxValue;
            int maxCfgSpeed = 0;
            int dimmCount = 0;
            HashSet<string> channelHints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                EnumerationOptions opts = new EnumerationOptions();
                opts.Timeout = TimeSpan.FromSeconds(4);
                opts.ReturnImmediately = true;
                opts.Rewindable = false;
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    new ManagementScope(@"root\CIMV2"),
                    new ObjectQuery("SELECT ConfiguredClockSpeed, Speed, SMBIOSMemoryType, BankLabel, DeviceLocator FROM Win32_PhysicalMemory"),
                    opts))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            dimmCount++;
                            if (m["SMBIOSMemoryType"] != null)
                            {
                                int mType = Convert.ToInt32(m["SMBIOSMemoryType"]);
                                string tName = "";
                                if (mType == 34) tName = "DDR5";
                                else if (mType == 35) tName = "LPDDR5";
                                else if (mType == 26) tName = "DDR4";
                                else if (mType == 30) tName = "LPDDR4";
                                else if (mType == 24) tName = "DDR3";

                                if (!string.IsNullOrEmpty(tName))
                                {
                                    if (string.IsNullOrEmpty(foundType)) foundType = tName;
                                    else if (!string.Equals(foundType, tName, StringComparison.Ordinal)) foundType = "混插内存";
                                }
                            }

                            int effClk = 0;
                            if (m["ConfiguredClockSpeed"] != null) effClk = Convert.ToInt32(m["ConfiguredClockSpeed"]);
                            if (effClk <= 0 && m["Speed"] != null) effClk = Convert.ToInt32(m["Speed"]);
                            if (effClk > 0)
                            {
                                if (effClk < minCfgSpeed) minCfgSpeed = effClk;
                                if (effClk > maxCfgSpeed) maxCfgSpeed = effClk;
                            }

                            string loc = (m["BankLabel"] != null ? m["BankLabel"].ToString() : "") + "|" + (m["DeviceLocator"] != null ? m["DeviceLocator"].ToString() : "");
                            if (loc.IndexOf("ChannelA", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("Channel A", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("CHA", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("DIMM_A", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("A1", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("A2", StringComparison.OrdinalIgnoreCase) >= 0)
                                channelHints.Add("A");
                            else if (loc.IndexOf("ChannelB", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("Channel B", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("CHB", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("DIMM_B", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("B1", StringComparison.OrdinalIgnoreCase) >= 0
                                || loc.IndexOf("B2", StringComparison.OrdinalIgnoreCase) >= 0)
                                channelHints.Add("B");
                        }
                    }
                }
            }
            catch { }

            string chSummary = "";
            if (dimmCount == 1) chSummary = "单条已插";
            else if (dimmCount >= 2 && channelHints.Count >= 2) chSummary = string.Format("双通道 ({0} 条)", dimmCount);
            else if (dimmCount >= 2) chSummary = string.Format("{0} 条已插", dimmCount);

            lock (_hwMetaLock)
            {
                _cachedRamType = string.IsNullOrEmpty(foundType) ? "系统内存" : foundType;
                _cachedRamSpeedMTs = (minCfgSpeed != int.MaxValue && minCfgSpeed > 0) ? minCfgSpeed : maxCfgSpeed;
                _cachedRamChannels = chSummary;
                _ramDiscoveryCompleted = true;
            }
        }

        public static string GetRamTypeName()
        {
            lock (_hwMetaLock) { return _cachedRamType; }
        }

        public static string GetRamChannelSummary()
        {
            lock (_hwMetaLock) { return _cachedRamChannels; }
        }

        public static int GetRamSpeedMTs()
        {
            lock (_hwMetaLock) { return _cachedRamSpeedMTs; }
        }

        private static Mutex TryAcquireSingleInstanceMutex(out bool ownsMutex)
        {
            ownsMutex = false;
            try
            {
                MutexSecurity sec = new MutexSecurity();
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    if (id.User != null)
                    {
                        sec.AddAccessRule(new MutexAccessRule(id.User, MutexRights.FullControl, AccessControlType.Allow));
                    }
                }
                bool createdNew;
                Mutex m = new Mutex(true, SingleInstanceMutexName, out createdNew, sec);
                ownsMutex = createdNew;
                return m;
            }
            catch
            {
                ownsMutex = false;
                return null;
            }
        }

        private static EventWaitHandle CreateNamedIpcServerEvent(string eventName)
        {
            try
            {
                bool createdNew;
                EventWaitHandleSecurity sec = new EventWaitHandleSecurity();
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    if (id.User != null)
                    {
                        sec.AddAccessRule(new EventWaitHandleAccessRule(id.User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
                    }
                }
                SecurityIdentifier admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                sec.AddAccessRule(new EventWaitHandleAccessRule(admins, EventWaitHandleRights.FullControl, AccessControlType.Allow));
                SecurityIdentifier sys = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                sec.AddAccessRule(new EventWaitHandleAccessRule(sys, EventWaitHandleRights.FullControl, AccessControlType.Allow));
                return new EventWaitHandle(false, EventResetMode.AutoReset, eventName, out createdNew, sec);
            }
            catch
            {
                return null;
            }
        }

        public static void EnsureRestrictedLogsDirectoryAcl(string logsDir)
        {
            if (string.IsNullOrEmpty(logsDir)) return;
            try
            {
                if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);
                DirectoryInfo di = new DirectoryInfo(logsDir);
                DirectorySecurity ds = di.GetAccessControl();
                ds.SetAccessRuleProtection(true, false);
                AuthorizationRuleCollection existing = ds.GetAccessRules(true, true, typeof(SecurityIdentifier));
                foreach (FileSystemAccessRule rule in existing)
                {
                    ds.RemoveAccessRuleSpecific(rule);
                }

                FileSystemRights full = FileSystemRights.FullControl;
                InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                PropagationFlags prop = PropagationFlags.None;

                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    if (id.User != null)
                    {
                        ds.AddAccessRule(new FileSystemAccessRule(id.User, full, inh, prop, AccessControlType.Allow));
                    }
                }
                SecurityIdentifier admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                ds.AddAccessRule(new FileSystemAccessRule(admins, full, inh, prop, AccessControlType.Allow));
                SecurityIdentifier sys = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                ds.AddAccessRule(new FileSystemAccessRule(sys, full, inh, prop, AccessControlType.Allow));

                di.SetAccessControl(ds);
            }
            catch { }
        }

        public static FileSecurity BuildRestrictedFileSecurity(out bool ok)
        {
            ok = false;
            try
            {
                SecurityIdentifier curUserSid = null;
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    curUserSid = id.User;
                }
                if (curUserSid == null) return null;
                SecurityIdentifier adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                SecurityIdentifier sysSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

                FileSecurity fs = new FileSecurity();
                fs.SetAccessRuleProtection(true, false);
                fs.AddAccessRule(new FileSystemAccessRule(curUserSid, FileSystemRights.FullControl, AccessControlType.Allow));
                fs.AddAccessRule(new FileSystemAccessRule(adminsSid, FileSystemRights.FullControl, AccessControlType.Allow));
                fs.AddAccessRule(new FileSystemAccessRule(sysSid, FileSystemRights.FullControl, AccessControlType.Allow));
                ok = VerifyRestrictedFileSecurity(fs);
                return ok ? fs : null;
            }
            catch
            {
                ok = false;
                return null;
            }
        }

        public static bool VerifyRestrictedFileSecurity(FileSecurity verifyFs)
        {
            if (verifyFs == null) return false;
            try
            {
                SecurityIdentifier curUserSid = null;
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    curUserSid = id.User;
                }
                if (curUserSid == null) return false;
                SecurityIdentifier adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                SecurityIdentifier sysSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

                if (!verifyFs.AreAccessRulesProtected) return false;
                int allowCount = 0;
                foreach (FileSystemAccessRule vr in verifyFs.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    if (vr.AccessControlType != AccessControlType.Allow) continue;
                    SecurityIdentifier vsid = vr.IdentityReference as SecurityIdentifier;
                    if (vsid == null || (!vsid.Equals(curUserSid) && !vsid.Equals(adminsSid) && !vsid.Equals(sysSid)))
                        return false;
                    allowCount++;
                }
                return allowCount > 0;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryEnsureAndVerifyRestrictedAcl(string logsDir, string filePath)
        {
            if (string.IsNullOrEmpty(logsDir)) return false;
            try
            {
                EnsureRestrictedLogsDirectoryAcl(logsDir);

                SecurityIdentifier curUserSid = null;
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    curUserSid = id.User;
                }
                if (curUserSid == null) return false;
                SecurityIdentifier adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                SecurityIdentifier sysSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

                DirectoryInfo di = new DirectoryInfo(logsDir);
                DirectorySecurity checkDs = di.GetAccessControl();
                if (!checkDs.AreAccessRulesProtected) return false;
                AuthorizationRuleCollection dirRules = checkDs.GetAccessRules(true, true, typeof(SecurityIdentifier));
                int allowedCount = 0;
                foreach (FileSystemAccessRule r in dirRules)
                {
                    if (r.AccessControlType != AccessControlType.Allow) continue;
                    SecurityIdentifier sid = r.IdentityReference as SecurityIdentifier;
                    if (sid == null) return false;
                    if (!sid.Equals(curUserSid) && !sid.Equals(adminsSid) && !sid.Equals(sysSid))
                        return false;
                    allowedCount++;
                }
                if (allowedCount == 0) return false;

                if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                {
                    FileInfo fi = new FileInfo(filePath);
                    FileSecurity fs = fi.GetAccessControl();
                    fs.SetAccessRuleProtection(true, false);
                    AuthorizationRuleCollection existingFileRules = fs.GetAccessRules(true, true, typeof(SecurityIdentifier));
                    foreach (FileSystemAccessRule fr in existingFileRules)
                    {
                        fs.RemoveAccessRuleSpecific(fr);
                    }
                    fs.AddAccessRule(new FileSystemAccessRule(curUserSid, FileSystemRights.FullControl, AccessControlType.Allow));
                    fs.AddAccessRule(new FileSystemAccessRule(adminsSid, FileSystemRights.FullControl, AccessControlType.Allow));
                    fs.AddAccessRule(new FileSystemAccessRule(sysSid, FileSystemRights.FullControl, AccessControlType.Allow));
                    fi.SetAccessControl(fs);

                    if (!VerifyRestrictedFileSecurity(fi.GetAccessControl())) return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool SignalNamedIpcEvent(string eventName, int maxAttempts, int sleepMs, out bool eventConfirmedMissing)
        {
            eventConfirmedMissing = false;
            int missingCount = 0;
            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                try
                {
                    using (EventWaitHandle evt = EventWaitHandle.OpenExisting(
                        eventName,
                        EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize))
                    {
                        evt.Set();
                        return true;
                    }
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    missingCount++;
                    if (attempt + 1 < maxAttempts) Thread.Sleep(sleepMs);
                }
                catch
                {
                    return false;
                }
            }
            eventConfirmedMissing = (missingCount >= maxAttempts);
            return false;
        }

        private static bool SignalExistingInstanceToShutdownAndWait()
        {
            bool missing;
            SignalNamedIpcEvent(GracefulExitEventName, 3, 60, out missing);
            SignalNamedIpcEvent(LegacyGracefulExitEventName, 2, 60, out missing);
            for (int i = 0; i < 80; i++)
            {
                bool owns;
                Mutex m = TryAcquireSingleInstanceMutex(out owns);
                if (owns)
                {
                    if (m != null)
                    {
                        try { m.ReleaseMutex(); } catch { }
                        m.Dispose();
                    }
                    return true;
                }
                if (m != null) m.Dispose();
                Thread.Sleep(100);
            }
            return false;
        }

        private static string GetTrustedSchtasksPath()
        {
            return Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        }

        private static string ResolveActiveAutoStartTaskName()
        {
            if (CheckIsTaskMatchingExe(PrimaryScheduledTaskName, Application.ExecutablePath))
                return PrimaryScheduledTaskName;
            string siblingPulse = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath) ?? "", "PulseGuard.exe");
            if (File.Exists(siblingPulse) && CheckIsTaskMatchingExe(LegacyScheduledTaskName, siblingPulse))
                return LegacyScheduledTaskName;
            return "";
        }

        private static bool TryTriggerScheduledTaskColdStart(bool openWindow)
        {
            try
            {
                string taskName = ResolveActiveAutoStartTaskName();
                if (string.IsNullOrEmpty(taskName)) return false;

                ProcessStartInfo psi = new ProcessStartInfo(GetTrustedSchtasksPath(), "/run /tn \"" + taskName + "\"");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(3000) || p.ExitCode != 0) return false;
                }

                if (openWindow)
                {
                    bool missing;
                    SignalNamedIpcEvent(ShowWindowEventName, 25, 140, out missing);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try { NativeInterop.SetDefaultDllDirectories(NativeInterop.LOAD_LIBRARY_SEARCH_SYSTEM32); } catch { }

            bool verifyMode = false;
            bool selfTestFlag = false;
            bool dumpLiveFlag = false;
            bool triggerAiFlag = false;
            bool shutdownFlag = false;
            bool replaceExistingFlag = false;
            bool openWindowFlag = false;
            bool trayOnlyFlag = false;
            bool standardFlag = false;
            bool elevatedFlag = false;
            bool installAutoStart = false;
            bool uninstallAutoStart = false;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--verify", StringComparison.OrdinalIgnoreCase)) verifyMode = true;
                    if (string.Equals(args[i], "--self-test", StringComparison.OrdinalIgnoreCase)) selfTestFlag = true;
                    if (string.Equals(args[i], "--dump-live", StringComparison.OrdinalIgnoreCase)) dumpLiveFlag = true;
                    if (string.Equals(args[i], "--run-ai", StringComparison.OrdinalIgnoreCase)) triggerAiFlag = true;
                    if (string.Equals(args[i], "--shutdown", StringComparison.OrdinalIgnoreCase)) shutdownFlag = true;
                    if (string.Equals(args[i], "--replace", StringComparison.OrdinalIgnoreCase)) replaceExistingFlag = true;
                    if (string.Equals(args[i], "--open", StringComparison.OrdinalIgnoreCase)) openWindowFlag = true;
                    if (string.Equals(args[i], "--tray", StringComparison.OrdinalIgnoreCase)) trayOnlyFlag = true;
                    if (string.Equals(args[i], "--standard", StringComparison.OrdinalIgnoreCase)) standardFlag = true;
                    if (string.Equals(args[i], "--elevated", StringComparison.OrdinalIgnoreCase)) elevatedFlag = true;
                    if (string.Equals(args[i], "--install-autostart", StringComparison.OrdinalIgnoreCase)) installAutoStart = true;
                    if (string.Equals(args[i], "--uninstall-autostart", StringComparison.OrdinalIgnoreCase)) uninstallAutoStart = true;
                }
            }

            if (selfTestFlag)
            {
                DashboardPayload sample = new DashboardPayload { Latest = new TelemetryPoint() };
                bool ok = RunVerifyAiDumpGuardSelfTest() && RunWindowAndTraySelfTest(sample);
                return ok ? 0 : 1;
            }
            if (shutdownFlag) return SignalExistingInstanceToShutdownAndWait() ? 0 : 1;
            if (dumpLiveFlag)
            {
                bool miss;
                return SignalNamedIpcEvent(ExportLiveDiagEventName, 10, 100, out miss) ? 0 : 1;
            }
            if (triggerAiFlag)
            {
                bool missAi;
                return SignalNamedIpcEvent(TriggerAiDiagEventName, 10, 100, out missAi) ? 0 : 1;
            }
            if (installAutoStart) return SetScheduledAutoStart(true) ? 0 : 1;
            if (uninstallAutoStart) return SetScheduledAutoStart(false) ? 0 : 1;

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            DirectoryInfo parentDir = Directory.GetParent(baseDir.TrimEnd('\\'));
            string folderLeaf = Path.GetFileName(baseDir.TrimEnd('\\')) ?? "";
            string projectRoot = (parentDir != null && folderLeaf.StartsWith("dist", StringComparison.OrdinalIgnoreCase))
                ? parentDir.FullName
                : baseDir;
            string logsDir = Path.Combine(projectRoot, "logs");
            EnsureRestrictedLogsDirectoryAcl(logsDir);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (verifyMode)
            {
                return RunSelfVerificationAndExportPreviews(projectRoot, logsDir);
            }

            if (replaceExistingFlag)
            {
                SignalExistingInstanceToShutdownAndWait();
            }

            bool ownsInstance;
            Mutex instanceMutex = TryAcquireSingleInstanceMutex(out ownsInstance);
            if (!ownsInstance)
            {
                if (instanceMutex != null) { instanceMutex.Dispose(); instanceMutex = null; }
                bool eventMissing;
                SignalNamedIpcEvent(ShowWindowEventName, 15, 120, out eventMissing);
                return 0;
            }

            if (!CheckIsElevated() && !standardFlag && !elevatedFlag && !trayOnlyFlag)
            {
                if (instanceMutex != null)
                {
                    try { instanceMutex.ReleaseMutex(); } catch { }
                    instanceMutex.Dispose();
                    instanceMutex = null;
                }

                bool launchedFromSys32 = string.Equals(
                    Environment.CurrentDirectory.TrimEnd('\\'),
                    Environment.SystemDirectory.TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase);
                bool wantOpenWindow = openWindowFlag || (!trayOnlyFlag && !launchedFromSys32);

                if (TryTriggerScheduledTaskColdStart(wantOpenWindow))
                {
                    return 0;
                }

                if (wantOpenWindow)
                {
                    try
                    {
                        ProcessStartInfo psiRunAs = new ProcessStartInfo(Application.ExecutablePath, "--elevated --open");
                        psiRunAs.UseShellExecute = true;
                        psiRunAs.Verb = "runas";
                        Process.Start(psiRunAs);
                        return 0;
                    }
                    catch { }
                }

                instanceMutex = TryAcquireSingleInstanceMutex(out ownsInstance);
                if (!ownsInstance)
                {
                    if (instanceMutex != null) instanceMutex.Dispose();
                    return 0;
                }
            }

            EventWaitHandle showEvt = CreateNamedIpcServerEvent(ShowWindowEventName);
            EventWaitHandle exitEvt = CreateNamedIpcServerEvent(GracefulExitEventName);
            EventWaitHandle dumpEvt = CreateNamedIpcServerEvent(ExportLiveDiagEventName);
            EventWaitHandle aiEvt = CreateNamedIpcServerEvent(TriggerAiDiagEventName);
            try
            {
                bool launchedFromSystem32 = string.Equals(
                    Environment.CurrentDirectory.TrimEnd('\\'),
                    Environment.SystemDirectory.TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase);
                bool openMainOnStart = openWindowFlag || (!trayOnlyFlag && !launchedFromSystem32);
                using (TrayGuardianContext ctx = new TrayGuardianContext(logsDir, openMainOnStart, showEvt, exitEvt, dumpEvt, aiEvt))
                {
                    Application.Run(ctx);
                }
            }
            finally
            {
                if (showEvt != null) { try { showEvt.Close(); } catch { } }
                if (exitEvt != null) { try { exitEvt.Close(); } catch { } }
                if (dumpEvt != null) { try { dumpEvt.Close(); } catch { } }
                if (aiEvt != null) { try { aiEvt.Close(); } catch { } }
                if (instanceMutex != null)
                {
                    try { instanceMutex.ReleaseMutex(); } catch { }
                    instanceMutex.Dispose();
                }
            }
            return 0;
        }

        public static double QuerySelfTaskMgrPrivateWorkingSetMB()
        {
            try
            {
                int myPid;
                using (Process self = Process.GetCurrentProcess()) { myPid = self.Id; }
                EnumerationOptions opts = new EnumerationOptions();
                opts.Timeout = TimeSpan.FromSeconds(2);
                opts.ReturnImmediately = true;
                opts.Rewindable = false;
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    new ManagementScope(@"root\CIMV2"),
                    new ObjectQuery("SELECT WorkingSetPrivate FROM Win32_PerfFormattedData_PerfProc_Process WHERE IDProcess = " + myPid),
                    opts))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject m in col)
                    {
                        using (m)
                        {
                            if (m["WorkingSetPrivate"] != null)
                            {
                                return Math.Round(Convert.ToDouble(m["WorkingSetPrivate"]) / 1048576.0, 2);
                            }
                        }
                    }
                }
            }
            catch { }
            return -1.0;
        }

        public static double MeasureWorkingSetMB(out double privateCommitMB)
        {
            privateCommitMB = 0.0;
            try
            {
                NativeInterop.PROCESS_MEMORY_COUNTERS_EX pmc;
                uint cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeInterop.PROCESS_MEMORY_COUNTERS_EX));
                if (NativeInterop.K32GetProcessMemoryInfo(NativeInterop.GetCurrentProcess(), out pmc, cb))
                {
                    privateCommitMB = Math.Round(pmc.PrivateUsage.ToUInt64() / 1048576.0, 2);
                    return Math.Round(pmc.WorkingSetSize.ToUInt64() / 1048576.0, 2);
                }
            }
            catch { }
            using (Process self = Process.GetCurrentProcess())
            {
                self.Refresh();
                privateCommitMB = Math.Round(self.PrivateMemorySize64 / 1048576.0, 2);
                return Math.Round(self.WorkingSet64 / 1048576.0, 2);
            }
        }

        private static int RunSelfVerificationAndExportPreviews(string projectRoot, string logsDir)
        {
            try
            {
                EnsureRestrictedLogsDirectoryAcl(logsDir);
                EnsureRamMetadataDiscovered();
                AppConfig cfg = LoadConfigReadOnly(Path.Combine(logsDir, "config.json"));

                using (FastTelemetryCollector fast = new FastTelemetryCollector())
                {
                    bool elevated = CheckIsElevated();
                    AmdSmuCollector smu = new AmdSmuCollector();
                    AmdSmuInfo smuInfo = smu.RefreshBlocking(elevated);

                    RootCauseEngine engine = new RootCauseEngine(logsDir);
                    List<CoreTelemetry> cores = null;
                    List<NicTelemetry> nics = null;
                    Dictionary<string, double> rLat = null, wLat = null;
                    TelemetryPoint pt = null;

                    for (int s = 0; s < 6; s++)
                    {
                        Thread.Sleep(240);
                        pt = fast.Sample(cfg, out cores, out nics, out rLat, out wLat);
                        if (!elevated)
                        {
                            TryEnrichVerifyPointFromRecentLiveDump(logsDir, pt, ref smuInfo);
                        }
                        if (smuInfo.Available)
                        {
                            if (smuInfo.HasTemp && pt.CpuTempC <= 0) { pt.CpuTempC = smuInfo.CpuTempC; pt.CpuTempSource = "AMD SMU PMTable"; }
                            if (smuInfo.HasCoreVolt && pt.CpuCoreVoltV <= 0) { pt.CpuCoreVoltV = smuInfo.CpuCoreVoltV; pt.CpuCoreVoltSource = "AMD SMU SVI3"; }
                            if (smuInfo.HasSocVolt && pt.CpuSocVoltV <= 0) { pt.CpuSocVoltV = smuInfo.CpuSocVoltV; pt.CpuSocVoltSource = "AMD SMU SVI3"; }
                        }
                        if (pt.CpuTempC > 0 || pt.CpuCoreVoltV > 0 || pt.CpuSocVoltV > 0)
                        {
                            fast.RecordCpuSmuExtremes(pt.CpuTempC, pt.CpuCoreVoltV, pt.CpuSocVoltV);
                        }
                        engine.PushTelemetryAndAnalyze(pt, cores, null, nics);
                    }

                    SlowHealthCollector slow = new SlowHealthCollector(logsDir);
                    List<DiskHealthInfo> disks = slow.SampleDisks(rLat, wLat, false, cfg.DiskPullIntervalDays);
                    engine.CheckDisksSlowHealth(disks, cfg.DiskDailyWriteWarnGiB);

                    HardwareProfileCollector hwProfile = new HardwareProfileCollector(logsDir);
                    hwProfile.RefreshAutoDetection(pt);

                    MsiCenterHub msi = new MsiCenterHub(logsDir);
                    MsiHubStatus msiStatus = msi.GetStatus(cfg);

                    // If running --verify in non-elevated standard mode while elevated telemetry cache exists in logs,
                    // passively merge real-machine Ring-0 sensor fields (SMN CPU temp / Super I/O fans / BAR0 hotspot)
                    // so UI layout verification reflects full real-machine readings without invoking UAC or schtasks!
                    if (!elevated)
                    {
                        TryEnrichVerifyPointFromRecentLiveDump(logsDir, pt, ref smuInfo);
                    }

                    double pcBaseline;
                    double wsBaseline = MeasureWorkingSetMB(out pcBaseline);
                    pt.SelfMemoryMB = wsBaseline;
                    pt.SelfPrivateCommitMB = pcBaseline;

                    DashboardPayload payload = new DashboardPayload();
                    payload.HostName = Environment.MachineName;
                    payload.CpuName = GetCpuDisplayName();
                    payload.MotherboardName = fast.GetMotherboardProduct();
                    payload.RamTypeName = GetRamTypeName();
                    payload.RamChannelSummary = GetRamChannelSummary();
                    payload.IsElevated = elevated || pt.HasSuperIo || pt.CpuTempC > 0;
                    payload.IsAutoStartTaskInstalled = CheckIsAutoStartMatchingCurrentExe();
                    payload.IsPawnIoInstalled = PawnIoNvidiaHotSpot.IsPawnIoDriverInstalled();
                    payload.RamSpeedMTs = GetRamSpeedMTs();
                    payload.UptimeText = FormatUptime();
                    payload.HotkeyStatusText = "游戏内热键 Ctrl+Shift+O 已就绪";
                    payload.Latest = pt;
                    payload.AmdSmu = smuInfo;
                    payload.LatencyBench = MemoryLatencyBench.ExecuteLadder();
                    payload.Extremes = fast.GetExtremesSnapshot();
                    payload.Cores = cores;
                    payload.Disks = disks;
                    payload.Nics = nics;
                    payload.Incidents = engine.GetIncidentsSnapshot();
                    payload.MsiHub = msiStatus;
                    payload.HardwareProfile = hwProfile.GetSnapshot(pt);
                    payload.Config = cfg;

                    HardwareAssessmentEngine assess = new HardwareAssessmentEngine(logsDir);
                    payload.CheckupReport = assess.RunLocalCheckup(payload);
                    payload.AiState = assess.GetAiStateSnapshot();
                    TryEnrichVerifyAiStateFromRecentLiveDump(logsDir, payload);

                    string codexDir = Path.Combine(projectRoot, "Codex");
                    Dictionary<string, object> uiVerifyMetrics = null;
                    double wsWindowOpen = 0.0, privWindowOpen = 0.0;
                    using (Icon appIcon = TrayGuardianContext.LoadEmbeddedOrFallbackIcon(false))
                    using (MainForm previewMf = new MainForm(delegate { return payload; }, delegate { return ""; }, null, appIcon))
                    {
                        uiVerifyMetrics = previewMf.ExportPreviewBitmaps(codexDir, payload);
                        wsWindowOpen = MeasureWorkingSetMB(out privWindowOpen);
                    }

                    // 30-tick live OverlayHudForm GDI / DIB / staging-bitmap stability soak across all 4 layouts & 28 metrics
                    uint gdiBeforeHud = 0, gdiWarmHud = 0, gdiAfter30Hud = 0, gdiAfterDisposeHud = 0;
                    uint usrBeforeHud = 0, usrAfterDisposeHud = 0;
                    using (Process selfProc = Process.GetCurrentProcess())
                    {
                        gdiBeforeHud = NativeInterop.GetGuiResources(selfProc.Handle, 0);
                        usrBeforeHud = NativeInterop.GetGuiResources(selfProc.Handle, 1);

                        AppConfig soakCfg = AppConfig.CreateDefault();
                        soakCfg.HudEnabled = true;
                        soakCfg.HudLockedClickThrough = true;
                        soakCfg.HudFontSizePx = 28;
                        soakCfg.HudBgAlphaPct = 35;
                        soakCfg.HudMasterOpacityPct = 85;
                        List<string> all28 = new List<string>(OverlayHudForm.AllMetrics.Length);
                        for (int mi = 0; mi < OverlayHudForm.AllMetrics.Length; mi++) all28.Add(OverlayHudForm.AllMetrics[mi].Key);
                        soakCfg.HudItems = all28;

                        string[] soakLayouts = new string[] { "Horizontal", "Grouped", "CompactGrid", "Vertical" };
                        soakCfg.HudLayout = "Horizontal";
                        using (OverlayHudForm soakHud = new OverlayHudForm(Screen.PrimaryScreen, null))
                        {
                            soakHud.UpdateHud(soakCfg, payload);
                            gdiWarmHud = NativeInterop.GetGuiResources(selfProc.Handle, 0);
                            double origGpuTemp = payload.Latest.GpuTempC;
                            for (int tick = 0; tick < 30; tick++)
                            {
                                soakCfg.HudLayout = soakLayouts[tick % soakLayouts.Length];
                                payload.Latest.GpuTempC = origGpuTemp + (tick % 5) * 1.0;
                                soakHud.UpdateHud(soakCfg, payload);
                            }
                            payload.Latest.GpuTempC = origGpuTemp;
                            // Settle onto the exact warmup layout so DIB size matches warmup
                            soakCfg.HudLayout = "Horizontal";
                            soakHud.UpdateHud(soakCfg, payload);
                            gdiAfter30Hud = NativeInterop.GetGuiResources(selfProc.Handle, 0);
                        }
                        OverlayHudForm.ReleasePreviewCache();
                        gdiAfterDisposeHud = NativeInterop.GetGuiResources(selfProc.Handle, 0);
                        usrAfterDisposeHud = NativeInterop.GetGuiResources(selfProc.Handle, 1);
                    }

                    try { BufferedGraphicsManager.Current.Invalidate(); } catch { }
                    double privAfterClose;
                    double wsAfterClose = MeasureWorkingSetMB(out privAfterClose);
                    double taskMgrWsPrivateMB = QuerySelfTaskMgrPrivateWorkingSetMB();

                    bool sysWebLoaded = false;
                    bool sysSvcLoaded = false;
                    List<string> loadedManagedAssemblies = new List<string>();
                    Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                    for (int ai = 0; ai < asms.Length; ai++)
                    {
                        string an = asms[ai].GetName().Name ?? "";
                        loadedManagedAssemblies.Add(an);
                        if (an.StartsWith("System.Web", StringComparison.OrdinalIgnoreCase)) sysWebLoaded = true;
                        if (an.StartsWith("System.ServiceProcess", StringComparison.OrdinalIgnoreCase)) sysSvcLoaded = true;
                    }

                    if (uiVerifyMetrics != null)
                    {
                        uiVerifyMetrics["HudSoak30Ticks_GdiBefore"] = gdiBeforeHud;
                        uiVerifyMetrics["HudSoak30Ticks_GdiAfterWarmup"] = gdiWarmHud;
                        uiVerifyMetrics["HudSoak30Ticks_GdiAfter30Ticks"] = gdiAfter30Hud;
                        uiVerifyMetrics["HudSoak30Ticks_GdiAfterDispose"] = gdiAfterDisposeHud;
                        uiVerifyMetrics["HudSoak30Ticks_UserBefore"] = usrBeforeHud;
                        uiVerifyMetrics["HudSoak30Ticks_UserAfterDispose"] = usrAfterDisposeHud;
                        uiVerifyMetrics["BaselineBeforeBenchAndUi_WS_MB"] = wsBaseline;
                        uiVerifyMetrics["BaselineBeforeBenchAndUi_Priv_MB"] = pcBaseline;
                        uiVerifyMetrics["AfterBenchAndUiOpen_WS_MB"] = wsWindowOpen;
                        uiVerifyMetrics["AfterBenchAndUiOpen_Priv_MB"] = privWindowOpen;
                        uiVerifyMetrics["AfterUiDisposed_WS_MB"] = wsAfterClose;
                        uiVerifyMetrics["AfterUiDisposed_Priv_MB"] = privAfterClose;
                        uiVerifyMetrics["AfterVerifyTaskMgrWorkingSetPrivate_MB"] = taskMgrWsPrivateMB;
                        uiVerifyMetrics["SystemWebLoaded"] = sysWebLoaded;
                        uiVerifyMetrics["SystemServiceProcessLoaded"] = sysSvcLoaded;
                        uiVerifyMetrics["LoadedManagedAssemblies"] = loadedManagedAssemblies;
                    }

                    Dictionary<string, object> verifyDoc = new Dictionary<string, object>();
                    verifyDoc["CpuName"] = payload.CpuName;
                    verifyDoc["MotherboardName"] = payload.MotherboardName;
                    verifyDoc["RamTypeName"] = payload.RamTypeName;
                    verifyDoc["RamSpeedMTs"] = payload.RamSpeedMTs;
                    verifyDoc["Latest"] = payload.Latest;
                    verifyDoc["Disks"] = payload.Disks;
                    verifyDoc["HardwareProfile"] = payload.HardwareProfile;
                    verifyDoc["CheckupReport"] = payload.CheckupReport;
                    verifyDoc["UiLiveVerification"] = uiVerifyMetrics;
                    verifyDoc["LiteJsonVerification"] = LiteJson.RunSelfTest();
                    verifyDoc["SecurityAndCancelVerification"] = assess.RunSecurityAndCancellationSelfTest(logsDir);
                    ((Dictionary<string, object>)verifyDoc["SecurityAndCancelVerification"])["StaleOrMismatchedAiDumpRejected"] = RunVerifyAiDumpGuardSelfTest();
                    ((Dictionary<string, object>)verifyDoc["SecurityAndCancelVerification"])["WindowPlacementAndTrayCapSelfTest"] = RunWindowAndTraySelfTest(payload);
                    File.WriteAllText(Path.Combine(logsDir, "verify_native_gui.json"), LiteJson.Serialize(verifyDoc), Encoding.UTF8);
                    string staleErr = Path.Combine(logsDir, "verify_error.txt");
                    if (File.Exists(staleErr)) { try { File.Delete(staleErr); } catch { } }
                }
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(logsDir, "verify_error.txt"), ex.ToString(), Encoding.UTF8);
                return 1;
            }
        }

        private static void TryEnrichVerifyPointFromRecentLiveDump(string logsDir, TelemetryPoint pt, ref AmdSmuInfo smu)
        {
            try
            {
                string dumpPath = Path.Combine(logsDir, "live_state_verify.json");
                if (!File.Exists(dumpPath) || pt == null) return;
                Dictionary<string, object> root = LiteJson.DeserializeObject(File.ReadAllText(dumpPath, Encoding.UTF8)) as Dictionary<string, object>;
                if (root == null || !root.ContainsKey("Payload")) return;
                string payloadJson = LiteJson.Serialize(root["Payload"]);
                DashboardPayload cached = LiteJson.Deserialize<DashboardPayload>(payloadJson);
                if (cached == null || cached.Latest == null) return;
                TelemetryPoint src = cached.Latest;
                if (pt.CpuTempC <= 0 && src.CpuTempC > 0)
                {
                    pt.CpuTempC = src.CpuTempC;
                    pt.CpuTempSource = src.CpuTempSource;
                    pt.HasCpuCcdTemp = src.HasCpuCcdTemp;
                    pt.CpuCcd1TempC = src.CpuCcd1TempC;
                    pt.CpuCcd2TempC = src.CpuCcd2TempC;
                    pt.CpuCcdMaxTempC = src.CpuCcdMaxTempC;
                }
                if (pt.CpuCoreVoltV <= 0 && src.CpuCoreVoltV > 0)
                {
                    pt.CpuCoreVoltV = src.CpuCoreVoltV;
                    pt.CpuCoreVoltSource = src.CpuCoreVoltSource;
                    pt.CpuSocVoltV = src.CpuSocVoltV;
                    pt.CpuSocVoltSource = src.CpuSocVoltSource;
                }
                if (!pt.HasSuperIo && src.HasSuperIo)
                {
                    pt.HasSuperIo = true;
                    pt.SuperIoChipName = src.SuperIoChipName;
                    pt.HasAioPump = src.HasAioPump;
                    pt.AioPumpRpm = src.AioPumpRpm;
                    pt.AioPumpDutyPct = src.AioPumpDutyPct;
                    pt.HasCpuFan = src.HasCpuFan;
                    pt.CpuFanRpm = src.CpuFanRpm;
                    pt.CpuFanDutyPct = src.CpuFanDutyPct;
                    pt.ActiveSysFanCount = src.ActiveSysFanCount;
                    pt.SysFanMaxRpm = src.SysFanMaxRpm;
                    pt.SysFan1Rpm = src.SysFan1Rpm;
                    pt.HasMoboSysTemp = src.HasMoboSysTemp;
                    pt.MoboSysTempC = src.MoboSysTempC;
                    pt.HasMoboMosTemp = src.HasMoboMosTemp;
                    pt.MoboMosTempC = src.MoboMosTempC;
                    pt.HasMoboPchTemp = src.HasMoboPchTemp;
                    pt.MoboPchTempC = src.MoboPchTempC;
                    pt.HasCpuSocketTemp = src.HasCpuSocketTemp;
                    pt.CpuSocketTempC = src.CpuSocketTempC;
                    pt.HasMobo12V = src.HasMobo12V;
                    pt.Mobo12V = src.Mobo12V;
                    pt.HasMobo5V = src.HasMobo5V;
                    pt.Mobo5V = src.Mobo5V;
                    pt.HasMobo3V3 = src.HasMobo3V3;
                    pt.Mobo3V3 = src.Mobo3V3;
                    pt.HasDramVdd = src.HasDramVdd;
                    pt.DramVddV = src.DramVddV;
                }
                if (pt.GpuHotSpotState != HotSpotMeasurementState.Measured && src.GpuHotSpotState == HotSpotMeasurementState.Measured && src.GpuHotSpotTempC > 0)
                {
                    pt.GpuHotSpotTempC = src.GpuHotSpotTempC;
                    pt.GpuHotSpotDeltaC = Math.Max(0.0, src.GpuHotSpotTempC - pt.GpuTempC);
                    pt.GpuHotSpotState = HotSpotMeasurementState.Measured;
                    pt.GpuHotSpotSource = src.GpuHotSpotSource;
                }
                if ((smu == null || smu.UclkMHz <= 0) && cached.AmdSmu != null && cached.AmdSmu.UclkMHz > 0)
                {
                    smu = cached.AmdSmu;
                }
            }
            catch { }
        }

        internal static bool CanAcceptCachedVerifyAiState(DashboardPayload current, DashboardPayload cached, DateTime fileWriteUtc, DateTime nowUtc)
        {
            if (current == null || cached == null || cached.AiState == null) return false;
            if (string.IsNullOrEmpty(cached.AiState.ReportText)) return false;

            // 1. Dump file itself must be fresh (<= 15 minutes)
            double fileAgeMin = (nowUtc - fileWriteUtc).TotalMinutes;
            if (fileAgeMin < -2.0 || fileAgeMin > 15.0) return false;

            // 2. AI report completion timestamp must also be fresh (<= 15 minutes)
            if (string.IsNullOrEmpty(cached.AiState.LastCompletedUtcIso)) return false;
            DateTime completedUtc;
            if (!DateTime.TryParse(
                cached.AiState.LastCompletedUtcIso,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind,
                out completedUtc))
            {
                return false;
            }
            completedUtc = completedUtc.ToUniversalTime();
            double reportAgeMin = (nowUtc - completedUtc).TotalMinutes;
            if (reportAgeMin < -2.0 || reportAgeMin > 15.0) return false;

            // 3. Hardware identity must strictly be non-empty on both sides AND match across CPU + Motherboard + GPU
            string curCpu = (current.CpuName ?? "").Trim();
            string cachedCpu = (cached.CpuName ?? "").Trim();
            if (string.IsNullOrEmpty(curCpu) || string.IsNullOrEmpty(cachedCpu) || !string.Equals(curCpu, cachedCpu, StringComparison.OrdinalIgnoreCase))
                return false;

            string curMobo = (current.MotherboardName ?? "").Trim();
            string cachedMobo = (cached.MotherboardName ?? "").Trim();
            if (string.IsNullOrEmpty(curMobo) || string.IsNullOrEmpty(cachedMobo) || !string.Equals(curMobo, cachedMobo, StringComparison.OrdinalIgnoreCase))
                return false;

            string curGpu = (current.Latest != null && !string.IsNullOrEmpty(current.Latest.GpuName)) ? current.Latest.GpuName.Trim() : "";
            string cachedGpu = (cached.Latest != null && !string.IsNullOrEmpty(cached.Latest.GpuName)) ? cached.Latest.GpuName.Trim() : "";
            if (string.IsNullOrEmpty(curGpu) || string.IsNullOrEmpty(cachedGpu) || !string.Equals(curGpu, cachedGpu, StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }

        private static bool RunVerifyAiDumpGuardSelfTest()
        {
            DateTime now = new DateTime(2026, 11, 28, 5, 20, 0, DateTimeKind.Utc);
            DashboardPayload cur = new DashboardPayload
            {
                CpuName = "AMD Ryzen 9 9950X",
                MotherboardName = "MAG X870E TOMAHAWK WIFI",
                Latest = new TelemetryPoint { GpuName = "NVIDIA GeForce RTX 5070 Ti" }
            };
            DashboardPayload validCached = new DashboardPayload
            {
                CpuName = "AMD Ryzen 9 9950X",
                MotherboardName = "MAG X870E TOMAHAWK WIFI",
                Latest = new TelemetryPoint { GpuName = "NVIDIA GeForce RTX 5070 Ti" },
                AiState = new AiAnalysisState { ReportText = "【总体结论】正常", LastCompletedUtcIso = now.AddMinutes(-3).ToString("o") }
            };
            DashboardPayload staleReport = new DashboardPayload
            {
                CpuName = "AMD Ryzen 9 9950X",
                MotherboardName = "MAG X870E TOMAHAWK WIFI",
                Latest = new TelemetryPoint { GpuName = "NVIDIA GeForce RTX 5070 Ti" },
                AiState = new AiAnalysisState { ReportText = "【总体结论】过期", LastCompletedUtcIso = now.AddMinutes(-45).ToString("o") }
            };
            DashboardPayload mismatchedCpu = new DashboardPayload
            {
                CpuName = "Intel Core i9-14900K",
                MotherboardName = "MAG X870E TOMAHAWK WIFI",
                Latest = new TelemetryPoint { GpuName = "NVIDIA GeForce RTX 5070 Ti" },
                AiState = new AiAnalysisState { ReportText = "【总体结论】异机CPU", LastCompletedUtcIso = now.AddMinutes(-2).ToString("o") }
            };
            DashboardPayload mismatchedMobo = new DashboardPayload
            {
                CpuName = "AMD Ryzen 9 9950X",
                MotherboardName = "ROG CROSSHAIR X870E HERO",
                Latest = new TelemetryPoint { GpuName = "NVIDIA GeForce RTX 5070 Ti" },
                AiState = new AiAnalysisState { ReportText = "【总体结论】异机主板", LastCompletedUtcIso = now.AddMinutes(-2).ToString("o") }
            };
            DashboardPayload mismatchedGpu = new DashboardPayload
            {
                CpuName = "AMD Ryzen 9 9950X",
                MotherboardName = "MAG X870E TOMAHAWK WIFI",
                Latest = new TelemetryPoint { GpuName = "NVIDIA GeForce RTX 4080" },
                AiState = new AiAnalysisState { ReportText = "【总体结论】异机显卡", LastCompletedUtcIso = now.AddMinutes(-2).ToString("o") }
            };
            DashboardPayload missingCachedGpu = new DashboardPayload
            {
                CpuName = "AMD Ryzen 9 9950X",
                MotherboardName = "MAG X870E TOMAHAWK WIFI",
                Latest = new TelemetryPoint { GpuName = "" },
                AiState = new AiAnalysisState { ReportText = "【总体结论】缺失显卡名", LastCompletedUtcIso = now.AddMinutes(-2).ToString("o") }
            };
            DashboardPayload missingCurGpu = new DashboardPayload
            {
                CpuName = "AMD Ryzen 9 9950X",
                MotherboardName = "MAG X870E TOMAHAWK WIFI",
                Latest = new TelemetryPoint { GpuName = "" }
            };

            return CanAcceptCachedVerifyAiState(cur, validCached, now.AddMinutes(-1), now)
                && !CanAcceptCachedVerifyAiState(cur, staleReport, now.AddMinutes(-1), now)
                && !CanAcceptCachedVerifyAiState(cur, validCached, now.AddMinutes(-30), now)
                && !CanAcceptCachedVerifyAiState(cur, mismatchedCpu, now.AddMinutes(-1), now)
                && !CanAcceptCachedVerifyAiState(cur, mismatchedMobo, now.AddMinutes(-1), now)
                && !CanAcceptCachedVerifyAiState(cur, mismatchedGpu, now.AddMinutes(-1), now)
                && !CanAcceptCachedVerifyAiState(cur, missingCachedGpu, now.AddMinutes(-1), now)
                && !CanAcceptCachedVerifyAiState(missingCurGpu, validCached, now.AddMinutes(-1), now);
        }

        private static bool RunWindowAndTraySelfTest(DashboardPayload samplePayload)
        {
            Rectangle[] screens = new Rectangle[] { new Rectangle(0, 0, 2560, 1392) };
            AppConfig freshCfg = AppConfig.CreateDefault();
            Point centered = MainForm.ComputeWindowPlacementLocation(freshCfg, 1710, 1110, screens, screens[0]);
            if (centered.X != 425 || centered.Y != 141) return false;

            AppConfig savedCfg = AppConfig.CreateDefault();
            savedCfg.RememberWindowPosition = true;
            savedCfg.HasSavedWindowPos = true;
            savedCfg.SavedWindowX = 280;
            savedCfg.SavedWindowY = 96;
            Point restored = MainForm.ComputeWindowPlacementLocation(savedCfg, 1710, 1110, screens, screens[0]);
            if (restored.X != 280 || restored.Y != 96) return false;

            AppConfig offscreenCfg = AppConfig.CreateDefault();
            offscreenCfg.RememberWindowPosition = true;
            offscreenCfg.HasSavedWindowPos = true;
            offscreenCfg.SavedWindowX = -32000;
            offscreenCfg.SavedWindowY = -32000;
            Point rejectedOff = MainForm.ComputeWindowPlacementLocation(offscreenCfg, 1710, 1110, screens, screens[0]);
            if (rejectedOff.X != 425 || rejectedOff.Y != 141) return false;

            // Verify TrayTooltipCatalog strictly caps at 4 items and stays <= 63 UTF-16 chars
            List<string> fiveAttempt = new List<string> { "cpu_temp", "cpu_power", "gpu_hotspot", "aio_pump", "ram_used", "net_speed" };
            List<string> norm = TrayTooltipCatalog.NormalizeItems(fiveAttempt, true);
            if (norm.Count != 4) return false;
            string blockMsg;
            if (TrayTooltipCatalog.TryToggleSelectionWithCap(norm, "ram_used", out blockMsg) || string.IsNullOrEmpty(blockMsg))
                return false;

            // Even if an unnormalized 6-item list is passed directly to TryToggleSelectionWithCap for removal, postcondition must be <= 4!
            List<string> unnormalizedSix = new List<string> { "cpu_temp", "cpu_power", "gpu_hotspot", "aio_pump", "ram_used", "net_speed" };
            if (!TrayTooltipCatalog.TryToggleSelectionWithCap(unnormalizedSix, "cpu_temp", out blockMsg) || unnormalizedSix.Count > TrayTooltipCatalog.MaxItems)
                return false;

            AppConfig worstCfg = AppConfig.CreateDefault();
            worstCfg.TrayTooltipCustomized = true;
            worstCfg.TrayTooltipItems = new List<string> { "cpu_temp", "gpu_hotspot", "ram_used", "net_speed" };
            string tip = TrayTooltipCatalog.BuildTooltip(worstCfg, samplePayload);
            if (string.IsNullOrEmpty(tip) || tip.Length > TrayTooltipCatalog.NotifyIconMaxChars) return false;

            // Verify live disk overheat freshness guard: skipped (0UL) and stale (>25s) hot temps must NOT trigger, fresh must trigger!
            ulong nowMono = NativeInterop.GetTickCount64();
            RootCauseEngine testEng = new RootCauseEngine(Path.Combine(Path.GetTempPath(), "rk_selftest"));
            TelemetryPoint dummyPt = new TelemetryPoint { Timestamp = "12:00:00", MonotonicMs = nowMono };
            DiskHealthInfo skippedHot = new DiskHealthInfo
            {
                DiskNumber = 9, UniqueId = "TEST_NVME_SKIP", DiskKind = "NVMe", Model = "TestNVMe",
                HasTemperature = true, TemperatureC = 82, LastLiveTempMonoMs = 0UL, TempLiveStateText = "快照缓存保持"
            };
            DiskHealthInfo staleHot = new DiskHealthInfo
            {
                DiskNumber = 9, UniqueId = "TEST_NVME_STALE", DiskKind = "NVMe", Model = "TestNVMe",
                HasTemperature = true, TemperatureC = 82, LastLiveTempMonoMs = nowMono > 40000UL ? (nowMono - 40000UL) : 0UL, TempLiveStateText = "实时监测"
            };
            testEng.PushTelemetryAndAnalyze(dummyPt, null, new List<DiskHealthInfo> { skippedHot, staleHot }, null);
            if (testEng.HasActiveWarningOrCritical(60000L)) return false;

            DiskHealthInfo freshHot = new DiskHealthInfo
            {
                DiskNumber = 9, UniqueId = "TEST_NVME_FRESH", DiskKind = "NVMe", Model = "TestNVMe",
                HasTemperature = true, TemperatureC = 82, LastLiveTempMonoMs = nowMono, TempLiveStateText = "实时监测"
            };
            testEng.PushTelemetryAndAnalyze(dummyPt, null, new List<DiskHealthInfo> { freshHot }, null);
            if (!testEng.HasActiveWarningOrCritical(60000L)) return false;

            return true;
        }

        private static void TryEnrichVerifyAiStateFromRecentLiveDump(string logsDir, DashboardPayload payload)
        {
            try
            {
                if (payload == null) return;
                string dumpPath = Path.Combine(logsDir, "live_state_verify.json");
                if (!File.Exists(dumpPath)) return;
                DateTime fileWriteUtc = File.GetLastWriteTimeUtc(dumpPath);
                Dictionary<string, object> root = LiteJson.DeserializeObject(File.ReadAllText(dumpPath, Encoding.UTF8)) as Dictionary<string, object>;
                if (root == null || !root.ContainsKey("Payload")) return;
                DashboardPayload cached = LiteJson.Deserialize<DashboardPayload>(LiteJson.Serialize(root["Payload"]));
                if (CanAcceptCachedVerifyAiState(payload, cached, fileWriteUtc, DateTime.UtcNow))
                {
                    payload.AiState = cached.AiState;
                }
            }
            catch { }
        }

        public static bool CheckIsElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal pr = new WindowsPrincipal(id);
                    return pr.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        public static bool CheckIsAutoStartMatchingCurrentExe()
        {
            return !string.IsNullOrEmpty(ResolveActiveAutoStartTaskName());
        }

        private static bool CheckIsTaskMatchingExe(string taskName, string expectedExe)
        {
            try
            {
                string curExe = Path.GetFullPath(expectedExe);
                string schExe = GetTrustedSchtasksPath();
                if (!File.Exists(schExe)) return false;

                ProcessStartInfo psi = new ProcessStartInfo(schExe, "/query /tn \"" + taskName + "\" /xml");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string xml = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(2500) || p.ExitCode != 0 || string.IsNullOrEmpty(xml)) return false;

                    XmlReaderSettings xrs = new XmlReaderSettings();
                    xrs.DtdProcessing = DtdProcessing.Prohibit;
                    xrs.XmlResolver = null;
                    XmlDocument doc = new XmlDocument();
                    doc.XmlResolver = null;
                    using (StringReader sr = new StringReader(xml))
                    using (XmlReader xr = XmlReader.Create(sr, xrs))
                    {
                        doc.Load(xr);
                    }

                    XmlNodeList execNodes = doc.GetElementsByTagName("Exec");
                    if (execNodes == null || execNodes.Count != 1) return false;

                    string cmdVal = "";
                    string argVal = "";
                    foreach (XmlNode child in execNodes[0].ChildNodes)
                    {
                        if (string.Equals(child.LocalName, "Command", StringComparison.OrdinalIgnoreCase))
                            cmdVal = (child.InnerText ?? "").Trim().Trim('"');
                        else if (string.Equals(child.LocalName, "Arguments", StringComparison.OrdinalIgnoreCase))
                            argVal = (child.InnerText ?? "").Trim();
                    }

                    if (!string.Equals(cmdVal, curExe, StringComparison.OrdinalIgnoreCase)) return false;
                    if (!string.Equals(argVal, "--tray", StringComparison.Ordinal)) return false;

                    XmlNodeList rlNodes = doc.GetElementsByTagName("RunLevel");
                    if (rlNodes == null || rlNodes.Count == 0) return false;
                    if (!string.Equals((rlNodes[0].InnerText ?? "").Trim(), "HighestAvailable", StringComparison.OrdinalIgnoreCase))
                        return false;

                    return true;
                }
            }
            catch { return false; }
        }

        public static bool SetScheduledAutoStart(bool enable)
        {
            try
            {
                string exePath = Path.GetFullPath(Application.ExecutablePath);
                string schExe = GetTrustedSchtasksPath();
                if (!File.Exists(schExe)) return false;

                if (enable)
                {
                    DriveInfo di = new DriveInfo(Path.GetPathRoot(exePath));
                    if (di.DriveType != DriveType.Fixed) return false;
                    FileInfo exeFi = new FileInfo(exePath);
                    if ((exeFi.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                    if (exeFi.Directory != null && (exeFi.Directory.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                    string tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
                    if (exePath.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase)) return false;

                    if (!CheckIsElevated())
                    {
                        ProcessStartInfo psiRunAs = new ProcessStartInfo(exePath, "--install-autostart");
                        psiRunAs.UseShellExecute = true;
                        psiRunAs.Verb = "runas";
                        using (Process p = Process.Start(psiRunAs))
                        {
                            p.WaitForExit(10000);
                            return p.ExitCode == 0 && CheckIsTaskMatchingExe(PrimaryScheduledTaskName, exePath);
                        }
                    }

                    string xmlSafeExe = System.Security.SecurityElement.Escape(exePath);
                    string taskXml =
                        "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                        "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                        "  <Triggers>\r\n" +
                        "    <LogonTrigger>\r\n" +
                        "      <Enabled>true</Enabled>\r\n" +
                        "      <Delay>PT10S</Delay>\r\n" +
                        "    </LogonTrigger>\r\n" +
                        "  </Triggers>\r\n" +
                        "  <Principals>\r\n" +
                        "    <Principal id=\"Author\">\r\n" +
                        "      <LogonType>InteractiveToken</LogonType>\r\n" +
                        "      <RunLevel>HighestAvailable</RunLevel>\r\n" +
                        "    </Principal>\r\n" +
                        "  </Principals>\r\n" +
                        "  <Settings>\r\n" +
                        "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                        "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                        "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                        "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
                        "    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
                        "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                        "    <Enabled>true</Enabled>\r\n" +
                        "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
                        "  </Settings>\r\n" +
                        "  <Actions Context=\"Author\">\r\n" +
                        "    <Exec>\r\n" +
                        "      <Command>" + xmlSafeExe + "</Command>\r\n" +
                        "      <Arguments>--tray</Arguments>\r\n" +
                        "    </Exec>\r\n" +
                        "  </Actions>\r\n" +
                        "</Task>\r\n";

                    string localAppDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RigKeeper");
                    if (!Directory.Exists(localAppDir)) Directory.CreateDirectory(localAppDir);
                    string tempXml = Path.Combine(localAppDir, "task_" + Guid.NewGuid().ToString("N") + ".xml");
                    try
                    {
                        File.WriteAllText(tempXml, taskXml, Encoding.Unicode);
                        string xmlArgs = string.Format("/create /tn \"{0}\" /xml \"{1}\" /f", PrimaryScheduledTaskName, tempXml);
                        ProcessStartInfo psiXml = new ProcessStartInfo(schExe, xmlArgs);
                        psiXml.CreateNoWindow = true;
                        psiXml.UseShellExecute = false;
                        using (Process px = Process.Start(psiXml))
                        {
                            px.WaitForExit(5000);
                            if (px.ExitCode == 0 && CheckIsTaskMatchingExe(PrimaryScheduledTaskName, exePath))
                            {
                                TryDeleteScheduledTaskQuiet(schExe, LegacyScheduledTaskName);
                                return true;
                            }
                        }
                    }
                    finally
                    {
                        try { if (File.Exists(tempXml)) File.Delete(tempXml); } catch { }
                    }
                    return false;
                }
                else
                {
                    if (!CheckIsElevated())
                    {
                        ProcessStartInfo psiRunAs = new ProcessStartInfo(exePath, "--uninstall-autostart");
                        psiRunAs.UseShellExecute = true;
                        psiRunAs.Verb = "runas";
                        using (Process p = Process.Start(psiRunAs))
                        {
                            p.WaitForExit(10000);
                            return p.ExitCode == 0;
                        }
                    }
                    TryDeleteScheduledTaskQuiet(schExe, LegacyScheduledTaskName);
                    ProcessStartInfo psi = new ProcessStartInfo(schExe, string.Format("/delete /tn \"{0}\" /f", PrimaryScheduledTaskName));
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    using (Process p = Process.Start(psi))
                    {
                        p.WaitForExit(4000);
                        return p.ExitCode == 0;
                    }
                }
            }
            catch { return false; }
        }

        private static void TryDeleteScheduledTaskQuiet(string schExe, string taskName)
        {
            if (string.IsNullOrEmpty(schExe) || string.IsNullOrEmpty(taskName)) return;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(schExe, string.Format("/delete /tn \"{0}\" /f", taskName));
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(3000);
                }
            }
            catch { }
        }

        public static string FormatUptime()
        {
            ulong ms = NativeInterop.GetTickCount64();
            TimeSpan ts = TimeSpan.FromMilliseconds(ms);
            return string.Format("{0}天 {1}小时 {2}分", (int)ts.TotalDays, ts.Hours, ts.Minutes);
        }

        private static bool IsValidOption(string val, string[] allowed)
        {
            if (string.IsNullOrEmpty(val)) return false;
            for (int i = 0; i < allowed.Length; i++)
                if (string.Equals(val, allowed[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static AppConfig LoadConfigReadOnly(string cfgPath)
        {
            if (File.Exists(cfgPath))
            {
                try
                {
                    FileInfo fi = new FileInfo(cfgPath);
                    if (fi.Length > 0 && fi.Length <= 512 * 1024)
                    {
                        string rawJson = File.ReadAllText(cfgPath, Encoding.UTF8);
                        AppConfig loaded = LiteJson.Deserialize<AppConfig>(rawJson);
                        if (loaded != null)
                        {
                            loaded.DiskPullIntervalDays = SlowHealthCollector.NormalizeIntervalDays(loaded.DiskPullIntervalDays);
                            loaded.UseFahrenheit = false;
                            if (loaded.DiskDailyWriteWarnGiB < 50.0 || loaded.DiskDailyWriteWarnGiB > 5000.0)
                                loaded.DiskDailyWriteWarnGiB = 300.0;
                            if (loaded.GameProcessKeywords == null || loaded.GameProcessKeywords.Count == 0)
                                loaded.GameProcessKeywords = AppConfig.CreateDefault().GameProcessKeywords;

                            if (loaded.HudStyleVersion < 2)
                            {
                                loaded.HudStyleVersion = 5;
                                loaded.HudHotkeyEnabled = true;
                                loaded.HudBgAlphaPct = 0;
                                loaded.HudMasterOpacityPct = 100;
                                loaded.HudLockedClickThrough = true;
                                loaded.RememberWindowPosition = true;
                                loaded.HasSavedWindowPos = false;
                                if (loaded.HudItems == null) loaded.HudItems = AppConfig.CreateDefaultHudItems();
                            }
                            else if (loaded.HudStyleVersion == 2)
                            {
                                loaded.HudStyleVersion = 5;
                                loaded.HudHotkeyEnabled = true;
                                loaded.HudMasterOpacityPct = 100;
                                loaded.RememberWindowPosition = true;
                                loaded.HasSavedWindowPos = false;
                                if (string.Equals(loaded.HudCorner, "Custom", StringComparison.OrdinalIgnoreCase)
                                    && (loaded.HudCustomX != -1 || loaded.HudCustomY != -1))
                                {
                                    loaded.HudHasCustomPos = true;
                                }
                            }
                            else if (loaded.HudStyleVersion == 3)
                            {
                                loaded.HudStyleVersion = 5;
                                if (loaded.HudMasterOpacityPct < 40 || loaded.HudMasterOpacityPct > 100)
                                    loaded.HudMasterOpacityPct = 100;
                                loaded.RememberWindowPosition = true;
                                loaded.HasSavedWindowPos = false;
                            }
                            else if (loaded.HudStyleVersion == 4)
                            {
                                loaded.HudStyleVersion = 6;
                                loaded.RememberWindowPosition = true;
                                loaded.HasSavedWindowPos = false;
                                loaded.CloseToTray = true;
                            }
                            else if (loaded.HudStyleVersion == 5)
                            {
                                loaded.HudStyleVersion = 6;
                                if (rawJson.IndexOf("\"CloseToTray\"", StringComparison.OrdinalIgnoreCase) < 0)
                                    loaded.CloseToTray = true;
                            }
                            if (loaded.HudStyleVersion < 7)
                            {
                                loaded.HudStyleVersion = 7;
                                loaded.HudHotkeyEnabled = false;
                                loaded.HudLayout = "Horizontal";
                                loaded.HudBgAlphaPct = 70;
                                loaded.HudColorTheme = "PureSilver";
                                loaded.HudItems = AppConfig.CreateDefaultHudItems();
                            }

                            loaded.BackdropTheme = UiTheme.IsLightTheme(loaded.BackdropTheme) ? "Light" : "Dark";
                            loaded.LastDarkWallpaper = "Dark";
                            loaded.LastLightWallpaper = "Light";
                            if (loaded.HudFontSizePx < 11 || loaded.HudFontSizePx > 28) loaded.HudFontSizePx = 15;
                            if (loaded.HudBgAlphaPct < 0 || loaded.HudBgAlphaPct > 85) loaded.HudBgAlphaPct = 0;
                            if (loaded.HudMasterOpacityPct < 40 || loaded.HudMasterOpacityPct > 100) loaded.HudMasterOpacityPct = 100;
                            if (loaded.HudPreviewScene < 0 || loaded.HudPreviewScene > 2) loaded.HudPreviewScene = 0;
                            if (!IsValidOption(loaded.HudLayout, new string[] { "Grouped", "CompactGrid", "Vertical", "Horizontal" }))
                                loaded.HudLayout = "Grouped";
                            if (!IsValidOption(loaded.HudColorTheme, new string[] { "MysticTeal", "RtssAmber", "CyberCyan", "PureSilver", "MatrixGreen" }))
                                loaded.HudColorTheme = "MysticTeal";
                            if (!IsValidOption(loaded.HudCorner, new string[] { "TopLeft", "TopCenter", "TopRight", "BottomLeft", "BottomCenter", "BottomRight", "Custom" }))
                                loaded.HudCorner = "TopLeft";

                            if (loaded.SavedWindowX <= -10000 || loaded.SavedWindowY <= -10000
                                || loaded.SavedWindowX > 32000 || loaded.SavedWindowY > 32000)
                            {
                                loaded.HasSavedWindowPos = false;
                                loaded.SavedWindowX = 0;
                                loaded.SavedWindowY = 0;
                            }

                            loaded.TrayTooltipItems = TrayTooltipCatalog.NormalizeItems(loaded.TrayTooltipItems, loaded.TrayTooltipCustomized);

                            if (loaded.HudItems == null)
                            {
                                loaded.HudItems = AppConfig.CreateDefaultHudItems();
                            }
                            else
                            {
                                List<string> validKeys = new List<string>();
                                for (int i = 0; i < loaded.HudItems.Count; i++)
                                {
                                    string k = loaded.HudItems[i];
                                    if (OverlayHudForm.FindMetric(k) != null && !validKeys.Contains(k))
                                        validKeys.Add(k);
                                }
                                loaded.HudItems = validKeys;
                            }
                            return loaded;
                        }
                    }
                }
                catch { }
            }
            return AppConfig.CreateDefault();
        }

        public static bool SaveConfigAtomic(string cfgPath, AppConfig cfg)
        {
            if (cfg == null || string.IsNullOrEmpty(cfgPath)) return false;
            try
            {
                cfg.HudStyleVersion = 7;
                string dir = Path.GetDirectoryName(cfgPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                string json = LiteJson.Serialize(cfg);
                string tmpPath = cfgPath + ".tmp";
                File.WriteAllText(tmpPath, json, Encoding.UTF8);
                if (File.Exists(cfgPath))
                {
                    string bakPath = cfgPath + ".bak";
                    File.Replace(tmpPath, cfgPath, bakPath, true);
                    try { if (File.Exists(bakPath)) File.Delete(bakPath); } catch { }
                }
                else
                {
                    File.Move(tmpPath, cfgPath);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    internal sealed class TrayGuardianContext : ApplicationContext
    {
        private readonly string _logsDir;
        private readonly AppConfig _cfg;
        private readonly FastTelemetryCollector _fast;
        private readonly SlowHealthCollector _slow;
        private readonly HardwareProfileCollector _hwProfile;
        private readonly AmdSmuCollector _amdSmu;
        private readonly MemoryLatencyBench _latBench;
        private readonly KernelEventWatcher _kernelWatcher;
        private readonly RootCauseEngine _diagnosis;
        private readonly HardwareAssessmentEngine _assessment;
        private readonly MsiCenterHub _msiHub;

        private readonly HotkeyMessageControl _marshalAndHotkeyControl;
        private readonly SynchronizationContext _uiSync;
        private readonly EventWaitHandle _showWindowEvent;
        private readonly EventWaitHandle _exitEvent;
        private readonly EventWaitHandle _dumpLiveEvent;
        private readonly EventWaitHandle _triggerAiEvent;
        private RegisteredWaitHandle _showWindowWaitReg;
        private RegisteredWaitHandle _exitWaitReg;
        private RegisteredWaitHandle _dumpLiveWaitReg;
        private RegisteredWaitHandle _triggerAiWaitReg;

        private MainForm _mainForm;
        private OverlayHudForm _hudForm;

        private readonly NotifyIcon _trayIcon;
        private readonly Icon _iconHealthy;
        private readonly Icon _iconWarn;
        private readonly MenuItem _miOpen;
        private readonly MenuItem _miHud;
        private readonly MenuItem _miScenarios;
        private readonly MenuItem _miScSilent;
        private readonly MenuItem _miScBalanced;
        private readonly MenuItem _miScExtreme;
        private readonly MenuItem _miSettings;
        private readonly MenuItem _miExit;

        private readonly System.Threading.Timer _fastTimer;
        private readonly ManualResetEvent _fastTickIdleEvt = new ManualResetEvent(true);
        private readonly ManualResetEvent _slowTickIdleEvt = new ManualResetEvent(true);
        private readonly object _stateLock = new object();

        private DashboardPayload _publishedPayload;
        private List<DiskHealthInfo> _latestDisks = new List<DiskHealthInfo>();

        private ulong _lastDiskScheduleCheckMonoMs;
        private ulong _lastDiskLiveTempMonoMs;
        private ulong _lastSmuPollMonoMs;
        private int _smuStaticAttempts;
        private readonly bool _isElevated;
        private bool _autoStartQueriedOnce;
        private bool _cachedAutoStartInstalled;
        private bool _hudSessionVisible;
        private bool _hudManualDesktopOverride;
        private bool _lastKnownCfgHudEnabled;
        private bool _lastKnownCfgAutoGameHud;
        private string _hotkeyStatusText = "";
        private volatile bool _mainWindowActivelyVisible;
        private volatile bool _hudActivelyVisible;
        private volatile bool _disposing;
        private int _disposeOnce;
        private int _samplingBusy;
        private int _diskSlowBusy;
        private int _diskLiveTempBusy;
        private int _diskWorkerInFlight;
        private int _hwScanBusy;
        private int _pawnIoInstallBusy;
        private int _uiPostCoalesce;
        private bool _initialCheckupDone;
        private bool _trayDialogOpen;
        private string _lastTrayTip = "";

        private bool _wasGameRunning;
        private string _preGameSchemeGuid = "";
        private string _expectedGameSchemeGuid = "";
        private bool _autoSwitchedForGame;

        public TrayGuardianContext(string logsDir, bool openOnStart, EventWaitHandle showEvt, EventWaitHandle exitEvt, EventWaitHandle dumpEvt, EventWaitHandle aiEvt)
        {
            _logsDir = logsDir;
            _showWindowEvent = showEvt;
            _exitEvent = exitEvt;
            _dumpLiveEvent = dumpEvt;
            _triggerAiEvent = aiEvt;
            _cfg = Program.LoadConfigReadOnly(Path.Combine(logsDir, "config.json"));

            _marshalAndHotkeyControl = new HotkeyMessageControl();
            IntPtr h = _marshalAndHotkeyControl.Handle;
            _uiSync = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

            SyncHotkeyRegistrationOnUiThread();
            _hudSessionVisible = _cfg.HudEnabled;
            _lastKnownCfgHudEnabled = _cfg.HudEnabled;
            _lastKnownCfgAutoGameHud = _cfg.HudAutoShowInGame;
            _marshalAndHotkeyControl.OnToggleHudHotkey += delegate
            {
                if (_disposing) return;
                DashboardPayload curSnap = ReadPublishedPayload();
                bool isGame = (curSnap != null && curSnap.Latest != null && curSnap.Latest.IsGameRunning);
                if (ShouldDisplayOverlayNow(isGame))
                {
                    if (_cfg.HudAutoShowInGame && !isGame && _hudManualDesktopOverride)
                    {
                        // Dismiss temporary desktop peek back into Game-Only Standby while keeping HudEnabled active
                        _hudManualDesktopOverride = false;
                    }
                    else
                    {
                        _hudSessionVisible = false;
                        _cfg.HudEnabled = false;
                        _lastKnownCfgHudEnabled = false;
                        _hudManualDesktopOverride = false;
                    }
                }
                else
                {
                    _hudSessionVisible = true;
                    _cfg.HudEnabled = true;
                    _lastKnownCfgHudEnabled = true;
                    _hudManualDesktopOverride = (_cfg.HudAutoShowInGame && !isGame);
                }
                SyncOverlayHudOnUiThread(false, false, false);
                if (_mainForm != null && !_mainForm.IsDisposed)
                {
                    _mainForm.RefreshPayload();
                    _mainForm.Invalidate();
                }
            };

            _iconHealthy = LoadEmbeddedOrFallbackIcon(false);
            _iconWarn = LoadEmbeddedOrFallbackIcon(true);

            _isElevated = Program.CheckIsElevated();
            if (openOnStart)
            {
                _cachedAutoStartInstalled = Program.CheckIsAutoStartMatchingCurrentExe();
                _autoStartQueriedOnce = true;
            }

            _fast = new FastTelemetryCollector();
            _slow = new SlowHealthCollector(logsDir);
            _hwProfile = new HardwareProfileCollector(logsDir);
            _amdSmu = new AmdSmuCollector();
            _latBench = new MemoryLatencyBench();
            if (_isElevated)
            {
                // Single one-time static SMU discovery at startup to populate PPT Limit & DDR5 UCLK ratio (zero periodic polling!)
                _smuStaticAttempts = 1;
                _amdSmu.RefreshAsyncIfIdle(true, delegate { return !_disposing; });
                _lastSmuPollMonoMs = NativeInterop.GetTickCount64();
            }

            _diagnosis = new RootCauseEngine(logsDir);
            _diagnosis.OnIncidentDetected += HandleIncidentNotification;
            _assessment = new HardwareAssessmentEngine(logsDir);
            _assessment.OnStateUpdated += delegate
            {
                PostToUiThread(delegate
                {
                    if (_disposing) return;
                    PublishAssessmentStateInMemory();
                    if (_mainForm != null && !_mainForm.IsDisposed)
                    {
                        _mainForm.RefreshPayload();
                        _mainForm.Invalidate();
                    }
                });
            };
            _msiHub = new MsiCenterHub(logsDir);

            _kernelWatcher = new KernelEventWatcher();
            _kernelWatcher.OnHardwareKernelEvent += _diagnosis.HandleKernelHardwareEvent;
            _kernelWatcher.Start();

            bool pendingWakeFromStartup = false;
            if (_showWindowEvent != null)
            {
                try
                {
                    pendingWakeFromStartup = _showWindowEvent.WaitOne(0);
                    _showWindowWaitReg = ThreadPool.RegisterWaitForSingleObject(
                        _showWindowEvent,
                        delegate { PostToUiThread(delegate { if (!_disposing) OpenMainWindow(); }); },
                        null, -1, false);
                }
                catch { }
            }

            if (_exitEvent != null)
            {
                try
                {
                    _exitWaitReg = ThreadPool.RegisterWaitForSingleObject(
                        _exitEvent,
                        delegate { PostToUiThread(delegate { RequestExitApplication(); }); },
                        null, -1, true);
                }
                catch { }
            }

            if (_dumpLiveEvent != null)
            {
                try
                {
                    _dumpLiveWaitReg = ThreadPool.RegisterWaitForSingleObject(
                        _dumpLiveEvent,
                        delegate { PostToUiThread(delegate { if (!_disposing) ExportLiveElevatedDiagnosticsOnUiThread(); }); },
                        null, -1, false);
                }
                catch { }
            }

            if (_triggerAiEvent != null)
            {
                try
                {
                    _triggerAiWaitReg = ThreadPool.RegisterWaitForSingleObject(
                        _triggerAiEvent,
                        delegate
                        {
                            PostToUiThread(delegate
                            {
                                if (!_disposing)
                                {
                                    HandleUiAction("run_ai_analysis", "");
                                    if (_mainForm != null && !_mainForm.IsDisposed)
                                    {
                                        _mainForm.RefreshPayload();
                                        _mainForm.Invalidate();
                                    }
                                }
                            });
                        },
                        null, -1, false);
                }
                catch { }
            }

            // Streamlined System Tray Context Menu (Uncommon options consolidated into Settings Page)
            ContextMenu menu = new ContextMenu();
            _miOpen = new MenuItem("打开 RigKeeper 硬件管家", delegate { OpenMainWindow(); });
            _miOpen.DefaultItem = true;
            menu.MenuItems.Add(_miOpen);

            _miHud = new MenuItem("显示 / 隐藏悬浮窗 (Ctrl+Shift+O)", delegate
            {
                _cfg.HudEnabled = !_hudSessionVisible;
                _hudSessionVisible = _cfg.HudEnabled;
                _hudManualDesktopOverride = false;
                _lastKnownCfgHudEnabled = _cfg.HudEnabled;
                SyncOverlayHudOnUiThread(false, true, true);
                if (_mainForm != null && !_mainForm.IsDisposed) _mainForm.Invalidate();
            });
            _miHud.Checked = _hudSessionVisible;
            menu.MenuItems.Add(_miHud);

            _miScenarios = new MenuItem("电源与性能档位");
            _miScSilent = new MenuItem("1 静音节能", delegate { ApplyScenarioWithMark("Silent", true); });
            _miScBalanced = new MenuItem("2 均衡推荐", delegate { ApplyScenarioWithMark("Balanced", true); });
            _miScExtreme = new MenuItem("3 狂暴性能", delegate { ApplyScenarioWithMark("Extreme", true); });
            _miScenarios.MenuItems.Add(_miScSilent);
            _miScenarios.MenuItems.Add(_miScBalanced);
            _miScenarios.MenuItems.Add(_miScExtreme);
            menu.MenuItems.Add(_miScenarios);

            menu.MenuItems.Add("-");

            _miSettings = new MenuItem("设置...", delegate
            {
                OpenMainWindowAtTab(PulseGuard.MainForm.SettingsTabIndex);
            });
            menu.MenuItems.Add(_miSettings);

            menu.Popup += delegate
            {
                _miHud.Checked = _hudSessionVisible;
                RefreshTrayMenuLanguageOnUiThread();
            };

            menu.MenuItems.Add("-");
            _miExit = new MenuItem("退出", delegate { RequestExitApplication(); });
            menu.MenuItems.Add(_miExit);

            RefreshTrayMenuLanguageOnUiThread();

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _iconHealthy;
            _trayIcon.Text = UiI18n.IsEn(_cfg) ? "RigKeeper · Active" : "RigKeeper 硬件管家 · 运行中";
            _trayIcon.ContextMenu = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { OpenMainWindow(); };
            _trayIcon.BalloonTipClicked += delegate { OpenMainWindow(); };

            // One-time passive RAM + Hardware Profile + static SMU clock discovery in background
            TriggerHardwareProfileScanAsync();
            if (_isElevated)
            {
                _amdSmu.RefreshAsyncIfIdle(true, null);
            }

            _publishedPayload = CreateInitialEmptyPayload();
            _fastTimer = new System.Threading.Timer(SampleTick, null, 40, Timeout.Infinite);

            if (_hudSessionVisible)
            {
                SyncOverlayHudOnUiThread(false, false, false);
            }
            if (openOnStart || pendingWakeFromStartup)
            {
                OpenMainWindow();
            }
        }

        public static Icon LoadEmbeddedOrFallbackIcon(bool warningBadge)
        {
            try
            {
                Icon baseIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (baseIcon != null && !warningBadge) return baseIcon;
                if (baseIcon != null && warningBadge)
                {
                    using (baseIcon)
                    using (Bitmap bmp = baseIcon.ToBitmap())
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        int d = Math.Max(8, bmp.Width / 3);
                        using (SolidBrush wb = new SolidBrush(UiTheme.StatusWarn))
                        using (Pen op = new Pen(Color.FromArgb(0x17, 0x1A, 0x1E), 1.5f))
                        {
                            g.FillEllipse(wb, bmp.Width - d - 1, bmp.Height - d - 1, d, d);
                            g.DrawEllipse(op, bmp.Width - d - 1, bmp.Height - d - 1, d, d);
                        }
                        IntPtr hIcon = bmp.GetHicon();
                        try
                        {
                            using (Icon tmp = Icon.FromHandle(hIcon))
                            {
                                return (Icon)tmp.Clone();
                            }
                        }
                        finally
                        {
                            NativeInterop.DestroyIcon(hIcon);
                        }
                    }
                }
            }
            catch { }

            // Fallback procedural Smart Hardware Detection icon if executable icon extraction fails
            using (Bitmap fb = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(fb))
            {
                g.Clear(Color.Transparent);
                UiTheme.DrawSmartHardwareLogo(g, new Rectangle(0, 0, 32, 32), warningBadge);
                IntPtr hi = fb.GetHicon();
                try
                {
                    using (Icon ti = Icon.FromHandle(hi)) { return (Icon)ti.Clone(); }
                }
                finally { NativeInterop.DestroyIcon(hi); }
            }
        }

        private void TriggerHardwareProfileScanAsync()
        {
            if (Interlocked.CompareExchange(ref _hwScanBusy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Program.EnsureRamMetadataDiscovered();
                    DashboardPayload cur = ReadPublishedPayload();
                    _hwProfile.RefreshAutoDetection(cur != null ? cur.Latest : null);
                    PostToUiThread(delegate
                    {
                        PublishUpdatedHardwareProfileInMemory();
                        DashboardPayload afterProf = ReadPublishedPayload();
                        if (_initialCheckupDone && afterProf != null)
                        {
                            _assessment.RunLocalCheckup(afterProf);
                            PublishAssessmentStateInMemory();
                        }
                        if (_mainForm != null && !_mainForm.IsDisposed)
                        {
                            _mainForm.RefreshPayload();
                            _mainForm.Invalidate();
                        }
                    });
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _hwScanBusy, 0);
                }
            });
        }

        private DashboardPayload CreateInitialEmptyPayload()
        {
            TelemetryPoint emptyPt = new TelemetryPoint();
            DashboardPayload p = new DashboardPayload();
            p.HostName = Environment.MachineName;
            p.CpuName = Program.GetCpuDisplayName();
            p.MotherboardName = _fast.GetMotherboardProduct();
            p.RamTypeName = Program.GetRamTypeName();
            p.RamChannelSummary = Program.GetRamChannelSummary();
            p.IsElevated = _isElevated;
            p.IsAutoStartTaskInstalled = _cachedAutoStartInstalled;
            p.IsPawnIoInstalled = PawnIoNvidiaHotSpot.IsPawnIoDriverInstalled();
            p.RamSpeedMTs = Program.GetRamSpeedMTs();
            p.UptimeText = Program.FormatUptime();
            p.HotkeyStatusText = _hotkeyStatusText;
            p.Latest = emptyPt;
            p.AmdSmu = _amdSmu.GetSnapshot();
            p.Extremes = _fast.GetExtremesSnapshot();
            p.Cores = new List<CoreTelemetry>();
            p.Disks = new List<DiskHealthInfo>();
            p.Nics = new List<NicTelemetry>();
            p.Incidents = new List<AnomalyIncident>();
            p.MsiHub = _msiHub.GetStatus(_cfg);
            p.HardwareProfile = _hwProfile.GetSnapshot(emptyPt);
            p.CheckupReport = _assessment.GetLatestLocalReport();
            p.AiState = _assessment.GetAiStateSnapshot();
            p.Config = _cfg;
            return p;
        }

        private DashboardPayload ReadPublishedPayload()
        {
            lock (_stateLock)
            {
                return _publishedPayload;
            }
        }

        private void PostToUiThread(Action action)
        {
            if (_disposing || action == null) return;
            try
            {
                if (_marshalAndHotkeyControl != null && !_marshalAndHotkeyControl.IsDisposed && _marshalAndHotkeyControl.IsHandleCreated)
                {
                    _marshalAndHotkeyControl.BeginInvoke((MethodInvoker)delegate { if (!_disposing) action(); });
                    return;
                }
                if (_uiSync != null)
                {
                    _uiSync.Post(delegate { if (!_disposing) action(); }, null);
                }
            }
            catch { }
        }

        private void UpdateUiVisibilityFlagOnUiThread()
        {
            _mainWindowActivelyVisible = (_mainForm != null && !_mainForm.IsDisposed && _mainForm.Visible && _mainForm.WindowState != FormWindowState.Minimized);
            _hudActivelyVisible = (_hudForm != null && !_hudForm.IsDisposed && _hudForm.Visible);
        }

        private void OpenMainWindow()
        {
            OpenMainWindowAtTab(-1);
        }

        private void OpenMainWindowAtTab(int targetTab)
        {
            if (_disposing) return;
            if (!_autoStartQueriedOnce)
            {
                _cachedAutoStartInstalled = Program.CheckIsAutoStartMatchingCurrentExe();
                _autoStartQueriedOnce = true;
                lock (_stateLock)
                {
                    if (_publishedPayload != null) _publishedPayload.IsAutoStartTaskInstalled = _cachedAutoStartInstalled;
                }
            }
            if (_mainForm != null && !_mainForm.IsDisposed)
            {
                if (_mainForm.WindowState == FormWindowState.Minimized)
                {
                    _mainForm.WindowState = FormWindowState.Normal;
                }
                if (targetTab >= 0)
                {
                    _mainForm.RefreshPayload();
                    _mainForm.SwitchToTab(targetTab);
                }
                _mainForm.Show();
                _mainForm.Activate();
                _mainForm.BringToFront();
                UpdateUiVisibilityFlagOnUiThread();
                return;
            }

            MainForm created = new MainForm(ReadPublishedPayload, HandleUiAction,
                delegate(bool fastOnly, bool saveDisk)
                {
                    bool explicitToggleChanged = (_cfg.HudEnabled != _lastKnownCfgHudEnabled);
                    if (_cfg.HudAutoShowInGame != _lastKnownCfgAutoGameHud || explicitToggleChanged)
                    {
                        _hudManualDesktopOverride = false;
                        _lastKnownCfgAutoGameHud = _cfg.HudAutoShowInGame;
                    }
                    _hudSessionVisible = _cfg.HudEnabled;
                    _lastKnownCfgHudEnabled = _cfg.HudEnabled;
                    SyncOverlayHudOnUiThread(fastOnly, saveDisk, true);
                }, _iconHealthy);
            _mainForm = created;
            created.Resize += delegate { UpdateUiVisibilityFlagOnUiThread(); };
            created.VisibleChanged += delegate { UpdateUiVisibilityFlagOnUiThread(); };

            created.FormClosed += delegate
            {
                if (object.ReferenceEquals(_mainForm, created))
                {
                    _mainForm = null;
                }
                UpdateUiVisibilityFlagOnUiThread();
                if (!_disposing)
                {
                    try { created.Dispose(); } catch { }
                    try { BufferedGraphicsManager.Current.Invalidate(); } catch { }
                }
            };
            if (targetTab >= 0)
            {
                created.SwitchToTab(targetTab);
            }
            created.Show();
            created.Activate();
            UpdateUiVisibilityFlagOnUiThread();

            if (_isElevated)
            {
                _amdSmu.RefreshAsyncIfIdle(true, delegate { return !_disposing && _mainWindowActivelyVisible; });
                _lastSmuPollMonoMs = NativeInterop.GetTickCount64();
            }
        }

        private void SyncHotkeyRegistrationOnUiThread()
        {
            if (_marshalAndHotkeyControl == null || _disposing) return;
            if (_cfg.HudHotkeyEnabled)
            {
                bool hkOk = _marshalAndHotkeyControl.IsHotkeyRegistered || _marshalAndHotkeyControl.TryRegisterDefaultHudHotkey();
                _hotkeyStatusText = hkOk ? "游戏热键 Ctrl+Shift+O 已就绪" : "热键 Ctrl+Shift+O 被其他软件占用";
            }
            else
            {
                _marshalAndHotkeyControl.UnregisterHudHotkey();
                _hotkeyStatusText = "热键 Ctrl+Shift+O 已关闭";
            }
            lock (_stateLock)
            {
                if (_publishedPayload != null)
                {
                    _publishedPayload.HotkeyStatusText = _hotkeyStatusText;
                }
            }
        }

        private bool ShouldDisplayOverlayNow(bool isGameRunning)
        {
            if (!_hudSessionVisible) return false;
            if (!_cfg.HudAutoShowInGame) return true;
            // In Auto-Game mode: show while a 3D game runs, while unlocked for desktop drag positioning, or if manually forced via hotkey
            return isGameRunning || !_cfg.HudLockedClickThrough || _hudManualDesktopOverride;
        }

        private void SyncOverlayHudOnUiThread(bool fastLayoutOnly, bool persistToDisk, bool syncSessionFromConfig)
        {
            if (_disposing) return;
            if (syncSessionFromConfig)
            {
                _hudSessionVisible = _cfg.HudEnabled;
                _lastKnownCfgHudEnabled = _cfg.HudEnabled;
                _lastKnownCfgAutoGameHud = _cfg.HudAutoShowInGame;
            }
            SyncHotkeyRegistrationOnUiThread();
            if (persistToDisk)
            {
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
            }
            if (_miHud != null) _miHud.Checked = _hudSessionVisible;

            DashboardPayload snap = ReadPublishedPayload();
            bool isGame = (snap != null && snap.Latest != null && snap.Latest.IsGameRunning);
            if (isGame) _hudManualDesktopOverride = false;

            if (ShouldDisplayOverlayNow(isGame))
            {
                Screen pref = (_mainForm != null && !_mainForm.IsDisposed)
                    ? Screen.FromControl(_mainForm)
                    : Screen.PrimaryScreen;
                if (_hudForm == null || _hudForm.IsDisposed)
                {
                    _hudForm = new OverlayHudForm(pref, delegate
                    {
                        Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                        // If user just double-clicked to lock while in GameOnly mode on desktop, hide immediately to zero-RAM standby!
                        SyncOverlayHudOnUiThread(false, false, false);
                        if (_mainForm != null && !_mainForm.IsDisposed) _mainForm.Invalidate();
                    });
                    fastLayoutOnly = false;
                }
                else if (_mainForm != null && !_mainForm.IsDisposed)
                {
                    _hudForm.SetPreferredScreen(pref);
                }

                if (fastLayoutOnly && _hudForm.Visible)
                {
                    _hudForm.ApplyLayoutAndOpacityOnly(_cfg);
                }
                else
                {
                    if (!_hudForm.Visible) _hudForm.Show();
                    _hudForm.UpdateHud(_cfg, snap);
                }
            }
            else
            {
                OverlayHudForm oldHud = _hudForm;
                _hudForm = null;
                if (oldHud != null && !oldHud.IsDisposed)
                {
                    oldHud.Close();
                    oldHud.Dispose();
                }
            }
            UpdateUiVisibilityFlagOnUiThread();
            lock (_stateLock)
            {
                if (_publishedPayload != null)
                {
                    _publishedPayload.HudSessionActive = _hudSessionVisible;
                    _publishedPayload.HudCurrentlyOnScreen = _hudActivelyVisible;
                    _publishedPayload.HotkeyStatusText = _hotkeyStatusText;
                }
            }
        }

        private string ApplyScenarioWithMark(string scenario, bool manualUserAction)
        {
            if (manualUserAction)
            {
                _autoSwitchedForGame = false;
            }
            bool changed;
            string msg = _msiHub.ApplyUserScenario(scenario, _cfg, out changed);
            if (manualUserAction && changed)
            {
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
            }
            return msg;
        }

        private void RefreshTrayHealthIconOnUiThread()
        {
            if (_disposing || _trayIcon == null) return;
            bool hasActiveAlert = _diagnosis.HasActiveWarningOrCritical(180000L);
            Icon target = hasActiveAlert ? _iconWarn : _iconHealthy;
            if (!object.ReferenceEquals(_trayIcon.Icon, target))
            {
                _trayIcon.Icon = target;
            }
        }

        private void OpenTrayTooltipConfigOnUiThread()
        {
            if (_disposing || _trayDialogOpen) return;
            if (_mainForm != null && !_mainForm.IsDisposed && _mainForm.Visible && _mainForm.WindowState != FormWindowState.Minimized)
            {
                _mainForm.Activate();
                _mainForm.OpenTrayTooltipConfigDialog();
                return;
            }
            _trayDialogOpen = true;
            try
            {
                DashboardPayload snap = ReadPublishedPayload();
                bool isLight = UiTheme.IsLightTheme(_cfg.BackdropTheme ?? "Aurora");
                using (TrayTooltipConfigDialog dlg = new TrayTooltipConfigDialog(_cfg, snap, _iconHealthy, isLight, false))
                {
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        HandleUiAction("save_tray_tooltip", LiteJson.Serialize(dlg.SelectedKeys));
                        if (_mainForm != null && !_mainForm.IsDisposed)
                        {
                            _mainForm.RefreshPayload();
                            _mainForm.Invalidate();
                        }
                    }
                }
            }
            finally
            {
                _trayDialogOpen = false;
            }
        }

        private void RefreshTrayMenuLanguageOnUiThread()
        {
            bool en = UiI18n.IsEn(_cfg);
            bool hk = (_cfg != null && _cfg.HudHotkeyEnabled);
            if (_miOpen != null) _miOpen.Text = en ? "Open RigKeeper" : "打开 RigKeeper 硬件管家";
            if (_miHud != null) _miHud.Text = en
                ? (hk ? "Show / Hide Game OSD (Ctrl+Shift+O)" : "Show / Hide Game OSD")
                : (hk ? "显示 / 隐藏悬浮窗 (Ctrl+Shift+O)" : "显示 / 隐藏悬浮窗");
            if (_miScenarios != null) _miScenarios.Text = en ? "Power & Performance Profile" : "电源与性能档位";
            if (_miScSilent != null) _miScSilent.Text = en ? "1 Silent Power Saving" : "1 静音节能";
            if (_miScBalanced != null) _miScBalanced.Text = en ? "2 Balanced (Recommended)" : "2 均衡推荐";
            if (_miScExtreme != null) _miScExtreme.Text = en ? "3 Extreme Performance" : "3 狂暴性能";
            if (_miSettings != null) _miSettings.Text = en ? "Settings..." : "设置...";
            if (_miExit != null) _miExit.Text = en ? "Exit" : "退出";
        }

        private string HandleUiAction(string action, string arg)
        {
            if (_disposing) return "";
            bool en = UiI18n.IsEn(_cfg);
            if (action == "toggle_hotkey")
            {
                _cfg.HudHotkeyEnabled = !_cfg.HudHotkeyEnabled;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                PostToUiThread(delegate
                {
                    SyncHotkeyRegistrationOnUiThread();
                    RefreshTrayMenuLanguageOnUiThread();
                    if (_mainForm != null && !_mainForm.IsDisposed)
                    {
                        _mainForm.RefreshPayload();
                        _mainForm.Invalidate();
                    }
                });
                return _cfg.HudHotkeyEnabled
                    ? (en ? "Global hotkey & shortcuts enabled" : "已开启快捷键与全局热键")
                    : (en ? "Global hotkey & shortcuts disabled" : "已关闭快捷键与全局热键");
            }
            if (action == "set_language")
            {
                _cfg.Language = UiI18n.NormalizeLang(arg);
                en = UiI18n.IsEn(_cfg);
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                PostToUiThread(delegate
                {
                    RefreshTrayMenuLanguageOnUiThread();
                    DashboardPayload curSnap = ReadPublishedPayload();
                    string nextTip = TrayTooltipCatalog.BuildTooltip(_cfg, curSnap);
                    if (_trayIcon != null && _lastTrayTip != nextTip)
                    {
                        _lastTrayTip = nextTip;
                        _trayIcon.Text = nextTip;
                    }
                });
                return en ? "Display language switched to English" : "界面语言已切换为：简体中文";
            }
            if (action == "save_window_pos")
            {
                if (!string.IsNullOrEmpty(arg))
                {
                    string[] parts = arg.Split(',');
                    int wx, wy;
                    if (parts.Length == 2 && int.TryParse(parts[0], out wx) && int.TryParse(parts[1], out wy)
                        && wx > -10000 && wy > -10000 && wx < 32000 && wy < 32000)
                    {
                        _cfg.SavedWindowX = wx;
                        _cfg.SavedWindowY = wy;
                        _cfg.HasSavedWindowPos = true;
                        Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                    }
                }
                return "";
            }
            if (action == "save_tray_tooltip")
            {
                try
                {
                    List<string> rawList = LiteJson.Deserialize<List<string>>(arg ?? "");
                    _cfg.TrayTooltipCustomized = true;
                    _cfg.TrayTooltipItems = TrayTooltipCatalog.NormalizeItems(rawList, true);
                    Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                    DashboardPayload curSnap = ReadPublishedPayload();
                    string nextTip = TrayTooltipCatalog.BuildTooltip(_cfg, curSnap);
                    if (_trayIcon != null && _lastTrayTip != nextTip)
                    {
                        _lastTrayTip = nextTip;
                        _trayIcon.Text = nextTip;
                    }
                    return _cfg.TrayTooltipItems.Count > 0
                        ? string.Format(en ? "Updated tray hover metrics ({0}/4 selected)" : "已更新任务栏托盘悬停显示（当前已选 {0}/4 项）", _cfg.TrayTooltipItems.Count)
                        : UiI18n.Pick(en, "Restored default tray hover title", "已关闭托盘悬停动态数据，恢复默认标题");
                }
                catch { }
                return UiI18n.Pick(en, "Failed to save tray hover settings", "保存托盘悬停设置失败");
            }
            if (action == "reset_extremes")
            {
                _fast.ResetExtremes();
                RefreshTrayHealthIconOnUiThread();
                return UiI18n.Pick(en, "Reset all session Min/Max sensor extremes", "已重置全部传感器会话最低/最高极值");
            }
            if (action == "bench_latency")
            {
                if (_latBench.IsRunning) return UiI18n.Pick(en, "Memory latency benchmark is already running", "当前已有内存延迟实测任务正在执行");
                string rMsg = _latBench.RunBenchmarkAsync();
                return en ? "Running cache & DRAM latency benchmark..." : rMsg;
            }
            if (action == "msi_scenario")
            {
                string targetSc = string.IsNullOrEmpty(arg) ? "Balanced" : arg;
                string scMsg = ApplyScenarioWithMark(targetSc, true);
                return en ? ("Applied power profile: " + targetSc) : scMsg;
            }
            if (action == "export_snapshot")
            {
                string outFile = _diagnosis.ExportManualSnapshotToDisk();
                return !string.IsNullOrEmpty(outFile)
                    ? ((en ? "Exported snapshot: logs\\" : "已导出快照: logs\\") + Path.GetFileName(outFile))
                    : UiI18n.Pick(en, "Failed to export snapshot", "导出快照失败");
            }
            if (action == "install_pawnio")
            {
                string setupExe = Program.FindBundledPawnIoInstaller();
                if (string.IsNullOrEmpty(setupExe) || !File.Exists(setupExe))
                {
                    return UiI18n.Pick(en,
                        "未在程序目录或根目录找到内置的 PawnIO_setup.exe 安装包",
                        "PawnIO_setup.exe not found in package folder");
                }
                if (Interlocked.CompareExchange(ref _pawnIoInstallBusy, 1, 0) != 0)
                {
                    return UiI18n.Pick(en,
                        "PawnIO 驱动安装程序正在运行中，请完成弹窗授权...",
                        "PawnIO installer is already running...");
                }
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(setupExe, "-install");
                        psi.UseShellExecute = true;
                        psi.Verb = "runas";
                        psi.WorkingDirectory = Path.GetDirectoryName(setupExe) ?? AppDomain.CurrentDomain.BaseDirectory;
                        using (Process proc = Process.Start(psi))
                        {
                            if (proc != null)
                            {
                                proc.WaitForExit();
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        bool nowReady = PawnIoNvidiaHotSpot.IsPawnIoDriverInstalled(true);
                        _fast.ResetPawnIoBackoff();
                        lock (_stateLock)
                        {
                            if (_publishedPayload != null) _publishedPayload.IsPawnIoInstalled = nowReady;
                        }
                        Interlocked.Exchange(ref _pawnIoInstallBusy, 0);
                        PostToUiThread(delegate
                        {
                            if (_mainForm != null && !_mainForm.IsDisposed)
                            {
                                _mainForm.RefreshPayload();
                                _mainForm.Invalidate();
                            }
                        });
                    }
                });
                return UiI18n.Pick(en,
                    "已启动内置微软签名 PawnIO 驱动安装程序，请在弹窗中确认安装...",
                    "Launching signed PawnIO_setup.exe installer...");
            }
            if (action == "request_elevate")
            {
                if (_isElevated) return UiI18n.Pick(en, "Already running with Administrator rights", "当前已处于管理员权限模式");
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, "--elevated --open --replace");
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                    Process started = Process.Start(psi);
                    if (started != null)
                    {
                        started.Dispose();
                        return UiI18n.Pick(en, "Switching to elevated Administrator mode...", "已通过授权，正在平滑切换至管理员模式...");
                    }
                    return UiI18n.Pick(en, "Continuing in Standard mode", "未启动管理员进程，继续保持标准模式运行");
                }
                catch
                {
                    return UiI18n.Pick(en, "Elevation cancelled; continuing in Standard mode", "已取消提权授权，当前标准模式继续正常运行");
                }
            }
            if (action == "set_disk_interval")
            {
                int parsedDays;
                if (!int.TryParse(arg, out parsedDays)) parsedDays = 1;
                int normDays = SlowHealthCollector.NormalizeIntervalDays(parsedDays);
                _cfg.DiskPullIntervalDays = normDays;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                TriggerDiskScheduleCheckIfDue(null, null, false, true);
                return string.Format(en
                    ? "SMART snapshot schedule set to every {0} day(s) (sleeping HDDs stay undisturbed)"
                    : "已将磁盘历史定检周期设为每 {0} 天一次 (休眠机械盘全程免唤醒)", normDays);
            }
            if (action == "pull_disk_now")
            {
                if (Volatile.Read(ref _diskSlowBusy) != 0)
                    return UiI18n.Pick(en, "Disk SMART refresh is already in progress...", "磁盘健康快照刷新任务正在执行中...");
                int remMin;
                if (!_slow.CheckManualPullCooldown(out remMin))
                    return string.Format(en ? "Manual refresh cooldown active — retry in ~{0} min" : "距离上次手动刷新不足 2 分钟，请约 {0} 分钟后再试", remMin);
                TriggerDiskScheduleCheckIfDue(null, null, true, true);
                return _isElevated
                    ? UiI18n.Pick(en, "Refreshing disk SMART & C1 deltas (sleeping HDDs undisturbed)", "已发起全盘健康与 C1 阶段变化刷新 (休眠机械盘免唤醒保持)")
                    : UiI18n.Pick(en, "Refreshing awake SATA SMART (NVMe health requires Administrator)", "已刷新唤醒态 SATA 磁盘健康；NVMe 健康日志需管理员模式直读");
            }
            if (action == "save_hw_override")
            {
                try
                {
                    HardwareSpecOverride ov = LiteJson.Deserialize<HardwareSpecOverride>(arg ?? "");
                    if (ov != null)
                    {
                        if (_hwProfile.SaveSlotOverride(ov.SlotKey, ov.CustomModel, ov.CustomNote, ov.RatedWatts))
                        {
                            PublishUpdatedHardwareProfileInMemory();
                            return string.IsNullOrEmpty(ov.CustomModel) && string.IsNullOrEmpty(ov.CustomNote) && ov.RatedWatts <= 0
                                ? UiI18n.Pick(en, "Cleared manual spec override", "已清空该项手动补充并恢复默认状态")
                                : UiI18n.Pick(en, "Saved hardware spec to logs\\hardware_profile.json", "硬件型号档案已保存至 logs\\hardware_profile.json");
                        }
                        return UiI18n.Pick(en, "Failed to write logs\\hardware_profile.json", "保存硬件档案失败：无法写入 logs\\hardware_profile.json（已保留原记录）");
                    }
                }
                catch { }
                return UiI18n.Pick(en, "Failed to parse hardware spec input", "保存硬件档案失败：输入数据解析异常");
            }
            if (action == "rescan_hw_profile")
            {
                TriggerHardwareProfileScanAsync();
                return UiI18n.Pick(en, "Rescanning hardware profile in background (zero HDD wake)...", "正在后台重新识别硬件型号（免唤醒休眠机械盘）...");
            }
            if (action == "export_hw_profile")
            {
                DashboardPayload snap = ReadPublishedPayload();
                string p = _hwProfile.ExportProfileMarkdown(snap != null ? snap.Latest : null);
                return !string.IsNullOrEmpty(p)
                    ? ((en ? "Exported specs: logs\\" : "已导出硬件配置单: logs\\") + Path.GetFileName(p))
                    : UiI18n.Pick(en, "Failed to export hardware specs", "导出硬件配置单失败");
            }
            if (action == "toggle_theme_mode")
            {
                _cfg.ThemeFollowSystem = false;
                string cur = UiTheme.ResolveEffectiveThemeKey(_cfg);
                string next = UiTheme.IsLightTheme(cur) ? "Dark" : "Light";
                _cfg.BackdropTheme = next;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                return en
                    ? ("Switched theme: " + UiI18n.ThemeFullLabel(next, true))
                    : ("已切换为" + UiTheme.GetThemeFullLabel(next));
            }
            if (action == "set_theme_mode")
            {
                if (string.Equals(arg, "System", StringComparison.OrdinalIgnoreCase))
                {
                    _cfg.ThemeFollowSystem = true;
                    string eff = UiTheme.ResolveEffectiveThemeKey(_cfg);
                    _cfg.BackdropTheme = eff;
                    Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                    return en
                        ? ("Following Windows system theme (" + UiI18n.ThemeFullLabel(eff, true) + ")")
                        : ("已设为跟随 Windows 系统亮暗色设置 (" + UiTheme.GetThemeFullLabel(eff) + ")");
                }
                _cfg.ThemeFollowSystem = false;
                bool wantLight = string.Equals(arg, "Light", StringComparison.OrdinalIgnoreCase);
                string targetTheme = wantLight ? "Light" : "Dark";
                _cfg.BackdropTheme = targetTheme;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                return en
                    ? ("Switched to " + UiI18n.ThemeFullLabel(targetTheme, true))
                    : ("已切换为" + UiTheme.GetThemeFullLabel(targetTheme));
            }
            if (action == "select_backdrop" || action == "cycle_backdrop")
            {
                if (!string.IsNullOrEmpty(arg))
                {
                    _cfg.BackdropTheme = UiTheme.IsLightTheme(arg) ? "Light" : "Dark";
                    Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                }
                return "";
            }
            if (action == "set_temp_unit")
            {
                _cfg.UseFahrenheit = false;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                return en ? "Temperature unit locked to Celsius (°C)" : "温度显示单位固定为摄氏度 (°C)";
            }
            if (action == "toggle_close_to_tray")
            {
                _cfg.CloseToTray = !_cfg.CloseToTray;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                return _cfg.CloseToTray
                    ? UiI18n.Pick(en, "Enabled: Close button minimizes to system tray", "已开启：按下关闭键时常驻系统托盘")
                    : UiI18n.Pick(en, "Disabled: Close button exits RigKeeper directly", "已关闭：按下关闭键时将直接退出程序");
            }
            if (action == "toggle_remember_pos")
            {
                _cfg.RememberWindowPosition = !_cfg.RememberWindowPosition;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                return _cfg.RememberWindowPosition
                    ? UiI18n.Pick(en, "Enabled: Remember last window position", "已开启：记忆主窗口关闭时位置")
                    : UiI18n.Pick(en, "Disabled: Center window on active monitor when opened", "已设为：每次打开主窗口时自动居中显示");
            }
            if (action == "reset_window_center")
            {
                _cfg.HasSavedWindowPos = false;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                return UiI18n.Pick(en, "Window position reset to screen center", "已重置主窗口位置为屏幕居中");
            }
            if (action == "toggle_dnd")
            {
                _cfg.GameDoNotDisturb = !_cfg.GameDoNotDisturb;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                return _cfg.GameDoNotDisturb
                    ? UiI18n.Pick(en, "Enabled Game Do-Not-Disturb mode", "已开启游戏期间普通通知免打扰")
                    : UiI18n.Pick(en, "Disabled Game Do-Not-Disturb mode", "已关闭游戏期间通知免打扰");
            }
            if (action == "toggle_auto_game")
            {
                _cfg.AutoGameScenario = !_cfg.AutoGameScenario;
                Program.SaveConfigAtomic(Path.Combine(_logsDir, "config.json"), _cfg);
                return _cfg.AutoGameScenario
                    ? UiI18n.Pick(en, "Enabled automatic Balanced power plan for games", "已开启游戏启动自动切入均衡电源档位")
                    : UiI18n.Pick(en, "Disabled automatic game power plan switching", "已关闭游戏自动电源档位切换");
            }
            if (action == "toggle_autostart")
            {
                if (!_autoStartQueriedOnce)
                {
                    _cachedAutoStartInstalled = Program.CheckIsAutoStartMatchingCurrentExe();
                    _autoStartQueriedOnce = true;
                }
                bool target = !_cachedAutoStartInstalled;
                if (Program.SetScheduledAutoStart(target))
                {
                    _cachedAutoStartInstalled = Program.CheckIsAutoStartMatchingCurrentExe();
                    _autoStartQueriedOnce = true;
                    lock (_stateLock)
                    {
                        if (_publishedPayload != null) _publishedPayload.IsAutoStartTaskInstalled = _cachedAutoStartInstalled;
                    }
                    return _cachedAutoStartInstalled
                        ? UiI18n.Pick(en, "Enabled silent startup task at Windows login", "已开启开机免弹窗自动启动")
                        : UiI18n.Pick(en, "Disabled automatic startup at Windows login", "已取消开机自动启动");
                }
                return UiI18n.Pick(en, "Failed to update startup task (Administrator rights required)", "更改开机自启设置失败（请确认在管理员权限下操作）");
            }
            if (action == "exit_app")
            {
                PostToUiThread(delegate { RequestExitApplication(); });
                return UiI18n.Pick(en, "Exiting RigKeeper...", "正在退出 RigKeeper...");
            }
            if (action == "clear_incidents")
            {
                _diagnosis.ClearIncidents();
                lock (_stateLock)
                {
                    if (_publishedPayload != null)
                    {
                        _publishedPayload.Incidents = _diagnosis.GetIncidentsSnapshot();
                    }
                }
                RefreshTrayHealthIconOnUiThread();
                return UiI18n.Pick(en, "Cleared anomaly history", "已清空历史异常归因记录");
            }
            if (action == "run_local_checkup")
            {
                DashboardPayload snap = ReadPublishedPayload();
                HardwareCheckupReport rep = _assessment.RunLocalCheckup(snap);
                PublishAssessmentStateInMemory();
                return en
                    ? string.Format("Completed system health checkup (Score: {0}/100)", rep.OverallScore)
                    : string.Format("已完成整机硬件状态综合体检 ({0} 分 · {1})", rep.OverallScore, rep.OverallVerdict);
            }
            if (action == "save_ai_config")
            {
                try
                {
                    Dictionary<string, object> d = LiteJson.DeserializeObject(arg ?? "") as Dictionary<string, object>;
                    if (d != null)
                    {
                        string key = d.ContainsKey("apiKey") && d["apiKey"] != null ? d["apiKey"].ToString() : "";
                        string mdl = d.ContainsKey("modelName") && d["modelName"] != null ? d["modelName"].ToString() : "deepseek-chat";
                        bool rem = d.ContainsKey("remember") && d["remember"] is bool && (bool)d["remember"];
                        bool clr = d.ContainsKey("clearKey") && d["clearKey"] is bool && (bool)d["clearKey"];
                        string msg;
                        bool ok = _assessment.SaveApiKeyAndModel(key, mdl, rem, clr, out msg);
                        PublishAssessmentStateInMemory();
                        if (en && ok)
                        {
                            if (clr) return "Cleared DeepSeek API Key";
                            return rem ? "Saved DeepSeek API Key to ACL-protected logs" : "Loaded DeepSeek API Key into session memory";
                        }
                        return msg;
                    }
                }
                catch { }
                return UiI18n.Pick(en, "Failed to save DeepSeek settings", "保存 DeepSeek 配置失败");
            }
            if (action == "toggle_ai_model")
            {
                AiAnalysisState curAi = _assessment.GetAiStateSnapshot();
                string nextM = (curAi != null && curAi.ModelName == "deepseek-reasoner") ? "deepseek-chat" : "deepseek-reasoner";
                bool rem = (curAi != null && curAi.IsRememberedOnDisk);
                string msg;
                _assessment.SaveApiKeyAndModel("", nextM, rem, false, out msg);
                PublishAssessmentStateInMemory();
                return (en ? "Switched DeepSeek model: " : "已切换 DeepSeek 模型为: ") + nextM;
            }
            if (action == "set_ai_focus")
            {
                string msg = _assessment.SetDiagnosticFocus(arg, en);
                PublishAssessmentStateInMemory();
                return msg;
            }
            if (action == "get_ai_prompt_preview")
            {
                return _assessment.BuildSanitizedPromptPreview(ReadPublishedPayload(), _diagnosis.GetRecentRingSnapshot());
            }
            if (action == "run_ai_analysis")
            {
                string msg = _assessment.StartDeepSeekAnalysisAsync(ReadPublishedPayload(), _diagnosis.GetRecentRingSnapshot());
                PublishAssessmentStateInMemory();
                return msg;
            }
            if (action == "cancel_ai_analysis")
            {
                string msg = _assessment.CancelActiveRequest();
                PublishAssessmentStateInMemory();
                return en ? "Cancelled DeepSeek analysis request" : msg;
            }
            return "";
        }

        private void PublishAssessmentStateInMemory()
        {
            lock (_stateLock)
            {
                if (_publishedPayload != null)
                {
                    _publishedPayload.CheckupReport = _assessment.GetLatestLocalReport();
                    _publishedPayload.AiState = _assessment.GetAiStateSnapshot();
                }
            }
        }

        private void PublishUpdatedHardwareProfileInMemory()
        {
            lock (_stateLock)
            {
                if (_publishedPayload != null)
                {
                    _publishedPayload.HardwareProfile = _hwProfile.GetSnapshot(_publishedPayload.Latest);
                }
            }
        }

        private void TriggerDiskLiveTempRefreshIfDue(
            ulong nowMono,
            Dictionary<string, double> rLat,
            Dictionary<string, double> wLat)
        {
            if (_disposing) return;
            if (_lastDiskLiveTempMonoMs != 0UL && (nowMono - _lastDiskLiveTempMonoMs) < 10000UL) return;
            if (Volatile.Read(ref _diskSlowBusy) != 0) return;

            List<DiskHealthInfo> baseDisks;
            lock (_stateLock)
            {
                if (_latestDisks == null || _latestDisks.Count == 0) return;
                baseDisks = new List<DiskHealthInfo>(_latestDisks.Count);
                for (int i = 0; i < _latestDisks.Count; i++) baseDisks.Add(_latestDisks[i].Clone());
            }

            if (Interlocked.CompareExchange(ref _diskLiveTempBusy, 1, 0) != 0) return;
            _lastDiskLiveTempMonoMs = nowMono;
            Dictionary<string, double> rCopy = rLat != null ? new Dictionary<string, double>(rLat) : null;
            Dictionary<string, double> wCopy = wLat != null ? new Dictionary<string, double>(wLat) : null;

            int cfgDays = SlowHealthCollector.NormalizeIntervalDays(_cfg.DiskPullIntervalDays);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (_disposing || Volatile.Read(ref _diskSlowBusy) != 0) return;
                    List<DiskHealthInfo> refreshed = _slow.RefreshLiveTemperaturesSafe(baseDisks, rCopy, wCopy, cfgDays);
                    if (_disposing || refreshed == null || Volatile.Read(ref _diskSlowBusy) != 0) return;
                    lock (_stateLock)
                    {
                        if (_latestDisks != null && _latestDisks.Count == refreshed.Count)
                        {
                            _latestDisks = refreshed;
                        }
                    }
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _diskLiveTempBusy, 0);
                }
            });
        }

        private void TriggerDiskScheduleCheckIfDue(
            Dictionary<string, double> rLat,
            Dictionary<string, double> wLat,
            bool forceManualPull,
            bool immediateScheduleRecalc)
        {
            if (_disposing) return;
            ulong nowMono = NativeInterop.GetTickCount64();
            bool hasDisks;
            lock (_stateLock) { hasDisks = _latestDisks.Count > 0; }

            if (!forceManualPull && !immediateScheduleRecalc)
            {
                ulong checkEveryMs = hasDisks ? 1800000UL : 45000UL;
                if (_lastDiskScheduleCheckMonoMs != 0UL && (nowMono - _lastDiskScheduleCheckMonoMs) < checkEveryMs)
                    return;
            }

            if (Interlocked.CompareExchange(ref _diskSlowBusy, 1, 0) != 0) return;
            if (Interlocked.CompareExchange(ref _diskWorkerInFlight, 1, 0) != 0)
            {
                Interlocked.Exchange(ref _diskSlowBusy, 0);
                return;
            }
            _slowTickIdleEvt.Reset();
            _lastDiskScheduleCheckMonoMs = nowMono;

            Dictionary<string, double> rCopy = rLat != null ? new Dictionary<string, double>(rLat) : null;
            Dictionary<string, double> wCopy = wLat != null ? new Dictionary<string, double>(wLat) : null;
            int cfgDays = SlowHealthCollector.NormalizeIntervalDays(_cfg.DiskPullIntervalDays);
            double warnGiB = _cfg.DiskDailyWriteWarnGiB;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (_disposing)
                    {
                        Interlocked.Exchange(ref _diskWorkerInFlight, 0);
                        return;
                    }
                    List<DiskHealthInfo> disks = null;
                    using (ManualResetEvent doneEvt = new ManualResetEvent(false))
                    {
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try
                            {
                                disks = _slow.SampleDisks(rCopy, wCopy, forceManualPull, cfgDays);
                            }
                            catch { }
                            finally
                            {
                                Interlocked.Exchange(ref _diskWorkerInFlight, 0);
                                try { doneEvt.Set(); } catch { }
                            }
                        });

                        if (!doneEvt.WaitOne(12000) || disks == null)
                        {
                            return;
                        }
                    }

                    if (_disposing) return;
                    _diagnosis.CheckDisksSlowHealth(disks, warnGiB);
                    bool wasEmptyDisks;
                    lock (_stateLock)
                    {
                        wasEmptyDisks = (_latestDisks == null || _latestDisks.Count == 0);
                        _latestDisks = disks;
                        if (_publishedPayload != null) _publishedPayload.Disks = disks;
                    }
                    if (wasEmptyDisks || forceManualPull || immediateScheduleRecalc)
                    {
                        DashboardPayload snapAfterDisk = ReadPublishedPayload();
                        if (_initialCheckupDone && snapAfterDisk != null)
                        {
                            _assessment.RunLocalCheckup(snapAfterDisk);
                            PublishAssessmentStateInMemory();
                        }
                        PostToUiThread(delegate
                        {
                            if (_mainForm != null && !_mainForm.IsDisposed)
                            {
                                _mainForm.RefreshPayload();
                                _mainForm.Invalidate();
                            }
                        });
                    }
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _diskSlowBusy, 0);
                    try { _slowTickIdleEvt.Set(); } catch { }
                }
            });
        }

        private void SampleTick(object state)
        {
            if (_disposing) return;
            if (Interlocked.Exchange(ref _samplingBusy, 1) == 1) return;
            _fastTickIdleEvt.Reset();
            ulong tickStartMono = NativeInterop.GetTickCount64();
            try
            {
                if (_disposing) return;

                List<CoreTelemetry> cores;
                List<NicTelemetry> nics;
                Dictionary<string, double> rLat, wLat;
                TelemetryPoint pt = _fast.Sample(_cfg, out cores, out nics, out rLat, out wLat);
                if (_disposing) return;

                bool hasNative1sCpuAndVolt = (pt.CpuTempC > 0 && pt.CpuTempSource != null && pt.CpuTempSource.IndexOf("SMN") >= 0)
                                          && (pt.CpuCoreVoltV > 0);
                bool uiNeedsCpuTemp = _mainWindowActivelyVisible || (_hudActivelyVisible && _cfg.HudItems != null && _cfg.HudItems.Contains("cpu_temp"));
                ulong nowMono = pt.MonotonicMs;
                AmdSmuInfo smuSnap = _amdSmu.GetSnapshot();
                bool needStaticUclkOnce = _smuStaticAttempts < 2 && smuSnap.UclkMHz <= 0
                                       && (_lastSmuPollMonoMs == 0UL || (nowMono - _lastSmuPollMonoMs) >= 60000UL);
                if (_isElevated && uiNeedsCpuTemp && (!hasNative1sCpuAndVolt || needStaticUclkOnce))
                {
                    ulong smuPeriodMs = hasNative1sCpuAndVolt ? 60000UL : ((pt.CpuTempC > 0 && !string.IsNullOrEmpty(pt.CpuTempSource)) ? 30000UL : 15000UL);
                    if (_lastSmuPollMonoMs == 0UL || (nowMono - _lastSmuPollMonoMs) >= smuPeriodMs)
                    {
                        _smuStaticAttempts++;
                        _lastSmuPollMonoMs = nowMono;
                        _amdSmu.RefreshAsyncIfIdle(true, delegate
                        {
                            return !_disposing && (_mainWindowActivelyVisible || (_hudActivelyVisible && _cfg.HudItems != null && _cfg.HudItems.Contains("cpu_temp")));
                        });
                    }
                }

                smuSnap = _amdSmu.GetSnapshot();
                if (smuSnap.Available)
                {
                    if (smuSnap.HasTemp && pt.CpuTempC <= 0)
                    {
                        pt.CpuTempC = smuSnap.CpuTempC;
                        pt.CpuTempSource = "AMD SMU PMTable";
                    }
                    if (smuSnap.HasCoreVolt && pt.CpuCoreVoltV <= 0)
                    {
                        pt.CpuCoreVoltV = smuSnap.CpuCoreVoltV;
                        pt.CpuCoreVoltSource = "AMD SMU SVI3";
                    }
                    if (smuSnap.HasSocVolt && pt.CpuSocVoltV <= 0)
                    {
                        pt.CpuSocVoltV = smuSnap.CpuSocVoltV;
                        pt.CpuSocVoltSource = "AMD SMU SVI3";
                    }
                }
                if (pt.CpuTempC > 0 || pt.CpuCoreVoltV > 0 || pt.CpuSocVoltV > 0)
                {
                    _fast.RecordCpuSmuExtremes(pt.CpuTempC, pt.CpuCoreVoltV, pt.CpuSocVoltV);
                }

                MsiHubStatus curHub = _msiHub.GetStatus(_cfg);
                if (_cfg.AutoGameScenario)
                {
                    if (pt.IsGameRunning && !_wasGameRunning)
                    {
                        if (!string.Equals(curHub.ActiveScenario, "Balanced", StringComparison.OrdinalIgnoreCase))
                        {
                            string prevGuid = curHub.ActivePowerSchemeGuid;
                            bool changed;
                            _msiHub.ApplyUserScenario("Balanced", _cfg, out changed);
                            MsiHubStatus afterHub = _msiHub.GetStatus(_cfg);
                            if (changed && string.Equals(afterHub.ActiveScenario, "Balanced", StringComparison.OrdinalIgnoreCase))
                            {
                                _preGameSchemeGuid = prevGuid;
                                _expectedGameSchemeGuid = afterHub.ActivePowerSchemeGuid;
                                _autoSwitchedForGame = true;
                                curHub = afterHub;
                            }
                        }
                    }
                    else if (!pt.IsGameRunning && _wasGameRunning && _autoSwitchedForGame && !string.IsNullOrEmpty(_preGameSchemeGuid))
                    {
                        if (string.Equals(curHub.ActivePowerSchemeGuid, _expectedGameSchemeGuid, StringComparison.OrdinalIgnoreCase))
                        {
                            bool restored;
                            _msiHub.ApplyPowerSchemeByGuid(_preGameSchemeGuid, _cfg, false, out restored);
                            curHub = _msiHub.GetStatus(_cfg);
                        }
                        _autoSwitchedForGame = false;
                    }
                }
                _wasGameRunning = pt.IsGameRunning;

                List<DiskHealthInfo> disksSnap;
                lock (_stateLock)
                {
                    disksSnap = new List<DiskHealthInfo>(_latestDisks.Count);
                    for (int i = 0; i < _latestDisks.Count; i++)
                    {
                        DiskHealthInfo dc = _latestDisks[i].Clone();
                        string pfx = dc.DiskNumber.ToString() + " ";
                        string exact = dc.DiskNumber.ToString();
                        foreach (KeyValuePair<string, double> kv in rLat)
                        {
                            if (string.Equals(kv.Key, exact, StringComparison.Ordinal) || kv.Key.StartsWith(pfx, StringComparison.Ordinal))
                            {
                                dc.ReadLatencyMs = kv.Value;
                                double wv;
                                if (wLat.TryGetValue(kv.Key, out wv)) dc.WriteLatencyMs = wv;
                                break;
                            }
                        }
                        disksSnap.Add(dc);
                    }
                    _latestDisks = disksSnap;
                }

                TriggerDiskScheduleCheckIfDue(rLat, wLat, false, false);
                TriggerDiskLiveTempRefreshIfDue(nowMono, rLat, wLat);

                if (_disposing) return;
                _diagnosis.PushTelemetryAndAnalyze(pt, cores, disksSnap, nics);

                DashboardPayload pub = new DashboardPayload();
                pub.HostName = Environment.MachineName;
                pub.CpuName = Program.GetCpuDisplayName();
                pub.MotherboardName = _fast.GetMotherboardProduct();
                pub.RamTypeName = Program.GetRamTypeName();
                pub.RamChannelSummary = Program.GetRamChannelSummary();
                pub.IsElevated = _isElevated;
                pub.IsAutoStartTaskInstalled = _cachedAutoStartInstalled;
                pub.IsPawnIoInstalled = PawnIoNvidiaHotSpot.IsPawnIoDriverInstalled();
                pub.RamSpeedMTs = Program.GetRamSpeedMTs();
                pub.UptimeText = Program.FormatUptime();
                pub.HotkeyStatusText = _hotkeyStatusText;
                pub.HudSessionActive = _hudSessionVisible;
                pub.HudCurrentlyOnScreen = _hudActivelyVisible;
                pub.IsSharedSlotRunning = _latBench.IsRunning;
                pub.SharedSlotTaskName = _latBench.IsRunning ? "延迟测试中" : "";
                pub.Latest = pt;
                pub.AmdSmu = smuSnap;
                pub.LatencyBench = _latBench.GetLatest();
                pub.Extremes = _fast.GetExtremesSnapshot();
                pub.Cores = cores;
                pub.Disks = disksSnap;
                pub.Nics = nics;
                pub.Incidents = _diagnosis.GetIncidentsSnapshot();
                pub.MsiHub = curHub;
                pub.HardwareProfile = _hwProfile.GetSnapshot(pt);
                pub.Config = _cfg;
                if (!_initialCheckupDone && (pt.CpuPkgPowerW > 0 || pt.GpuTempC > 0))
                {
                    _initialCheckupDone = true;
                    pub.CheckupReport = _assessment.RunLocalCheckup(pub);
                }
                else
                {
                    pub.CheckupReport = _assessment.GetLatestLocalReport();
                }
                pub.AiState = _assessment.GetAiStateSnapshot();

                lock (_stateLock)
                {
                    _publishedPayload = pub;
                }

                string tip = TrayTooltipCatalog.BuildTooltip(_cfg, pub);
                if (tip.Length > TrayTooltipCatalog.NotifyIconMaxChars)
                    tip = tip.Substring(0, TrayTooltipCatalog.NotifyIconMaxChars);

                if (Interlocked.CompareExchange(ref _uiPostCoalesce, 1, 0) == 0)
                {
                    PostToUiThread(delegate
                    {
                        Interlocked.Exchange(ref _uiPostCoalesce, 0);
                        if (_disposing) return;
                        if (_trayIcon != null && _lastTrayTip != tip)
                        {
                            _lastTrayTip = tip;
                            _trayIcon.Text = tip;
                        }
                        RefreshTrayHealthIconOnUiThread();
                        DashboardPayload latestSnap = ReadPublishedPayload();
                        bool gameNow = (latestSnap != null && latestSnap.Latest != null && latestSnap.Latest.IsGameRunning);
                        if (gameNow) _hudManualDesktopOverride = false;
                        bool wantHud = ShouldDisplayOverlayNow(gameNow);
                        bool hasHud = (_hudForm != null && !_hudForm.IsDisposed);
                        if (wantHud != hasHud)
                        {
                            SyncOverlayHudOnUiThread(false, false, false);
                        }
                        else if (wantHud && _hudForm != null && !_hudForm.IsDisposed)
                        {
                            _hudForm.UpdateHud(_cfg, latestSnap);
                        }
                    });
                }
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _samplingBusy, 0);
                try { _fastTickIdleEvt.Set(); } catch { }
                if (!_disposing && _fastTimer != null)
                {
                    ulong elapsedMs = NativeInterop.GetTickCount64() - tickStartMono;
                    int nextDueMs = elapsedMs >= 800UL ? 200 : (int)(1000UL - elapsedMs);
                    try { _fastTimer.Change(nextDueMs, Timeout.Infinite); } catch { }
                }
            }
        }

        private void HandleIncidentNotification(AnomalyIncident inc)
        {
            if (_disposing || inc == null || string.Equals(inc.Severity, "Info", StringComparison.OrdinalIgnoreCase)) return;

            DashboardPayload snap = ReadPublishedPayload();
            bool isGameActive = (snap != null && snap.Latest != null && snap.Latest.IsGameRunning);

            PostToUiThread(delegate
            {
                if (_disposing || _trayIcon == null) return;
                _trayIcon.Icon = _iconWarn;

                bool isCritical = string.Equals(inc.Severity, "Critical", StringComparison.OrdinalIgnoreCase);
                if (_cfg.GameDoNotDisturb && isGameActive && !isCritical)
                {
                    return;
                }

                string body = inc.EvidenceChain ?? "";
                if (body.Length > 160) body = body.Substring(0, 160) + "...";
                _trayIcon.ShowBalloonTip(
                    5000,
                    "RigKeeper · " + inc.Title,
                    body,
                    isCritical ? ToolTipIcon.Error : ToolTipIcon.Warning);
            });
        }

        private void ExportLiveElevatedDiagnosticsOnUiThread()
        {
            try
            {
                DashboardPayload snap = ReadPublishedPayload();
                if (snap == null) return;
                if (snap.CheckupReport == null)
                {
                    snap.CheckupReport = _assessment.RunLocalCheckup(snap);
                    snap.AiState = _assessment.GetAiStateSnapshot();
                }

                double privMB;
                double wsMB = Program.MeasureWorkingSetMB(out privMB);
                uint gdiCnt = 0, usrCnt = 0;
                int handleCnt = 0, threadCnt = 0, pid = 0;
                double totalCpuSec = 0.0;
                string procName = "";
                string fileDesc = "";
                using (Process self = Process.GetCurrentProcess())
                {
                    self.Refresh();
                    pid = self.Id;
                    procName = self.ProcessName;
                    handleCnt = self.HandleCount;
                    threadCnt = self.Threads != null ? self.Threads.Count : 0;
                    totalCpuSec = Math.Round(self.TotalProcessorTime.TotalSeconds, 3);
                    gdiCnt = NativeInterop.GetGuiResources(self.Handle, 0);
                    usrCnt = NativeInterop.GetGuiResources(self.Handle, 1);
                    try { fileDesc = FileVersionInfo.GetVersionInfo(Application.ExecutablePath).FileDescription; } catch { }
                }

                Program.EnsureRestrictedLogsDirectoryAcl(_logsDir);
                DirectoryInfo logsParent = Directory.GetParent(_logsDir.TrimEnd('\\'));
                string codexOutDir = logsParent != null ? Path.Combine(logsParent.FullName, "Codex") : _logsDir;

                if (_mainForm != null && !_mainForm.IsDisposed
                    && _mainForm.WindowState != FormWindowState.Minimized
                    && _mainForm.ClientSize.Width > 32 && _mainForm.ClientSize.Height > 32)
                {
                    _mainForm.ExportPreviewBitmaps(codexOutDir, snap);
                }
                else
                {
                    using (MainForm tmpMf = new MainForm(delegate { return snap; }, delegate { return ""; }, null, _iconHealthy))
                    {
                        tmpMf.ExportPreviewBitmaps(codexOutDir, snap);
                    }
                }

                // Sanitize diagnostic export: strip local IP addresses and process-list context strings
                List<NicTelemetry> cleanNics = new List<NicTelemetry>();
                if (snap.Nics != null)
                {
                    for (int i = 0; i < snap.Nics.Count; i++)
                    {
                        NicTelemetry srcNic = snap.Nics[i];
                        NicTelemetry cn = new NicTelemetry();
                        cn.Name = srcNic.Name;
                        cn.Description = srcNic.Description;
                        cn.IsPhysical = srcNic.IsPhysical;
                        cn.Status = srcNic.Status;
                        cn.LinkSpeedMbps = srcNic.LinkSpeedMbps;
                        cn.MaxObservedSpeedMbps = srcNic.MaxObservedSpeedMbps;
                        cn.IpAddress = "";
                        cn.RxKBps = srcNic.RxKBps;
                        cn.TxKBps = srcNic.TxKBps;
                        cn.TotalRxMB = srcNic.TotalRxMB;
                        cn.TotalTxMB = srcNic.TotalTxMB;
                        cn.PacketErrors = srcNic.PacketErrors;
                        cn.PacketErrorDelta = srcNic.PacketErrorDelta;
                        cn.Discards = srcNic.Discards;
                        cleanNics.Add(cn);
                    }
                }
                List<AnomalyIncident> cleanIncs = new List<AnomalyIncident>();
                if (snap.Incidents != null)
                {
                    for (int i = 0; i < snap.Incidents.Count; i++)
                    {
                        AnomalyIncident ci = snap.Incidents[i].Clone();
                        ci.ContextSummary = "";
                        cleanIncs.Add(ci);
                    }
                }

                Dictionary<string, object> cleanPayload = new Dictionary<string, object>();
                cleanPayload["CpuName"] = snap.CpuName;
                cleanPayload["MotherboardName"] = snap.MotherboardName;
                cleanPayload["RamTypeName"] = snap.RamTypeName;
                cleanPayload["RamChannelSummary"] = snap.RamChannelSummary;
                cleanPayload["RamSpeedMTs"] = snap.RamSpeedMTs;
                cleanPayload["IsElevated"] = snap.IsElevated;
                cleanPayload["IsAutoStartTaskInstalled"] = snap.IsAutoStartTaskInstalled;
                cleanPayload["IsPawnIoInstalled"] = snap.IsPawnIoInstalled;
                cleanPayload["Latest"] = snap.Latest;
                cleanPayload["AmdSmu"] = snap.AmdSmu;
                cleanPayload["LatencyBench"] = snap.LatencyBench;
                cleanPayload["Extremes"] = snap.Extremes;
                cleanPayload["Disks"] = snap.Disks;
                cleanPayload["Nics"] = cleanNics;
                cleanPayload["Incidents"] = cleanIncs;
                cleanPayload["MsiHub"] = snap.MsiHub;
                cleanPayload["HardwareProfile"] = snap.HardwareProfile;
                cleanPayload["CheckupReport"] = snap.CheckupReport;
                cleanPayload["AiState"] = snap.AiState;

                Dictionary<string, object> liveDoc = new Dictionary<string, object>();
                liveDoc["CapturedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                liveDoc["Pid"] = pid;
                liveDoc["ProcessName"] = procName;
                liveDoc["TaskManagerFileDescription"] = fileDesc;
                liveDoc["IsElevated"] = _isElevated;
                liveDoc["MainWindowVisible"] = _mainWindowActivelyVisible;
                liveDoc["HudWindowVisible"] = _hudActivelyVisible;
                liveDoc["WorkingSetMB"] = wsMB;
                liveDoc["PrivateCommitMB"] = privMB;
                liveDoc["Handles"] = handleCnt;
                liveDoc["Threads"] = threadCnt;
                liveDoc["TotalCpuSeconds"] = totalCpuSec;
                liveDoc["GdiObjects"] = gdiCnt;
                liveDoc["UserObjects"] = usrCnt;
                liveDoc["Payload"] = cleanPayload;

                string dumpPath = Path.Combine(_logsDir, "live_state_verify.json");
                string tmpDump = dumpPath + ".tmp";
                File.WriteAllText(tmpDump, LiteJson.Serialize(liveDoc), Encoding.UTF8);
                if (File.Exists(dumpPath))
                {
                    string bakDump = dumpPath + ".bak";
                    File.Replace(tmpDump, dumpPath, bakDump, true);
                    try { if (File.Exists(bakDump)) File.Delete(bakDump); } catch { }
                }
                else
                {
                    File.Move(tmpDump, dumpPath);
                }
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(_logsDir, "live_dump_error.txt"), ex.ToString(), Encoding.UTF8); } catch { }
            }
        }

        private void RequestExitApplication()
        {
            _disposing = true;
            try { if (_trayIcon != null) _trayIcon.Visible = false; } catch { }
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (Interlocked.Exchange(ref _disposeOnce, 1) == 1)
            {
                base.Dispose(disposing);
                return;
            }
            _disposing = true;

            if (disposing)
            {
                if (_fastTimer != null)
                {
                    try { _fastTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch { }
                    _fastTimer.Dispose();
                }
                try { _fastTickIdleEvt.WaitOne(2500); } catch { }
                try { _slowTickIdleEvt.WaitOne(2500); } catch { }

                if (_showWindowWaitReg != null) { try { _showWindowWaitReg.Unregister(null); } catch { } }
                if (_exitWaitReg != null) { try { _exitWaitReg.Unregister(null); } catch { } }
                if (_dumpLiveWaitReg != null) { try { _dumpLiveWaitReg.Unregister(null); } catch { } }
                if (_triggerAiWaitReg != null) { try { _triggerAiWaitReg.Unregister(null); } catch { } }

                if (_kernelWatcher != null) _kernelWatcher.Dispose();
                if (_mainForm != null && !_mainForm.IsDisposed) { try { _mainForm.Close(); _mainForm.Dispose(); } catch { } }
                if (_hudForm != null && !_hudForm.IsDisposed) { try { _hudForm.Close(); _hudForm.Dispose(); } catch { } }
                if (_trayIcon != null) { try { _trayIcon.Visible = false; _trayIcon.Dispose(); } catch { } }
                if (_iconHealthy != null) _iconHealthy.Dispose();
                if (_iconWarn != null) _iconWarn.Dispose();
                if (_marshalAndHotkeyControl != null) _marshalAndHotkeyControl.Dispose();
                if (_fast != null) _fast.Dispose();
                _fastTickIdleEvt.Close();
                _slowTickIdleEvt.Close();
            }
            base.Dispose(disposing);
        }
    }
}
