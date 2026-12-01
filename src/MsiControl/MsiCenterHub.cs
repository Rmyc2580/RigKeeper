using System;
using System.Runtime.InteropServices;

namespace PulseGuard
{
    public class MsiCenterHub
    {
        private const string GUID_POWER_SAVER = "a1841308-3541-4fab-bc81-f71556f20b4a";
        private const string GUID_BALANCED = "381b4222-f694-41f0-9685-ff5bb260df2e";
        private const string GUID_HIGH_PERF = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

        private readonly object _sync = new object();
        private string _confirmedScenario = "Balanced";
        private string _cachedSchemeGuid = GUID_BALANCED;
        private string _cachedSchemeName = "平衡";
        private bool _cachedMsiServiceRunning;
        private ulong _lastRefreshTick64;

        public MsiCenterHub(string logsDir)
        {
            SyncConfirmedScenarioFromOs();
        }

        public static bool IsMsiCenterServiceRunning()
        {
            IntPtr hScm = IntPtr.Zero;
            IntPtr hSvc = IntPtr.Zero;
            try
            {
                hScm = NativeInterop.OpenSCManagerW(null, null, NativeInterop.SC_MANAGER_CONNECT);
                if (hScm == IntPtr.Zero) return false;
                hSvc = NativeInterop.OpenServiceW(hScm, "MSI_Center_Service", NativeInterop.SERVICE_QUERY_STATUS);
                if (hSvc == IntPtr.Zero) return false;
                NativeInterop.SERVICE_STATUS st;
                return NativeInterop.QueryServiceStatus(hSvc, out st) && st.dwCurrentState == NativeInterop.SERVICE_RUNNING;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (hSvc != IntPtr.Zero) NativeInterop.CloseServiceHandle(hSvc);
                if (hScm != IntPtr.Zero) NativeInterop.CloseServiceHandle(hScm);
            }
        }

        private void SyncConfirmedScenarioFromOs()
        {
            bool svcRun = IsMsiCenterServiceRunning();
            string guid, name;
            bool ok = TryReadActivePowerSchemeNative(out guid, out name);
            lock (_sync)
            {
                _cachedMsiServiceRunning = svcRun;
                if (ok)
                {
                    _cachedSchemeGuid = guid;
                    _cachedSchemeName = name;
                    _confirmedScenario = DeriveScenarioFromGuid(guid);
                }
                _lastRefreshTick64 = NativeInterop.GetTickCount64();
            }
        }

        private static string DeriveScenarioFromGuid(string guid)
        {
            if (string.Equals(guid, GUID_POWER_SAVER, StringComparison.OrdinalIgnoreCase))
                return "Silent";
            if (string.Equals(guid, GUID_HIGH_PERF, StringComparison.OrdinalIgnoreCase))
                return "Extreme";
            return "Balanced";
        }

        public MsiHubStatus GetStatus(AppConfig cfg)
        {
            ulong now = NativeInterop.GetTickCount64();
            bool needSync;
            lock (_sync)
            {
                needSync = (_lastRefreshTick64 == 0UL || (now - _lastRefreshTick64) > 15000UL);
            }
            if (needSync)
            {
                SyncConfirmedScenarioFromOs();
            }

            lock (_sync)
            {
                MsiHubStatus st = new MsiHubStatus();
                st.MsiCenterServiceRunning = _cachedMsiServiceRunning;
                st.ControlMode = _cachedMsiServiceRunning ? "MSI Center 服务协同中" : "系统原生电源档位直控";
                st.ActivePowerSchemeGuid = _cachedSchemeGuid;
                st.ActivePowerSchemeName = _cachedSchemeName;
                st.ActiveScenario = _confirmedScenario;
                st.AutoGameBoost = cfg != null && cfg.AutoGameScenario;
                return st;
            }
        }

        public string ApplyUserScenario(string scenario, AppConfig cfg, out bool confirmedChanged)
        {
            confirmedChanged = false;
            string targetGuid = GUID_BALANCED;
            if (string.Equals(scenario, "Silent", StringComparison.OrdinalIgnoreCase))
            {
                targetGuid = GUID_POWER_SAVER;
            }
            else if (string.Equals(scenario, "Extreme", StringComparison.OrdinalIgnoreCase))
            {
                targetGuid = GUID_HIGH_PERF;
            }

            return ApplyPowerSchemeByGuid(targetGuid, cfg, true, out confirmedChanged);
        }

