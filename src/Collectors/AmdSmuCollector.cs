using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace PulseGuard
{
    public class AmdSmuCollector
    {
        private const string CliDir = @"C:\Program Files\AMD\RyzenMasterSDK\AMDRyzenMasterCLI\bin-prebuilt";
        private const ulong StaleTimeoutMs = 45000UL;
        private readonly string _cliExe;
        private readonly object _sync = new object();
        private AmdSmuInfo _cached = new AmdSmuInfo();
        private AmdSmuInfo _staticMemTimings;
        private int _busy;

        public AmdSmuCollector()
        {
            _cliExe = Path.Combine(CliDir, "AMDRyzenMasterCLI.exe");
            _cached.Available = false;
            _cached.UclkRatioText = "待提权读取";
        }

        public AmdSmuInfo GetSnapshot()
        {
            lock (_sync)
            {
                AmdSmuInfo snap = _cached.Clone();
                if (snap.Available)
                {
                    ulong now = NativeInterop.GetTickCount64();
                    if (snap.LastSuccessTick64 == 0UL || (now - snap.LastSuccessTick64) > StaleTimeoutMs)
                    {
                        // Expire only dynamic thermal/voltage readings after 45s; static boot frequencies (MemClkMHz / UclkMHz / FclkMHz) remain valid for the session
                        snap.Available = false;
                        snap.HasTemp = false;
                        snap.CpuTempC = 0.0;
                        snap.HasCoreVolt = false;
                        snap.CpuCoreVoltV = 0.0;
                        snap.HasSocVolt = false;
                        snap.CpuSocVoltV = 0.0;
                    }
                }
                return snap;
            }
        }

        public void RefreshAsyncIfIdle(bool isElevated, Func<bool> stillVisibleGate)
        {
            if (!isElevated || !File.Exists(_cliExe)) return;
            if (stillVisibleGate != null && !stillVisibleGate()) return;
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (stillVisibleGate != null && !stillVisibleGate()) return;
                    RefreshBlocking(isElevated, stillVisibleGate);
                }
                finally
                {
                    Interlocked.Exchange(ref _busy, 0);
                }
            });
        }

        public AmdSmuInfo RefreshBlocking(bool isElevated)
        {
            return RefreshBlocking(isElevated, null);
        }

        public AmdSmuInfo RefreshBlocking(bool isElevated, Func<bool> stillVisibleGate)
        {
            if (!isElevated || !File.Exists(_cliExe))
            {
                return GetSnapshot();
            }

            // Parse into a fresh object so failed/partial CLI runs never recycle stale temperatures!
            AmdSmuInfo fresh = new AmdSmuInfo();
            fresh.UclkRatioText = "未知";
            try
            {
                if (_staticMemTimings == null)
                {
                    if (stillVisibleGate != null && !stillVisibleGate()) return GetSnapshot();
                    int memCode;
                    string memOut = RunCliSafe("-a GetMemInfo", 3000, out memCode);
                    if (memCode == 0 && !string.IsNullOrEmpty(memOut))
                    {
                        AmdSmuInfo memParsed = new AmdSmuInfo();
                        ParseMemInfo(memOut, memParsed);
                        if (memParsed.Tcl > 0 || memParsed.MemClkMHz > 0)
                        {
                            _staticMemTimings = memParsed;
                        }
                    }
                }

                if (_staticMemTimings != null)
                {
                    CopyMemTimings(_staticMemTimings, fresh);
                }

                if (stillVisibleGate != null && !stillVisibleGate()) return GetSnapshot();
                int pmCode;
                string pmOut = RunCliSafe("-a GetPMTableData", 3000, out pmCode);
                if (pmCode == 0 && !string.IsNullOrEmpty(pmOut))
                {
                    ParsePmTable(pmOut, fresh);
                    if (fresh.HasTemp || fresh.HasCoreVolt || fresh.UclkMHz > 0)
                    {
                        fresh.Available = true;
                        fresh.LastSuccessTick64 = NativeInterop.GetTickCount64();
                        fresh.LastUpdated = DateTime.Now.ToString("HH:mm:ss");
                        lock (_sync)
                        {
                            _cached = fresh;
                        }
                        return fresh.Clone();
                    }
                }
            }
            catch { }

            return GetSnapshot();
        }

        private static void CopyMemTimings(AmdSmuInfo src, AmdSmuInfo dst)
        {
            dst.MemClkMHz = src.MemClkMHz;
            dst.Tcl = src.Tcl;
            dst.Trcdrd = src.Trcdrd;
            dst.Trcdwr = src.Trcdwr;
            dst.Trp = src.Trp;
            dst.Tras = src.Tras;
            dst.Trc = src.Trc;
            dst.Trfc = src.Trfc;
            dst.Tfaw = src.Tfaw;
            dst.GearDownMode = src.GearDownMode;
            dst.CommandRate = src.CommandRate;
            dst.TimingsSummary = src.TimingsSummary;
        }

        private string RunCliSafe(string args, int timeoutMs, out int exitCode)
        {
            exitCode = -1;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(_cliExe, args);
                psi.WorkingDirectory = CliDir;
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    System.Text.StringBuilder outSb = new System.Text.StringBuilder();
                    using (ManualResetEvent outDone = new ManualResetEvent(false))
                    using (ManualResetEvent errDone = new ManualResetEvent(false))
                    {
                        p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                        {
                            if (e.Data == null) { try { outDone.Set(); } catch { } }
                            else
                            {
                                lock (outSb)
                                {
                                    if (outSb.Length < 65536) outSb.AppendLine(e.Data);
                                }
                            }
                        };
                        p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                        {
                            if (e.Data == null) { try { errDone.Set(); } catch { } }
                        };

                        if (!p.Start()) return "";
                        p.BeginOutputReadLine();
                        p.BeginErrorReadLine();

                        if (!p.WaitForExit(timeoutMs))
                        {
                            try { p.Kill(); } catch { }
                            return "";
                        }
                        outDone.WaitOne(250);
                        errDone.WaitOne(120);
                        exitCode = p.ExitCode;
                        lock (outSb) { return outSb.ToString(); }
                    }
                }
            }
            catch
            {
                return "";
            }
        }

        private static void ParseMemInfo(string text, AmdSmuInfo info)
        {
            string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim();
                int iv;
                if (TryExtractLeadingIntAfterColon(ln, "Memory clock:", out iv)) info.MemClkMHz = iv;
                else if (TryExtractLeadingIntAfterColon(ln, "Tcl:", out iv)) info.Tcl = iv;
                else if (TryExtractLeadingIntAfterColon(ln, "Trcdrd:", out iv)) info.Trcdrd = iv;
                else if (TryExtractLeadingIntAfterColon(ln, "Trcdwr:", out iv)) info.Trcdwr = iv;
                else if (TryExtractLeadingIntAfterColon(ln, "Trp:", out iv)) info.Trp = iv;
                else if (TryExtractLeadingIntAfterColon(ln, "Tras:", out iv)) info.Tras = iv;
                else if (TryExtractLeadingIntAfterColon(ln, "Trc:", out iv)) info.Trc = iv;
                else if (TryExtractLeadingIntAfterColon(ln, "Trfc:", out iv)) info.Trfc = iv;
                else if (TryExtractLeadingIntAfterColon(ln, "Tfaw:", out iv)) info.Tfaw = iv;
                else if (ln.StartsWith("GearDownEn:", StringComparison.OrdinalIgnoreCase))
                    info.GearDownMode = ln.Substring(11).Trim();
                else if (ln.StartsWith("Cmd2t:", StringComparison.OrdinalIgnoreCase))
                    info.CommandRate = ln.Substring(6).Replace("Command Rate", "").Trim();
            }
            if (info.Tcl > 0)
            {
                info.TimingsSummary = string.Format("CL{0}-{1}-{2}-{3} (tRC {4}, tRFC {5}, {6}, GDM {7})",
                    info.Tcl, info.Trcdrd, info.Trp, info.Tras, info.Trc, info.Trfc,
                    string.IsNullOrEmpty(info.CommandRate) ? "1T" : info.CommandRate,
                    string.IsNullOrEmpty(info.GearDownMode) ? "Auto" : info.GearDownMode);
            }
        }

        private static void ParsePmTable(string text, AmdSmuInfo info)
        {
            string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim();
                double dv;
                if (TryExtractDoubleFromLine(ln, "GetCurrentTemperature", out dv) && dv > 0.0 && dv < 130.0)
                {
                    info.CpuTempC = Math.Round(dv, 1);
                    info.HasTemp = true;
                }
                else if (TryExtractDoubleFromLine(ln, "cHTC Current Value:", out dv) && !info.HasTemp && dv > 0.0 && dv < 130.0)
                {
                    info.CpuTempC = Math.Round(dv, 1);
                    info.HasTemp = true;
                }
                else if (TryExtractDoubleFromLine(ln, "GetPeakCore(s)Voltage", out dv) && !ln.Contains("_1") && dv > 0.2 && dv < 2.0)
                {
                    info.CpuCoreVoltV = Math.Round(dv, 3);
                    info.HasCoreVolt = true;
                }
                else if (TryExtractDoubleFromLine(ln, "GetSOCTelemetryVoltage", out dv) && dv > 0.3 && dv < 1.6)
                {
                    info.CpuSocVoltV = Math.Round(dv, 3);
                    info.HasSocVolt = true;
                }
                else if (TryExtractDoubleFromLine(ln, "GetVDDCR_SOC", out dv) && !info.HasSocVolt && dv > 0.3 && dv < 1.6)
                {
                    info.CpuSocVoltV = Math.Round(dv, 3);
                    info.HasSocVolt = true;
                }
                else if (TryExtractDoubleFromLine(ln, "P0 Memory Clock Frequency", out dv) && dv > 100 && dv < 10000)
                {
                    info.MemClkMHz = Math.Round(dv, 0);
                }
                else if (TryExtractDoubleFromLine(ln, "P0 UCLK Frequency", out dv) && dv > 100 && dv < 10000)
                {
                    info.UclkMHz = Math.Round(dv, 0);
                }
                else if (TryExtractDoubleFromLine(ln, "P0 Fabric Clock Frequency", out dv) && dv > 100 && dv < 5000)
                {
                    info.FclkMHz = Math.Round(dv, 0);
                }
                else if (TryExtractDoubleFromLine(ln, "Fabric Clock Frequency", out dv) && dv > 100 && dv < 5000 && info.FclkMHz <= 0)
                {
                    info.FclkMHz = Math.Round(dv, 0);
                }
                else if (TryExtractDoubleFromLine(ln, "PPT Current Limit", out dv) && dv >= 0) info.PptLimitW = Math.Round(dv, 0);
                else if (TryExtractDoubleFromLine(ln, "PPT Current Value", out dv) && dv >= 0) info.PptValueW = Math.Round(dv, 1);
                else if (TryExtractDoubleFromLine(ln, "TDC Current Limit", out dv) && !ln.Contains("CCD") && !ln.Contains("SOC") && dv >= 0) info.TdcLimitA = Math.Round(dv, 0);
                else if (TryExtractDoubleFromLine(ln, "TDC Current Value", out dv) && !ln.Contains("CCD") && !ln.Contains("SOC") && !ln.Contains("_1") && dv >= 0) info.TdcValueA = Math.Round(dv, 1);
                else if (TryExtractDoubleFromLine(ln, "EDC Current Limit", out dv) && !ln.Contains("CCD") && !ln.Contains("SOC") && dv >= 0) info.EdcLimitA = Math.Round(dv, 0);
                else if (TryExtractDoubleFromLine(ln, "EDC Current Value", out dv) && !ln.Contains("CCD") && !ln.Contains("SOC") && !ln.Contains("_1") && dv >= 0) info.EdcValueA = Math.Round(dv, 1);
            }

            if (info.MemClkMHz > 0 && info.UclkMHz > 0)
            {
                double ratio = info.MemClkMHz / info.UclkMHz;
                if (Math.Abs(ratio - 1.0) < 0.06)
                {
                    info.UclkRatioText = string.Format("1:1 同频 ({0:0}={1:0} MHz)", info.UclkMHz, info.MemClkMHz);
                    info.IsUclkOneToOne = true;
                }
                else if (Math.Abs(ratio - 2.0) < 0.12)
                {
                    info.UclkRatioText = string.Format("1:2 分频 (UCLK {0:0} / MCLK {1:0} MHz)", info.UclkMHz, info.MemClkMHz);
                    info.IsUclkOneToOne = false;
                }
                else
                {
                    info.UclkRatioText = string.Format("UCLK {0:0} / MCLK {1:0} MHz", info.UclkMHz, info.MemClkMHz);
                    info.IsUclkOneToOne = false;
                }
            }
        }

        private static bool TryExtractLeadingIntAfterColon(string line, string prefix, out int val)
        {
            val = 0;
            if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            string rest = line.Substring(prefix.Length).Trim();
            string[] parts = rest.Split(' ');
            if (parts.Length > 0 && int.TryParse(parts[0], out val)) return true;
            return false;
        }

        private static bool TryExtractDoubleFromLine(string line, string marker, out double val)
        {
            val = 0.0;
            if (line.IndexOf(marker, StringComparison.OrdinalIgnoreCase) < 0) return false;
            char[] chars = line.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] == '.')
                {
                    bool prevDigit = (i > 0 && char.IsDigit(chars[i - 1]));
                    bool nextDigit = (i + 1 < chars.Length && char.IsDigit(chars[i + 1]));
                    if (!(prevDigit && nextDigit)) chars[i] = ' ';
                }
                else if (chars[i] == ':')
                {
                    chars[i] = ' ';
                }
            }
            string[] tokens = new string(chars).Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = tokens.Length - 1; i >= 0; i--)
            {
                double parsed;
                if (double.TryParse(tokens[i], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                    && !double.IsNaN(parsed) && !double.IsInfinity(parsed))
                {
                    val = parsed;
                    return true;
                }
            }
            return false;
        }
    }
}
