using System;
using System.Diagnostics.Eventing.Reader;

namespace PulseGuard
{
    public class KernelEventWatcher : IDisposable
    {
        private EventLogWatcher _watcher;
        private volatile bool _disposed;
        public event Action<string, int, int, string> OnHardwareKernelEvent;

        public void Start()
        {
            if (_disposed) return;
            EventLogWatcher created = null;
            try
            {
                string xpath = "*[System[(Level=1 or Level=2 or Level=3) and Provider[@Name='Microsoft-Windows-WHEA-Logger' or @Name='nvlddmkm' or @Name='Display' or @Name='stornvme' or @Name='disk' or @Name='Microsoft-Windows-Kernel-Power' or @Name='rt640x64']]]";
                EventLogQuery query = new EventLogQuery("System", PathType.LogName, xpath);
                created = new EventLogWatcher(query);
                created.EventRecordWritten += HandleEventRecordWritten;
                created.Enabled = true;
                _watcher = created;
                created = null;
            }
            catch
            {
                if (created != null)
                {
                    try { created.Dispose(); } catch { }
                }
            }
        }

        private void HandleEventRecordWritten(object sender, EventRecordWrittenEventArgs e)
        {
            if (e == null || e.EventRecord == null) return;
            try
            {
                // Always take ownership and dispose EventRecord even if shutting down
                using (EventRecord rec = e.EventRecord)
                {
                    if (_disposed) return;
                    string provider = rec.ProviderName ?? "System";
                    int eventId = rec.Id;
                    int level = rec.Level.HasValue ? (int)rec.Level.Value : 3;
                    string desc = "";
                    try { desc = rec.FormatDescription() ?? ""; } catch { }
                    Action<string, int, int, string> handler = OnHardwareKernelEvent;
                    if (handler != null && !_disposed)
                    {
                        handler(provider, eventId, level, desc);
                    }
                }
            }
            catch { }
        }

        public void Dispose()
        {
            _disposed = true;
            EventLogWatcher w = _watcher;
            _watcher = null;
            if (w != null)
            {
                try
                {
                    w.Enabled = false;
                    w.EventRecordWritten -= HandleEventRecordWritten;
                    w.Dispose();
                }
                catch { }
            }
        }
    }
}