        public string ApplyPowerSchemeByGuid(string targetGuid, AppConfig cfg, bool updatePreferred, out bool confirmedChanged)
        {
            confirmedChanged = false;
            if (string.IsNullOrEmpty(targetGuid)) targetGuid = GUID_BALANCED;

            string prevGuid;
            lock (_sync) { prevGuid = _cachedSchemeGuid; }

            Guid parsedTarget;
            try { parsedTarget = new Guid(targetGuid); }
            catch { parsedTarget = new Guid(GUID_BALANCED); targetGuid = GUID_BALANCED; }

            bool setOk = (NativeInterop.PowerSetActiveScheme(IntPtr.Zero, ref parsedTarget) == 0u);

            string readGuid, readName;
            bool readOk = TryReadActivePowerSchemeNative(out readGuid, out readName);
            string curScenario;
            string curName;
            lock (_sync)
            {
                if (readOk)
                {
                    _cachedSchemeGuid = readGuid;
                    _cachedSchemeName = readName;
                    _confirmedScenario = DeriveScenarioFromGuid(readGuid);
                }
                _lastRefreshTick64 = NativeInterop.GetTickCount64();
                curScenario = _confirmedScenario;
                curName = _cachedSchemeName;
            }

            if (setOk && readOk && string.Equals(readGuid, targetGuid, StringComparison.OrdinalIgnoreCase))
            {
                if (updatePreferred && cfg != null) cfg.PreferredScenario = curScenario;
                confirmedChanged = !string.Equals(prevGuid, readGuid, StringComparison.OrdinalIgnoreCase);
                return string.Format("电源档位已确认: [{0}] ({1})", FormatScenarioCn(curScenario), curName);
            }
            return string.Format("未切换目标档位，当前生效: [{0}] ({1})", FormatScenarioCn(curScenario), curName);
        }

        private static string FormatScenarioCn(string s)
        {
            if (string.Equals(s, "Silent", StringComparison.OrdinalIgnoreCase)) return "静音节能";
            if (string.Equals(s, "Extreme", StringComparison.OrdinalIgnoreCase)) return "狂暴性能";
            return "均衡推荐";
        }

        private static bool TryReadActivePowerSchemeNative(out string guidStr, out string friendlyName)
        {
            guidStr = "";
            friendlyName = "";
            IntPtr pGuid = IntPtr.Zero;
            try
            {
                if (NativeInterop.PowerGetActiveScheme(IntPtr.Zero, out pGuid) != 0u || pGuid == IntPtr.Zero)
                    return false;

                Guid activeGuid = (Guid)Marshal.PtrToStructure(pGuid, typeof(Guid));
                guidStr = activeGuid.ToString("D");

                uint bufSize = 0;
                NativeInterop.PowerReadFriendlyName(IntPtr.Zero, ref activeGuid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref bufSize);
                if (bufSize > 0 && bufSize <= 2048)
                {
                    IntPtr pName = Marshal.AllocHGlobal((int)bufSize + 4);
                    try
                    {
                        if (NativeInterop.PowerReadFriendlyName(IntPtr.Zero, ref activeGuid, IntPtr.Zero, IntPtr.Zero, pName, ref bufSize) == 0u)
                        {
                            friendlyName = Marshal.PtrToStringUni(pName) ?? "";
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(pName);
                    }
                }
                if (string.IsNullOrEmpty(friendlyName))
                {
                    if (string.Equals(guidStr, GUID_POWER_SAVER, StringComparison.OrdinalIgnoreCase)) friendlyName = "节能";
                    else if (string.Equals(guidStr, GUID_HIGH_PERF, StringComparison.OrdinalIgnoreCase)) friendlyName = "高性能";
                    else if (string.Equals(guidStr, GUID_BALANCED, StringComparison.OrdinalIgnoreCase)) friendlyName = "平衡";
                    else friendlyName = guidStr;
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (pGuid != IntPtr.Zero) NativeInterop.LocalFree(pGuid);
            }
        }
    }
}
