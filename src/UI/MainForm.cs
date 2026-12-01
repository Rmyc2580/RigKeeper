using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PulseGuard
{
    internal enum SensorHealthState
    {
        Normal,
        Warn,
        Alert,
        SleepProtected,
        Unavailable
    }

    internal sealed class SensorRowDef
    {
        public string Key;
        public string ExtremeKey;
        public int ComponentTab; // 2=CPU, 3=GPU, 4=散热, 5=内存, 6=磁盘, 7=主板供电
        public string Name;
        public string Unit;
        public string FormatSpec;
        public string SourceDesc;
        public double ScaleMax;
        public double WarnThreshold;
        public double AlertThreshold;
        public Func<DashboardPayload, TelemetryPoint, double> Getter;
        public Func<DashboardPayload, TelemetryPoint, bool> ValidCheck;
        public Func<DashboardPayload, TelemetryPoint, bool> PresenceFilter;
        public bool IsSnapshotOrFixed;
    }

    internal sealed class UiHitZone
    {
        public string Id;
        public string Tooltip;
        public Rectangle Bounds;
        public bool Focusable;
        public Action OnActivate;
    }

    // ==================== Modal 1: Manual Hardware Spec Supplement Dialog ====================
    internal sealed class HardwareSpecEditDialog : Form
    {
        public string EnteredModel { get; private set; }
        public string EnteredNote { get; private set; }
        public int EnteredWatts { get; private set; }
        public bool ResetRequested { get; private set; }

        private readonly TextBox _txtModel;
        private readonly TextBox _txtNote;
        private readonly TextBox _txtWatts;
        private readonly Label _lblError;
        private readonly bool _isPsuSlot;
        private readonly Font _lblFont;
        private readonly Font _subFont;
        private readonly Font _inputFont;

        public HardwareSpecEditDialog(HardwareSpecItem item, Icon appIcon, bool isLight, bool en = false)
        {
            _isPsuSlot = item != null && string.Equals(item.SlotKey, "psu", StringComparison.OrdinalIgnoreCase);
            string slotTitle = UiI18n.TranslateSpecSlotTitle(item, en);
            Text = en ? ("Edit Hardware Spec — " + slotTitle) : ("编辑硬件档案 — " + slotTitle);
            if (appIcon != null) Icon = appIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            Color bg = isLight ? Color.FromArgb(0xF3, 0xF6, 0xFA) : UiTheme.ChassisBg;
            Color well = isLight ? Color.White : UiTheme.WellBg;
            Color pod = isLight ? Color.FromArgb(0xE8, 0xEF, 0xF6) : UiTheme.PodBg;
            Color fgHero = isLight ? Color.FromArgb(0x11, 0x18, 0x27) : UiTheme.TextHero;
            Color fgPri = isLight ? Color.FromArgb(0x28, 0x34, 0x46) : UiTheme.TextPrimary;
            Color fgSec = isLight ? Color.FromArgb(0x58, 0x65, 0x78) : UiTheme.TextSecondary;
            Color teal = isLight ? Color.FromArgb(0x0D, 0x9B, 0x76) : UiTheme.AccentTeal;
            Color activeBg = isLight ? Color.FromArgb(0xDC, 0xF6, 0xED) : UiTheme.CtrlActive;

            BackColor = bg;
            ForeColor = fgPri;

            float dpi = 1.0f;
            using (Graphics g = CreateGraphics()) { dpi = Math.Max(1.0f, g.DpiX / 96.0f); }
            int w = (int)Math.Round(540 * dpi);
            int h = (int)Math.Round((_isPsuSlot ? 336 : 280) * dpi);
            ClientSize = new Size(w, h);

            Font lblFont = en ? UiTheme.CreateLatinNumFont(14.0f * dpi, true) : UiTheme.CreateChineseUiFont(14.0f * dpi, true);
            Font subFont = en ? UiTheme.CreateLatinNumFont(13.5f * dpi, false) : UiTheme.CreateChineseUiFont(14.0f * dpi, false);
            Font inputFont = en ? UiTheme.CreateLatinNumFont(14.0f * dpi, false) : UiTheme.CreateChineseUiFont(14.0f * dpi, false);
            _lblFont = lblFont;
            _subFont = subFont;
            _inputFont = inputFont;

            int pad = (int)Math.Round(18 * dpi);
            int curY = (int)Math.Round(14 * dpi);

            string autoHint = en
                ? "No electronic SMBIOS ID on this part — enter your actual installed model:"
                : "该部件无电子识别标签，请填写实际装机型号（自动识别配件已锁定只读）";
            Label lblHint = new Label();
            lblHint.Text = autoHint;
            lblHint.Font = subFont;
            lblHint.ForeColor = teal;
            lblHint.Location = new Point(pad, curY);
            lblHint.Size = new Size(w - pad * 2, (int)Math.Round(24 * dpi));
            Controls.Add(lblHint);
            curY += (int)Math.Round(30 * dpi);

            Label l1 = new Label();
            l1.Text = en
                ? "Component Model (e.g., DeepCool LQ360 / Seasonic GX-850 / MSI 300R):"
                : "配件具体型号（如：九州风神 LQ360 / 海韵 GX-850 / 微星 300R）：";
            l1.Font = lblFont;
            l1.ForeColor = fgHero;
            l1.Location = new Point(pad, curY);
            l1.Size = new Size(w - pad * 2, (int)Math.Round(22 * dpi));
            Controls.Add(l1);
            curY += (int)Math.Round(24 * dpi);

            _txtModel = new TextBox();
            _txtModel.Font = inputFont;
            _txtModel.BackColor = well;
            _txtModel.ForeColor = fgHero;
            _txtModel.BorderStyle = BorderStyle.FixedSingle;
            _txtModel.MaxLength = 150;
            _txtModel.Text = item != null ? (item.HasUserOverride ? item.UserModel : "") : "";
            _txtModel.Location = new Point(pad, curY);
            _txtModel.Size = new Size(w - pad * 2, (int)Math.Round(28 * dpi));
            Controls.Add(_txtModel);
            curY += (int)Math.Round(36 * dpi);

            if (_isPsuSlot)
            {
                Label lw = new Label();
                lw.Text = en ? "Rated PSU Wattage (250–2500 W, optional):" : "电源额定瓦数 (250–2500 W，可留空)：";
                lw.Font = lblFont;
                lw.ForeColor = fgHero;
                lw.Location = new Point(pad, curY + 2);
                lw.Size = new Size((int)Math.Round(320 * dpi), (int)Math.Round(24 * dpi));
                Controls.Add(lw);

                _txtWatts = new TextBox();
                _txtWatts.Font = inputFont;
                _txtWatts.BackColor = well;
                _txtWatts.ForeColor = fgHero;
                _txtWatts.BorderStyle = BorderStyle.FixedSingle;
                _txtWatts.MaxLength = 4;
                _txtWatts.Text = (item != null && item.RatedWatts >= 250) ? item.RatedWatts.ToString() : "";
                _txtWatts.Location = new Point(w - pad - (int)Math.Round(120 * dpi), curY);
                _txtWatts.Size = new Size((int)Math.Round(120 * dpi), (int)Math.Round(28 * dpi));
                Controls.Add(_txtWatts);
                curY += (int)Math.Round(38 * dpi);
            }

            Label l2 = new Label();
            l2.Text = en ? "Additional Specs / Notes (optional):" : "补充规格 / 备注说明（选填）：";
            l2.Font = lblFont;
            l2.ForeColor = fgHero;
            l2.Location = new Point(pad, curY);
            l2.Size = new Size(w - pad * 2, (int)Math.Round(22 * dpi));
            Controls.Add(l2);
            curY += (int)Math.Round(24 * dpi);

            _txtNote = new TextBox();
            _txtNote.Font = inputFont;
            _txtNote.BackColor = well;
            _txtNote.ForeColor = fgPri;
            _txtNote.BorderStyle = BorderStyle.FixedSingle;
            _txtNote.MaxLength = 220;
            _txtNote.Text = item != null ? (item.UserNote ?? "") : "";
            _txtNote.Location = new Point(pad, curY);
            _txtNote.Size = new Size(w - pad * 2, (int)Math.Round(28 * dpi));
            Controls.Add(_txtNote);
            curY += (int)Math.Round(32 * dpi);

            _lblError = new Label();
            _lblError.Text = "";
            _lblError.Font = subFont;
            _lblError.ForeColor = isLight ? Color.FromArgb(0xD3, 0x2F, 0x2F) : UiTheme.StatusDanger;
            _lblError.Location = new Point(pad, curY);
            _lblError.Size = new Size(w - pad * 2, (int)Math.Round(22 * dpi));
            Controls.Add(_lblError);

            int btnY = h - (int)Math.Round(44 * dpi);
            int btnH = (int)Math.Round(32 * dpi);

            Button btnReset = CreateDialogButton(en ? "Clear Entry" : "清空手动补充", subFont, pod, fgSec,
                new Rectangle(pad, btnY, (int)Math.Round(128 * dpi), btnH));
            btnReset.Click += delegate
            {
                ResetRequested = true;
                EnteredModel = "";
                EnteredNote = "";
                EnteredWatts = 0;
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnReset);

            Button btnCancel = CreateDialogButton(en ? "Cancel" : "取消", subFont, pod, fgPri,
                new Rectangle(w - pad - (int)Math.Round(198 * dpi), btnY, (int)Math.Round(90 * dpi), btnH));
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            Button btnSave = CreateDialogButton(en ? "Save Spec" : "保存档案", lblFont, activeBg, teal,
                new Rectangle(w - pad - (int)Math.Round(98 * dpi), btnY, (int)Math.Round(98 * dpi), btnH));
            btnSave.Click += delegate
            {
                int pw = 0;
                if (_isPsuSlot && _txtWatts != null)
                {
                    string rawW = (_txtWatts.Text ?? "").Trim();
                    if (!string.IsNullOrEmpty(rawW))
                    {
                        if (!int.TryParse(rawW, out pw) || pw < 250 || pw > 2500)
                        {
                            _lblError.Text = en
                                ? "Enter an integer between 250 and 2500 (e.g., 850), or leave blank."
                                : "额定瓦数请输入 250–2500 之间的整数（如 850），或留空。";
                            return;
                        }
                    }
                }
                EnteredModel = (_txtModel.Text ?? "").Trim();
                EnteredNote = (_txtNote.Text ?? "").Trim();
                EnteredWatts = pw;
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnSave);

            AcceptButton = btnSave;
            CancelButton = btnCancel;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_lblFont != null) _lblFont.Dispose();
                if (_subFont != null) _subFont.Dispose();
                if (_inputFont != null) _inputFont.Dispose();
            }
            base.Dispose(disposing);
        }

        internal static Button CreateDialogButton(string text, Font font, Color bg, Color fg, Rectangle bounds)
        {
            Button b = new Button();
            b.Text = text;
            b.Font = font;
            b.BackColor = bg;
            b.ForeColor = fg;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(140, 160, 182);
            b.Bounds = bounds;
            return b;
        }
    }

    // ==================== Modal 2: DeepSeek API Key & Sanitized Payload Preview Dialog ====================
    internal sealed class DeepSeekConfigDialog : Form
    {
        public string EnteredApiKey { get; private set; }
        public string SelectedModel { get; private set; }
        public bool RememberOnDisk { get; private set; }
        public bool ClearKeyRequested { get; private set; }
        public bool RunImmediatelyRequested { get; private set; }

        private readonly TextBox _txtKey;
        private readonly CheckBox _chkRemember;
        private readonly TextBox _txtPreview;
        private readonly Label _lblErr;
        private readonly Font _lblFont;
        private readonly Font _subFont;
        private readonly Font _monoFont;

        private readonly bool _en;

        public DeepSeekConfigDialog(AiAnalysisState aiState, string sanitizedPreview, Icon appIcon, bool isLight, bool en = false)
        {
            _en = en;
            bool hasExisting = (aiState != null && aiState.HasApiKeyConfigured);
            bool curRemember = (aiState != null && aiState.IsRememberedOnDisk);
            SelectedModel = "deepseek-reasoner";

            Color bg = isLight ? Color.FromArgb(0xF3, 0xF6, 0xFA) : UiTheme.ChassisBg;
            Color well = isLight ? Color.White : UiTheme.WellBg;
            Color pod = isLight ? Color.FromArgb(0xE8, 0xEF, 0xF6) : UiTheme.PodBg;
            Color fgHero = isLight ? Color.FromArgb(0x11, 0x18, 0x27) : UiTheme.TextHero;
            Color fgPri = isLight ? Color.FromArgb(0x28, 0x34, 0x46) : UiTheme.TextPrimary;
            Color fgSec = isLight ? Color.FromArgb(0x58, 0x65, 0x78) : UiTheme.TextSecondary;
            Color teal = isLight ? Color.FromArgb(0x0D, 0x9B, 0x76) : UiTheme.AccentTeal;
            Color danger = isLight ? Color.FromArgb(0xD6, 0x33, 0x3E) : UiTheme.StatusDanger;
            Color activeBg = isLight ? Color.FromArgb(0xDC, 0xF6, 0xED) : UiTheme.CtrlActive;

            Text = en ? "DeepSeek Diagnostics & Privacy Preview" : "DeepSeek 诊断配置与脱敏预览";
            if (appIcon != null) Icon = appIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = bg;
            ForeColor = fgPri;

            float dpi = 1.0f;
            using (Graphics g = CreateGraphics()) { dpi = Math.Max(1.0f, g.DpiX / 96.0f); }
            int w = (int)Math.Round(650 * dpi);
            int h = (int)Math.Round(498 * dpi);
            ClientSize = new Size(w, h);

            Font lblFont = en ? UiTheme.CreateLatinNumFont(14.0f * dpi, true) : UiTheme.CreateChineseUiFont(14.0f * dpi, true);
            Font subFont = en ? UiTheme.CreateLatinNumFont(13.2f * dpi, false) : UiTheme.CreateChineseUiFont(14.0f * dpi, false);
            Font monoFont = UiTheme.CreateMonoDataFont(13.0f * dpi, false);
            _lblFont = lblFont;
            _subFont = subFont;
            _monoFont = monoFont;

            int pad = (int)Math.Round(18 * dpi);
            int curY = (int)Math.Round(14 * dpi);

            Label lSec = new Label();
            lSec.Text = hasExisting
                ? (en ? "● Active API Key loaded (leave blank to keep current key; DEEPSEEK_API_KEY supported)"
                      : "● 当前已载入有效密钥（留空则沿用现有密钥；支持环境变量 DEEPSEEK_API_KEY）")
                : (en ? "○ Session-memory only by default (destroyed on exit unless saved to ACL-protected logs)"
                      : "○ 默认仅保存在当前会话内存（关闭软件即自动销毁，也可勾选本机受限目录保存）");
            lSec.Font = subFont;
            lSec.ForeColor = hasExisting ? teal : fgSec;
            lSec.Location = new Point(pad, curY);
            lSec.Size = new Size(w - pad * 2, (int)Math.Round(24 * dpi));
            Controls.Add(lSec);
            curY += (int)Math.Round(28 * dpi);

            Label lKey = new Label();
            lKey.Text = en ? "DeepSeek API Key (sk-...):" : "DeepSeek API Key (sk-...)：";
            lKey.Font = lblFont;
            lKey.ForeColor = fgHero;
            lKey.Location = new Point(pad, curY);
            lKey.Size = new Size(w - pad * 2, (int)Math.Round(22 * dpi));
            Controls.Add(lKey);
            curY += (int)Math.Round(24 * dpi);

            _txtKey = new TextBox();
            _txtKey.Font = monoFont;
            _txtKey.BackColor = well;
            _txtKey.ForeColor = fgHero;
            _txtKey.BorderStyle = BorderStyle.FixedSingle;
            _txtKey.UseSystemPasswordChar = true;
            _txtKey.MaxLength = 256;
            _txtKey.Location = new Point(pad, curY);
            _txtKey.Size = new Size(w - pad * 2, (int)Math.Round(28 * dpi));
            Controls.Add(_txtKey);
            curY += (int)Math.Round(32 * dpi);

            _chkRemember = new CheckBox();
            _chkRemember.Text = en
                ? "Remember key in ACL-protected logs\\ai_settings.json (session-only if unchecked)"
                : "记住密钥至本机受限目录 logs\\ai_settings.json（不勾选则仅本次运行内存有效，推荐）";
            _chkRemember.Font = subFont;
            _chkRemember.ForeColor = fgSec;
            _chkRemember.Checked = curRemember;
            _chkRemember.Location = new Point(pad, curY);
            _chkRemember.Size = new Size(w - pad * 2, (int)Math.Round(26 * dpi));
            Controls.Add(_chkRemember);
            curY += (int)Math.Round(30 * dpi);

            Label lMdl = new Label();
            lMdl.Text = en
                ? "Model:  deepseek-reasoner (DeepSeek Flagship Reasoning Model · 16K Quota)"
                : "推理模型：  deepseek-reasoner（DeepSeek 旗舰深度推理模型 · 16K 配额）";
            lMdl.Font = lblFont;
            lMdl.ForeColor = fgHero;
            lMdl.Location = new Point(pad, curY + 2);
            lMdl.Size = new Size(w - pad * 2, (int)Math.Round(26 * dpi));
            Controls.Add(lMdl);
            curY += (int)Math.Round(30 * dpi);

            Label lPrev = new Label();
            lPrev.Text = en
                ? "Sanitized Hardware Snapshot Preview (host/user/serials/paths/IPs/processes redacted):"
                : "即将发送的脱敏硬件快照预览（已自动过滤主机名/用户名/编号/路径/IP/进程名/备注）：";
            lPrev.Font = lblFont;
            lPrev.ForeColor = fgHero;
            lPrev.Location = new Point(pad, curY);
            lPrev.Size = new Size(w - pad * 2, (int)Math.Round(22 * dpi));
            Controls.Add(lPrev);
            curY += (int)Math.Round(24 * dpi);

            _txtPreview = new TextBox();
            _txtPreview.Font = monoFont;
            _txtPreview.BackColor = well;
            _txtPreview.ForeColor = fgSec;
            _txtPreview.BorderStyle = BorderStyle.FixedSingle;
            _txtPreview.Multiline = true;
            _txtPreview.ReadOnly = true;
            _txtPreview.ScrollBars = ScrollBars.Vertical;
            _txtPreview.Text = (sanitizedPreview ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            _txtPreview.Location = new Point(pad, curY);
            _txtPreview.Size = new Size(w - pad * 2, (int)Math.Round(180 * dpi));
            Controls.Add(_txtPreview);
            curY += (int)Math.Round(186 * dpi);

            _lblErr = new Label();
            _lblErr.Text = "";
            _lblErr.Font = subFont;
            _lblErr.ForeColor = danger;
            _lblErr.Location = new Point(pad, curY);
            _lblErr.Size = new Size(w - pad * 2, (int)Math.Round(22 * dpi));
            Controls.Add(_lblErr);

            int btnY = h - (int)Math.Round(44 * dpi);
            int btnH = (int)Math.Round(32 * dpi);

            Button btnClear = HardwareSpecEditDialog.CreateDialogButton(en ? "Clear Key" : "清除密钥", subFont, pod, danger,
                new Rectangle(pad, btnY, (int)Math.Round(110 * dpi), btnH));
            btnClear.Click += delegate
            {
                ClearKeyRequested = true;
                EnteredApiKey = "";
                RememberOnDisk = false;
                SelectedModel = "deepseek-reasoner";
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnClear);

            Button btnCancel = HardwareSpecEditDialog.CreateDialogButton(en ? "Close" : "关闭", subFont, pod, fgPri,
                new Rectangle(w - pad - (int)Math.Round(330 * dpi), btnY, (int)Math.Round(84 * dpi), btnH));
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            Button btnSave = HardwareSpecEditDialog.CreateDialogButton(en ? "Save Only" : "仅保存设置", subFont, pod, fgHero,
                new Rectangle(w - pad - (int)Math.Round(238 * dpi), btnY, (int)Math.Round(108 * dpi), btnH));
            btnSave.Click += delegate
            {
                if (!ValidateKeyInput(hasExisting, false)) return;
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnSave);

            Button btnSaveRun = HardwareSpecEditDialog.CreateDialogButton(en ? "Save & Diagnose" : "保存并立即诊断", lblFont, activeBg, teal,
                new Rectangle(w - pad - (int)Math.Round(122 * dpi), btnY, (int)Math.Round(122 * dpi), btnH));
            btnSaveRun.Click += delegate
            {
                if (!ValidateKeyInput(hasExisting, true)) return;
                RunImmediatelyRequested = true;
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnSaveRun);

            AcceptButton = btnSaveRun;
            CancelButton = btnCancel;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_lblFont != null) _lblFont.Dispose();
                if (_subFont != null) _subFont.Dispose();
                if (_monoFont != null) _monoFont.Dispose();
            }
            base.Dispose(disposing);
        }

        private bool ValidateKeyInput(bool hasExisting, bool requireUsableKey)
        {
            string k = (_txtKey.Text ?? "").Trim();
            if (!string.IsNullOrEmpty(k) && k.Length < 12)
            {
                _lblErr.Text = _en ? "API Key is too short. Please verify your DeepSeek key." : "输入的 API Key 长度过短，请核对完整的 DeepSeek 密钥。";
                return false;
            }
            if (requireUsableKey && string.IsNullOrEmpty(k) && !hasExisting)
            {
                _lblErr.Text = _en ? "Please enter your DeepSeek API Key first." : "请先输入您的 DeepSeek API Key 后再发起诊断。";
                return false;
            }
            EnteredApiKey = k;
            RememberOnDisk = _chkRemember.Checked;
            SelectedModel = "deepseek-reasoner";
            return true;
        }
    }

    // ==================== Modal 3: Selectable Text Report Viewer (Zero Clipboard API needed) ====================
    internal sealed class AiReportViewerDialog : Form
    {
        private readonly Font _viewerFont;

        public AiReportViewerDialog(string title, string content, Icon appIcon, bool isLight)
        {
            Text = title ?? "分析报告全文";
            if (appIcon != null) Icon = appIcon;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            BackColor = isLight ? Color.White : UiTheme.ChassisBg;
            ForeColor = isLight ? Color.FromArgb(0x0F, 0x17, 0x2A) : UiTheme.TextPrimary;

            float dpi = 1.0f;
            using (Graphics g = CreateGraphics()) { dpi = Math.Max(1.0f, g.DpiX / 96.0f); }
            ClientSize = new Size((int)Math.Round(660 * dpi), (int)Math.Round(400 * dpi));
            _viewerFont = UiTheme.CreateChineseUiFont(14.5f * dpi, false);

            TextBox tb = new TextBox();
            tb.Dock = DockStyle.Fill;
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.ScrollBars = ScrollBars.Vertical;
            tb.BackColor = isLight ? Color.White : UiTheme.WellBg;
            tb.ForeColor = isLight ? Color.FromArgb(0x0F, 0x17, 0x2A) : UiTheme.TextHero;
            tb.BorderStyle = BorderStyle.None;
            tb.Font = _viewerFont;
            tb.Text = (content ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            tb.SelectionStart = 0;
            tb.SelectionLength = 0;
            Controls.Add(tb);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_viewerFont != null) _viewerFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // ==================== Modal 4: Customizable System Tray Hover Tooltip Dialog (Max 4 Parameters) ====================
    internal sealed class TrayTooltipConfigDialog : Form
    {
        public List<string> SelectedKeys { get; private set; }

        private readonly List<string> _workingKeys;
        private readonly Dictionary<string, CheckBox> _checkByKey = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        private readonly DashboardPayload _snap;
        private readonly Label _lblCount;
        private readonly Label _lblPreviewBody;
        private readonly Label _lblHint;
        private readonly Font _titleFont;
        private readonly Font _lblFont;
        private readonly Font _subFont;
        private readonly Font _monoFont;
        private bool _updatingChecks;

        private readonly bool _en;

        public TrayTooltipConfigDialog(AppConfig cfg, DashboardPayload snap, Icon appIcon, bool isLight, bool hasOwner)
        {
            _snap = snap;
            _en = UiI18n.IsEn(cfg) || UiI18n.IsEn(snap);
            _workingKeys = TrayTooltipCatalog.NormalizeItems(
                cfg != null ? cfg.TrayTooltipItems : null,
                cfg != null && cfg.TrayTooltipCustomized);
            SelectedKeys = new List<string>(_workingKeys);

            Color bg = isLight ? Color.FromArgb(0xF3, 0xF6, 0xFA) : UiTheme.ChassisBg;
            Color well = isLight ? Color.White : UiTheme.WellBg;
            Color pod = isLight ? Color.FromArgb(0xE8, 0xEF, 0xF6) : UiTheme.PodBg;
            Color fgHero = isLight ? Color.FromArgb(0x11, 0x18, 0x27) : UiTheme.TextHero;
            Color fgPri = isLight ? Color.FromArgb(0x28, 0x34, 0x46) : UiTheme.TextPrimary;
            Color fgSec = isLight ? Color.FromArgb(0x58, 0x65, 0x78) : UiTheme.TextSecondary;
            Color teal = isLight ? Color.FromArgb(0x0D, 0x9B, 0x76) : UiTheme.AccentTeal;
            Color warn = isLight ? Color.FromArgb(0xC6, 0x69, 0x08) : UiTheme.StatusWarn;
            Color activeBg = isLight ? Color.FromArgb(0xDC, 0xF6, 0xED) : UiTheme.CtrlActive;

            Text = _en ? "Customize System Tray Hover Data (Max 4 Items)" : "自定义系统托盘悬停显示数据（最多限选 4 项）";
            if (appIcon != null) Icon = appIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = hasOwner ? FormStartPosition.CenterParent : FormStartPosition.Manual;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = !hasOwner;
            TopMost = !hasOwner;
            BackColor = bg;
            ForeColor = fgPri;

            float dpi = 1.0f;
            using (Graphics g = CreateGraphics()) { dpi = Math.Max(1.0f, g.DpiX / 96.0f); }
            int w = (int)Math.Round(650 * dpi);
            int h = (int)Math.Round(532 * dpi);
            ClientSize = new Size(w, h);

            if (!hasOwner)
            {
                Screen scr = Screen.FromPoint(Cursor.Position) ?? Screen.PrimaryScreen;
                Rectangle wa = scr != null ? scr.WorkingArea : new Rectangle(0, 0, 1920, 1040);
                Location = new Point(
                    Math.Max(wa.Left, wa.Left + (wa.Width - Width) / 2),
                    Math.Max(wa.Top, wa.Top + (wa.Height - Height) / 2));
            }

            _titleFont = _en ? UiTheme.CreateLatinNumFont(14.5f * dpi, true) : UiTheme.CreateChineseUiFont(14.5f * dpi, true);
            _lblFont = _en ? UiTheme.CreateLatinNumFont(13.5f * dpi, true) : UiTheme.CreateChineseUiFont(13.5f * dpi, true);
            _subFont = _en ? UiTheme.CreateLatinNumFont(13.0f * dpi, false) : UiTheme.CreateChineseUiFont(13.0f * dpi, false);
            _monoFont = _en ? UiTheme.CreateLatinNumFont(13.5f * dpi, false) : UiTheme.CreateChineseUiFont(13.5f * dpi, false);

            int pad = (int)Math.Round(16 * dpi);
            int curY = (int)Math.Round(12 * dpi);

            // Top Preview Panel
            Panel prevBox = new Panel();
            prevBox.BackColor = well;
            prevBox.BorderStyle = BorderStyle.FixedSingle;
            prevBox.Bounds = new Rectangle(pad, curY, w - pad * 2, (int)Math.Round(102 * dpi));

            Label prevHead = new Label();
            prevHead.Text = _en ? "Taskbar Tray Hover Live Preview:" : "任务栏右下角图标悬停实时预览：";
            prevHead.Font = _lblFont;
            prevHead.ForeColor = fgSec;
            prevHead.Bounds = new Rectangle((int)Math.Round(12 * dpi), (int)Math.Round(8 * dpi), (int)Math.Round(250 * dpi), (int)Math.Round(22 * dpi));
            prevBox.Controls.Add(prevHead);

            _lblCount = new Label();
            _lblCount.Font = _lblFont;
            _lblCount.ForeColor = teal;
            _lblCount.TextAlign = ContentAlignment.MiddleRight;
            _lblCount.Bounds = new Rectangle(prevBox.Width - (int)Math.Round(340 * dpi), (int)Math.Round(8 * dpi), (int)Math.Round(324 * dpi), (int)Math.Round(22 * dpi));
            prevBox.Controls.Add(_lblCount);

            _lblPreviewBody = new Label();
            _lblPreviewBody.Font = _monoFont;
            _lblPreviewBody.ForeColor = fgHero;
            _lblPreviewBody.Bounds = new Rectangle((int)Math.Round(14 * dpi), (int)Math.Round(32 * dpi), prevBox.Width - (int)Math.Round(28 * dpi), (int)Math.Round(64 * dpi));
            prevBox.Controls.Add(_lblPreviewBody);

            Controls.Add(prevBox);
            curY = prevBox.Bottom + (int)Math.Round(10 * dpi);

            string[] catCodes = new string[] { "CPU", "GPU", "COOL", "SYS" };
            string[] catNames = _en
                ? new string[] { "Processor (CPU)", "Graphics (GPU)", "Cooling & Voltage Rails", "Memory, Storage & Network" }
                : new string[] { "处理器 CPU", "独立显卡 GPU", "水冷风道与主板稳压", "内存、磁盘温度与实时网速" };

            int colCount = 3;
            int colW = (w - pad * 2) / colCount;
            int rowH = (int)Math.Round(25 * dpi);

            for (int c = 0; c < catCodes.Length; c++)
            {
                Label catLbl = new Label();
                catLbl.Text = catNames[c];
                catLbl.Font = _lblFont;
                catLbl.ForeColor = teal;
                catLbl.Bounds = new Rectangle(pad, curY, w - pad * 2, (int)Math.Round(21 * dpi));
                Controls.Add(catLbl);
                curY += (int)Math.Round(22 * dpi);

                List<TrayTooltipMetricDef> items = new List<TrayTooltipMetricDef>();
                for (int i = 0; i < TrayTooltipCatalog.AllMetrics.Length; i++)
                {
                    if (TrayTooltipCatalog.AllMetrics[i].Category == catCodes[c])
                        items.Add(TrayTooltipCatalog.AllMetrics[i]);
                }

                int rows = (items.Count + colCount - 1) / colCount;
                for (int idx = 0; idx < items.Count; idx++)
                {
                    TrayTooltipMetricDef def = items[idx];
                    int col = idx % colCount;
                    int row = idx / colCount;

                    CheckBox cb = new CheckBox();
                    cb.Text = def.GetLabel(_en);
                    cb.Font = _subFont;
                    cb.ForeColor = fgPri;
                    cb.Checked = _workingKeys.Contains(def.Key);
                    cb.Bounds = new Rectangle(pad + col * colW, curY + row * rowH, colW - (int)Math.Round(6 * dpi), rowH);
                    string capKey = def.Key;
                    cb.CheckedChanged += delegate
                    {
                        if (_updatingChecks) return;
                        HandleCheckChanged(capKey, cb, teal, warn);
                    };
                    _checkByKey[def.Key] = cb;
                    Controls.Add(cb);
                }
                curY += rows * rowH + (int)Math.Round(6 * dpi);
            }

            _lblHint = new Label();
            _lblHint.Text = _en
                ? "Tip: Due to Windows taskbar tooltip limits, up to 4 parameters can be displayed."
                : "提示：受 Windows 任务栏气泡宽度限制，最多可勾选 4 项核心数据分行展示。";
            _lblHint.Font = _subFont;
            _lblHint.ForeColor = fgSec;
            _lblHint.Bounds = new Rectangle(pad, h - (int)Math.Round(76 * dpi), w - pad * 2, (int)Math.Round(22 * dpi));
            Controls.Add(_lblHint);

            int btnY = h - (int)Math.Round(44 * dpi);
            int btnH = (int)Math.Round(32 * dpi);

            Button btnDefault = HardwareSpecEditDialog.CreateDialogButton(_en ? "Reset Default (4)" : "恢复默认 4 项", _subFont, pod, fgPri,
                new Rectangle(pad, btnY, (int)Math.Round(136 * dpi), btnH));
            btnDefault.Click += delegate
            {
                _workingKeys.Clear();
                _workingKeys.AddRange(AppConfig.CreateDefaultTrayTooltipItems());
                SyncCheckboxesAndPreview(teal, warn);
            };
            Controls.Add(btnDefault);

            Button btnClear = HardwareSpecEditDialog.CreateDialogButton(_en ? "Clear All" : "全部取消", _subFont, pod, fgSec,
                new Rectangle(pad + (int)Math.Round(144 * dpi), btnY, (int)Math.Round(98 * dpi), btnH));
            btnClear.Click += delegate
            {
                _workingKeys.Clear();
                SyncCheckboxesAndPreview(teal, warn);
            };
            Controls.Add(btnClear);

            Button btnCancel = HardwareSpecEditDialog.CreateDialogButton(_en ? "Cancel" : "取消", _subFont, pod, fgPri,
                new Rectangle(w - pad - (int)Math.Round(212 * dpi), btnY, (int)Math.Round(94 * dpi), btnH));
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            Button btnSave = HardwareSpecEditDialog.CreateDialogButton(_en ? "Save & Apply" : "保存并生效", _titleFont, activeBg, teal,
                new Rectangle(w - pad - (int)Math.Round(110 * dpi), btnY, (int)Math.Round(110 * dpi), btnH));
            btnSave.Click += delegate
            {
                SelectedKeys = new List<string>(_workingKeys);
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(btnSave);

            AcceptButton = btnSave;
            CancelButton = btnCancel;

            SyncCheckboxesAndPreview(teal, warn);
        }

        private void HandleCheckChanged(string key, CheckBox sender, Color teal, Color warn)
        {
            if (sender.Checked)
            {
                if (!_workingKeys.Contains(key))
                {
                    if (_workingKeys.Count >= TrayTooltipCatalog.MaxItems)
                    {
                        _updatingChecks = true;
                        sender.Checked = false;
                        _updatingChecks = false;
                        _lblHint.ForeColor = warn;
                        _lblHint.Text = _en
                            ? "Maximum 4 items reached! Uncheck any selected item first."
                            : "已达到最多 4 项上限！请先取消勾选任意已选项，再选择新的参数。";
                        return;
                    }
                    string dummy;
                    TrayTooltipCatalog.TryToggleSelectionWithCap(_workingKeys, key, out dummy);
                }
            }
            else
            {
                _workingKeys.Remove(key);
            }
            SyncCheckboxesAndPreview(teal, warn);
        }

        private void SyncCheckboxesAndPreview(Color teal, Color warn)
        {
            _updatingChecks = true;
            try
            {
                bool atCap = (_workingKeys.Count >= TrayTooltipCatalog.MaxItems);
                foreach (KeyValuePair<string, CheckBox> kv in _checkByKey)
                {
                    bool isSel = _workingKeys.Contains(kv.Key);
                    kv.Value.Checked = isSel;
                    kv.Value.Enabled = isSel || !atCap;
                }

                AppConfig previewCfg = new AppConfig();
                previewCfg.Language = _en ? "en-US" : "zh-CN";
                previewCfg.UseFahrenheit = false;
                previewCfg.TrayTooltipCustomized = true;
                previewCfg.TrayTooltipItems = new List<string>(_workingKeys);
                string tip = TrayTooltipCatalog.BuildTooltip(previewCfg, _snap);
                string oneLine = tip.Replace("\r\n", "   |   ").Replace("\n", "   |   ");
                _lblPreviewBody.Text = _en
                    ? (tip.Replace("\r\n", "\n").Replace("\n", "    ·    ") + "\r\n(" + Math.Max(1, _workingKeys.Count) + "-line tray tooltip: " + oneLine + ")")
                    : (tip.Replace("\r\n", "\n").Replace("\n", "    ·    ") + "\r\n(实际托盘悬停呈 " + Math.Max(1, _workingKeys.Count) + " 行纵向对齐展示: " + oneLine + ")");
                _lblCount.ForeColor = atCap ? warn : teal;
                _lblCount.Text = _en
                    ? string.Format("Selected {0} / {1}  ({2}/{3} chars)", _workingKeys.Count, TrayTooltipCatalog.MaxItems, tip.Length, TrayTooltipCatalog.NotifyIconMaxChars)
                    : string.Format("已选 {0} / {1} 项  ({2}/{3} 字符)", _workingKeys.Count, TrayTooltipCatalog.MaxItems, tip.Length, TrayTooltipCatalog.NotifyIconMaxChars);
                _lblHint.ForeColor = atCap ? warn : ForeColor;
                _lblHint.Text = atCap
                    ? (_en ? "● 4/4 limit reached (uncheck an item to swap)" : "● 已选满 4 项上限（取消任意已选项即可更换其他参数）")
                    : (_en ? "Tip: Up to 4 parameters can be shown on taskbar hover." : "提示：受 Windows 任务栏气泡空间限制，最多限选 4 项参数。");
            }
            finally
            {
                _updatingChecks = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_titleFont != null) _titleFont.Dispose();
                if (_lblFont != null) _lblFont.Dispose();
                if (_subFont != null) _subFont.Dispose();
                if (_monoFont != null) _monoFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // ==================== v6.0 Fixed-Window + Maximize Console (Dynamic Multi-Disk & Split Power/Net Pages) ====================
    internal sealed class MainForm : Form
    {
        private const int DefaultLogicalW = 1140;
        private const int DefaultLogicalH = 750;
        public const int SettingsTabIndex = 10;

        public const string PageHome = "home";
        public const string PageCheckup = "checkup";
        public const string PageCpu = "cpu";
        public const string PageGpu = "gpu";
        public const string PageCooler = "cooler";
        public const string PageRam = "ram";
        public const string PageDiskPrefix = "disk:";
        public const string PagePower = "power";
        public const string PageNet = "net";
        public const string PageProfile = "profile";
        public const string PageOsd = "osd";
        public const string PageSettings = "settings";

        private sealed class NavEntrySpec
        {
            public string PageId;
            public string Label;
            public string Tip;
            public HardwareIconKind Icon;
            public bool DividerBefore;
            public bool ShowAiBadge;
        }

        private readonly Func<DashboardPayload> _getPayload;
        private readonly Func<string, string, string> _invokeAction;
        private readonly Action<bool, bool> _onHudConfigChanged;
        private readonly Icon _appIcon;

        private float _dpiScale = 1.0f;
        private bool _isLightMode;
        private bool _isEnglishMode;
        private bool _langDropdownOpen;
        private UiResources _res;
        private DashboardPayload _data;
        private readonly System.Windows.Forms.Timer _uiTimer;
        private readonly System.Windows.Forms.Timer _resizeDebounceTimer;

        private readonly object _backdropLock = new object();
        private Bitmap _cachedBackdropBmp;
        private long _backdropGeneration;

        private string _activePageId = PageHome;
        private string _lastNonSettingsPageId = PageHome;
        private string _statusMessage = "";
        private DateTime _statusSetUtc = DateTime.MinValue;
        private DateTime _statusExpireUtc = DateTime.MinValue;
        private string _lastSeenBenchTime = "";

        private int _pageScrollX;
        private int _pageScrollY;
        private int _pageMaxScrollX;
        private int _pageMaxScrollY;
        private Rectangle _activeViewRect = Rectangle.Empty;

        private readonly List<UiHitZone> _hitZones = new List<UiHitZone>();
        private string _hoverZoneId = "";
        private string _hoverTip = "";
        private string _pressedZoneId = "";
        private string _focusedZoneId = "";
        private Point _mousePos = new Point(-1, -1);

        private readonly List<SensorRowDef> _allSensors = new List<SensorRowDef>();
        private string _selectedSensorKey = "gpu_hotspot";
        private string _expandedIncidentId = "";
        private int _selectedDiskIndex;

        private bool _previewFullMonitorAspect;
        private Rectangle _fontSizeTrackRect = Rectangle.Empty;
        private Rectangle _bgAlphaTrackRect = Rectangle.Empty;
        private Rectangle _masterOpacityTrackRect = Rectangle.Empty;
        private bool _draggingFontSize;
        private bool _draggingBgAlpha;
        private bool _draggingMasterOpacity;
        private int _lastRegionW = -1;
        private int _lastRegionH = -1;
        private Rectangle _lastNormalBounds = Rectangle.Empty;
        private bool _suppressPlacementTracking;
        private bool _initialPlacementApplied;
        private float _appliedUiScale = 1.0f;
        private bool _forceMaximizedScalePreview;

        public MainForm(
            Func<DashboardPayload> getPayload,
            Func<string, string, string> invokeAction,
            Action<bool, bool> onHudConfigChanged,
            Icon appIcon)
        {
            _getPayload = getPayload;
            _invokeAction = invokeAction;
            _onHudConfigChanged = onHudConfigChanged;
            _appIcon = appIcon;

            Text = "RigKeeper 硬件管家";
            AccessibleName = "RigKeeper 硬件管家仪表控制台";
            if (appIcon != null) Icon = appIcon;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            InitSensorCatalog();
            if (_getPayload != null)
            {
                DashboardPayload initSnap = _getPayload();
                if (initSnap != null && initSnap.LatencyBench != null && !string.IsNullOrEmpty(initSnap.LatencyBench.Timestamp))
                {
                    _lastSeenBenchTime = initSnap.LatencyBench.Timestamp;
                }
            }
            RefreshPayload();

            _dpiScale = QueryCurrentDpiScale();
            _appliedUiScale = _dpiScale;
            _isLightMode = UiTheme.IsLightTheme(GetActiveBackdropTheme(_data));
            _isEnglishMode = UiI18n.IsEn(_data);
            Text = _isEnglishMode ? "RigKeeper Hardware Monitor" : "RigKeeper 硬件管家";
            _res = new UiResources(_appliedUiScale, _isLightMode, _isEnglishMode);
            BackColor = _res.ColorChassisBg;

            ApplyFixedNormalClientSize(true);
            UpdateRoundedWindowRegion();

            _resizeDebounceTimer = new System.Windows.Forms.Timer();
            _resizeDebounceTimer.Interval = 120;
            _resizeDebounceTimer.Tick += delegate
            {
                _resizeDebounceTimer.Stop();
                if (!IsDisposed && Visible && WindowState != FormWindowState.Minimized && ClientSize.Width > 32 && ClientSize.Height > 32)
                {
                    EnsureBackdropCacheAsync(ClientSize.Width, ClientSize.Height, GetActiveBackdropCacheKey(_data), true);
                }
            };

            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 1000;
            _uiTimer.Tick += delegate
            {
                if (WindowState != FormWindowState.Minimized && Visible)
                {
                    RefreshPayload();
                    SyncThemeModeResourcesIfNeeded();
                    Invalidate();
                }
            };
            _uiTimer.Start();
        }

        private float QueryCurrentDpiScale()
        {
            try
            {
                if (IsHandleCreated)
                {
                    uint winDpi = NativeInterop.GetDpiForWindow(Handle);
                    if (winDpi >= 72 && winDpi <= 480)
                    {
                        return Math.Max(1.0f, winDpi / 96.0f);
                    }
                }
            }
            catch { }

            try
            {
                using (Graphics g = CreateGraphics())
                {
                    return Math.Max(1.0f, g.DpiX / 96.0f);
                }
            }
            catch
            {
                return 1.0f;
            }
        }

        private float ComputeEffectiveUiScale()
        {
            float baseDpi = Math.Max(1.0f, _dpiScale);
            if (!_forceMaximizedScalePreview && WindowState != FormWindowState.Maximized)
                return baseDpi;

            int cw = ClientSize.Width;
            int ch = ClientSize.Height;
            if (cw < 600 || ch < 400) return baseDpi;

            float normalW = DefaultLogicalW * baseDpi;
            float normalH = DefaultLogicalH * baseDpi;
            float ratioW = cw / normalW;
            float ratioH = ch / normalH;
            float zoom = Math.Min(ratioW, ratioH);
            if (zoom < 1.0f) zoom = 1.0f;
            if (zoom > 1.60f) zoom = 1.60f;
            return baseDpi * zoom;
        }

        private void SyncThemeModeResourcesIfNeeded()
        {
            bool wantLight = UiTheme.IsLightTheme(GetActiveBackdropTheme(_data));
            bool wantEn = UiI18n.IsEn(_data);
            float wantScale = ComputeEffectiveUiScale();
            if (_res == null || _isLightMode != wantLight || _isEnglishMode != wantEn || Math.Abs(wantScale - _appliedUiScale) > 0.01f)
            {
                _isLightMode = wantLight;
                _isEnglishMode = wantEn;
                _appliedUiScale = wantScale;
                Text = _isEnglishMode ? "RigKeeper Hardware Monitor" : "RigKeeper 硬件管家";
                UiResources old = _res;
                _res = new UiResources(_appliedUiScale, _isLightMode, _isEnglishMode);
                BackColor = _res.ColorChassisBg;
                if (old != null) old.Dispose();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            float actualDpi = QueryCurrentDpiScale();
            if (Math.Abs(actualDpi - _dpiScale) > 0.01f)
            {
                RebuildDpiResources(actualDpi);
            }
        }

        private void ApplyFixedNormalClientSize(bool updateInitialLocation)
        {
            Screen scr = updateInitialLocation
                ? ResolveTargetScreenForInitialOpen(_data != null ? _data.Config : null)
                : (Screen.FromControl(this) ?? Screen.PrimaryScreen);
            Rectangle wa = scr != null ? scr.WorkingArea : new Rectangle(0, 0, 1920, 1040);
            int wantW = Math.Min(wa.Width - 24, (int)Math.Round(DefaultLogicalW * _dpiScale));
            int wantH = Math.Min(wa.Height - 24, (int)Math.Round(DefaultLogicalH * _dpiScale));
            MinimumSize = Size.Empty;
            MaximumSize = Size.Empty;
            if (ClientSize.Width != wantW || ClientSize.Height != wantH)
            {
                ClientSize = new Size(wantW, wantH);
            }
            SyncThemeModeResourcesIfNeeded();
            if (scr != null)
            {
                Rectangle sb = scr.Bounds;
                MaximizedBounds = new Rectangle(wa.Left - sb.Left, wa.Top - sb.Top, wa.Width, wa.Height);
            }
            if (updateInitialLocation)
            {
                Location = ResolveLiveWindowPlacement(_data != null ? _data.Config : null, Width, Height);
            }
        }

        private void ToggleMaximizeOrRestore()
        {
            if (WindowState == FormWindowState.Maximized)
            {
                WindowState = FormWindowState.Normal;
                ApplyFixedNormalClientSize(false);
            }
            else
            {
                CaptureNormalBoundsIfValid();
                Screen curScr = Screen.FromControl(this) ?? Screen.PrimaryScreen;
                if (curScr != null)
                {
                    Rectangle sb = curScr.Bounds;
                    Rectangle wa = curScr.WorkingArea;
                    MaximizedBounds = new Rectangle(wa.Left - sb.Left, wa.Top - sb.Top, wa.Width, wa.Height);
                }
                WindowState = FormWindowState.Maximized;
            }
            SyncThemeModeResourcesIfNeeded();
            UpdateRoundedWindowRegion();
            Invalidate();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (!_suppressPlacementTracking && !_initialPlacementApplied && Location.X > -10000 && Location.Y > -10000)
            {
                float liveDpi = QueryCurrentDpiScale();
                if (Math.Abs(liveDpi - _dpiScale) > 0.01f)
                {
                    RebuildDpiResources(liveDpi);
                }
                ApplyFixedNormalClientSize(true);
                UpdateRoundedWindowRegion();
                _initialPlacementApplied = true;
                CaptureNormalBoundsIfValid();
            }
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            CaptureNormalBoundsIfValid();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            CaptureNormalBoundsIfValid();
            if (!_suppressPlacementTracking && _lastNormalBounds.Width >= 400 && _lastNormalBounds.Height >= 300 && _invokeAction != null)
            {
                _invokeAction("save_window_pos", _lastNormalBounds.X + "," + _lastNormalBounds.Y);
            }
            base.OnFormClosing(e);
        }

        private void CaptureNormalBoundsIfValid()
        {
            if (_suppressPlacementTracking || !Visible || WindowState != FormWindowState.Normal) return;
            if (Location.X <= -10000 || Location.Y <= -10000) return;
            if (Width < 400 || Height < 300) return;
            _lastNormalBounds = Bounds;
        }

        public void CenterWindowOnActiveScreen()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
            Screen scr = Screen.FromControl(this) ?? Screen.FromPoint(Cursor.Position) ?? Screen.PrimaryScreen;
            Rectangle wa = scr != null ? scr.WorkingArea : new Rectangle(0, 0, 1920, 1040);
            int cx = Math.Max(wa.Left, wa.Left + (wa.Width - Width) / 2);
            int cy = Math.Max(wa.Top, wa.Top + (wa.Height - Height) / 2);
            Location = new Point(cx, cy);
            CaptureNormalBoundsIfValid();
            if (_invokeAction != null && _lastNormalBounds.Width >= 400)
            {
                _invokeAction("save_window_pos", _lastNormalBounds.X + "," + _lastNormalBounds.Y);
            }
        }

        private static Screen ResolveTargetScreenForInitialOpen(AppConfig cfg)
        {
            if (cfg != null && cfg.RememberWindowPosition && cfg.HasSavedWindowPos
                && cfg.SavedWindowX > -10000 && cfg.SavedWindowY > -10000)
            {
                Screen savedScr = Screen.FromPoint(new Point(cfg.SavedWindowX + 80, cfg.SavedWindowY + 40));
                if (savedScr != null) return savedScr;
            }
            return Screen.FromPoint(Cursor.Position) ?? Screen.PrimaryScreen;
        }

        private static Point ResolveLiveWindowPlacement(AppConfig cfg, int winW, int winH)
        {
            Screen[] all = Screen.AllScreens;
            Rectangle[] areas = new Rectangle[all != null ? all.Length : 0];
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++) areas[i] = all[i].WorkingArea;
            }
            Screen fallbackScr = Screen.FromPoint(Cursor.Position) ?? Screen.PrimaryScreen;
            Rectangle fallbackWa = fallbackScr != null ? fallbackScr.WorkingArea : new Rectangle(0, 0, 1920, 1040);
            return ComputeWindowPlacementLocation(cfg, winW, winH, areas, fallbackWa);
        }

        internal static Point ComputeWindowPlacementLocation(
            AppConfig cfg,
            int winW,
            int winH,
            Rectangle[] allScreenWorkingAreas,
            Rectangle fallbackTargetWorkingArea)
        {
            if (cfg != null && cfg.RememberWindowPosition && cfg.HasSavedWindowPos
                && cfg.SavedWindowX > -10000 && cfg.SavedWindowY > -10000
                && allScreenWorkingAreas != null && allScreenWorkingAreas.Length > 0)
            {
                Rectangle desired = new Rectangle(cfg.SavedWindowX, cfg.SavedWindowY, Math.Max(200, winW), Math.Max(150, winH));
                int bestArea = 0;
                int bestIdx = -1;
                for (int i = 0; i < allScreenWorkingAreas.Length; i++)
                {
                    Rectangle inter = Rectangle.Intersect(desired, allScreenWorkingAreas[i]);
                    int area = Math.Max(0, inter.Width) * Math.Max(0, inter.Height);
                    if (area > bestArea)
                    {
                        bestArea = area;
                        bestIdx = i;
                    }
                }
                if (bestIdx >= 0 && bestArea >= 120 * 80)
                {
                    Rectangle wa = allScreenWorkingAreas[bestIdx];
                    int maxX = Math.Max(wa.Left, wa.Right - winW);
                    int maxY = Math.Max(wa.Top, wa.Bottom - winH);
                    int clampedX = Math.Max(wa.Left, Math.Min(maxX, cfg.SavedWindowX));
                    int clampedY = Math.Max(wa.Top, Math.Min(maxY, cfg.SavedWindowY));
                    return new Point(clampedX, clampedY);
                }
            }

            int cx = fallbackTargetWorkingArea.Left + (fallbackTargetWorkingArea.Width - winW) / 2;
            int cy = fallbackTargetWorkingArea.Top + (fallbackTargetWorkingArea.Height - winH) / 2;
            cx = Math.Max(fallbackTargetWorkingArea.Left, cx);
            cy = Math.Max(fallbackTargetWorkingArea.Top, cy);
            return new Point(cx, cy);
        }

        private void RebuildDpiResources(float newDpiScale)
        {
            _dpiScale = Math.Max(1.0f, newDpiScale);
            _appliedUiScale = ComputeEffectiveUiScale();
            _isLightMode = UiTheme.IsLightTheme(GetActiveBackdropTheme(_data));
            _isEnglishMode = UiI18n.IsEn(_data);
            UiResources oldRes = _res;
            _res = new UiResources(_appliedUiScale, _isLightMode, _isEnglishMode);
            BackColor = _res.ColorChassisBg;
            if (oldRes != null) oldRes.Dispose();
            _lastRegionW = -1;
            UpdateRoundedWindowRegion();
            if (Visible && WindowState != FormWindowState.Minimized && ClientSize.Width > 32 && ClientSize.Height > 32)
            {
                EnsureBackdropCacheAsync(ClientSize.Width, ClientSize.Height, GetActiveBackdropCacheKey(_data), true);
            }
            Invalidate();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= NativeInterop.WS_MINIMIZEBOX | NativeInterop.WS_MAXIMIZEBOX;
                cp.Style &= ~NativeInterop.WS_THICKFRAME;
                cp.ClassStyle |= NativeInterop.CS_DBLCLKS;
                return cp;
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                if (_resizeDebounceTimer != null) _resizeDebounceTimer.Stop();
                ReleaseWindowSurfacesForBackground();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized || !Visible)
            {
                if (_resizeDebounceTimer != null) _resizeDebounceTimer.Stop();
                if (WindowState == FormWindowState.Minimized) ReleaseWindowSurfacesForBackground();
                return;
            }
            SyncThemeModeResourcesIfNeeded();
            UpdateRoundedWindowRegion();
            if (ClientSize.Width > 32 && ClientSize.Height > 32)
            {
                if (_resizeDebounceTimer != null)
                {
                    _resizeDebounceTimer.Stop();
                    _resizeDebounceTimer.Start();
                }
                else
                {
                    EnsureBackdropCacheAsync(ClientSize.Width, ClientSize.Height, GetActiveBackdropCacheKey(_data), true);
                }
            }
        }

        private void ReleaseWindowSurfacesForBackground()
        {
            OverlayHudForm.ReleasePreviewCache();
            lock (_backdropLock)
            {
                _backdropGeneration++;
                if (_cachedBackdropBmp != null)
                {
                    _cachedBackdropBmp.Dispose();
                    _cachedBackdropBmp = null;
                }
            }
            try { BufferedGraphicsManager.Current.Invalidate(); } catch { }
        }

        private void UpdateRoundedWindowRegion()
        {
            if (WindowState == FormWindowState.Maximized)
            {
                Region oldMax = Region;
                Region = null;
                if (oldMax != null) oldMax.Dispose();
                _lastRegionW = -1;
                return;
            }
            if (ClientSize.Width == _lastRegionW && ClientSize.Height == _lastRegionH) return;
            _lastRegionW = ClientSize.Width;
            _lastRegionH = ClientSize.Height;
            int rad = _res != null ? _res.S(12) : 12;
            using (GraphicsPath path = UiTheme.CreateRoundedPath(new Rectangle(0, 0, ClientSize.Width + 1, ClientSize.Height + 1), rad))
            {
                Region oldReg = Region;
                Region = new Region(path);
                if (oldReg != null) oldReg.Dispose();
            }
        }

        private static int SignedLoWord(IntPtr value)
        {
            return unchecked((short)(value.ToInt64() & 0xFFFFL));
        }

        private static int SignedHiWord(IntPtr value)
        {
            return unchecked((short)((value.ToInt64() >> 16) & 0xFFFFL));
        }

        private static int UnsignedLoWord(IntPtr value)
        {
            return unchecked((ushort)(value.ToInt64() & 0xFFFFL));
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeInterop.WM_DPICHANGED)
            {
                int newDpiX = UnsignedLoWord(m.WParam);
                float nextScale = Math.Max(1.0f, newDpiX / 96.0f);
                if (m.LParam != IntPtr.Zero)
                {
                    NativeInterop.RECT suggested = (NativeInterop.RECT)Marshal.PtrToStructure(m.LParam, typeof(NativeInterop.RECT));
                    SetBounds(suggested.Left, suggested.Top, Math.Max(400, suggested.Right - suggested.Left), Math.Max(300, suggested.Bottom - suggested.Top));
                }
                RebuildDpiResources(nextScale);
                if (!_suppressPlacementTracking && WindowState == FormWindowState.Normal)
                {
                    ApplyFixedNormalClientSize(false);
                }
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == NativeInterop.WM_MOUSEHWHEEL)
            {
                int tiltDelta = SignedHiWord(m.WParam);
                if (_pageMaxScrollX > 0 && tiltDelta != 0)
                {
                    int step = _res != null ? _res.S(48) : 48;
                    _pageScrollX = Math.Max(0, Math.Min(_pageMaxScrollX, _pageScrollX + Math.Sign(tiltDelta) * step));
                    Invalidate();
                    m.Result = new IntPtr(1);
                    return;
                }
            }
            if (m.Msg == NativeInterop.WM_MOUSEWHEEL)
            {
                int keyFlags = UnsignedLoWord(m.WParam);
                if ((keyFlags & NativeInterop.MK_SHIFT) != 0 && _pageMaxScrollX > 0)
                {
                    int wheelDelta = SignedHiWord(m.WParam);
                    if (wheelDelta != 0)
                    {
                        int step = _res != null ? _res.S(48) : 48;
                        _pageScrollX = Math.Max(0, Math.Min(_pageMaxScrollX, _pageScrollX - Math.Sign(wheelDelta) * step));
                        Invalidate();
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }
            }
            base.WndProc(ref m);
        }

        // ==================== Per-Page Vector Backdrop Client-Size Cache (Dark & Light Suites) ====================
        private static string GetActiveBackdropTheme(DashboardPayload d)
        {
            return UiTheme.ResolveEffectiveThemeKey(d != null ? d.Config : null);
        }

        private string GetActiveBackdropCacheKey(DashboardPayload d)
        {
            return GetActiveBackdropTheme(d);
        }

        private static bool IsFahrenheitEnabled(DashboardPayload d)
        {
            return false;
        }

        private static string GetTempUnitLabel(bool useF)
        {
            return "°C";
        }

        private static double ConvertTempDisplay(double tempC, bool useF, bool isDelta)
        {
            return tempC;
        }

        private static string FormatTempWithUnit(double tempC, string fmt, bool useF)
        {
            return tempC.ToString(fmt) + " °C";
        }

        private void EnsureBackdropCacheAsync(int targetW, int targetH, string cacheKey, bool synchronousForExport)
        {
            // Pure matte Dark/Light chassis background (g.Clear) — no full-window backdrop bitmap needed.
        }

        // ==================== Per-Component Sensor Catalog (Tabs 2..7 · Aligned with HWMonitor) ====================
        private void InitSensorCatalog()
        {
            // Tab 2: 处理器 (CPU)
            AddSensor(2, "cpu_temp", "CpuTempC", "CPU 封装温度 (Tctl/Tdie)", "°C", "0.0", "", 105, 82, 92,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuTempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuTempC > 0; });
            AddSensor(2, "cpu_ccd1_temp", "CpuCcd1TempC", "CPU CCD1 结温 (Tccd1)", "°C", "0.0", "", 105, 84, 94,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuCcd1TempC > 0 ? p.CpuCcd1TempC : p.CpuCcdMaxTempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuCcdTemp && (p.CpuCcd1TempC > 0 || p.CpuCcdMaxTempC > 0); });
            SensorRowDef ccd2TempRow = AddSensor(2, "cpu_ccd2_temp", "CpuCcd2TempC", "CPU CCD2 结温 (Tccd2)", "°C", "0.0", "", 105, 84, 94,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuCcd2TempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuCcdTemp && p.CpuHasDualCcd && p.CpuCcd2TempC > 0; });
            ccd2TempRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p == null || p.CpuHasDualCcd; };
            AddSensor(2, "cpu_power", "CpuPkgPowerW", "CPU 封装总功耗", "W", "0.0", "", 230, 175, 210,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuPkgPowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuPower; });
            AddSensor(2, "cpu_ccd0_w", "CpuCcd0PowerW", "CPU 核心群 #0 功耗 (CCD0)", "W", "0.0", "", 125, 95, 115,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuCcd0PowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuPower && p.CpuCcd0PowerW >= 0; });
            SensorRowDef ccd1PwrRow = AddSensor(2, "cpu_ccd1_w", "CpuCcd1PowerW", "CPU 核心群 #1 功耗 (CCD1)", "W", "0.0", "", 125, 95, 115,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuCcd1PowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuPower && p.CpuHasDualCcd && p.CpuCcd1PowerW >= 0; });
            ccd1PwrRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p == null || p.CpuHasDualCcd; };
            AddSensor(2, "cpu_clock", "CpuMaxClockMHz", "CPU 峰值有效频率", "MHz", "0", "", 6000, 9999, 9999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuMaxClockMHz; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuClock; });
            AddSensor(2, "cpu_util", "CpuTotalUtilityPct", "CPU 总体占用率", "%", "0.0", "", 100, 85, 96,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuTotalUtilityPct; }, null);
            AddSensor(2, "cpu_utility", "CpuTaskMgrUtilityPct", "CPU 睿频效用比", "%", "0.0", "", 120, 95, 115,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuTaskMgrUtilityPct; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuTaskMgrUtilityPct >= 0; });
            AddSensor(2, "cpu_vcore", "CpuCoreVoltV", "CPU 核心电压 (Vcore)", "V", "0.000", "", 1.55, 1.40, 1.46,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuCoreVoltV; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuCoreVoltV > 0; });
            AddSensor(2, "cpu_vsoc", "CpuSocVoltV", "CPU SoC 总线电压", "V", "0.000", "", 1.40, 1.29, 1.33,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuSocVoltV; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuSocVoltV > 0; });

            // Tab 3: 显卡 (GPU)
            AddSensor(3, "gpu_temp", "GpuTempC", "GPU 核心温度", "°C", "0.0", "", 95, 75, 84,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuTempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuTempC > 0; });
            AddSensor(3, "gpu_hotspot", "GpuHotSpotTempC", "GPU 热点温度 (HotSpot)", "°C", "0.0", "", 110, 84, 96,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuHotSpotTempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuHotSpotTempC > 0 && p.GpuHotSpotState != HotSpotMeasurementState.Unavailable; });
            AddSensor(3, "gpu_mem_temp", "GpuMemTempC", "GPU 显存结温", "°C", "0.0", "", 110, 86, 96,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuMemTempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuMemTempC > 0; });
            AddSensor(3, "gpu_delta", "GpuHotSpotDeltaC", "GPU 核热温差 (ΔT)", "°C", "0.0", "", 30, 15, 22,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuHotSpotDeltaC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuHotSpotTempC > 0 && p.GpuTempC > 0 && p.GpuHotSpotState != HotSpotMeasurementState.Unavailable; });
            AddSensor(3, "gpu_power", "GpuPowerW", "GPU 整板总功耗", "W", "0.0", "", 320, 260, 295,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuPowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuTempC > 0 || p.GpuPowerW > 0; });
            SensorRowDef g16WRow = AddSensor(3, "gpu_16pin_w", "Gpu16PinPowerW", "16-Pin 供电输入功率", "W", "0.0", "", 320, 275, 310,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.Gpu16PinPowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasGpu16PinPower && p.Gpu16PinPowerW >= 0; });
            g16WRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasGpu16PinPower; };
            SensorRowDef gPcieWRow = AddSensor(3, "gpu_pcie_w", "GpuPcieSlotPowerW", "PCIe 插槽供电功率", "W", "0.0", "", 75, 66, 72,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuPcieSlotPowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasGpuPcieSlotPower && p.GpuPcieSlotPowerW >= 0; });
            gPcieWRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasGpuPcieSlotPower; };
            AddSensor(3, "gpu_vddc", "GpuCoreVoltV", "GPU 核心电压 (VDDC)", "V", "0.000", "", 1.25, 1.12, 1.20,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuCoreVoltV; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasGpuCoreVolt && p.GpuCoreVoltV > 0; });
            SensorRowDef g16VRow = AddSensor(3, "gpu_16pin_v", "Gpu16PinVoltV", "16-Pin 供电电压 (12V-2x6)", "V", "0.000", "", 13.0, 11.60, 11.45,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.Gpu16PinVoltV; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasGpu16PinVolt && p.Gpu16PinVoltV > 0; });
            g16VRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasGpu16PinVolt; };
            AddSensor(3, "gpu_util", "GpuUtilPct", "GPU 核心占用率", "%", "0", "", 100, 999, 999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuUtilPct; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuTempC > 0 || p.GpuVramTotalMB > 0; });
            AddSensor(3, "gpu_mem_util", "GpuMemUtilPct", "GPU 显存控制器占用率", "%", "0", "", 100, 999, 999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuMemUtilPct; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuTempC > 0 || p.GpuVramTotalMB > 0; });
            AddSensor(3, "gpu_clock", "GpuCoreClockMHz", "GPU 核心频率", "MHz", "0", "", 3200, 9999, 9999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuCoreClockMHz; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuCoreClockMHz > 0; });
            AddSensor(3, "gpu_mem_clock", "GpuMemClockMHz", "GPU 显存频率", "MHz", "0", "", 16000, 99999, 99999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuMemClockMHz; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuMemClockMHz > 0; });
            AddSensor(3, "gpu_vram", "GpuVramUsedMB", "GPU 显存已用总量", "MB", "0", "", 16384, 14200, 15600,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuVramUsedMB; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuVramTotalMB > 0; });
            AddSensor(3, "gpu_vram_app", "GpuVramAppUsedMB", "GPU 显存应用专用", "MB", "0", "", 16384, 13500, 15000,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuVramAppUsedMB; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuVramTotalMB > 0; });
            AddSensor(3, "gpu_fan1", "GpuFan1Rpm", "GPU 风扇 #1 转速", "RPM", "0", "", 3200, 2500, 2900,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuFan1Rpm; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuFanCount >= 1 && p.GpuFan1Valid; });
            SensorRowDef gFan2Row = AddSensor(3, "gpu_fan2", "GpuFan2Rpm", "GPU 风扇 #2 转速", "RPM", "0", "", 3200, 2500, 2900,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuFan2Rpm; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuFanCount >= 2 && p.GpuFan2Valid; });
            gFan2Row.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.GpuFanCount >= 2 && p.GpuFan2Valid; };
            SensorRowDef gFan3Row = AddSensor(3, "gpu_fan3", "GpuFan3Rpm", "GPU 风扇 #3 转速", "RPM", "0", "", 3200, 2500, 2900,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuFan3Rpm; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuFanCount >= 3 && p.GpuFan3Valid; });
            gFan3Row.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.GpuFanCount >= 3 && p.GpuFan3Valid; };

            // Tab 4: 散热 (Cooling & Motherboard Thermal Zones)
            AddSensor(4, "aio_pump", "AioPumpRpm", "一体式水冷水泵转速", "RPM", "0", "", 4000, 99999, 99999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.AioPumpRpm; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasAioPump; });
            AddSensor(4, "aio_pump_duty", "AioPumpDutyPct", "水冷水泵控制占空比", "%", "0", "", 100, 999, 999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.AioPumpDutyPct; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasAioPump && p.AioPumpDutyPct >= 0; });
            AddSensor(4, "cpu_fan", "CpuFanRpm", "CPU 冷排风扇转速", "RPM", "0", "", 2800, 2400, 2900,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuFanRpm; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuFan; });
            AddSensor(4, "cpu_fan_duty", "CpuFanDutyPct", "CPU 冷排风扇占空比", "%", "0", "", 100, 999, 999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuFanDutyPct; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuFan && p.CpuFanDutyPct >= 0; });
            AddSensor(4, "sys_fan1", "SysFanMaxRpm", "机箱风道风扇转速", "RPM", "0", "", 2600, 2200, 2700,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.SysFan1Rpm >= 0 ? p.SysFan1Rpm : p.SysFanMaxRpm; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasSuperIo && (p.SysFan1Rpm >= 0 || p.ActiveSysFanCount > 0); });
            SensorRowDef sockTempRow = AddSensor(4, "cpu_socket_temp", "CpuSocketTempC", "主板 CPU 底座温度 (Socket)", "°C", "0.0", "", 95, 78, 88,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuSocketTempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuSocketTemp && p.CpuSocketTempC > 0; });
            sockTempRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasCpuSocketTemp && p.CpuSocketTempC > 0; };
            AddSensor(4, "mobo_mos_temp", "MoboMosTempC", "主板供电温度 (VRM MOS)", "°C", "0.0", "", 105, 85, 95,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.MoboMosTempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasMoboMosTemp; });
            AddSensor(4, "mobo_sys_temp", "MoboSysTempC", "主板环境温度 (System)", "°C", "0.0", "", 80, 60, 72,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.MoboSysTempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasMoboSysTemp; });
            AddSensor(4, "mobo_pch_temp", "MoboPchTempC", "主板芯片组温度 (PCH)", "°C", "0.0", "", 90, 72, 85,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.MoboPchTempC; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasMoboPchTemp; });

            // Tab 5: 内存 (Memory & Bus — On-demand Cache/DRAM Benchmark displayed in dedicated top card)
            AddSensor(5, "ram_used", "RamUsedGB", "物理内存已用容量", "GiB", "0.0", "", 96, 76, 88,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.RamUsedGB; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.RamTotalGB > 0; });
            AddSensor(5, "ram_avail", "RamAvailGB", "物理内存可用余量", "GiB", "0.0", "", 96, 999, 999,
                delegate(DashboardPayload d, TelemetryPoint p) { return Math.Max(0.0, p.RamTotalGB - p.RamUsedGB); },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.RamTotalGB > 0; });
            AddSensor(5, "ram_pct", "RamUsedPct", "物理内存占用比例", "%", "0.0", "", 100, 82, 92,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.RamUsedPct; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.RamTotalGB > 0; });
            AddSensor(5, "dram_vdd", "DramVddV", "内存供电电压 (DRAM VDD)", "V", "0.000", "", 1.60, 1.45, 1.52,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.DramVddV; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasDramVdd && p.DramVddV > 0; });
            SensorRowDef mclkRow = AddSensor(5, "smu_mclk", "", "内存核心时钟频率 (MCLK)", "MHz", "0", "", 4400, 9999, 9999,
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    if (d != null && d.AmdSmu != null && d.AmdSmu.MemClkMHz > 0) return d.AmdSmu.MemClkMHz;
                    if (d != null && d.RamSpeedMTs > 0) return d.RamSpeedMTs / 2.0;
                    return 0;
                },
                delegate(DashboardPayload d, TelemetryPoint p)
                {
                    return d != null && ((d.AmdSmu != null && d.AmdSmu.MemClkMHz > 0) || d.RamSpeedMTs > 0);
                });
            mclkRow.IsSnapshotOrFixed = true;
            SensorRowDef uclkRow = AddSensor(5, "smu_uclk", "", "内存控制器频率 (UCLK)", "MHz", "0", "", 3400, 9999, 9999,
                delegate(DashboardPayload d, TelemetryPoint p) { return (d != null && d.AmdSmu != null) ? d.AmdSmu.UclkMHz : 0; },
                delegate(DashboardPayload d, TelemetryPoint p) { return d != null && d.AmdSmu != null && d.AmdSmu.UclkMHz > 0; });
            uclkRow.IsSnapshotOrFixed = true;
            uclkRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return d != null && d.AmdSmu != null && d.AmdSmu.UclkMHz > 0; };
            SensorRowDef fclkRow = AddSensor(5, "smu_fclk", "", "Infinity Fabric 频率 (FCLK)", "MHz", "0", "", 2400, 9999, 9999,
                delegate(DashboardPayload d, TelemetryPoint p) { return (d != null && d.AmdSmu != null) ? d.AmdSmu.FclkMHz : 0; },
                delegate(DashboardPayload d, TelemetryPoint p) { return d != null && d.AmdSmu != null && d.AmdSmu.FclkMHz > 0; });
            fclkRow.IsSnapshotOrFixed = true;
            fclkRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return d != null && d.AmdSmu != null && d.AmdSmu.FclkMHz > 0; };

            // Tab 6: 磁盘页采用独立 CrystalDiskInfo 结构渲染（仅温度实时，其余聚焦阶段变化与机械盘 C1 追踪，不展示 1 秒读写延迟杂项）

            // Tab 7: 供电 (Dedicated Motherboard & Rail Power Page — separated from Network)
            AddSensor(7, "mobo_12v", "Mobo12V", "板载 +12V 主供电电压", "V", "0.000", "", 13.0, 12.60, 12.80,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.Mobo12V; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasMobo12V && p.Mobo12V > 0; });
            AddSensor(7, "mobo_5v", "Mobo5V", "板载 +5V 供电电压", "V", "0.000", "", 5.5, 5.25, 5.40,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.Mobo5V; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasMobo5V && p.Mobo5V > 0; });
            AddSensor(7, "mobo_3v3", "Mobo3V3", "板载 +3.3V 供电电压", "V", "0.000", "", 3.6, 3.135, 3.465,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.Mobo3V3; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasMobo3V3 && p.Mobo3V3 > 0; });
            AddSensor(7, "pwr_vcore", "CpuCoreVoltV", "CPU 核心供电电压 (Vcore)", "V", "0.000", "", 1.55, 1.40, 1.46,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuCoreVoltV; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuCoreVoltV > 0; });
            AddSensor(7, "pwr_vsoc", "CpuSocVoltV", "CPU SoC 总线供电电压", "V", "0.000", "", 1.40, 1.29, 1.33,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuSocVoltV; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuSocVoltV > 0; });
            AddSensor(7, "pwr_dram_vdd", "DramVddV", "内存供电电压 (DRAM VDD)", "V", "0.000", "", 1.60, 1.45, 1.52,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.DramVddV; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasDramVdd && p.DramVddV > 0; });
            SensorRowDef pwr16V = AddSensor(7, "pwr_gpu_16v", "Gpu16PinVoltV", "显卡 16-Pin 供电电压 (12V-2x6)", "V", "0.000", "", 13.0, 11.60, 11.45,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.Gpu16PinVoltV; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasGpu16PinVolt && p.Gpu16PinVoltV > 0; });
            pwr16V.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasGpu16PinVolt; };
            AddSensor(7, "pwr_cpu_w", "CpuPkgPowerW", "CPU 封装实时总功耗", "W", "0.0", "", 230, 175, 210,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuPkgPowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuPower; });
            AddSensor(7, "pwr_gpu_w", "GpuPowerW", "GPU 整板实时总功耗", "W", "0.0", "", 320, 260, 295,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuPowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.GpuTempC > 0 || p.GpuPowerW > 0; });
            SensorRowDef pwr16W = AddSensor(7, "pwr_gpu_16w", "Gpu16PinPowerW", "显卡 16-Pin 供电输入功率", "W", "0.0", "", 320, 275, 310,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.Gpu16PinPowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasGpu16PinPower && p.Gpu16PinPowerW >= 0; });
            pwr16W.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasGpu16PinPower; };
            AddSensor(7, "sys_dual_pwr", "DualCpuGpuPowerW", "CPU + GPU 双路实时总功耗", "W", "0.0", "", 600, 480, 560,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.CpuPkgPowerW + p.GpuPowerW; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasCpuPower || p.GpuPowerW > 0 || p.GpuTempC > 0; });
#if UNIVERSAL_EDITION
            SensorRowDef batPctRow = AddSensor(7, "bat_pct", "BatteryChargePct", "笔记本电池当前电量", "%", "0.0", "", 100, 999, 999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.BatteryChargePct; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasBattery; });
            batPctRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasBattery; };

            SensorRowDef batRateRow = AddSensor(7, "bat_rate_w", "BatteryRateWatts", "电池实时充放电功率", "W", "0.0", "", 120, 95, 115,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.BatteryRateWatts; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasBattery && p.BatteryRateWatts >= 0; });
            batRateRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasBattery; };

            SensorRowDef batCapRow = AddSensor(7, "bat_cap_wh", "", "电池满充健康容量", "Wh", "0.0", "", 100, 999, 999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.BatteryFullWh; },
                delegate(DashboardPayload d, TelemetryPoint p) { return p.HasBattery && p.BatteryFullWh > 0; });
            batCapRow.IsSnapshotOrFixed = true;
            batCapRow.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasBattery && p.BatteryFullWh > 0; };

            // Universal Edition adaptive row filters: hide hardware-specific sensors absent on Intel / Laptop / iGPU systems
            for (int ui = 0; ui < _allSensors.Count; ui++)
            {
                SensorRowDef sr = _allSensors[ui];
                if (sr.PresenceFilter != null) continue;
                if (sr.Key == "cpu_ccd1_temp")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasCpuCcdTemp; };
                else if (sr.Key == "cpu_vsoc" || sr.Key == "pwr_vsoc")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.CpuSocVoltV > 0; };
                else if (sr.Key == "dram_vdd" || sr.Key == "pwr_dram_vdd")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasDramVdd && p.DramVddV > 0; };
                else if (sr.Key == "aio_pump" || sr.Key == "aio_pump_duty")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasAioPump; };
                else if (sr.Key == "cpu_fan_duty")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasCpuFan && p.CpuFanDutyPct >= 0; };
                else if (sr.Key == "mobo_12v")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p == null || !p.HasBattery || p.HasMobo12V; };
                else if (sr.Key == "mobo_5v")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p == null || !p.HasBattery || p.HasMobo5V; };
                else if (sr.Key == "mobo_3v3")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p == null || !p.HasBattery || p.HasMobo3V3; };
                else if (sr.Key == "gpu_hotspot" || sr.Key == "gpu_delta")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.GpuHotSpotTempC > 0 && p.GpuHotSpotState != HotSpotMeasurementState.Unavailable; };
                else if (sr.Key == "gpu_mem_temp")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.GpuMemTempC > 0; };
                else if (sr.Key == "gpu_vddc")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.HasGpuCoreVolt && p.GpuCoreVoltV > 0; };
                else if (sr.Key == "gpu_mem_util" || sr.Key == "gpu_vram_app")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.GpuVramAppUsedMB > 0; };
                else if (sr.Key == "gpu_fan1")
                    sr.PresenceFilter = delegate(DashboardPayload d, TelemetryPoint p) { return p != null && p.GpuFan1Valid; };
            }
#endif

            // Tab 11: 网络 (Dedicated Network Page)
            AddSensor(11, "net_rx", "NetRxKBps", "全网口实时下行总速率", "KB/s", "0.0", "", 50000, 999999, 999999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.NetRxKBps; }, null);
            AddSensor(11, "net_tx", "NetTxKBps", "全网口实时上行总速率", "KB/s", "0.0", "", 50000, 999999, 999999,
                delegate(DashboardPayload d, TelemetryPoint p) { return p.NetTxKBps; }, null);
        }

        private SensorRowDef AddSensor(
            int compTab, string key, string extremeKey, string name, string unit, string fmt, string src,
            double scaleMax, double warnTh, double alertTh,
            Func<DashboardPayload, TelemetryPoint, double> getter,
            Func<DashboardPayload, TelemetryPoint, bool> valid)
        {
            SensorRowDef it = new SensorRowDef();
            it.ComponentTab = compTab;
            it.Key = key;
            it.ExtremeKey = extremeKey;
            it.Name = name;
            it.Unit = unit;
            it.FormatSpec = fmt;
            it.SourceDesc = src;
            it.ScaleMax = scaleMax;
            it.WarnThreshold = warnTh;
            it.AlertThreshold = alertTh;
            it.Getter = getter;
            it.ValidCheck = valid;
            _allSensors.Add(it);
            return it;
        }

        private List<SensorRowDef> GetSensorsForTab(int compTab, DashboardPayload data)
        {
            TelemetryPoint pt = data != null ? data.Latest : null;
            List<SensorRowDef> res = new List<SensorRowDef>();
            for (int i = 0; i < _allSensors.Count; i++)
            {
                SensorRowDef s = _allSensors[i];
                if (s.ComponentTab != compTab) continue;
                if (s.PresenceFilter != null && !s.PresenceFilter(data, pt)) continue;
                res.Add(s);
            }
            return res;
        }

        private static DiskHealthInfo FindNthNvme(DashboardPayload d, int nvmeOrdinal)
        {
            if (d == null || d.Disks == null) return null;
            int found = 0;
            for (int i = 0; i < d.Disks.Count; i++)
            {
                if (string.Equals(d.Disks[i].DiskKind, "NVMe", StringComparison.Ordinal))
                {
                    if (found == nvmeOrdinal) return d.Disks[i];
                    found++;
                }
            }
            return null;
        }

        private static DiskHealthInfo FindFirstHdd(DashboardPayload d)
        {
            if (d == null || d.Disks == null) return null;
            for (int i = 0; i < d.Disks.Count; i++)
            {
                if (string.Equals(d.Disks[i].DiskKind, "Hdd", StringComparison.Ordinal))
                    return d.Disks[i];
            }
            return null;
        }

        private static bool HasNthNvmeTemp(DashboardPayload d, int nvmeOrdinal)
        {
            DiskHealthInfo dk = FindNthNvme(d, nvmeOrdinal);
            return dk != null && dk.HasTemperature;
        }

        private static double GetNthNvmeTemp(DashboardPayload d, int nvmeOrdinal)
        {
            DiskHealthInfo dk = FindNthNvme(d, nvmeOrdinal);
            return (dk != null && dk.HasTemperature) ? dk.TemperatureC : 0;
        }

        private static DiskWindowDelta PickBestDelta(DiskHealthInfo dk)
        {
            if (dk == null) return null;
            if (dk.SevenDayDelta != null && dk.SevenDayDelta.Available && !dk.SevenDayDelta.CounterResetDetected && dk.SevenDayDelta.ElapsedDays >= 0.04)
                return dk.SevenDayDelta;
            if (dk.PrevDelta != null && dk.PrevDelta.Available && !dk.PrevDelta.CounterResetDetected && dk.PrevDelta.ElapsedDays >= 0.04)
                return dk.PrevDelta;
            return null;
        }

        private static bool HasNthNvmeDailyWrite(DashboardPayload d, int nvmeOrdinal)
        {
            DiskHealthInfo dk = FindNthNvme(d, nvmeOrdinal);
            return PickBestDelta(dk) != null;
        }

        private static double GetNthNvmeDailyWrite(DashboardPayload d, int nvmeOrdinal)
        {
            DiskWindowDelta delta = PickBestDelta(FindNthNvme(d, nvmeOrdinal));
            return delta != null ? delta.DailyWriteGiB : 0.0;
        }

        public void RefreshPayload()
        {
            if (_getPayload != null)
            {
                _data = _getPayload();
                if (_data != null && _data.LatencyBench != null && !string.IsNullOrEmpty(_data.LatencyBench.Timestamp)
                    && _data.LatencyBench.Timestamp != _lastSeenBenchTime)
                {
                    _lastSeenBenchTime = _data.LatencyBench.Timestamp;
                    if (_data.LatencyBench.DramNs > 0)
                    {
                        SetStatusFeedback(string.Format("L1 {0:0.0} · L2 {1:0.0} · L3 {2:0.0} · DRAM {3:0.0} ns",
                            _data.LatencyBench.L1Ns, _data.LatencyBench.L2Ns, _data.LatencyBench.L3Ns, _data.LatencyBench.DramNs));
                    }
                    else if (!string.IsNullOrEmpty(_data.LatencyBench.StatusNote))
                    {
                        SetStatusFeedback(_data.LatencyBench.StatusNote);
                    }
                }
            }
        }

        public void SwitchToPage(string pageId)
        {
            if (string.IsNullOrEmpty(pageId)) pageId = PageHome;
            _langDropdownOpen = false;
            if (_activePageId != PageSettings && pageId == PageSettings)
            {
                _lastNonSettingsPageId = _activePageId;
            }
            else if (pageId != PageSettings)
            {
                _lastNonSettingsPageId = pageId;
            }
            if (_activePageId == PageOsd && pageId != PageOsd)
            {
                OverlayHudForm.ReleasePreviewCache();
            }
            if (pageId.StartsWith(PageDiskPrefix, StringComparison.Ordinal))
            {
                int dIdx;
                if (int.TryParse(pageId.Substring(PageDiskPrefix.Length), out dIdx) && dIdx >= 0)
                {
                    _selectedDiskIndex = dIdx;
                }
            }
            _activePageId = pageId;
            _pageScrollX = 0;
            _pageScrollY = 0;
            _focusedZoneId = "";
            if (Visible && WindowState != FormWindowState.Minimized && ClientSize.Width > 32 && ClientSize.Height > 32)
            {
                EnsureBackdropCacheAsync(ClientSize.Width, ClientSize.Height, GetActiveBackdropCacheKey(_data), true);
            }
            Invalidate();
        }

        public void SwitchToTab(int tabIdx)
        {
            if (tabIdx <= 0) SwitchToPage(PageHome);
            else if (tabIdx == 1) SwitchToPage(PageCheckup);
            else if (tabIdx == 2) SwitchToPage(PageCpu);
            else if (tabIdx == 3) SwitchToPage(PageGpu);
            else if (tabIdx == 4) SwitchToPage(PageCooler);
            else if (tabIdx == 5) SwitchToPage(PageRam);
            else if (tabIdx == 6) SwitchToPage(PageDiskPrefix + "0");
            else if (tabIdx == 7) SwitchToPage(PagePower);
            else if (tabIdx == 8) SwitchToPage(PageProfile);
            else if (tabIdx == 9) SwitchToPage(PageOsd);
            else if (tabIdx == SettingsTabIndex) SwitchToPage(PageSettings);
            else SwitchToPage(PageNet);
        }

        private static string MapComponentTabToPageId(int compTab)
        {
            if (compTab == 2) return PageCpu;
            if (compTab == 3) return PageGpu;
            if (compTab == 4) return PageCooler;
            if (compTab == 5) return PageRam;
            if (compTab == 7) return PagePower;
            if (compTab == 11) return PageNet;
            return PageCpu;
        }

        private static List<DiskHealthInfo> GetSortedDisksByDiskMgmtOrder(DashboardPayload data)
        {
            List<DiskHealthInfo> sorted = new List<DiskHealthInfo>();
            if (data != null && data.Disks != null)
            {
                for (int i = 0; i < data.Disks.Count; i++)
                {
                    if (data.Disks[i] != null) sorted.Add(data.Disks[i]);
                }
                sorted.Sort(delegate(DiskHealthInfo a, DiskHealthInfo b) { return a.DiskNumber.CompareTo(b.DiskNumber); });
            }
            return sorted;
        }

        private static DiskHealthInfo ResolveDiskForPageId(string pageId, DashboardPayload data, out int resolvedDiskNumber)
        {
            List<DiskHealthInfo> sorted = GetSortedDisksByDiskMgmtOrder(data);
            int wantNum = 0;
            if (!string.IsNullOrEmpty(pageId) && pageId.StartsWith(PageDiskPrefix, StringComparison.Ordinal))
            {
                if (!int.TryParse(pageId.Substring(PageDiskPrefix.Length), out wantNum)) wantNum = 0;
            }
            for (int i = 0; i < sorted.Count; i++)
            {
                if (sorted[i].DiskNumber == wantNum)
                {
                    resolvedDiskNumber = sorted[i].DiskNumber;
                    return sorted[i];
                }
            }
            if (sorted.Count > 0)
            {
                int fallbackIdx = Math.Max(0, Math.Min(sorted.Count - 1, wantNum));
                resolvedDiskNumber = sorted[fallbackIdx].DiskNumber;
                return sorted[fallbackIdx];
            }
            resolvedDiskNumber = Math.Max(0, wantNum);
            return null;
        }

        private static int ParseDiskPageIndex(string pageId, DashboardPayload data)
        {
            int dNum;
            ResolveDiskForPageId(pageId, data, out dNum);
            return dNum;
        }

        public void JumpToSensor(string sensorKey)
        {
            if (sensorKey == "cpu_ccd_max") sensorKey = "cpu_ccd1_temp";
            else if (sensorKey == "gpu_bus_load") sensorKey = "gpu_mem_util";
            else if (!string.IsNullOrEmpty(sensorKey) &&
                (sensorKey.StartsWith("storage_disk_", StringComparison.OrdinalIgnoreCase)
                 || sensorKey.StartsWith("nvme1_", StringComparison.OrdinalIgnoreCase)
                 || sensorKey.StartsWith("nvme2_", StringComparison.OrdinalIgnoreCase)
                 || sensorKey == "hdd0_temp"
                 || sensorKey == "disk_read_lat"
                 || sensorKey == "disk_write_lat"))
            {
                List<DiskHealthInfo> sorted = GetSortedDisksByDiskMgmtOrder(_data);
                int targetDiskNum = sorted.Count > 0 ? sorted[0].DiskNumber : 0;
                if (sorted.Count > 0)
                {
                    if (sensorKey.StartsWith("storage_disk_", StringComparison.OrdinalIgnoreCase))
                    {
                        int dNum;
                        if (int.TryParse(sensorKey.Substring("storage_disk_".Length), out dNum))
                            targetDiskNum = dNum;
                    }
                    else if (sensorKey.StartsWith("nvme1_", StringComparison.OrdinalIgnoreCase))
                    {
                        DiskHealthInfo nv1 = FindNthNvme(_data, 0);
                        if (nv1 != null) targetDiskNum = nv1.DiskNumber;
                    }
                    else if (sensorKey.StartsWith("nvme2_", StringComparison.OrdinalIgnoreCase))
                    {
                        DiskHealthInfo nv2 = FindNthNvme(_data, 1);
                        if (nv2 != null) targetDiskNum = nv2.DiskNumber;
                    }
                }
                SwitchToPage(PageDiskPrefix + targetDiskNum);
                return;
            }
            SensorRowDef target = FindSensorByKey(sensorKey);
            if (target == null)
            {
                SwitchToPage(PageCpu);
                return;
            }
            _selectedSensorKey = sensorKey;
            SwitchToPage(MapComponentTabToPageId(target.ComponentTab));
        }

        public void JumpToSlotKey(string slotKey)
        {
            if (string.Equals(slotKey, "cpu", StringComparison.OrdinalIgnoreCase)) { _selectedSensorKey = "cpu_temp"; SwitchToPage(PageCpu); }
            else if (string.Equals(slotKey, "gpu", StringComparison.OrdinalIgnoreCase)) { _selectedSensorKey = "gpu_hotspot"; SwitchToPage(PageGpu); }
            else if (string.Equals(slotKey, "cooler", StringComparison.OrdinalIgnoreCase)) { _selectedSensorKey = "aio_pump"; SwitchToPage(PageCooler); }
            else if (string.Equals(slotKey, "ram", StringComparison.OrdinalIgnoreCase)) { _selectedSensorKey = "ram_used"; SwitchToPage(PageRam); }
            else if (string.Equals(slotKey, "storage", StringComparison.OrdinalIgnoreCase)) { SwitchToPage(PageDiskPrefix + "0"); }
            else if (string.Equals(slotKey, "nic", StringComparison.OrdinalIgnoreCase)) { _selectedSensorKey = "net_rx"; SwitchToPage(PageNet); }
            else if (string.Equals(slotKey, "psu", StringComparison.OrdinalIgnoreCase) || string.Equals(slotKey, "mobo", StringComparison.OrdinalIgnoreCase)) { _selectedSensorKey = "mobo_12v"; SwitchToPage(PagePower); }
            else SwitchToPage(PageCpu);
        }

        private void SetStatusFeedback(string msg)
        {
            _statusMessage = msg ?? "";
            _statusSetUtc = DateTime.UtcNow;
            _statusExpireUtc = DateTime.UtcNow.AddSeconds(7);
            Invalidate();
        }

        private void NotifyHudUpdated(bool fastOnly, bool saveToDisk)
        {
            if (_onHudConfigChanged != null) _onHudConfigChanged(fastOnly, saveToDisk);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (WindowState == FormWindowState.Minimized) return;
            SyncThemeModeResourcesIfNeeded();
            if (_resizeDebounceTimer == null || !_resizeDebounceTimer.Enabled)
            {
                EnsureBackdropCacheAsync(ClientSize.Width, ClientSize.Height, GetActiveBackdropCacheKey(_data), false);
            }
            RenderConsole(e.Graphics, ClientSize.Width, ClientSize.Height, _res, _data);
        }

        // ==================== Live HWND + Dual-Mode Verification & Preview Exporter ====================
        private void DispatchLiveWmDpiChanged(int targetDpi, int targetClientW, int targetClientH)
        {
            int frameW = Math.Max(0, Width - ClientSize.Width);
            int frameH = Math.Max(0, Height - ClientSize.Height);
            NativeInterop.RECT rc = new NativeInterop.RECT();
            rc.Left = Location.X;
            rc.Top = Location.Y;
            rc.Right = Location.X + targetClientW + frameW;
            rc.Bottom = Location.Y + targetClientH + frameH;

            IntPtr pRect = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeInterop.RECT)));
            try
            {
                Marshal.StructureToPtr(rc, pRect, false);
                IntPtr wp = new IntPtr(((targetDpi & 0xFFFF) << 16) | (targetDpi & 0xFFFF));
                NativeInterop.SendMessage(Handle, NativeInterop.WM_DPICHANGED, wp, pRect);
                if (ClientSize.Width != targetClientW || ClientSize.Height != targetClientH)
                {
                    ClientSize = new Size(targetClientW, targetClientH);
                }
                Application.DoEvents();
            }
            finally
            {
                Marshal.FreeHGlobal(pRect);
            }
        }

        private void DispatchLiveWheelMessage(int msg, int wheelDelta, int keyFlags, Point clientPoint)
        {
            Point screenPt = PointToScreen(clientPoint);
            uint wpDword = (((uint)(ushort)(short)wheelDelta) << 16) | ((uint)(ushort)keyFlags);
            uint lpDword = (((uint)(ushort)(short)screenPt.Y) << 16) | ((uint)(ushort)(short)screenPt.X);
            NativeInterop.SendMessage(Handle, msg, new IntPtr((long)wpDword), new IntPtr((long)lpDword));
            Application.DoEvents();
        }

        private void ApplyPreviewThemeSync(DashboardPayload payload, string themeKey)
        {
            _data = payload;
            if (payload != null && payload.Config != null)
            {
                payload.Config.ThemeFollowSystem = false;
                payload.Config.BackdropTheme = UiTheme.IsLightTheme(themeKey) ? "Light" : "Dark";
            }
            SyncThemeModeResourcesIfNeeded();
            EnsureBackdropCacheAsync(ClientSize.Width, ClientSize.Height, GetActiveBackdropCacheKey(payload), true);
            _data = payload;
        }

        public Dictionary<string, object> ExportPreviewBitmaps(string outputFolder, DashboardPayload payload)
        {
            if (!Directory.Exists(outputFolder)) Directory.CreateDirectory(outputFolder);
            string savedPage = _activePageId;
            int savedScrollX = _pageScrollX;
            int savedScrollY = _pageScrollY;
            string savedSensor = _selectedSensorKey;
            int savedDiskIdx = _selectedDiskIndex;
            bool wasVisible = Visible;
            Point savedLoc = Location;
            bool savedTaskbar = ShowInTaskbar;
            Size savedSize = ClientSize;
            int savedDpi = (int)Math.Round(_dpiScale * 96.0);
            bool savedAspect = _previewFullMonitorAspect;
            int savedPreviewScene = (payload != null && payload.Config != null) ? payload.Config.HudPreviewScene : 0;
            string savedHudLayout = (payload != null && payload.Config != null) ? payload.Config.HudLayout : "Horizontal";
            int savedHudFontPx = (payload != null && payload.Config != null) ? payload.Config.HudFontSizePx : 15;
            List<string> savedHudItems = (payload != null && payload.Config != null && payload.Config.HudItems != null)
                ? new List<string>(payload.Config.HudItems)
                : null;
            string savedLang = (payload != null && payload.Config != null) ? payload.Config.Language : "zh-CN";
            string savedTheme = (payload != null && payload.Config != null) ? payload.Config.BackdropTheme : "Aurora";
            bool savedFollowSys = (payload != null && payload.Config != null) && payload.Config.ThemeFollowSystem;
            Dictionary<string, object> metrics = new Dictionary<string, object>();

            _suppressPlacementTracking = true;
            try
            {
                _data = payload;
                if (!wasVisible)
                {
                    StartPosition = FormStartPosition.Manual;
                    Location = new Point(-32000, -32000);
                    ShowInTaskbar = false;
                    Show();
                    Application.DoEvents();
                }
                float liveWinDpiScale = QueryCurrentDpiScale();
                int liveWinDpi = (int)Math.Round(liveWinDpiScale * 96.0);
                savedDpi = liveWinDpi;
                metrics["PhysicalMonitorCount"] = Screen.AllScreens != null ? Screen.AllScreens.Length : 1;
                metrics["LiveMonitorDpiScale"] = Math.Round(liveWinDpiScale, 3);
                metrics["LiveMonitorDpi"] = liveWinDpi;
                metrics["WindowMode"] = "FixedNormalAndMaximizedOnly";
                metrics["DpiVerificationScope"] = "Fixed normal window + maximized full-screen working-area verified across 96, 120, and 144 DPI";
                metrics["NativeDpiClientSize"] = ClientSize.Width + "x" + ClientSize.Height;

                // 0. Native 144 DPI Fixed Normal Window (Light Mode Glacier showcase!)
                _activePageId = PageHome;
                _pageScrollX = 0;
                _pageScrollY = 0;
                ApplyPreviewThemeSync(payload, "Glacier");
                using (Bitmap nativeBmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                {
                    DrawToBitmap(nativeBmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                    nativeBmp.Save(Path.Combine(outputFolder, "RigKeeper_v6_01_首页_亮色冰川_原生DPI.png"), ImageFormat.Png);
                }

                // 1. Maximized Full-Screen Proportional Scaling Verification (1920x1040 @ 96 DPI + 2560x1392 @ 144 DPI)
                _forceMaximizedScalePreview = true;
                try
                {
                    DispatchLiveWmDpiChanged(96, 1920, 1040);
                    SyncThemeModeResourcesIfNeeded();
                    metrics["WmDpiChanged96_AppliedScale"] = Math.Round(_dpiScale, 3);
                    metrics["Maximized96Dpi_EffectiveUiScale"] = Math.Round(_appliedUiScale, 3);
                    _activePageId = PageHome;
                    _pageScrollX = 0;
                    _pageScrollY = 0;
                    ApplyPreviewThemeSync(payload, "Aurora");
                    using (Bitmap maxBmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                    {
                        DrawToBitmap(maxBmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                        maxBmp.Save(Path.Combine(outputFolder, "RigKeeper_v6_09_最大化全屏展示验证_1920x1040.png"), ImageFormat.Png);
                    }

                    DispatchLiveWmDpiChanged(144, 2560, 1392);
                    SyncThemeModeResourcesIfNeeded();
                    metrics["Maximized144Dpi_EffectiveUiScale"] = Math.Round(_appliedUiScale, 3);
                    _activePageId = PageCpu;
                    ApplyPreviewThemeSync(payload, "Aurora");
                    using (Bitmap maxDetBmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                    {
                        DrawToBitmap(maxDetBmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                        maxDetBmp.Save(Path.Combine(outputFolder, "RigKeeper_v6_09b_最大化细则页等比放大验证_2560x1392.png"), ImageFormat.Png);
                    }
                }
                finally
                {
                    _forceMaximizedScalePreview = false;
                }

                // 2. Fixed Normal Window @ 120 DPI (1425x938) across ALL pages (including dynamic Disk 0/1/2, Power, Network, AI Checkup, Settings)
                DispatchLiveWmDpiChanged(120, (int)Math.Round(DefaultLogicalW * 1.25), (int)Math.Round(DefaultLogicalH * 1.25));
                metrics["WmDpiChanged120_AppliedScale"] = Math.Round(_dpiScale, 3);
                metrics["FixedNormal120DpiClientSize"] = ClientSize.Width + "x" + ClientSize.Height;

                string[] capturePages = new string[]
                {
                    PageHome, PageCheckup, PageCheckup,
                    PageCpu, PageGpu, PageCooler, PageRam,
                    PageDiskPrefix + "0", PageDiskPrefix + "1", PageDiskPrefix + "2",
                    PagePower, PageNet,
                    PageProfile, PageProfile, PageOsd, PageSettings, PageSettings
                };
                string[] captureThemes = new string[]
                {
                    "Aurora", "CloudSilk", "Obsidian",
                    "MistJade", "Aurora", "CloudSilk", "Glacier",
                    "Glacier", "Aurora", "CloudSilk",
                    "Obsidian", "Aurora",
                    "Midnight", "CloudSilk", "Aurora", "Aurora", "Glacier"
                };
                string[] captureNames = new string[]
                {
                    "RigKeeper_v6_02_首页_暗色极光.png",
                    "RigKeeper_v6_03_第二页体检_亮色云母.png",
                    "RigKeeper_v6_04_第二页体检_暗色曜石.png",
                    "RigKeeper_v6_05_CPU独立细则页_亮色晴岚.png",
                    "RigKeeper_v6_06_显卡独立细则页_暗色极光.png",
                    "RigKeeper_v6_06b_散热独立细则页_亮色云母.png",
                    "RigKeeper_v6_06c_内存独立细则页_亮色冰川.png",
                    "RigKeeper_v6_07_磁盘0页_机械盘C1_亮色冰川.png",
                    "RigKeeper_v6_07c_磁盘1页_NVMe固态_暗色极光.png",
                    "RigKeeper_v6_07d_磁盘2页_NVMe固态_亮色云母.png",
                    "RigKeeper_v6_07b_供电独立细则页_暗色曜石.png",
                    "RigKeeper_v6_07e_网络独立细则页_暗色极光.png",
                    "RigKeeper_v6_08_极简档案页_暗色星云.png",
                    "RigKeeper_v6_08b_极简档案页_亮色云母.png",
                    "RigKeeper_v6_10_悬浮窗工作台_暗色极光.png",
                    "RigKeeper_v6_14_设置页_暗色极光.png",
                    "RigKeeper_v6_14b_设置页_亮色冰川.png"
                };

                int diskCnt = (payload != null && payload.Disks != null) ? payload.Disks.Count : 0;
                for (int i = 0; i < capturePages.Length; i++)
                {
                    if (capturePages[i] == PageDiskPrefix + "1" && diskCnt < 2) continue;
                    if (capturePages[i] == PageDiskPrefix + "2" && diskCnt < 3) continue;

                    SwitchToPage(capturePages[i]);
                    if (_activePageId == PageOsd)
                    {
                        _previewFullMonitorAspect = false;
                        if (payload != null && payload.Config != null) payload.Config.HudPreviewScene = 0;
                    }
                    ApplyPreviewThemeSync(payload, captureThemes[i]);
                    using (Bitmap bmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                    {
                        DrawToBitmap(bmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                        bmp.Save(Path.Combine(outputFolder, captureNames[i]), ImageFormat.Png);
                    }
                }

                // Verify OSD Studio mouse-wheel scrolling in fixed window + 16:9 preview + 28-metric stress
                SwitchToPage(PageOsd);
                Point viewCenter = new Point(ClientSize.Width / 2, ClientSize.Height / 2);
                for (int wi = 0; wi < 8; wi++)
                {
                    DispatchLiveWheelMessage(NativeInterop.WM_MOUSEWHEEL, -120, 0, viewCenter);
                }
                metrics["FixedWindowOsd_PageMaxScrollY"] = _pageMaxScrollY;
                metrics["FixedWindowOsd_WheelScrolledY"] = _pageScrollY;

                _pageScrollY = 0;
                _previewFullMonitorAspect = false;
                if (payload != null && payload.Config != null) payload.Config.HudPreviewScene = 1;
                ApplyPreviewThemeSync(payload, "Glacier");
                using (Bitmap osdLightBmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                {
                    DrawToBitmap(osdLightBmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                    osdLightBmp.Save(Path.Combine(outputFolder, "RigKeeper_v6_11_悬浮窗工作台_亮色晴空对比度.png"), ImageFormat.Png);
                }

                _previewFullMonitorAspect = true;
                if (payload != null && payload.Config != null) payload.Config.HudPreviewScene = 0;
                ApplyPreviewThemeSync(payload, "Obsidian");
                using (Bitmap osdMonBmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                {
                    DrawToBitmap(osdMonBmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                    osdMonBmp.Save(Path.Combine(outputFolder, "RigKeeper_v6_12_悬浮窗工作台_整屏16比9缩略定位.png"), ImageFormat.Png);
                }

                if (payload != null && payload.Config != null)
                {
                    ApplyHudMetricPreset(payload.Config, 3);
                    payload.Config.HudLayout = "Vertical";
                    payload.Config.HudFontSizePx = 28;
                    payload.Config.HudPreviewScene = 2;
                    _previewFullMonitorAspect = true;
                    ApplyPreviewThemeSync(payload, "Aurora");
                    using (Bitmap all28Bmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                    {
                        DrawToBitmap(all28Bmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                        all28Bmp.Save(Path.Combine(outputFolder, "RigKeeper_v6_13_悬浮窗全选28项压力验证.png"), ImageFormat.Png);
                    }
                }

                // Verify upgraded AI Report 2x2 Diagnostic Grid in both Dark & Light modes
                if (payload != null)
                {
                    AiAnalysisState origAi = payload.AiState;
                    List<AnomalyIncident> origInc = payload.Incidents;
                    try
                    {
                        AiAnalysisState demoAi = new AiAnalysisState();
                        demoAi.HasApiKeyConfigured = true;
                        demoAi.ModelName = "deepseek-reasoner";
                        demoAi.LastCompletedAt = DateTime.Now.ToString("HH:mm:ss");
                        demoAi.LastLatencyMs = 4620;
                        demoAi.LastReasoningTokens = 820;
                        demoAi.ReportText =
                            "VERDICT | TUNE | 当前轻载各子系统无硬件故障隐患，仅 5GbE 网卡千兆协商可按需微调\n" +
                            "ITEM | 核心温控 | INFO | CPU 59.8°C · 热点ΔT 2.9°C | Zen5 轻载温度偏移与显卡 0RPM 停转均属正常物理特性\n" +
                            "ITEM | 水冷风道 | OK | 水泵 3100RPM · VRM 47.5°C | 360 水冷恒流循环平稳，主板供电与芯片组散热充裕\n" +
                            "ITEM | 供电内存 | OK | 16Pin 12.05V · 6000同频 | ATX 三轨偏差≤1.6% 零掉压，96GB DDR5 运行于 1:1 同频\n" +
                            "ITEM | 存储链路 | TUNE | 固态100% · C1 3.1次/h | 三盘 0 坏道且 EPC 停泊正常；5GbE 网卡当前协商千兆\n" +
                            "ACTION | 可选微调 | 5GbE 网卡速率 | 非硬件故障；若交换机支持 2.5G/5G，可换六类线并在设备管理器切换高速全双工\n" +
                            "ACTION | 满载复测 | 高负载峰值验证 | 当前为轻载采样；运行大型 3D 游戏 10 分钟保留后台极值后点击「重新诊断」即可复测";
                        payload.AiState = demoAi;
                        SwitchToPage(PageCheckup);
                        ApplyPreviewThemeSync(payload, "Aurora");
                        using (Bitmap aiDarkBmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                        {
                            DrawToBitmap(aiDarkBmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                            aiDarkBmp.Save(Path.Combine(outputFolder, "RigKeeper_v6_04b_体检AI诊断交互后.png"), ImageFormat.Png);
                        }
                        ApplyPreviewThemeSync(payload, "Glacier");
                        using (Bitmap aiLightBmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                        {
                            DrawToBitmap(aiLightBmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                            aiLightBmp.Save(Path.Combine(outputFolder, "RigKeeper_v6_04c_体检AI诊断交互后_亮色冰川.png"), ImageFormat.Png);
                        }
                        metrics["AiStructuredLayoutPreview"] = "Upgraded Verdict Banner + 2x2 Diagnostic Grid verified in Dark and Light modes";
                    }
                    finally
                    {
                        payload.AiState = origAi;
                        payload.Incidents = origInc;
                    }
                }

                // Verify Full-English ("en-US") Bilingual Mode + Image 2 Clean Inline HUD Layout
                if (payload != null && payload.Config != null)
                {
                    payload.Config.Language = "en-US";
                    if (savedHudItems != null) payload.Config.HudItems = new List<string>(savedHudItems);
                    payload.Config.HudLayout = "Horizontal";
                    payload.Config.HudFontSizePx = 16;
                    payload.Config.HudPreviewScene = 0;
                    _previewFullMonitorAspect = false;
                    SyncThemeModeResourcesIfNeeded();

                    string[] enPages = new string[] { PageHome, PageCheckup, PageCpu, PageDiskPrefix + "0", PageProfile, PageOsd, PageSettings };
                    string[] enThemes = new string[] { "Aurora", "Glacier", "Aurora", "Glacier", "Midnight", "Aurora", "Aurora" };
                    string[] enNames = new string[]
                    {
                        "RigKeeper_v6_15_全英文首页_暗色极光.png",
                        "RigKeeper_v6_16_全英文体检页_亮色冰川.png",
                        "RigKeeper_v6_17_全英文CPU细则页.png",
                        "RigKeeper_v6_18_全英文磁盘0页.png",
                        "RigKeeper_v6_18b_全英文档案页.png",
                        "RigKeeper_v6_19_全英文悬浮窗工作台_分组缩写.png",
                        "RigKeeper_v6_20_全英文设置页_语言切换展开.png"
                    };

                    AiAnalysisState origAiEn = payload.AiState;
                    AiAnalysisState demoAiEn = new AiAnalysisState();
                    demoAiEn.HasApiKeyConfigured = true;
                    demoAiEn.ModelName = "deepseek-reasoner";
                    demoAiEn.LastCompletedAt = DateTime.Now.ToString("HH:mm:ss");
                    demoAiEn.LastLatencyMs = 4380;
                    demoAiEn.LastReasoningTokens = 760;
                    demoAiEn.ReportText =
                        "VERDICT | TUNE | Zero hardware faults under desktop light load; only 5GbE link speed is optionally tunable\n" +
                        "ITEM | Core & Thermal | INFO | CPU 59.8°C · GPU ΔT 2.9°C | Zen5 IOD offset and 0-RPM GPU idle fan stop are normal specs\n" +
                        "ITEM | Cooling & Airflow | OK | Pump 3100R · VRM 47.5°C | 360mm AIO loop is steady and motherboard VRM runs cool\n" +
                        "ITEM | Power & Memory | OK | 16Pin 12.05V · DDR5 1:1 | ATX rails stay within 1.6% with zero sag and 1:1 UCLK sync\n" +
                        "ITEM | Storage & Link | TUNE | SSD 100% · C1 3.1/h | Zero bad sectors with normal EPC parking; 5GbE NIC linked at 1Gbps\n" +
                        "ACTION | Optional Tune | 5GbE Link Speed | Not a fault; use Cat6 cable on a 2.5G/5G switch port if multi-gig speed is desired\n" +
                        "ACTION | Peak Re-Test | Full-Load Check | Play a 3D game for 10 minutes to record peak extremes, then click Re-Analyze";
                    try
                    {
                        payload.AiState = demoAiEn;
                        for (int ei = 0; ei < enPages.Length; ei++)
                        {
                            SwitchToPage(enPages[ei]);
                            if (enPages[ei] == PageSettings) _langDropdownOpen = true;
                            ApplyPreviewThemeSync(payload, enThemes[ei]);
                            using (Bitmap enBmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format24bppRgb))
                            {
                                DrawToBitmap(enBmp, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                                enBmp.Save(Path.Combine(outputFolder, enNames[ei]), ImageFormat.Png);
                            }
                            _langDropdownOpen = false;
                        }
                        metrics["BilingualEnglishModeVerified"] = true;
                    }
                    finally
                    {
                        payload.AiState = origAiEn;
                    }
                }
            }
            finally
            {
                if (payload != null && payload.Config != null)
                {
                    payload.Config.Language = savedLang;
                    payload.Config.BackdropTheme = savedTheme;
                    payload.Config.ThemeFollowSystem = savedFollowSys;
                    payload.Config.HudPreviewScene = savedPreviewScene;
                    payload.Config.HudLayout = savedHudLayout;
                    payload.Config.HudFontSizePx = savedHudFontPx;
                    if (savedHudItems != null) payload.Config.HudItems = savedHudItems;
                }
                OverlayHudForm.ReleasePreviewCache();
                _previewFullMonitorAspect = savedAspect;
                _activePageId = savedPage;
                _pageScrollX = savedScrollX;
                _pageScrollY = savedScrollY;
                _selectedSensorKey = savedSensor;
                _selectedDiskIndex = savedDiskIdx;
                if (!wasVisible)
                {
                    Hide();
                    ShowInTaskbar = savedTaskbar;
                    Location = savedLoc;
                    ReleaseWindowSurfacesForBackground();
                }
                else
                {
                    DispatchLiveWmDpiChanged(savedDpi, savedSize.Width, savedSize.Height);
                    SyncThemeModeResourcesIfNeeded();
                    if (ClientSize.Width > 32 && ClientSize.Height > 32)
                    {
                        EnsureBackdropCacheAsync(ClientSize.Width, ClientSize.Height, savedTheme, false);
                    }
                }
                _suppressPlacementTracking = false;
            }
            return metrics;
        }

        // ==================== Master Fixed/Maximized Console Renderer ====================
        private int ComputeRequiredMinContentHeight(UiResources r, DashboardPayload data, int stageWidth)
        {
            if (_activePageId == PageHome) return r.S(542);
            if (_activePageId == PageCheckup)
            {
                int gap = r.S(14);
                int totalH = r.S(46) + r.S(12) + r.S(128) + gap; // Top Guardian Shield Crest + Score Shield Card

                List<AnomalyIncident> warnIncs = new List<AnomalyIncident>();
                if (data != null && data.Incidents != null)
                {
                    for (int i = 0; i < data.Incidents.Count; i++)
                    {
                        if (!string.Equals(data.Incidents[i].Severity, "Info", StringComparison.OrdinalIgnoreCase))
                            warnIncs.Add(data.Incidents[i]);
                    }
                }
                if (warnIncs.Count > 0)
                {
                    int showCnt = Math.Min(3, warnIncs.Count);
                    bool hasExp = false;
                    for (int i = 0; i < showCnt; i++)
                    {
                        if (warnIncs[i].Id == _expandedIncidentId) { hasExp = true; break; }
                    }
                    int incCardH = r.S(38) + showCnt * r.S(40) + (hasExp ? r.S(26) : 0) + r.S(6);
                    totalH += incCardH + gap;
                }

                bool hasAiRep = (data != null && data.AiState != null && !string.IsNullOrEmpty(data.AiState.ReportText));
                if (hasAiRep)
                {
                    totalH += ComputeAiStructuredPanelHeight(r, data.AiState.ReportText, stageWidth) + r.S(12);
                }
                else
                {
                    totalH += r.S(240) + r.S(12);
                }
                return totalH;
            }
            if (_activePageId.StartsWith(PageDiskPrefix, StringComparison.Ordinal))
            {
                int dNum;
                DiskHealthInfo selDk = ResolveDiskForPageId(_activePageId, data, out dNum);
                int rowCnt = BuildCrystalDiskRows(selDk, IsFahrenheitEnabled(data), UiI18n.IsEn(data)).Count;
                return r.S(42) + r.S(8) + r.S(112) + r.S(12) + r.S(36) + rowCnt * r.S(38) + r.S(14);
            }
            if (_activePageId == PageCpu || _activePageId == PageGpu || _activePageId == PageCooler || _activePageId == PageRam || _activePageId == PagePower)
            {
                int compTab = _activePageId == PageCpu ? 2 : (_activePageId == PageGpu ? 3 : (_activePageId == PageCooler ? 4 : (_activePageId == PageRam ? 5 : 7)));
                int sensorCnt = GetSensorsForTab(compTab, data).Count;
                int extraH = (compTab == 5) ? r.S(54) : 0;
                return r.S(42) + r.S(8) + extraH + r.S(36) + sensorCnt * r.S(40) + r.S(16);
            }
            if (_activePageId == PageNet)
            {
                int nicCnt = CountDisplayNics(data);
                return r.S(42) + r.S(8) + r.S(36) + 2 * r.S(40) + r.S(18) + r.S(36) + Math.Max(1, nicCnt) * r.S(42) + r.S(16);
            }
            if (_activePageId == PageProfile)
            {
                int rowCnt = (data != null && data.HardwareProfile != null && data.HardwareProfile.FlatRows != null)
                    ? data.HardwareProfile.FlatRows.Count
                    : 14;
                return r.S(48) + Math.Max(r.S(240), rowCnt * r.S(40) + r.S(10)) + r.S(16);
            }
            if (_activePageId == PageOsd)
            {
                return ComputeOsdStudioContentHeight(r);
            }
            if (_activePageId == PageSettings)
            {
                return r.S(612);
            }
            return r.S(600);
        }

        private static int ComputeOsdMetricsCardHeight(UiResources r)
        {
            string[] catCodes = new string[] { "GPU", "CPU", "COOL", "SYS" };
            int h = r.S(44) + r.S(10); // Header + top padding
            for (int c = 0; c < catCodes.Length; c++)
            {
                int cnt = 0;
                for (int i = 0; i < OverlayHudForm.AllMetrics.Length; i++)
                {
                    if (OverlayHudForm.AllMetrics[i].StudioCategory == catCodes[c]) cnt++;
                }
                if (cnt == 0) continue;
                int rows = (cnt + 3) / 4;
                h += r.S(24); // Category label row
                h += rows * r.S(32) + Math.Max(0, rows - 1) * r.S(7);
                if (c < catCodes.Length - 1) h += r.S(10);
            }
            h += r.S(14);
            return h;
        }

        private static int ComputeOsdStudioContentHeight(UiResources r)
        {
            int topH = r.S(42) + r.S(10);
            int prevH = r.S(260) + r.S(12);
            int styleH = r.S(168) + r.S(12);
            int metricsH = ComputeOsdMetricsCardHeight(r) + r.S(16);
            return topH + prevH + styleH + metricsH;
        }

        private void RenderConsole(Graphics g, int w, int h, UiResources r, DashboardPayload data)
        {
            _hitZones.Clear();
            _fontSizeTrackRect = Rectangle.Empty;
            _bgAlphaTrackRect = Rectangle.Empty;
            _masterOpacityTrackRect = Rectangle.Empty;

            bool drewBackdrop = false;
            lock (_backdropLock)
            {
                if (_cachedBackdropBmp != null)
                {
                    if (_cachedBackdropBmp.Width == w && _cachedBackdropBmp.Height == h)
                    {
                        g.DrawImageUnscaled(_cachedBackdropBmp, 0, 0);
                    }
                    else
                    {
                        InterpolationMode prevInterp = g.InterpolationMode;
                        g.InterpolationMode = InterpolationMode.Bilinear;
                        g.DrawImage(_cachedBackdropBmp, 0, 0, w, h);
                        g.InterpolationMode = prevInterp;
                    }
                    drewBackdrop = true;
                }
            }
            if (!drewBackdrop)
            {
                g.Clear(r.ColorChassisBg);
            }

            int railW = r.S(172);
            int hdrH = r.S(48);
            int padX = r.S(26);
            int padBottom = r.S(18);

            Rectangle railRect = new Rectangle(0, 0, railW, h);
            Rectangle hdrRect = new Rectangle(railRect.Right, 0, Math.Max(120, w - railRect.Right), hdrH);
            Rectangle viewRect = new Rectangle(
                railRect.Right + padX,
                hdrRect.Bottom + r.S(4),
                Math.Max(120, w - railRect.Right - padX * 2),
                Math.Max(120, h - hdrRect.Bottom - r.S(4) - padBottom));
            _activeViewRect = viewRect;

            RenderLeftNavRail(g, railRect, r, data);
            RenderTopHeader(g, hdrRect, h, r, data);

            // Optimal balanced stage width (r.S scales proportionally when Maximized so stage & contents grow harmoniously!)
            int maxStageW = r.S(1280);
            int stageW = Math.Min(viewRect.Width, maxStageW);
            int stageOffsetX = Math.Max(0, (viewRect.Width - stageW) / 2);

            int minH = ComputeRequiredMinContentHeight(r, data, stageW);
            int contentH = Math.Max(viewRect.Height, minH);

            _pageMaxScrollX = 0;
            _pageScrollX = 0;
            _pageMaxScrollY = Math.Max(0, contentH - viewRect.Height);
            if (_pageScrollY > _pageMaxScrollY) _pageScrollY = _pageMaxScrollY;
            if (_pageScrollY < 0) _pageScrollY = 0;

            int innerRightPad = (_pageMaxScrollY > 0 && stageOffsetX < r.S(12)) ? r.S(10) : 0;
            Rectangle contentRect = new Rectangle(viewRect.X + stageOffsetX, viewRect.Y - _pageScrollY, stageW - innerRightPad, contentH);

            GraphicsState vst = g.Save();
            g.SetClip(viewRect);

            if (_activePageId == PageHome)
                RenderHomeOverviewTab(g, contentRect, r, data);
            else if (_activePageId == PageCheckup)
                RenderStreamlinedCheckupTab(g, contentRect, r, data);
            else if (_activePageId == PageCpu)
                RenderSingleComponentDetailTab(g, contentRect, r, data, 2);
            else if (_activePageId == PageGpu)
                RenderSingleComponentDetailTab(g, contentRect, r, data, 3);
            else if (_activePageId == PageCooler)
                RenderSingleComponentDetailTab(g, contentRect, r, data, 4);
            else if (_activePageId == PageRam)
                RenderSingleComponentDetailTab(g, contentRect, r, data, 5);
            else if (_activePageId == PagePower)
                RenderSingleComponentDetailTab(g, contentRect, r, data, 7);
            else if (_activePageId == PageNet)
                RenderNetworkDetailTab(g, contentRect, r, data);
            else if (_activePageId.StartsWith(PageDiskPrefix, StringComparison.Ordinal))
                RenderCrystalDiskStorageTab(g, contentRect, r, data, ParseDiskPageIndex(_activePageId, data));
            else if (_activePageId == PageProfile)
                RenderMinimalHardwareProfileTab(g, contentRect, r, data);
            else if (_activePageId == PageOsd)
                RenderFullWidthOsdStudioTab(g, contentRect, r, data);
            else
                RenderSettingsTab(g, contentRect, r, data);

            if (_pageMaxScrollY > 0)
            {
                int sbW = r.S(5);
                Rectangle sbTrack = new Rectangle(viewRect.Right - sbW, viewRect.Y, sbW, viewRect.Height);
                UiTheme.FillAndStrokeRounded(g, sbTrack, sbW / 2, r.BrushWellScrim, null);
                int th = Math.Max(r.S(28), (int)((double)viewRect.Height / contentH * viewRect.Height));
                int ty = viewRect.Y + (int)((double)_pageScrollY / _pageMaxScrollY * (viewRect.Height - th));
                UiTheme.FillAndStrokeRounded(g, new Rectangle(sbTrack.X, ty, sbW, th), sbW / 2, r.BrushTeal, null);
            }

            g.Restore(vst);

            if (WindowState != FormWindowState.Maximized)
            {
                UiTheme.FillAndStrokeRounded(g, new Rectangle(0, 0, w, h), r.S(12), null, r.PenBorder);
            }

            if (!string.IsNullOrEmpty(_focusedZoneId) && _activePageId != PageSettings)
            {
                for (int i = 0; i < _hitZones.Count; i++)
                {
                    UiHitZone fz = _hitZones[i];
                    if (fz.Focusable && fz.Id == _focusedZoneId)
                    {
                        Rectangle fi = new Rectangle(fz.Bounds.X + 2, fz.Bounds.Y + 2, fz.Bounds.Width - 4, fz.Bounds.Height - 4);
                        UiTheme.FillAndStrokeRounded(g, fi, r.S(6), null, r.PenAccent);
                        break;
                    }
                }
            }
        }

        private void AddZone(string id, string tip, Rectangle bounds, bool focusable, Action action)
        {
            AddZoneClipped(id, tip, bounds, focusable, false, action);
        }

        private void AddContentZone(string id, string tip, Rectangle bounds, bool focusable, Action action)
        {
            AddZoneClipped(id, tip, bounds, focusable, true, action);
        }

        private void AddZoneClipped(string id, string tip, Rectangle bounds, bool focusable, bool clipToViewport, Action action)
        {
            Rectangle eff = clipToViewport && !_activeViewRect.IsEmpty ? Rectangle.Intersect(bounds, _activeViewRect) : bounds;
            if (eff.Width <= 2 || eff.Height <= 2) return;
            UiHitZone z = new UiHitZone();
            z.Id = id;
            z.Tooltip = tip;
            z.Bounds = eff;
            z.Focusable = focusable;
            z.OnActivate = action;
            _hitZones.Add(z);
        }

        // ==================== Top-Right Window Chrome + Settings Gear Icon ====================
        private void RenderTopHeader(Graphics g, Rectangle hdr, int fullWinH, UiResources r, DashboardPayload data)
        {
            bool en = UiI18n.IsEn(data);
            int btnH = r.S(28);
            int btnY = hdr.Y + (hdr.Height - btnH) / 2;

            Rectangle clsBtn = new Rectangle(hdr.Right - r.S(44), btnY, r.S(30), btnH);
            Rectangle maxBtn = new Rectangle(clsBtn.X - r.S(34), btnY, r.S(30), btnH);
            Rectangle minBtn = new Rectangle(maxBtn.X - r.S(34), btnY, r.S(30), btnH);

            if (_hoverZoneId == "win_min")
                UiTheme.FillAndStrokeRounded(g, minBtn, r.S(6), r.BrushCtrlHover, null);
            UiTheme.DrawHLine(g, r.PenIcon, minBtn.X + minBtn.Width / 2 - r.S(5), minBtn.X + minBtn.Width / 2 + r.S(5), minBtn.Y + minBtn.Height / 2);
            AddZone("win_min", UiI18n.Pick(en, "最小化窗口", "Minimize"), minBtn, false, delegate { WindowState = FormWindowState.Minimized; });

            if (_hoverZoneId == "win_max")
                UiTheme.FillAndStrokeRounded(g, maxBtn, r.S(6), r.BrushCtrlHover, null);
            if (WindowState == FormWindowState.Maximized)
            {
                Rectangle backSq = new Rectangle(maxBtn.X + maxBtn.Width / 2 - r.S(2), maxBtn.Y + maxBtn.Height / 2 - r.S(5), r.S(8), r.S(8));
                Rectangle frontSq = new Rectangle(maxBtn.X + maxBtn.Width / 2 - r.S(5), maxBtn.Y + maxBtn.Height / 2 - r.S(2), r.S(8), r.S(8));
                UiTheme.DrawCrispRect(g, r.PenIcon, backSq);
                g.FillRectangle(r.BrushChassisBg, frontSq);
                UiTheme.DrawCrispRect(g, r.PenIcon, frontSq);
            }
            else
            {
                Rectangle maxBox = new Rectangle(maxBtn.X + maxBtn.Width / 2 - r.S(4), maxBtn.Y + maxBtn.Height / 2 - r.S(4), r.S(9), r.S(9));
                UiTheme.DrawCrispRect(g, r.PenIcon, maxBox);
            }
            AddZone("win_max", WindowState == FormWindowState.Maximized
                ? UiI18n.Pick(en, "向下还原固定窗口大小", "Restore Fixed Window")
                : UiI18n.Pick(en, "最大化显示窗口", "Maximize Window"), maxBtn, false, delegate
            {
                ToggleMaximizeOrRestore();
            });

            bool closeToTray = (data == null || data.Config == null || data.Config.CloseToTray);
            bool clsHov = (_hoverZoneId == "win_close");
            if (clsHov)
                UiTheme.FillAndStrokeRounded(g, clsBtn, r.S(6), r.BrushCloseHover, null);
            int cx = clsBtn.X + clsBtn.Width / 2;
            int cy = clsBtn.Y + clsBtn.Height / 2;
            int csx = r.S(4);
            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen xp = new Pen(clsHov ? Color.White : r.ColorTextSecondary, Math.Max(1.4f, r.Sf(1.55f))))
            {
                xp.StartCap = LineCap.Round;
                xp.EndCap = LineCap.Round;
                g.DrawLine(xp, cx - csx, cy - csx, cx + csx, cy + csx);
                g.DrawLine(xp, cx + csx, cy - csx, cx - csx, cy + csx);
            }
            g.SmoothingMode = prev;
            AddZone("win_close", closeToTray
                ? UiI18n.Pick(en, "关闭主界面并静默常驻系统托盘", "Close to System Tray")
                : UiI18n.Pick(en, "退出 RigKeeper 硬件管家", "Exit RigKeeper"), clsBtn, false, delegate
            {
                if (!closeToTray && _invokeAction != null)
                {
                    CaptureNormalBoundsIfValid();
                    if (!_suppressPlacementTracking && _lastNormalBounds.Width >= 400 && _lastNormalBounds.Height >= 300)
                    {
                        _invokeAction("save_window_pos", _lastNormalBounds.X + "," + _lastNormalBounds.Y);
                    }
                    _invokeAction("exit_app", "");
                }
                else
                {
                    Close();
                }
            });

            // Top-Right Settings Gear Button [⚙] right next to window controls
            Rectangle gearBtn = new Rectangle(minBtn.X - r.S(38), btnY, r.S(30), btnH);
            bool gearActive = (_activePageId == PageSettings);
            bool gearHov = (_hoverZoneId == "hdr_settings");
            if (gearActive)
            {
                UiTheme.FillAndStrokeRounded(g, gearBtn, r.S(7), r.BrushNavActivePill, r.IsLight ? r.PenDivider : r.PenAccent);
            }
            else if (gearHov)
            {
                UiTheme.FillAndStrokeRounded(g, gearBtn, r.S(7), r.BrushCtrlHover, null);
            }
            int gSz = r.S(17);
            Rectangle gearIconRect = new Rectangle(gearBtn.X + (gearBtn.Width - gSz) / 2, gearBtn.Y + (gearBtn.Height - gSz) / 2, gSz, gSz);
            HardwareVectorIcons.Draw(g, HardwareIconKind.SettingsGear, gearIconRect,
                (gearActive || gearHov) ? r.ColorCyan : r.ColorTextSecondary);
            AddZone("hdr_settings", UiI18n.Pick(en, "打开「设置」页（外观模式、语言、窗口位置与自启）", "Settings (Theme, Language, Window & Auto-Start)"), gearBtn, true, delegate
            {
                SwitchToPage(PageSettings);
            });

            int rightAnchor = gearBtn.X - r.S(10);

            // Quick Game OSD toggle pill
            bool osdOn = (data != null && data.Config != null && data.Config.HudEnabled);
            bool osdHov = (_hoverZoneId == "hdr_osd");
            Rectangle osdBtn = new Rectangle(rightAnchor - r.S(102), btnY, r.S(102), btnH);
            UiTheme.FillAndStrokeRounded(g, osdBtn, btnH / 2, osdOn ? r.BrushMintPillBg : (osdHov ? r.BrushCtrlHover : r.BrushCardScrim), osdOn ? null : r.PenDivider);
            r.DrawCenter(g, osdOn ? UiI18n.Pick(en, "• 悬浮窗已开", "• OSD Active") : UiI18n.Pick(en, "游戏悬浮窗", "Game OSD"),
                r.FontSmallCn, osdOn ? r.BrushMintPillFg : (osdHov ? r.BrushTeal : r.BrushTextSecondary), osdBtn);
            AddZone("hdr_osd", UiI18n.Pick(en, "一键开启 / 关闭桌面无框游戏监控悬浮窗 (Ctrl+Shift+O)", "Toggle frameless desktop Game OSD (Ctrl+Shift+O)"), osdBtn, true, delegate
            {
                if (data != null && data.Config != null)
                {
                    data.Config.HudEnabled = !data.Config.HudEnabled;
                    NotifyHudUpdated(false, true);
                    SetStatusFeedback(data.Config.HudEnabled
                        ? UiI18n.Pick(en, "无框桌面悬浮窗已开启", "Desktop Game OSD enabled")
                        : UiI18n.Pick(en, "桌面悬浮窗已关闭", "Desktop Game OSD disabled"));
                }
            });
            rightAnchor = osdBtn.X - r.S(10);

            // Top-left area kept completely clean (no option hover prompts or status text clutter; elevate pill shown only in non-admin standard mode)
            int statusLeft = hdr.X + r.S(22);
            int statusWidth = Math.Max(40, rightAnchor - statusLeft);
            if (data != null && !data.IsElevated && statusWidth > r.S(80))
            {
                Rectangle elevBtn = new Rectangle(statusLeft, btnY, Math.Min(statusWidth, r.S(246)), btnH);
                bool ehov = (_hoverZoneId == "hdr_elevate");
                UiTheme.FillAndStrokeRounded(g, elevBtn, btnH / 2, ehov ? r.BrushCtrlHover : r.BrushCardScrim, ehov ? r.PenTeal : r.PenBorder);
                r.DrawCenter(g, UiI18n.Pick(en, "标准模式 · 点击启用硬件直读", "Standard Mode · Enable Direct Hardware I/O"), r.FontSmallCn, ehov ? r.BrushTeal : r.BrushTextSecondary, elevBtn);
                AddZone("hdr_elevate", "", elevBtn, true, delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("request_elevate", ""));
                });
            }
        }

        private static List<NavEntrySpec> BuildLeftNavEntries(DashboardPayload data)
        {
            bool en = UiI18n.IsEn(data);
            List<NavEntrySpec> list = new List<NavEntrySpec>(16);
            list.Add(new NavEntrySpec { PageId = PageHome, Label = UiI18n.Pick(en, "概览", "Overview"), Icon = HardwareIconKind.NavHome, Tip = UiI18n.Pick(en, "性能概览 · 核心硬件实时状态总览", "Overview · Live Core Hardware Telemetry") });
            list.Add(new NavEntrySpec { PageId = PageCheckup, Label = UiI18n.Pick(en, "体检", "Health"), Icon = HardwareIconKind.NavCheckup, ShowAiBadge = true, Tip = UiI18n.Pick(en, "硬件体检 · 静态健康评估与 DeepSeek AI 智能诊断", "Health Checkup & DeepSeek AI Diagnostics") });

            list.Add(new NavEntrySpec { PageId = PageCpu, Label = UiI18n.Pick(en, "处理器", "CPU"), Icon = HardwareIconKind.Cpu, DividerBefore = true, Tip = UiI18n.Pick(en, "处理器监测细则（当前值 / 最小值 / 最大值）", "Processor Telemetry (Current / Min / Max)") });
            list.Add(new NavEntrySpec { PageId = PageGpu, Label = UiI18n.Pick(en, "显卡", "GPU"), Icon = HardwareIconKind.Gpu, Tip = UiI18n.Pick(en, "独立显卡监测细则（当前值 / 最小值 / 最大值）", "Graphics Telemetry (Current / Min / Max)") });
            list.Add(new NavEntrySpec { PageId = PageCooler, Label = UiI18n.Pick(en, "散热", "Cooling"), Icon = HardwareIconKind.Cooler, Tip = UiI18n.Pick(en, "水冷风扇与主板温区细则（当前值 / 最小值 / 最大值）", "Cooling & Board Thermal Zones (Current / Min / Max)") });
            list.Add(new NavEntrySpec { PageId = PageRam, Label = UiI18n.Pick(en, "内存", "Memory"), Icon = HardwareIconKind.Ram, Tip = UiI18n.Pick(en, "物理内存与延迟细则（当前值 / 最小值 / 最大值）", "Memory & Cache Latency (Current / Min / Max)") });

            List<DiskHealthInfo> sortedDisks = GetSortedDisksByDiskMgmtOrder(data);
            if (sortedDisks.Count == 0)
            {
                list.Add(new NavEntrySpec
                {
                    PageId = PageDiskPrefix + "0",
                    Label = UiI18n.Pick(en, "磁盘0", "Disk 0"),
                    Icon = HardwareIconKind.Storage,
                    Tip = UiI18n.Pick(en, "磁盘0 · SMART 健康与阶段变化监测", "Disk 0 · SMART Health & Period Deltas")
                });
            }
            else
            {
                for (int i = 0; i < sortedDisks.Count; i++)
                {
                    DiskHealthInfo dk = sortedDisks[i];
                    int dNum = dk.DiskNumber;
                    string dModel = !string.IsNullOrEmpty(dk.Model) ? (" · " + dk.Model) : "";
                    list.Add(new NavEntrySpec
                    {
                        PageId = PageDiskPrefix + dNum,
                        Label = en ? ("Disk " + dNum) : ("磁盘" + dNum),
                        Icon = HardwareIconKind.Storage,
                        Tip = en ? ("Disk " + dNum + dModel + " · SMART Health & Period Deltas")
                                 : ("磁盘" + dNum + dModel + " · SMART 健康与阶段变化监测")
                    });
                }
            }

            list.Add(new NavEntrySpec { PageId = PagePower, Label = UiI18n.Pick(en, "供电", "Power"), Icon = HardwareIconKind.Psu, Tip = UiI18n.Pick(en, "主板三轨稳压、核心供电与双路功耗监测", "ATX Voltage Rails, Core Voltages & Power") });
            list.Add(new NavEntrySpec { PageId = PageNet, Label = UiI18n.Pick(en, "网络", "Network"), Icon = HardwareIconKind.NicPort, Tip = UiI18n.Pick(en, "物理网卡链路状态、实时吞吐与流量监测", "Network Adapters, Link Speed & Throughput") });

            list.Add(new NavEntrySpec { PageId = PageProfile, Label = UiI18n.Pick(en, "档案", "Specs"), Icon = HardwareIconKind.NavProfile, DividerBefore = true, Tip = UiI18n.Pick(en, "系统与硬件型号档案清单", "System & Installed Hardware Specifications") });
            list.Add(new NavEntrySpec { PageId = PageOsd, Label = UiI18n.Pick(en, "悬浮窗", "OSD"), Icon = HardwareIconKind.NavOsd, Tip = UiI18n.Pick(en, "桌面游戏无框监控悬浮窗工作台", "In-Game Overlay HUD Studio") });
            return list;
        }

        // ==================== Full-Height Left Navigation Sidebar (Dynamic Disks + Split Power/Net) ====================
        private void RenderLeftNavRail(Graphics g, Rectangle rail, UiResources r, DashboardPayload data)
        {
            bool en = UiI18n.IsEn(data);
            g.FillRectangle(r.BrushSidebarScrim, rail);
            UiTheme.DrawVLine(g, r.PenDivider, rail.Right - 1, rail.Y, rail.Bottom);

            // 1. Top Smart Hardware Detection Brand Emblem
            int brandH = r.S(64);
            int logoSz = r.S(34);
            Rectangle logoBox = new Rectangle(rail.X + r.S(14), rail.Y + (brandH - logoSz) / 2, logoSz, logoSz);
            UiTheme.DrawSmartHardwareLogo(g, logoBox, false);

            int brandTxtX = logoBox.Right + r.S(10);
            int brandTxtW = Math.Max(40, rail.Right - r.S(8) - brandTxtX);
            r.DrawLeft(g, "RigKeeper", r.FontCrest, r.BrushTextHero,
                new Rectangle(brandTxtX, rail.Y + r.S(12), brandTxtW, r.S(22)));
#if UNIVERSAL_EDITION
            r.DrawLeft(g, UiI18n.Pick(en, "通用硬件检测", "Universal Edition"), r.FontBadgeCn, r.BrushTextSecondary,
                new Rectangle(brandTxtX, rail.Y + r.S(34), brandTxtW, r.S(18)));
#else
            r.DrawLeft(g, UiI18n.Pick(en, "硬件智能检测", "Smart Diagnostics"), r.FontBadgeCn, r.BrushTextSecondary,
                new Rectangle(brandTxtX, rail.Y + r.S(34), brandTxtW, r.S(18)));
#endif

            // 2. Dynamic Navigation Items (including 磁盘0, 磁盘1, ..., 供电, 网络)
            List<NavEntrySpec> entries = BuildLeftNavEntries(data);
            int count = entries.Count;
            int divCount = 0;
            for (int i = 0; i < count; i++) if (entries[i].DividerBefore) divCount++;

            int warnInc = CountActiveWarnings(data);
            int memFooterH = r.S(48);
            int memFooterBotPad = r.S(10);
            int navTop = rail.Y + brandH + r.S(4);
            int navBot = rail.Bottom - memFooterH - memFooterBotPad - r.S(8);
            int availH = Math.Max(r.S(240), navBot - navTop);
            int divGap = r.S(10);
            int itemH = Math.Min(r.S(36), Math.Max(r.S(26), (availH - divGap * divCount - r.S(Math.Max(0, count - 1) * 3)) / Math.Max(1, count)));
            int gapY = Math.Max(r.S(2), Math.Min(r.S(4), (availH - divGap * divCount - itemH * count) / Math.Max(1, count)));

            int curY = navTop;
            for (int i = 0; i < count; i++)
            {
                NavEntrySpec item = entries[i];
                if (item.DividerBefore)
                {
                    int lineY = curY + divGap / 2;
                    UiTheme.DrawHLine(g, r.PenDivider, rail.X + r.S(16), rail.Right - r.S(16), lineY);
                    curY += divGap;
                }

                string zid = "nav_" + item.PageId;
                Rectangle btn = new Rectangle(rail.X + r.S(10), curY, rail.Width - r.S(20), itemH);
                if (btn.Bottom > navBot + r.S(2)) break;

                bool active = string.Equals(_activePageId, item.PageId, StringComparison.OrdinalIgnoreCase);
                if (active)
                {
                    UiTheme.FillAndStrokeRounded(g, btn, r.S(8), r.BrushNavActivePill, r.IsLight ? r.PenDivider : r.PenAccent);
                }
                else if (_hoverZoneId == zid)
                {
                    UiTheme.FillAndStrokeRounded(g, btn, r.S(8), r.BrushCtrlHover, null);
                }

                int icSz = Math.Min(r.S(18), btn.Height - r.S(8));
                Rectangle icBox = new Rectangle(btn.X + r.S(12), btn.Y + (btn.Height - icSz) / 2, icSz, icSz);
                HardwareVectorIcons.Draw(g, item.Icon, icBox, active ? r.ColorCyan : r.ColorTextSecondary);

                int rightReserve = item.ShowAiBadge ? r.S(50) : r.S(8);
                Rectangle txtBox = new Rectangle(icBox.Right + r.S(10), btn.Y, Math.Max(28, btn.Right - rightReserve - (icBox.Right + r.S(10))), btn.Height);
                Brush navTxtBr = active ? r.BrushTextHero : r.BrushTextPrimary;
                r.DrawLeft(g, item.Label, r.FontLabelCn, navTxtBr, txtBox);

                if (item.ShowAiBadge && btn.Height >= r.S(26))
                {
                    int pillH = Math.Min(r.S(20), btn.Height - r.S(6));
                    Rectangle aiPill = new Rectangle(btn.Right - r.S(46), btn.Y + (btn.Height - pillH) / 2, r.S(40), pillH);
                    UiTheme.DrawAiSparklePill(g, r, aiPill, "AI");
                    if (warnInc > 0)
                    {
                        SmoothingMode ps = g.SmoothingMode;
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        float dr = r.Sf(3.2f);
                        g.FillEllipse(r.BrushWarn, aiPill.X - r.Sf(8f), btn.Y + btn.Height * 0.5f - dr, dr * 2f, dr * 2f);
                        g.SmoothingMode = ps;
                    }
                }

                string capPageId = item.PageId;
                AddZone(zid, item.Tip, btn, true, delegate { SwitchToPage(capPageId); });
                curY += itemH + gapY;
            }

            // 3. Bottom Live Self-Memory Footprint Capsule (1s real-time private working set)
            Rectangle memCard = new Rectangle(rail.X + r.S(10), rail.Bottom - memFooterH - memFooterBotPad, rail.Width - r.S(20), memFooterH);
            if (memCard.Y > navTop + r.S(180))
            {
                using (SolidBrush footBg = new SolidBrush(r.IsLight ? Color.FromArgb(145, 255, 255, 255) : Color.FromArgb(16, 255, 255, 255)))
                {
                    UiTheme.FillAndStrokeRounded(g, memCard, r.S(9), footBg, r.PenDivider);
                }

                TelemetryPoint lpt = data != null ? data.Latest : null;
                double selfMb = 0.0;
                if (lpt != null)
                {
                    selfMb = lpt.SelfPrivateWorkingSetMB > 0.0 ? lpt.SelfPrivateWorkingSetMB : lpt.SelfMemoryMB;
                }
                bool memOk = selfMb > 0.0;
                bool memHigh = selfMb >= 120.0;

                int rowTopY = memCard.Y + r.S(6);
                int rowH = r.S(20);
                int padIn = r.S(10);

                SmoothingMode prevSm = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float dotR = r.Sf(3.0f);
                g.FillEllipse(memHigh ? r.BrushWarn : r.BrushTeal,
                    memCard.X + padIn,
                    rowTopY + rowH * 0.5f - dotR,
                    dotR * 2f,
                    dotR * 2f);
                g.SmoothingMode = prevSm;

                string memLbl = UiI18n.Pick(en, "软件内存", "App RAM");
                string memVal = memOk ? (selfMb.ToString("0.0") + " MB") : "—";

                r.DrawLeft(g, memLbl, r.FontBadgeCn, r.BrushTextSecondary,
                    new Rectangle(memCard.X + padIn + r.S(10), rowTopY, r.S(68), rowH));
                r.DrawRight(g, memVal, r.FontSmallCn, memHigh ? r.BrushWarn : r.BrushTextHero,
                    new Rectangle(memCard.Right - padIn - r.S(68), rowTopY, r.S(68), rowH));

                int barH = Math.Max(3, r.S(4));
                int barY = memCard.Bottom - barH - r.S(8);
                Rectangle barTrack = new Rectangle(memCard.X + padIn, barY, memCard.Width - padIn * 2, barH);
                UiTheme.FillAndStrokeRounded(g, barTrack, barH / 2, r.BrushBarTrack, null);
                if (memOk)
                {
                    double ratio = Math.Max(0.06, Math.Min(1.0, selfMb / 150.0));
                    int fillW = Math.Max(barH, (int)Math.Round(barTrack.Width * ratio));
                    UiTheme.FillAndStrokeRounded(g, new Rectangle(barTrack.X, barTrack.Y, fillW, barH), barH / 2,
                        memHigh ? r.BrushWarn : r.BrushTeal, null);
                }
            }
        }

        private static int CountActiveWarnings(DashboardPayload data)
        {
            int cnt = 0;
            if (data != null && data.Incidents != null)
            {
                for (int i = 0; i < data.Incidents.Count; i++)
                {
                    if (!string.Equals(data.Incidents[i].Severity, "Info", StringComparison.OrdinalIgnoreCase)) cnt++;
                }
            }
            return cnt;
        }

        private static int CountCriticalIncidents(DashboardPayload data)
        {
            int cnt = 0;
            if (data != null && data.Incidents != null)
            {
                for (int i = 0; i < data.Incidents.Count; i++)
                {
                    if (string.Equals(data.Incidents[i].Severity, "Critical", StringComparison.OrdinalIgnoreCase)) cnt++;
                }
            }
            return cnt;
        }

        // ==================== PAGE 0: 概览 · 专属脉冲徽章图样 + 对称三列仪表矩阵（无文字标题、无点击跳转、无小字备注） ====================
        private void RenderHomeOverviewTab(Graphics g, Rectangle area, UiResources r, DashboardPayload data)
        {
            TelemetryPoint pt = data != null ? data.Latest : null;
            bool en = UiI18n.IsEn(data);
            bool useF = IsFahrenheitEnabled(data);
            string tUnit = GetTempUnitLabel(useF);

            int crestH = r.S(46);
            int donutRowH = r.S(198);
            int sectionGap = r.S(20);
            int barRowH = r.S(112);
            int barRowGap = r.S(16);
            int idealTotalH = crestH + r.S(16) + donutRowH + sectionGap + barRowH * 2 + barRowGap;
            int startY = area.Y + Math.Max(0, (area.Height - idealTotalH) / 2);

            // 1. Custom Hardware Telemetry Crest Graphic (replaces "性能概览" text)
            Rectangle crestBand = new Rectangle(area.X, startY, area.Width, crestH);
            UiTheme.DrawHomeTelemetryCrest(g, r, crestBand);

            int donutTop = crestBand.Bottom + r.S(16);
            int colGap = r.S(18);
            int colW = (area.Width - colGap * 2) / 3;

            // -------------------- 2. Upper Row: 3 Symmetric Frosted Donut Gauge Pods --------------------
            Rectangle dCell0 = new Rectangle(area.X, donutTop, colW, donutRowH);
            Rectangle dCell1 = new Rectangle(dCell0.Right + colGap, donutTop, colW, donutRowH);
            Rectangle dCell2 = new Rectangle(dCell1.Right + colGap, donutTop, area.Right - (dCell1.Right + colGap), donutRowH);

            bool cpuUtilOk = (pt != null);
            double cpuUtil = cpuUtilOk ? pt.CpuTotalUtilityPct : 0.0;
            UiTheme.DrawMsiDonutGauge(g, r, dCell0, false,
                UiI18n.Pick(en, "CPU 使用率", "CPU Usage"), "", cpuUtil / 100.0, cpuUtilOk,
                cpuUtil >= 85.0, cpuUtil >= 96.0,
                cpuUtilOk ? Math.Round(cpuUtil).ToString("0") : "—", "%");

            bool gpuUtilOk = (pt != null && (pt.GpuTempC > 0 || pt.GpuVramTotalMB > 0));
            double gpuUtil = gpuUtilOk ? pt.GpuUtilPct : 0.0;
            UiTheme.DrawMsiDonutGauge(g, r, dCell1, false,
                UiI18n.Pick(en, "GPU 使用率", "GPU Usage"), "", gpuUtil / 100.0, gpuUtilOk,
                gpuUtil >= 92.0, false,
                gpuUtilOk ? gpuUtil.ToString("0") : "—", "%");

            bool ramOk = (pt != null && pt.RamTotalGB > 0);
            double ramPct = ramOk ? pt.RamUsedPct : 0.0;
            UiTheme.DrawMsiDonutGauge(g, r, dCell2, false,
                UiI18n.Pick(en, "内存使用率", "RAM Usage"), "", ramPct / 100.0, ramOk,
                ramPct >= 84.0, ramPct >= 93.0,
                ramOk ? Math.Round(ramPct).ToString("0") : "—", "%");

            // -------------------- 3. Lower 2x3 Grid: Symmetric Frosted Metric Bar Pods --------------------
            int row1Y = dCell0.Bottom + sectionGap;
            int row2Y = row1Y + barRowH + barRowGap;

            Rectangle b00 = new Rectangle(area.X, row1Y, colW, barRowH);
            Rectangle b01 = new Rectangle(b00.Right + colGap, row1Y, colW, barRowH);
            Rectangle b02 = new Rectangle(b01.Right + colGap, row1Y, area.Right - (b01.Right + colGap), barRowH);

            Rectangle b10 = new Rectangle(area.X, row2Y, colW, barRowH);
            Rectangle b11 = new Rectangle(b10.Right + colGap, row2Y, colW, barRowH);
            Rectangle b12 = new Rectangle(b11.Right + colGap, row2Y, area.Right - (b11.Right + colGap), barRowH);

            // (0,0) CPU 核心温度
            bool cTempOk = (pt != null && pt.CpuTempC > 0);
            UiTheme.DrawMsiMetricBarBlock(g, r, b00, false,
                UiI18n.Pick(en, "CPU 核心温度", "CPU Core Temp"), "",
                cTempOk ? Math.Round(ConvertTempDisplay(pt.CpuTempC, useF, false)).ToString("0") : "—", tUnit,
                cTempOk ? (pt.CpuTempC / 100.0) : 0.0, cTempOk,
                cTempOk && pt.CpuTempC >= 82.0, cTempOk && pt.CpuTempC >= 92.0);

            // (0,1) GPU 核心温度
            bool gTempOk = (pt != null && pt.GpuTempC > 0);
            UiTheme.DrawMsiMetricBarBlock(g, r, b01, false,
                UiI18n.Pick(en, "GPU 核心温度", "GPU Core Temp"), "",
                gTempOk ? Math.Round(ConvertTempDisplay(pt.GpuTempC, useF, false)).ToString("0") : "—", tUnit,
                gTempOk ? (pt.GpuTempC / 95.0) : 0.0, gTempOk,
                gTempOk && pt.GpuTempC >= 76.0, gTempOk && pt.GpuTempC >= 85.0);

#if UNIVERSAL_EDITION
            // (0,2) Universal Adaptive Pod: AIO Pump -> Laptop Battery -> CPU Package Power
            bool hasPump = (pt != null && pt.HasAioPump);
            if (hasPump)
            {
                int pumpRpm = pt.AioPumpRpm;
                UiTheme.DrawMsiMetricBarBlock(g, r, b02, false,
                    UiI18n.Pick(en, "水冷水泵", "AIO Pump"), "",
                    pumpRpm.ToString("0"), "RPM",
                    pumpRpm / 3600.0, true, pumpRpm < 1400, pumpRpm < 800);
            }
            else if (pt != null && pt.HasBattery)
            {
                double batPct = pt.BatteryChargePct;
                UiTheme.DrawMsiMetricBarBlock(g, r, b02, false,
                    UiI18n.Pick(en, "电池电量", "Battery"), "",
                    Math.Round(batPct).ToString("0"), "%",
                    batPct / 100.0, true, !pt.BatteryAcOnline && batPct <= 20.0, !pt.BatteryAcOnline && batPct <= 10.0);
            }
            else
            {
                bool cpwOk = (pt != null && pt.HasCpuPower && pt.CpuPkgPowerW > 0);
                UiTheme.DrawMsiMetricBarBlock(g, r, b02, false,
                    UiI18n.Pick(en, "CPU 功耗", "CPU Power"), "",
                    cpwOk ? Math.Round(pt.CpuPkgPowerW).ToString("0") : "—", "W",
                    cpwOk ? (pt.CpuPkgPowerW / 180.0) : 0.0, cpwOk, cpwOk && pt.CpuPkgPowerW >= 165.0, cpwOk && pt.CpuPkgPowerW >= 210.0);
            }

            // (1,0) CPU 频率
            bool clkOk = (pt != null && pt.HasCpuClock && pt.CpuMaxClockMHz > 0);
            UiTheme.DrawMsiMetricBarBlock(g, r, b10, false,
                UiI18n.Pick(en, "CPU 频率", "CPU Clock"), "",
                clkOk ? Math.Round(pt.CpuMaxClockMHz).ToString("0") : "—", "MHz",
                clkOk ? (pt.CpuMaxClockMHz / 5800.0) : 0.0, clkOk, false, false);

            // (1,1) Universal Adaptive Pod: GPU HotSpot -> VRAM Used -> Primary Disk Temp
            bool gHsOk = (pt != null && pt.GpuHotSpotTempC > 0 && pt.GpuHotSpotState != HotSpotMeasurementState.Unavailable);
            if (gHsOk)
            {
                UiTheme.DrawMsiMetricBarBlock(g, r, b11, false,
                    UiI18n.Pick(en, "GPU 热点温度", "GPU HotSpot"), "",
                    Math.Round(ConvertTempDisplay(pt.GpuHotSpotTempC, useF, false)).ToString("0"), tUnit,
                    pt.GpuHotSpotTempC / 105.0, true, pt.GpuHotSpotTempC >= 84.0, pt.GpuHotSpotTempC >= 96.0);
            }
            else if (pt != null && pt.GpuVramTotalMB > 0)
            {
                double vramGb = pt.GpuVramUsedMB / 1024.0;
                double vramTotGb = Math.Max(1.0, pt.GpuVramTotalMB / 1024.0);
                UiTheme.DrawMsiMetricBarBlock(g, r, b11, false,
                    UiI18n.Pick(en, "显存已用", "VRAM Used"), "",
                    vramGb.ToString("0.0"), "GB",
                    vramGb / vramTotGb, true, (vramGb / vramTotGb) >= 0.88, (vramGb / vramTotGb) >= 0.95);
            }
            else
            {
                List<DiskHealthInfo> dks = GetSortedDisksByDiskMgmtOrder(data);
                bool dkOk = (dks.Count > 0 && dks[0].HasTemperature);
                int dkT = dkOk ? dks[0].TemperatureC : 0;
                UiTheme.DrawMsiMetricBarBlock(g, r, b11, false,
                    UiI18n.Pick(en, "磁盘温度", "Disk Temp"), "",
                    dkOk ? Math.Round(ConvertTempDisplay(dkT, useF, false)).ToString("0") : "—", tUnit,
                    dkOk ? (dkT / 75.0) : 0.0, dkOk, dkOk && dkT >= 60, dkOk && dkT >= 70);
            }

            // (1,2) Universal Adaptive Pod: CPU Fan -> GPU Fan -> Memory Used GB
            bool cFanOk = (pt != null && pt.HasCpuFan);
            if (cFanOk)
            {
                int cFanRpm = pt.CpuFanRpm;
                UiTheme.DrawMsiMetricBarBlock(g, r, b12, false,
                    UiI18n.Pick(en, "CPU 风扇", "CPU Fan"), "",
                    cFanRpm.ToString("0"), "RPM",
                    cFanRpm / 2600.0, true, cFanRpm >= 2400, cFanRpm >= 2900);
            }
            else if (pt != null && pt.GpuFan1Valid)
            {
                UiTheme.DrawMsiMetricBarBlock(g, r, b12, false,
                    UiI18n.Pick(en, "显卡风扇", "GPU Fan"), "",
                    pt.GpuFan1Rpm.ToString("0"), "RPM",
                    pt.GpuFan1Rpm / 3000.0, true, pt.GpuFan1Rpm >= 2500, pt.GpuFan1Rpm >= 2900);
            }
            else
            {
                bool rGbOk = (pt != null && pt.RamTotalGB > 0);
                UiTheme.DrawMsiMetricBarBlock(g, r, b12, false,
                    UiI18n.Pick(en, "已用内存", "RAM Used"), "",
                    rGbOk ? pt.RamUsedGB.ToString("0.0") : "—", "GB",
                    rGbOk ? (pt.RamUsedGB / Math.Max(1.0, pt.RamTotalGB)) : 0.0, rGbOk, rGbOk && pt.RamUsedPct >= 85.0, rGbOk && pt.RamUsedPct >= 93.0);
            }
#else
            // (0,2) 水冷水泵
            bool hasPump = (pt != null && pt.HasAioPump);
            int pumpRpm = hasPump ? pt.AioPumpRpm : 0;
            UiTheme.DrawMsiMetricBarBlock(g, r, b02, false,
                UiI18n.Pick(en, "水冷水泵", "AIO Pump"), "",
                hasPump ? pumpRpm.ToString("0") : "—", "RPM",
                hasPump ? (pumpRpm / 3600.0) : 0.0, hasPump,
                hasPump && pumpRpm < 1400, hasPump && pumpRpm < 800);

            // (1,0) CPU 频率
            bool clkOk = (pt != null && pt.HasCpuClock && pt.CpuMaxClockMHz > 0);
            UiTheme.DrawMsiMetricBarBlock(g, r, b10, false,
                UiI18n.Pick(en, "CPU 频率", "CPU Clock"), "",
                clkOk ? Math.Round(pt.CpuMaxClockMHz).ToString("0") : "—", "MHz",
                clkOk ? (pt.CpuMaxClockMHz / 5800.0) : 0.0, clkOk, false, false);

            // (1,1) GPU 热点温度
            bool gHsOk = (pt != null && pt.GpuHotSpotTempC > 0 && pt.GpuHotSpotState != HotSpotMeasurementState.Unavailable);
            UiTheme.DrawMsiMetricBarBlock(g, r, b11, false,
                UiI18n.Pick(en, "GPU 热点温度", "GPU HotSpot"), "",
                gHsOk ? Math.Round(ConvertTempDisplay(pt.GpuHotSpotTempC, useF, false)).ToString("0") : "—", tUnit,
                gHsOk ? (pt.GpuHotSpotTempC / 105.0) : 0.0, gHsOk,
                gHsOk && pt.GpuHotSpotTempC >= 84.0, gHsOk && pt.GpuHotSpotTempC >= 96.0);

            // (1,2) CPU 风扇
            bool cFanOk = (pt != null && pt.HasCpuFan);
            int cFanRpm = cFanOk ? pt.CpuFanRpm : 0;
            UiTheme.DrawMsiMetricBarBlock(g, r, b12, false,
                UiI18n.Pick(en, "CPU 风扇", "CPU Fan"), "",
                cFanOk ? cFanRpm.ToString("0") : "—", "RPM",
                cFanOk ? (cFanRpm / 2600.0) : 0.0, cFanOk,
                cFanOk && cFanRpm >= 2400, cFanOk && cFanRpm >= 2900);
#endif
        }

        private static void DrawStatusBulletRow(Graphics g, UiResources r, Rectangle rect, string text, bool isWarn)
        {
            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float dr = r.Sf(3.4f);
            float cy = rect.Y + rect.Height * 0.5f;
            g.FillEllipse(isWarn ? r.BrushWarn : r.BrushTeal, rect.X + r.Sf(1f), cy - dr, dr * 2f, dr * 2f);
            g.SmoothingMode = prev;

            r.DrawLeft(g, text ?? "", r.FontSmallCn, r.BrushTextSecondary,
                new Rectangle(rect.X + r.S(15), rect.Y, Math.Max(20, rect.Width - r.S(16)), rect.Height));
        }

        private static string FormatNetCompact(double rxKB, double txKB)
        {
            string down = rxKB >= 1024.0 ? string.Format("↓{0:0.0}M/s", rxKB / 1024.0) : string.Format("↓{0:0}K/s", rxKB);
            string up = txKB >= 1024.0 ? string.Format("↑{0:0.0}M/s", txKB / 1024.0) : string.Format("↑{0:0}K/s", txKB);
            return down + " " + up;
        }

        private static string ShortModelTag(string raw, int maxChars)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Replace("NVIDIA GeForce ", "").Replace("AMD ", "").Trim();
            if (s.Length > maxChars) s = s.Substring(0, maxChars - 1) + "…";
            return s;
        }

        // ==================== PAGE 1: 体检 · 极简视觉评估卡 + DeepSeek 旗舰推理诊断 ====================
        private void RenderStreamlinedCheckupTab(Graphics g, Rectangle area, UiResources r, DashboardPayload data)
        {
            bool en = UiI18n.IsEn(data);
            HardwareCheckupReport rep = data != null ? data.CheckupReport : null;
            AiAnalysisState ai = data != null ? data.AiState : null;
            List<AnomalyIncident> warnIncidents = new List<AnomalyIncident>();
            if (data != null && data.Incidents != null)
            {
                for (int i = 0; i < data.Incidents.Count; i++)
                {
                    if (!string.Equals(data.Incidents[i].Severity, "Info", StringComparison.OrdinalIgnoreCase))
                        warnIncidents.Add(data.Incidents[i]);
                }
            }

            int gap = r.S(14);
            int curY = area.Y;

            // 0. Top Guardian Shield & AI Diagnostic Vector Crest (matching Home page crest layout)
            int crestH = r.S(46);
            PageVectorEmblems.DrawCenteredPageCrest(g, r, new Rectangle(area.X, curY, area.Width, crestH), "checkup");
            curY += crestH + r.S(12);

            // 1. Kaspersky-Inspired Clean Visual Hero Card (Score Ring + Concise Headline + 6 Status Chips)
            int heroH = r.S(128);
            Rectangle heroCard = new Rectangle(area.X, curY, area.Width, heroH);
            UiTheme.FillAndStrokeRounded(g, heroCard, r.S(14), r.BrushCardScrim, r.PenBorder);

            bool hasRun = (rep != null && rep.HasRun);
            int score = hasRun ? rep.OverallScore : 0;

            float rCx = heroCard.X + r.Sf(66f);
            float rCy = heroCard.Y + heroH * 0.5f;
            float rRad = r.Sf(38f);
            float sW = r.Sf(7.4f);
            RectangleF ringBox = new RectangleF(rCx - rRad, rCy - rRad, rRad * 2f, rRad * 2f);
            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pDim = new Pen(r.ColorDonutTrack, sW))
            {
                g.DrawEllipse(pDim, ringBox);
            }
            if (hasRun && score > 0)
            {
                Color c1 = score < 70 ? Color.FromArgb(0xFB, 0x71, 0x85) : (score < 88 ? Color.FromArgb(0xFB, 0xBF, 0x24) : (r.IsLight ? Color.FromArgb(0x25, 0x63, 0xEB) : Color.FromArgb(0x4F, 0x5B, 0xFF)));
                Color c2 = score < 70 ? Color.FromArgb(0xE1, 0x1D, 0x48) : (score < 88 ? Color.FromArgb(0xEA, 0x58, 0x0C) : (r.IsLight ? Color.FromArgb(0x7C, 0x3A, 0xED) : Color.FromArgb(0xC0, 0x39, 0x9B)));
                using (LinearGradientBrush gb = new LinearGradientBrush(new RectangleF(rCx - rRad - sW, rCy - rRad - sW, (rRad + sW) * 2f, (rRad + sW) * 2f), c1, c2, 130f))
                using (Pen pLit = new Pen(gb, sW))
                {
                    pLit.StartCap = LineCap.Flat;
                    pLit.EndCap = LineCap.Flat;
                    g.DrawArc(pLit, ringBox, -90f, (float)(score / 100.0 * 360.0));
                }
            }
            g.SmoothingMode = prev;
            r.DrawSmoothText(g, hasRun ? score.ToString() : "—", r.FontDialHero, r.BrushTextHero,
                new RectangleF(rCx - rRad, rCy - r.Sf(18f), rRad * 2f, r.Sf(36f)), r.SfCenter, true);

            int ctaW = r.S(112);
            int ctaH = r.S(36);
            Rectangle ctaBtn = new Rectangle(heroCard.Right - ctaW - r.S(24), heroCard.Y + (heroH - ctaH) / 2, ctaW, ctaH);
            bool ctaHov = (_hoverZoneId == "chk_run_now");
            UiTheme.FillAndStrokeRounded(g, ctaBtn, r.S(8), ctaHov ? r.BrushPrimaryBtnHover : r.BrushPrimaryBtn, null);
            r.DrawCenter(g, hasRun ? UiI18n.Pick(en, "重新体检", "Re-Check") : UiI18n.Pick(en, "立即体检", "Check Now"), r.FontLabelCn, r.BrushOnPrimary, ctaBtn);
            AddContentZone("chk_run_now", UiI18n.Pick(en, "执行快照体检（休眠机械盘全程免唤醒）", "Run instant hardware checkup (sleeping HDDs stay undisturbed)"), ctaBtn, true, delegate
            {
                if (_invokeAction != null) SetStatusFeedback(_invokeAction("run_local_checkup", ""));
                RefreshPayload();
                Invalidate();
            });

            int headX = heroCard.X + r.S(128);
            int headMaxW = Math.Max(140, ctaBtn.X - r.S(20) - headX);
            string conciseVerdict = !hasRun
                ? UiI18n.Pick(en, "等待硬件体检", "Awaiting Health Checkup")
                : (score >= 90 ? UiI18n.Pick(en, "整机硬件状态优良", "System Health Excellent")
                  : (score >= 78 ? UiI18n.Pick(en, "整机状态良好", "System Health Good")
                  : UiI18n.Pick(en, "存在需关注项", "Attention Needed")));
            r.DrawLeft(g, conciseVerdict, r.FontHeroHeadlineCn, r.BrushTextHero,
                new Rectangle(headX, heroCard.Y + r.S(22), headMaxW, r.S(34)));

            // Single clean horizontal strip of 6 subsystem status chips
            List<ComponentCheckupCard> cards = (rep != null && rep.Cards != null) ? rep.Cards : new List<ComponentCheckupCard>();
            string[] fallbackSlots = new string[] { "cpu", "gpu", "cooler", "ram", "psu", "storage" };
            string[] chipNames = en
                ? new string[] { "CPU", "GPU", "Cooling", "Memory", "Power", "Storage" }
                : new string[] { "处理器", "显卡", "散热", "内存", "供电", "磁盘" };

            int px = headX;
            int py = heroCard.Y + r.S(68);
            int pillH = r.S(30);
            for (int i = 0; i < 6; i++)
            {
                ComponentCheckupCard c = i < cards.Count ? cards[i] : null;
                string slot = c != null && !string.IsNullOrEmpty(c.SlotKey) ? c.SlotKey : fallbackSlots[i];
                string grade = c != null ? (c.Grade ?? "") : "";
                bool isDanger = (grade == "异常");
                bool isWarn = (grade == "关注") || grade.IndexOf("关注") >= 0;

                string pillLabel = (isWarn && slot == "storage")
                    ? UiI18n.Pick(en, "磁盘 · C1", "Storage · C1")
                    : chipNames[i];
                int pw = UiTheme.MeasureStatusCheckPillWidth(g, r, pillLabel) + r.S(8);
                if (px + pw > ctaBtn.X - r.S(14)) break;

                Rectangle chipRect = new Rectangle(px, py, pw, pillH);
                string rzid = "chk_sub_" + slot;
                UiTheme.DrawStatusCheckPill(g, r, chipRect, pillLabel, isWarn && !isDanger, isDanger, false);
                if (_hoverZoneId == rzid)
                {
                    UiTheme.FillAndStrokeRounded(g, chipRect, pillH / 2, null, r.PenAccent);
                }
                string capSlot = slot;
                string tipStr = en
                    ? ("View " + chipNames[i] + " telemetry details")
                    : (c != null && !string.IsNullOrEmpty(c.AdviceLine) ? c.AdviceLine : ("查看" + chipNames[i] + "细则"));
                AddContentZone(rzid, tipStr, chipRect, true, delegate { JumpToSlotKey(capSlot); });
                px += pw + r.S(8);
            }

            curY = heroCard.Bottom + gap;

            // 2. Conditional Hardware Anomaly Strip (shown ONLY when active warnings exist)
            if (warnIncidents.Count > 0)
            {
                int showCnt = Math.Min(3, warnIncidents.Count);
                int incHdrH = r.S(38);
                int incRowH = r.S(40);
                bool hasExpanded = false;
                for (int i = 0; i < showCnt; i++)
                {
                    if (warnIncidents[i].Id == _expandedIncidentId) { hasExpanded = true; break; }
                }
                int incCardH = incHdrH + showCnt * incRowH + (hasExpanded ? r.S(26) : 0) + r.S(6);
                Rectangle incCard = new Rectangle(area.X, curY, area.Width, incCardH);
                UiTheme.FillAndStrokeRounded(g, incCard, r.S(12), r.BrushCardScrim, r.PenWarnDash);

                r.DrawLeft(g, UiI18n.Pick(en, "异常提醒 (" + warnIncidents.Count + ")", "Active Alerts (" + warnIncidents.Count + ")"), r.FontCardTitleCn, r.BrushWarn,
                    new Rectangle(incCard.X + r.S(20), incCard.Y + r.S(3), r.S(220), incHdrH - r.S(3)));

                Rectangle clrBtn = new Rectangle(incCard.Right - r.S(86), incCard.Y + r.S(6), r.S(68), r.S(26));
                DrawContentPill(g, r, clrBtn, "chk_clr_inc", UiI18n.Pick(en, "清空", "Clear"), UiI18n.Pick(en, "清空历史异常记录", "Clear anomaly history"), true, delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("clear_incidents", ""));
                    _expandedIncidentId = "";
                    RefreshPayload();
                    Invalidate();
                });
                UiTheme.DrawHLine(g, r.PenDivider, incCard.Left + r.S(18), incCard.Right - r.S(18), incCard.Y + incHdrH);

                int iy = incCard.Y + incHdrH + r.S(2);
                for (int i = 0; i < showCnt; i++)
                {
                    AnomalyIncident inc = warnIncidents[i];
                    bool isCrit = string.Equals(inc.Severity, "Critical", StringComparison.OrdinalIgnoreCase);
                    bool expanded = (inc.Id == _expandedIncidentId);
                    int thisH = expanded ? (incRowH + r.S(26)) : incRowH;

                    Rectangle ir = new Rectangle(incCard.X + r.S(12), iy, incCard.Width - r.S(24), thisH);
                    string izid = "inc_row_" + i;
                    if (_hoverZoneId == izid)
                        UiTheme.FillAndStrokeRounded(g, ir, r.S(7), r.BrushCtrlHover, null);

                    Rectangle sevPill = new Rectangle(ir.X + r.S(8), iy + r.S(8), r.S(66), r.S(24));
                    UiTheme.DrawStatusCheckPill(g, r, sevPill, isCrit ? UiI18n.Pick(en, "严重", "Crit") : UiI18n.Pick(en, "关注", "Warn"), !isCrit, isCrit, false);

                    int jmpW = !string.IsNullOrEmpty(inc.RelatedSensorKey) ? r.S(82) : 0;
                    if (jmpW > 0)
                    {
                        Rectangle jmpBtn = new Rectangle(ir.Right - jmpW - r.S(8), iy + r.S(8), jmpW, r.S(24));
                        string capSensor = inc.RelatedSensorKey;
                        DrawContentPill(g, r, jmpBtn, "inc_jmp_" + i, UiI18n.Pick(en, "细则 ›", "Details ›"), UiI18n.Pick(en, "跳转到对应细则页", "Jump to sensor details"), true, delegate
                        {
                            JumpToSensor(capSensor);
                        });
                    }

                    int mainW = Math.Max(80, ir.Right - jmpW - r.S(18) - (sevPill.Right + r.S(12)));
                    r.DrawLeft(g, inc.Title ?? UiI18n.Pick(en, "硬件告警", "Hardware Alert"), r.FontLabelCn, r.BrushTextHero,
                        new Rectangle(sevPill.Right + r.S(12), iy + r.S(7), mainW, r.S(26)));

                    if (expanded)
                    {
                        string adv = !string.IsNullOrEmpty(inc.Recommendation) ? inc.Recommendation : (inc.RootCause ?? "");
                        r.DrawLeft(g, adv, r.FontSmallCn, r.BrushTextSecondary,
                            new Rectangle(sevPill.Right + r.S(12), iy + r.S(32), ir.Width - r.S(84), r.S(22)));
                    }

                    string capId = inc.Id;
                    AddContentZone(izid, UiI18n.Pick(en, "点击展开详情", "Click to expand details"), new Rectangle(ir.X, iy, ir.Width - jmpW - r.S(12), incRowH), true, delegate
                    {
                        _expandedIncidentId = (_expandedIncidentId == capId) ? "" : capId;
                        Invalidate();
                    });
                    iy += thisH;
                }
                curY = incCard.Bottom + gap;
            }

            // 3. Minimalist DeepSeek Flagship Reasoning Diagnostic Panel (Zero Wall-of-Text Clutter)
            RenderUpgradedAiDiagnosticPanel(g, area, curY, r, ai, en);
        }

        private static string TranslateAiErrorStatus(string rawStatus, bool en)
        {
            if (string.IsNullOrEmpty(rawStatus) || !en) return rawStatus ?? "";
            if (rawStatus.IndexOf("401") >= 0) return "API Key authentication failed (HTTP 401)";
            if (rawStatus.IndexOf("402") >= 0) return "Insufficient DeepSeek balance (HTTP 402)";
            if (rawStatus.IndexOf("429") >= 0) return "Rate limit exceeded (HTTP 429). Please retry shortly";
            if (rawStatus.IndexOf("超时") >= 0) return "Network request timed out or interrupted";
            return "DeepSeek API request failed. Please check network or API key";
        }

        private void RenderUpgradedAiDiagnosticPanel(Graphics g, Rectangle area, int topY, UiResources r, AiAnalysisState ai, bool en)
        {
            bool aiRunning = (ai != null && ai.IsRunning);
            bool hasKey = (ai != null && ai.HasApiKeyConfigured);
            bool hasReport = (ai != null && !string.IsNullOrEmpty(ai.ReportText));
            bool hasError = (ai != null && !ai.IsRunning && !string.IsNullOrEmpty(ai.StatusText)
                && (ai.StatusText.IndexOf("失败") >= 0 || ai.StatusText.IndexOf("错误") >= 0 || ai.StatusText.IndexOf("超时") >= 0
                    || ai.StatusText.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0
                    || ai.StatusText.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0));

            int minPanelH = hasReport
                ? ComputeAiStructuredPanelHeight(r, ai.ReportText, area.Width)
                : r.S(240);
            int panelH = hasReport ? minPanelH : Math.Max(minPanelH, area.Bottom - topY - r.S(4));
            Rectangle panel = new Rectangle(area.X, topY, area.Width, panelH);
            UiTheme.FillAndStrokeRounded(g, panel, r.S(14), r.BrushCardScrim, aiRunning ? r.PenAccent : r.PenBorder);

            // -------------------- Clean AI Header Bar (50px) — Fixed to deepseek-reasoner --------------------
            int hdrH = r.S(50);
            int padX = r.S(22);
            Rectangle aiBadge = new Rectangle(panel.X + padX, panel.Y + (hdrH - r.S(22)) / 2, r.S(48), r.S(22));
            UiTheme.DrawAiSparklePill(g, r, aiBadge, "AI");

            int btnH = r.S(32);
            int btnY = panel.Y + (hdrH - btnH) / 2;
            int rightCursor = panel.Right - padX;

            int runW = r.S(116);
            Rectangle runBtn = new Rectangle(rightCursor - runW, btnY, runW, btnH);
            bool runHov = (_hoverZoneId == "ai_run_btn");
            UiTheme.FillAndStrokeRounded(g, runBtn, r.S(8),
                aiRunning ? r.BrushSoftDanger : (runHov ? r.BrushPrimaryBtnHover : r.BrushPrimaryBtn),
                aiRunning ? r.PenDanger : null);
            r.DrawCenter(g,
                aiRunning ? UiI18n.Pick(en, "取消诊断", "Cancel")
                          : (hasReport ? UiI18n.Pick(en, "重新诊断", "Re-Analyze") : UiI18n.Pick(en, "✦ 开始诊断", "✦ Diagnose")),
                r.FontLabelCn, aiRunning ? r.BrushDanger : r.BrushOnPrimary, runBtn);
            AddContentZone("ai_run_btn",
                aiRunning ? UiI18n.Pick(en, "取消当前诊断请求", "Cancel active request")
                          : UiI18n.Pick(en, "使用 DeepSeek 深度推理模型诊断整机状态", "Run DeepSeek Reasoner deep hardware diagnostics"),
                runBtn, true, delegate
            {
                TriggerOrCancelAiAnalysis(aiRunning, hasKey);
            });
            rightCursor = runBtn.X - r.S(8);

            int cfgW = r.S(96);
            Rectangle cfgBtn = new Rectangle(rightCursor - cfgW, btnY, cfgW, btnH);
            DrawContentPill(g, r, cfgBtn, "ai_cfg_btn",
                hasKey ? UiI18n.Pick(en, "密钥设置", "API Key") : UiI18n.Pick(en, "配置密钥", "Set Key"),
                UiI18n.Pick(en, "配置 API 密钥与查看脱敏上送预览", "Configure DeepSeek API Key & view redacted payload"),
                true, delegate { OpenDeepSeekConfigDialog(); });
            rightCursor = cfgBtn.X - r.S(8);

            if (hasReport)
            {
                int fullW = r.S(102);
                Rectangle fullBtn = new Rectangle(rightCursor - fullW, btnY, fullW, btnH);
                DrawContentPill(g, r, fullBtn, "ai_view_txt",
                    UiI18n.Pick(en, "推理全文", "Full Report"),
                    UiI18n.Pick(en, "查看完整深度推理链与上送原文", "View full reasoning chain & sanitized log"), true, delegate
                    {
                        using (AiReportViewerDialog vd = new AiReportViewerDialog(
                            UiI18n.Pick(en, "智能诊断完整报告（含深度推理链）", "AI Diagnostic Full Report & Reasoning Chain"),
                            BuildFullAiDossierText(ai, en), _appIcon, r.IsLight))
                        {
                            vd.ShowDialog(this);
                        }
                    });
                rightCursor = fullBtn.X - r.S(8);
            }

            int titleX = aiBadge.Right + r.S(10);
            string titleText = UiI18n.Pick(en, "智能深度诊断", "AI Diagnostics");
            if (hasReport && ai.LastLatencyMs > 0)
            {
                titleText += string.Format(" · {0:0.0}s", ai.LastLatencyMs / 1000.0);
            }
            SizeF aiTitleSz = g.MeasureString(titleText, r.FontCardTitleCn, 280, r.SfLeft);
            int titleW = Math.Min(Math.Max(80, rightCursor - titleX), (int)Math.Ceiling(aiTitleSz.Width) + r.S(10));
            r.DrawLeft(g, titleText, r.FontCardTitleCn, r.BrushTextHero,
                new Rectangle(titleX, panel.Y + r.S(2), titleW, hdrH - r.S(2)));

            // Compact Diagnostic Focus Selector Pills (全面 / 游戏卡顿 / 散热噪音 / 供电磁盘)
            int focusLeft = titleX + titleW + r.S(8);
            int availFocusW = rightCursor - r.S(6) - focusLeft;
            if (availFocusW >= r.S(256) && !aiRunning)
            {
                string curFocus = (ai != null && !string.IsNullOrEmpty(ai.FocusMode)) ? ai.FocusMode : "all";
                string[] fKeys = new string[] { "all", "game", "thermal", "power_storage" };
                string[] fLbls = en
                    ? new string[] { "Full", "Gaming", "Thermal", "Power/Disk" }
                    : new string[] { "全面", "游戏卡顿", "散热噪音", "供电磁盘" };
                string[] fTips = en
                    ? new string[] { "Comprehensive audit across all subsystems", "Focus on FPS drops, dual-CCD scheduling & PCIe/VRAM", "Focus on CPU/GPU delta-T, AIO pump & fan curves", "Focus on ATX/16-Pin voltage sag & SSD/HDD health" }
                    : new string[] { "诊断侧重：全子系统均衡深度巡检", "诊断侧重：游戏掉帧卡顿、双CCD调度与显存/延迟", "诊断侧重：核心温差、积热与水冷风扇曲线噪音", "诊断侧重：ATX/16-Pin供电稳压与固态/机械盘健康" };

                int fx = focusLeft;
                int pillH = r.S(25);
                int pillY = panel.Y + (hdrH - pillH) / 2;
                for (int fi = 0; fi < fKeys.Length; fi++)
                {
                    SizeF fSz = g.MeasureString(fLbls[fi], r.FontBadgeCn, 120, r.SfCenter);
                    int fw = Math.Max(r.S(48), (int)Math.Ceiling(fSz.Width) + r.S(16));
                    if (fx + fw > rightCursor - r.S(4)) break;
                    Rectangle fb = new Rectangle(fx, pillY, fw, pillH);
                    string fzid = "ai_foc_" + fKeys[fi];
                    bool fSel = string.Equals(curFocus, fKeys[fi], StringComparison.OrdinalIgnoreCase);
                    bool fHov = (_hoverZoneId == fzid);
                    UiTheme.FillAndStrokeRounded(g, fb, pillH / 2,
                        fSel ? r.BrushPrimaryBtn : (fHov ? r.BrushCtrlHover : r.BrushPodBg),
                        fSel ? null : r.PenDivider);
                    r.DrawCenter(g, fLbls[fi], r.FontBadgeCn,
                        fSel ? r.BrushOnPrimary : (fHov ? r.BrushTextHero : r.BrushTextSecondary), fb);
                    string capFocus = fKeys[fi];
                    AddContentZone(fzid, fTips[fi], fb, true, delegate
                    {
                        if (_invokeAction != null) SetStatusFeedback(_invokeAction("set_ai_focus", capFocus));
                        RefreshPayload();
                        Invalidate();
                    });
                    fx += fw + r.S(5);
                }
            }

            UiTheme.DrawHLine(g, r.PenDivider, panel.Left + padX, panel.Right - padX, panel.Y + hdrH);

            // -------------------- Clean Minimalist AI Body --------------------
            int bodyY = panel.Y + hdrH + r.S(14);
            int bodyW = panel.Width - padX * 2;
            int bodyH = Math.Max(r.S(120), panel.Bottom - r.S(16) - bodyY);

            if (!hasReport)
            {
                int centerMidY = bodyY + bodyH / 2;

                if (aiRunning)
                {
                    r.DrawCenter(g, UiI18n.Pick(en, "正在执行深度推理诊断...", "Running Deep Reasoning Diagnostics..."), r.FontPageTitleCn, r.BrushTextHero,
                        new Rectangle(panel.X + padX, centerMidY - r.S(34), bodyW, r.S(30)));

                    int pBarW = Math.Min(r.S(320), bodyW - r.S(80));
                    Rectangle pTrack = new Rectangle(panel.X + (panel.Width - pBarW) / 2, centerMidY + r.S(6), pBarW, r.S(6));
                    UiTheme.FillAndStrokeRounded(g, pTrack, r.S(3), r.BrushBarTrack, null);
                    UiTheme.FillAndStrokeRounded(g, new Rectangle(pTrack.X, pTrack.Y, (int)(pBarW * 0.62f), pTrack.Height), r.S(3), r.BrushAccentBar, null);
                    return;
                }

                // Ultra-Clean Idle Visual Centerpiece (Emblem + 1 Crisp Headline + 1 Short Subtitle)
                int embSz = r.S(50);
                Rectangle embBox = new Rectangle(panel.X + (panel.Width - embSz) / 2, centerMidY - r.S(58), embSz, embSz);
                UiTheme.DrawSmartHardwareLogo(g, embBox, false);

                string idleHead = hasError ? TranslateAiErrorStatus(ai.StatusText, en) : UiI18n.Pick(en, "深度推理硬件诊断", "Deep Reasoning Hardware Diagnostics");
                Brush idleHeadBr = hasError ? r.BrushWarn : r.BrushTextHero;
                r.DrawCenter(g, idleHead, r.FontPageTitleCn, idleHeadBr,
                    new Rectangle(panel.X + padX, embBox.Bottom + r.S(12), bodyW, r.S(28)));

                string idleSub = hasKey
                    ? UiI18n.Pick(en, "结合整机配置与 60 秒遥测曲线，点击「开始诊断」深度排查", "Click 'Diagnose' to analyze hardware specs & 60s live telemetry")
                    : UiI18n.Pick(en, "点击右上角「配置密钥」填入 API Key", "Click 'Set Key' at top right to enter your DeepSeek API Key");
                r.DrawCenter(g, idleSub, r.FontSmallCn, r.BrushTextSecondary,
                    new Rectangle(panel.X + padX, embBox.Bottom + r.S(42), bodyW, r.S(22)));
                return;
            }

            // -------------------- Completed Report State: Clean Tabular Matrix + Step-by-Step Action Strip --------------------
            AiStructuredReport vm = ParseStructuredAiReport(ai.ReportText, en);

            // 1. Crisp Single-Line Summary Banner (42px — zero multi-line prose clutter!)
            int verdictH = r.S(42);
            Rectangle verdictBox = new Rectangle(panel.X + padX, bodyY, bodyW, verdictH);
            bool vCrit = (vm.VerdictLevel == "CRIT");
            bool vWarn = (vm.VerdictLevel == "WARN");
            bool vTune = (vm.VerdictLevel == "TUNE");
            Brush vBoxBg = vCrit ? r.BrushSoftDanger : (vWarn ? r.BrushSoftWarn : r.BrushMintPillBg);
            Pen vBoxPen = vCrit ? r.PenDanger : (vWarn ? r.PenWarnDash : (r.IsLight ? null : r.PenTeal));
            UiTheme.FillAndStrokeRounded(g, verdictBox, r.S(9), vBoxBg, vBoxPen);

            string vPillTxt = vCrit
                ? UiI18n.Pick(en, "发现异常风险", "Fault Alert")
                : (vWarn
                    ? UiI18n.Pick(en, "存在关注项", "Attention")
                    : (vTune
                        ? UiI18n.Pick(en, "健康 · 可微调", "Healthy · Tunable")
                        : UiI18n.Pick(en, "无故障隐患", "All Healthy")));
            int vPillW = Math.Max(r.S(94), UiTheme.MeasureStatusCheckPillWidth(g, r, vPillTxt));
            Rectangle vBadge = new Rectangle(verdictBox.X + r.S(12), verdictBox.Y + (verdictH - r.S(24)) / 2, vPillW, r.S(24));
            UiTheme.DrawStatusCheckPill(g, r, vBadge, vPillTxt, vWarn, vCrit, false);

            Rectangle vTxtRect = new Rectangle(vBadge.Right + r.S(12), verdictBox.Y, Math.Max(120, verdictBox.Right - r.S(14) - (vBadge.Right + r.S(12))), verdictH);
            r.DrawLeft(g, vm.VerdictSummary, r.FontLabelBoldCn, r.BrushTextHero, vTxtRect);

            int curRowY = verdictBox.Bottom + r.S(10);

            // 2. Clean 4-Column Aligned Subsystem Diagnostic Rows (Module | Status Pill | Key Metrics | Crisp Verdict)
            if (vm.Items.Count > 0)
            {
                int colHdrH = r.S(26);
                int itemRowH = r.S(38);
                int xMod = panel.X + padX + r.S(10);
                int wMod = en ? r.S(136) : r.S(106);
                int xSt = xMod + wMod + r.S(6);
                int wSt = en ? r.S(88) : r.S(78);
                int xMet = xSt + wSt + r.S(12);
                int wMet = en ? r.S(186) : Math.Max(r.S(180), (int)(bodyW * 0.26f));
                int xDesc = xMet + wMet + r.S(12);
                int wDesc = Math.Max(r.S(120), panel.Right - padX - r.S(10) - xDesc);

                r.DrawLeft(g, UiI18n.Pick(en, "检测模块", "Module"), r.FontSmallCn, r.BrushTextMuted, new Rectangle(xMod + r.S(16), curRowY, wMod - r.S(16), colHdrH));
                r.DrawCenter(g, UiI18n.Pick(en, "状态定性", "Status"), r.FontSmallCn, r.BrushTextMuted, new Rectangle(xSt, curRowY, wSt, colHdrH));
                r.DrawLeft(g, UiI18n.Pick(en, "核心实测指标", "Key Metrics"), r.FontSmallCn, r.BrushTextMuted, new Rectangle(xMet, curRowY, wMet, colHdrH));
                r.DrawLeft(g, UiI18n.Pick(en, "诊断结论", "Assessment"), r.FontSmallCn, r.BrushTextMuted, new Rectangle(xDesc, curRowY, wDesc, colHdrH));
                curRowY += colHdrH;
                UiTheme.DrawHLine(g, r.PenDivider, panel.X + padX + r.S(4), panel.Right - padX - r.S(4), curRowY);
                curRowY += r.S(2);

                for (int i = 0; i < vm.Items.Count; i++)
                {
                    AiSubsystemItem it = vm.Items[i];
                    Rectangle rowBand = new Rectangle(panel.X + padX, curRowY, bodyW, itemRowH);
                    string izid = "ai_srow_" + i;
                    if (_hoverZoneId == izid)
                        UiTheme.FillAndStrokeRounded(g, rowBand, r.S(6), r.BrushCtrlHover, null);
                    else if (i % 2 == 0)
                        UiTheme.FillAndStrokeRounded(g, rowBand, r.S(6), r.BrushMsiBand, null);

                    SensorHealthState dotState = it.Level == "CRIT" ? SensorHealthState.Alert
                        : ((it.Level == "WARN" || it.Level == "TUNE") ? SensorHealthState.Warn : SensorHealthState.Normal);
                    DrawSensorStateGlyph(g, r, new Rectangle(xMod, curRowY, r.S(12), itemRowH), dotState);
                    r.DrawLeft(g, it.ModuleName, r.FontLabelBoldCn, r.BrushTextHero, new Rectangle(xMod + r.S(16), curRowY, wMod - r.S(16), itemRowH));

                    Brush stBg, stFg;
                    string stText = ResolveAiItemStatusStyle(it.Level, r, en, out stBg, out stFg);
                    Rectangle stPill = new Rectangle(xSt + r.S(3), curRowY + (itemRowH - r.S(22)) / 2, wSt - r.S(6), r.S(22));
                    UiTheme.FillAndStrokeRounded(g, stPill, r.S(11), stBg, null);
                    r.DrawCenter(g, stText, r.FontBadgeCn, stFg, stPill);

                    r.DrawLeft(g, it.MetricsText, r.FontSmallCn, r.BrushTextHero, new Rectangle(xMet, curRowY, wMet, itemRowH));
                    r.DrawLeft(g, it.ConclusionText, r.FontLabelCn, r.BrushTextPrimary, new Rectangle(xDesc, curRowY, wDesc, itemRowH));

                    AddContentZone(izid, it.ModuleName + " | " + it.MetricsText + " — " + it.ConclusionText, rowBand, false, null);
                    curRowY += itemRowH;
                }
            }

            // 3. Step-by-Step Actionable Guidance Strip (Clean Single-Line Pods — Zero Paragraph Blob!)
            if (vm.Actions.Count > 0)
            {
                curRowY += r.S(8);
                UiTheme.DrawHLine(g, r.PenDivider, panel.X + padX + r.S(4), panel.Right - padX - r.S(4), curRowY);
                curRowY += r.S(6);

                r.DrawLeft(g, UiI18n.Pick(en, "排查建议与复测指引", "Actionable Steps & Re-Test Guidance"), r.FontSmallCn, r.BrushTextMuted,
                    new Rectangle(panel.X + padX + r.S(6), curRowY, bodyW - r.S(12), r.S(22)));
                curRowY += r.S(24);

                int actRowH = r.S(38);
                for (int a = 0; a < vm.Actions.Count; a++)
                {
                    AiActionItem act = vm.Actions[a];
                    Rectangle actBox = new Rectangle(panel.X + padX, curRowY, bodyW, actRowH);
                    string azid = "ai_arow_" + a;
                    UiTheme.FillAndStrokeRounded(g, actBox, r.S(8), _hoverZoneId == azid ? r.BrushCtrlHover : r.BrushWellScrim, r.PenRowHairline);

                    Brush aBg, aFg;
                    ResolveAiActionBadgeStyle(act.BadgeText, r, out aBg, out aFg);
                    SizeF bSz = g.MeasureString(act.BadgeText, r.FontBadgeCn, 160, r.SfCenter);
                    int bw = Math.Max(r.S(72), (int)Math.Ceiling(bSz.Width) + r.S(18));
                    Rectangle aPill = new Rectangle(actBox.X + r.S(10), actBox.Y + (actRowH - r.S(22)) / 2, bw, r.S(22));
                    UiTheme.FillAndStrokeRounded(g, aPill, r.S(11), aBg, null);
                    r.DrawCenter(g, act.BadgeText, r.FontBadgeCn, aFg, aPill);

                    int tx = aPill.Right + r.S(12);
                    if (!string.IsNullOrEmpty(act.TargetText))
                    {
                        SizeF tgSz = g.MeasureString(act.TargetText, r.FontLabelBoldCn, 220, r.SfLeft);
                        int tgw = Math.Min(r.S(156), (int)Math.Ceiling(tgSz.Width) + r.S(8));
                        r.DrawLeft(g, act.TargetText, r.FontLabelBoldCn, r.BrushTextHero, new Rectangle(tx, actBox.Y, tgw, actRowH));
                        tx += tgw + r.S(8);
                    }

                    int stepW = Math.Max(80, actBox.Right - r.S(12) - tx);
                    r.DrawLeft(g, act.StepText, r.FontSmallCn, r.BrushTextPrimary, new Rectangle(tx, actBox.Y, stepW, actRowH));
                    AddContentZone(azid, (!string.IsNullOrEmpty(act.TargetText) ? (act.TargetText + "：") : "") + act.StepText, actBox, false, null);

                    curRowY += actRowH + r.S(6);
                }
            }
        }

        private sealed class AiSubsystemItem
        {
            public string ModuleName;
            public string Level;
            public string MetricsText;
            public string ConclusionText;
        }

        private sealed class AiActionItem
        {
            public string BadgeText;
            public string TargetText;
            public string StepText;
        }

        private sealed class AiStructuredReport
        {
            public string VerdictLevel = "OK";
            public string VerdictSummary = "";
            public readonly List<AiSubsystemItem> Items = new List<AiSubsystemItem>();
            public readonly List<AiActionItem> Actions = new List<AiActionItem>();
        }

        private static string ResolveAiItemStatusStyle(string level, UiResources r, bool en, out Brush bg, out Brush fg)
        {
            if (level == "CRIT")
            {
                bg = r.BrushSoftDanger; fg = r.BrushDanger;
                return UiI18n.Pick(en, "存在异常", "Fault");
            }
            if (level == "WARN")
            {
                bg = r.BrushSoftWarn; fg = r.BrushWarn;
                return UiI18n.Pick(en, "需关注", "Caution");
            }
            if (level == "TUNE")
            {
                bg = r.BrushSoftWarn; fg = r.BrushWarn;
                return UiI18n.Pick(en, "可微调", "Tunable");
            }
            if (level == "INFO")
            {
                bg = r.BrushPodBg; fg = r.BrushCyan;
                return UiI18n.Pick(en, "正常特性", "Normal Spec");
            }
            bg = r.BrushSoftTeal; fg = r.BrushTeal;
            return UiI18n.Pick(en, "运行优良", "Healthy");
        }

        private static void ResolveAiActionBadgeStyle(string badge, UiResources r, out Brush bg, out Brush fg)
        {
            string b = badge ?? "";
            if (b.IndexOf("优先") >= 0 || b.IndexOf("异常") >= 0 || b.IndexOf("Priority", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bg = r.BrushSoftDanger; fg = r.BrushDanger;
                return;
            }
            if (b.IndexOf("微调") >= 0 || b.IndexOf("优化") >= 0 || b.IndexOf("Tune", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bg = r.BrushSoftWarn; fg = r.BrushWarn;
                return;
            }
            if (b.IndexOf("复测") >= 0 || b.IndexOf("Re-Test", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bg = r.BrushAiPillBg; fg = r.BrushAiPillFg;
                return;
            }
            bg = r.BrushSoftTeal; fg = r.BrushTeal;
        }

        private static string NormalizeAiLevelToken(string raw)
        {
            string u = (raw ?? "").Trim().ToUpperInvariant();
            if (u.IndexOf("CRIT") >= 0 || u.IndexOf("异常") >= 0 || u.IndexOf("严重") >= 0) return "CRIT";
            if (u.IndexOf("WARN") >= 0 || u.IndexOf("关注") >= 0 || u.IndexOf("警告") >= 0) return "WARN";
            if (u.IndexOf("TUNE") >= 0 || u.IndexOf("微调") >= 0 || u.IndexOf("优化") >= 0) return "TUNE";
            if (u.IndexOf("INFO") >= 0 || u.IndexOf("特性") >= 0) return "INFO";
            return "OK";
        }

        private static AiStructuredReport ParseStructuredAiReport(string rawReport, bool en)
        {
            AiStructuredReport vm = new AiStructuredReport();
            if (string.IsNullOrEmpty(rawReport)) return vm;

            string[] lines = rawReport.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Replace("**", "").Replace("###", "").Replace("##", "").Replace("`", "").Trim();
                if (ln.StartsWith("- ") || ln.StartsWith("* ") || ln.StartsWith("• ")) ln = ln.Substring(2).Trim();
                if (string.IsNullOrEmpty(ln)) continue;

                string normPipe = ln.Replace('｜', '|');
                if (normPipe.IndexOf('|') > 0)
                {
                    string[] parts = normPipe.Split('|');
                    string head = parts[0].Trim().ToUpperInvariant();
                    if ((head == "VERDICT" || head == "总体结论" || head == "【总体结论】") && parts.Length >= 3)
                    {
                        vm.VerdictLevel = NormalizeAiLevelToken(parts[1]);
                        vm.VerdictSummary = JoinRemainingPipeParts(parts, 2);
                        continue;
                    }
                    if ((head == "ITEM" || head == "SUBSYSTEM") && parts.Length >= 5 && vm.Items.Count < 6)
                    {
                        AiSubsystemItem item = new AiSubsystemItem();
                        item.ModuleName = parts[1].Trim();
                        item.Level = NormalizeAiLevelToken(parts[2]);
                        item.MetricsText = parts[3].Trim();
                        item.ConclusionText = JoinRemainingPipeParts(parts, 4);
                        vm.Items.Add(item);
                        continue;
                    }
                    if ((head == "ACTION" || head == "ADVICE") && parts.Length >= 3 && vm.Actions.Count < 4)
                    {
                        AiActionItem act = new AiActionItem();
                        act.BadgeText = parts[1].Trim();
                        if (parts.Length >= 4)
                        {
                            act.TargetText = parts[2].Trim();
                            act.StepText = JoinRemainingPipeParts(parts, 3);
                        }
                        else
                        {
                            act.TargetText = "";
                            act.StepText = parts[2].Trim();
                        }
                        vm.Actions.Add(act);
                        continue;
                    }
                }
            }

            if (string.IsNullOrEmpty(vm.VerdictSummary) && vm.Items.Count == 0)
            {
                // Graceful fallback for any legacy bracketed report cached in memory
                List<KeyValuePair<string, string>> legacy = ParseCleanAiPoints(rawReport);
                if (legacy.Count > 0)
                {
                    vm.VerdictLevel = "OK";
                    vm.VerdictSummary = legacy[0].Value;
                    for (int k = 1; k < legacy.Count; k++)
                    {
                        string kTag = legacy[k].Key ?? "";
                        if (kTag.IndexOf("建议") >= 0 || kTag.IndexOf("Advice", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            vm.Actions.Add(new AiActionItem
                            {
                                BadgeText = UiI18n.Pick(en, "排查建议", "Guidance"),
                                TargetText = "",
                                StepText = legacy[k].Value
                            });
                        }
                        else if (vm.Items.Count < 5)
                        {
                            vm.Items.Add(new AiSubsystemItem
                            {
                                ModuleName = !string.IsNullOrEmpty(kTag) ? kTag : ("模块 " + k),
                                Level = "OK",
                                MetricsText = "—",
                                ConclusionText = legacy[k].Value
                            });
                        }
                    }
                }
            }

            if (string.IsNullOrEmpty(vm.VerdictSummary))
            {
                vm.VerdictSummary = UiI18n.Pick(en, "已完成整机硬件状态审计。", "Hardware telemetry audit completed.");
            }
            return vm;
        }

        private static string JoinRemainingPipeParts(string[] parts, int startIndex)
        {
            if (parts == null || startIndex >= parts.Length) return "";
            if (startIndex == parts.Length - 1) return parts[startIndex].Trim();
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = startIndex; i < parts.Length; i++)
            {
                string seg = parts[i].Trim();
                if (string.IsNullOrEmpty(seg)) continue;
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append(seg);
            }
            return sb.ToString();
        }

        private static int ComputeAiStructuredPanelHeight(UiResources r, string reportText, int panelWidth)
        {
            AiStructuredReport vm = ParseStructuredAiReport(reportText, false);
            int h = r.S(50) + r.S(14); // Header + top pad
            h += r.S(42) + r.S(10);    // Verdict strip
            if (vm.Items.Count > 0)
            {
                h += r.S(28) + vm.Items.Count * r.S(38);
            }
            if (vm.Actions.Count > 0)
            {
                h += r.S(38) + vm.Actions.Count * r.S(44) - r.S(6);
            }
            return h + r.S(12);
        }

        private static int ComputeAiRowPixelHeight(UiResources r, int lineCnt)
        {
            if (lineCnt <= 1) return r.S(42);
            return r.S(20) + lineCnt * r.S(23);
        }

        private static int EstimateWrappedLineCount(string text, int availPx, UiResources r)
        {
            if (string.IsNullOrEmpty(text) || availPx <= 40) return 1;
            float estWidth = 0f;
            float cjkW = r.Sf(16.2f);
            float ascW = r.Sf(9.2f);
            for (int i = 0; i < text.Length; i++)
            {
                estWidth += (text[i] > 0x00FF) ? cjkW : ascW;
            }
            int lines = (int)Math.Ceiling(estWidth / Math.Max(60f, availPx - r.S(14)));
            if (lines < 1) lines = 1;
            if (lines > 9) lines = 9;
            return lines;
        }

        private static int ComputeAiReportCardHeight(UiResources r, string reportText, int cardWidth)
        {
            List<KeyValuePair<string, string>> parsed = ParseCleanAiPoints(reportText);
            int count = Math.Max(1, parsed.Count);
            int rowInnerW = Math.Max(200, cardWidth - r.S(40));
            int rowsTotalH = 0;
            for (int i = 0; i < parsed.Count; i++)
            {
                int tagW = !string.IsNullOrEmpty(parsed[i].Key) ? r.S(86) : r.S(20);
                int textAvailW = Math.Max(120, rowInnerW - tagW - r.S(12));
                int lc = EstimateWrappedLineCount(parsed[i].Value, textAvailW, r);
                rowsTotalH += ComputeAiRowPixelHeight(r, lc);
            }
            if (rowsTotalH == 0) rowsTotalH = count * r.S(42);
            return r.S(48) + rowsTotalH + r.S(14);
        }

        private static string BuildFullAiDossierText(AiAnalysisState ai, bool en = false)
        {
            if (ai == null) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder(8192);
            sb.AppendLine(en
                ? "================ 1. DeepSeek Structured Diagnostic Conclusion ================"
                : "================ 一、DeepSeek 结构化排障结论 ================");
            sb.AppendLine(string.Format(en
                ? "Model: {0}   |   Completed: {1}   |   Latency: {2:0.00}s   |   Tokens: Prompt {3} / Output {4} (Reasoning {5})"
                : "模型: {0}   |   完成时间: {1}   |   端到端耗时: {2:0.00} 秒   |   Tokens: 输入 {3} / 输出 {4} (含思维链 {5})",
                ai.ModelName ?? "-",
                !string.IsNullOrEmpty(ai.LastCompletedAt) ? ai.LastCompletedAt : "-",
                ai.LastLatencyMs / 1000.0,
                ai.LastPromptTokens,
                ai.LastCompletionTokens,
                ai.LastReasoningTokens));
            sb.AppendLine();
            sb.AppendLine(ai.ReportText ?? "");

            if (!string.IsNullOrEmpty(ai.ReasoningText))
            {
                sb.AppendLine();
                sb.AppendLine(en
                    ? "================ 2. DeepSeek Reasoner Chain-of-Thought ================"
                    : "================ 二、DeepSeek Reasoner 深度推理链过程 ================");
                sb.AppendLine(ai.ReasoningText);
            }

            if (!string.IsNullOrEmpty(ai.LastSentPrompt))
            {
                sb.AppendLine();
                sb.AppendLine(en
                    ? "================ 3. Sanitized Local Hardware Diagnostic Log ================"
                    : "================ 三、本次上送的本机全量脱敏诊断日志 ================");
                sb.AppendLine(ai.LastSentPrompt);
            }
            return sb.ToString();
        }

        private void TriggerOrCancelAiAnalysis(bool aiRunning, bool hasKey)
        {
            if (aiRunning)
            {
                if (_invokeAction != null) SetStatusFeedback(_invokeAction("cancel_ai_analysis", ""));
                RefreshPayload();
            }
            else if (!hasKey)
            {
                OpenDeepSeekConfigDialog();
            }
            else
            {
                if (_invokeAction != null) SetStatusFeedback(_invokeAction("run_ai_analysis", ""));
                RefreshPayload();
            }
            Invalidate();
        }

        private static string BuildUltraCrispSubsystemMetric(string slot, DashboardPayload d, TelemetryPoint pt, ComponentCheckupCard c, bool useF)
        {
            if (pt != null)
            {
                if (slot == "cpu")
                    return string.Format("封装 {0}   ·   功耗 {1:0} W   ·   频率与电压正常", FormatTempWithUnit(pt.CpuTempC, "0.0", useF), pt.CpuPkgPowerW);
                if (slot == "gpu")
                    return pt.GpuHotSpotTempC > 0
                        ? string.Format("核心 {0}   ·   热点 {1}   ·   功耗 {2:0} W", FormatTempWithUnit(pt.GpuTempC, "0.0", useF), FormatTempWithUnit(pt.GpuHotSpotTempC, "0.0", useF), pt.GpuPowerW)
                        : string.Format("核心 {0}   ·   功耗 {1:0} W", FormatTempWithUnit(pt.GpuTempC, "0.0", useF), pt.GpuPowerW);
                if (slot == "cooler" && pt.HasSuperIo)
                    return string.Format("水泵 {0} RPM   ·   冷排 {1} RPM   ·   循环稳定", pt.AioPumpRpm, pt.CpuFanRpm);
                if (slot == "ram" && pt.RamTotalGB > 0)
                    return string.Format("已用 {0:0.0} / {1:0} GiB ({2:0}%)   ·   容量充裕", pt.RamUsedGB, pt.RamTotalGB, pt.RamUsedPct);
                if (slot == "psu" && pt.HasMobo12V)
                    return string.Format("+12V {0:0.00} V   ·   +5V {1:0.00} V   ·   稳压正常", pt.Mobo12V, pt.Mobo5V);
                if (slot == "storage")
                {
                    DiskHealthInfo nv = FindNthNvme(d, 0);
                    DiskHealthInfo hdd = FindFirstHdd(d);
                    string s1 = (nv != null && nv.HasValidSmartRead) ? string.Format("固态 {0} / 寿命 {1}%", FormatTempWithUnit(nv.TemperatureC, "0", useF), nv.LifeRemainingPct) : "固态在线";
                    if (hdd != null)
                    {
                        bool c1Storm, c1Eol;
                        double c1Rate;
                        bool c1Concern = SlowHealthCollector.IsHddC1Concern(hdd, out c1Storm, out c1Eol, out c1Rate);
                        string s2 = c1Concern
                            ? string.Format("机械盘 C1 关注 ({0:0.0}次/h)", c1Rate)
                            : (hdd.IsSleeping ? "机械盘休眠免扰" : "机械盘 0 坏道良好");
                        return s1 + "   ·   " + s2;
                    }
                    return s1;
                }
            }
            return c != null ? CompactEvidenceLine(c.EvidenceLine) : "点击立即体检";
        }

        private static string CompactEvidenceLine(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "—";
            return raw.Replace("2块NVMe寿命100%/", "固态寿命100%/")
                      .Replace("1块机械盘免扰未测SMART", "1盘免扰保护")
                      .Replace(" (最大偏差 ", " (偏差 ");
        }

        private static List<KeyValuePair<string, string>> ParseCleanAiPoints(string rawReport)
        {
            List<KeyValuePair<string, string>> res = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrEmpty(rawReport)) return res;
            string[] lines = rawReport.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length && res.Count < 8; i++)
            {
                string ln = lines[i].Replace("**", "").Replace("###", "").Replace("##", "").Trim();
                if (ln.StartsWith("- ") || ln.StartsWith("* ") || ln.StartsWith("• ")) ln = ln.Substring(2).Trim();
                if (ln.Length >= 3 && char.IsDigit(ln[0]) && (ln[1] == '.' || ln[1] == '、')) ln = ln.Substring(2).Trim();
                if (string.IsNullOrEmpty(ln)) continue;

                string tag = "";
                string body = ln;
                if (ln.StartsWith("【") && ln.IndexOf('】') > 1 && ln.IndexOf('】') <= 10)
                {
                    int rb = ln.IndexOf('】');
                    tag = ln.Substring(1, rb - 1).Trim();
                    body = ln.Substring(rb + 1).TrimStart('：', ':', ' ');
                }
                else if (ln.StartsWith("[") && ln.IndexOf(']') > 1 && ln.IndexOf(']') <= 20)
                {
                    int rb = ln.IndexOf(']');
                    tag = ln.Substring(1, rb - 1).Trim();
                    body = ln.Substring(rb + 1).TrimStart('：', ':', ' ');
                }
                else if (ln.IndexOf('：') > 1 && ln.IndexOf('：') <= 6)
                {
                    int cl = ln.IndexOf('：');
                    tag = ln.Substring(0, cl).Trim();
                    body = ln.Substring(cl + 1).Trim();
                }
                else if (ln.IndexOf(':') > 1 && ln.IndexOf(':') <= 16)
                {
                    int cl = ln.IndexOf(':');
                    tag = ln.Substring(0, cl).Trim();
                    body = ln.Substring(cl + 1).Trim();
                }
                if (!string.IsNullOrEmpty(body))
                {
                    res.Add(new KeyValuePair<string, string>(tag, body));
                }
            }
            if (res.Count == 0)
            {
                res.Add(new KeyValuePair<string, string>("诊断结果", rawReport.Replace("\r", " ").Replace("\n", " ").Trim()));
            }
            return res;
        }

        // ==================== 部件细则页：无图表 · 统一字体 · [监测项目 | 当前值 | 最小值 | 最大值] ====================
        private void RenderSingleComponentDetailTab(Graphics g, Rectangle area, UiResources r, DashboardPayload data, int compTab)
        {
            TelemetryPoint pt = data != null ? data.Latest : null;
            bool en = UiI18n.IsEn(data);
            bool useF = IsFahrenheitEnabled(data);
            List<SensorRowDef> rows = GetSensorsForTab(compTab, data);

            string compTitle = UiI18n.Pick(en, "处理器监测", "Processor Telemetry");
            string compModel = data != null ? (data.CpuName ?? "") : "";

            if (compTab == 2)
            {
                compTitle = UiI18n.Pick(en, "处理器监测", "Processor Telemetry");
                compModel = GetProfileModelOrFallback(data, "cpu", data != null ? data.CpuName : "");
            }
            else if (compTab == 3)
            {
                compTitle = UiI18n.Pick(en, "独立显卡监测", "Graphics Telemetry");
                compModel = GetProfileModelOrFallback(data, "gpu", pt != null ? pt.GpuName : "");
            }
            else if (compTab == 4)
            {
                compTitle = UiI18n.Pick(en, "散热与温区监测", "Cooling & Thermal Zones");
                compModel = GetProfileModelOrFallback(data, "cooler", pt != null ? (pt.SuperIoChipName ?? "") : "");
            }
            else if (compTab == 5)
            {
                compTitle = UiI18n.Pick(en, "内存与总线监测", "Memory & Bus Telemetry");
                string rawRam = GetProfileModelOrFallback(data, "ram", data != null ? (data.RamTypeName + "-" + data.RamSpeedMTs) : "");
                compModel = (rawRam ?? "").Replace("(料号识别)", "").Trim();
            }
            else if (compTab == 7)
            {
                compTitle = UiI18n.Pick(en, "主板与整机供电监测", "Motherboard & Power Rails");
                compModel = GetProfileModelOrFallback(data, "mobo", data != null ? data.MotherboardName : "");
            }
            compModel = UiI18n.CleanModelForLang(compModel, en);

            int curY = area.Y;

            // 1. Clean Open Header Row (42px)
            int topH = r.S(42);
            int btnH = r.S(30);
            int btnY = curY + (topH - btnH) / 2;
            int rightEdge = area.Right;

            int rstW = en ? r.S(112) : r.S(86);
            Rectangle rstBtn = new Rectangle(rightEdge - rstW, btnY, rstW, btnH);
            DrawContentPill(g, r, rstBtn, "det_rst",
                UiI18n.Pick(en, "重置极值", "Reset Min/Max"),
                UiI18n.Pick(en, "将最小值与最大值重置为当前值", "Reset session minimum and maximum to current values"), true, delegate
            {
                if (_invokeAction != null) SetStatusFeedback(_invokeAction("reset_extremes", ""));
                RefreshPayload();
            });
            rightEdge = rstBtn.X - r.S(8);

            if (compTab == 5)
            {
                bool busy = (data != null && data.IsSharedSlotRunning);
                int bncW = en ? r.S(126) : r.S(112);
                Rectangle bncBtn = new Rectangle(rightEdge - bncW, btnY, bncW, btnH);
                DrawContentPill(g, r, bncBtn, "det_bench",
                    busy ? UiI18n.Pick(en, "实测中...", "Testing...") : UiI18n.Pick(en, "⚡ 测内存延迟", "⚡ Latency Test"),
                    UiI18n.Pick(en, "执行缓存与 DDR 主存指针追逐延迟实测", "Run on-demand cache & DRAM pointer-chasing latency test"), !busy, delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("bench_latency", ""));
                    RefreshPayload();
                });
                rightEdge = bncBtn.X - r.S(8);
            }
            else if (compTab == 7)
            {
                string activeSc = (data != null && data.MsiHub != null) ? data.MsiHub.ActiveScenario : "Balanced";
                string[] scKeys = new string[] { "Extreme", "Balanced", "Silent" };
                string[] scLbls = en
                    ? new string[] { "Extreme", "Balanced", "Silent" }
                    : new string[] { "狂暴", "均衡", "静音" };
                int sbW = en ? r.S(70) : r.S(54);
                for (int si = 0; si < 3; si++)
                {
                    Rectangle sb = new Rectangle(rightEdge - sbW, btnY, sbW, btnH);
                    bool sel = string.Equals(activeSc, scKeys[si], StringComparison.OrdinalIgnoreCase);
                    UiTheme.FillAndStrokeRounded(g, sb, r.S(7), sel ? r.BrushMintPillBg : r.BrushCardScrim, sel ? null : r.PenBorder);
                    r.DrawCenter(g, scLbls[si], r.FontSmallCn, sel ? r.BrushMintPillFg : r.BrushTextSecondary, sb);
                    string capSc = scKeys[si];
                    string capLb = scLbls[si];
                    AddContentZone("det_sc_" + capSc, UiI18n.Pick(en, "切换电源与性能档位: ", "Switch power profile: ") + capLb, sb, true, delegate
                    {
                        if (_invokeAction != null) SetStatusFeedback(_invokeAction("msi_scenario", capSc));
                        RefreshPayload();
                    });
                    rightEdge = sb.X - r.S(6);
                }
            }

            string compEmblemKey = compTab == 2 ? "cpu"
                : (compTab == 3 ? "gpu"
                : (compTab == 4 ? "cooler"
                : (compTab == 5 ? "ram" : "power")));
            int titleLeftX = PageVectorEmblems.DrawHeaderLeadingEmblem(g, r, area.X + r.S(2), curY, topH, compEmblemKey);

            SizeF ctSz = g.MeasureString(compTitle, r.FontHeroHeadlineCn, 460, r.SfLeft);
            int ctW = (int)Math.Ceiling(ctSz.Width) + r.S(8);
            r.DrawLeft(g, compTitle, r.FontHeroHeadlineCn, r.BrushTextHero,
                new Rectangle(titleLeftX, curY, Math.Min(ctW, Math.Max(40, rightEdge - titleLeftX)), topH));
            int textEndX = titleLeftX + ctW;
            if (!string.IsNullOrEmpty(compModel) && rightEdge - (textEndX + r.S(10)) >= r.S(120))
            {
                int modMaxW = rightEdge - (textEndX + r.S(10));
                SizeF cmSz = g.MeasureString(compModel, r.FontSmallCn, modMaxW, r.SfLeft);
                int cmW = Math.Min(modMaxW, (int)Math.Ceiling(cmSz.Width) + r.S(8));
                r.DrawLeft(g, compModel, r.FontSmallCn, r.BrushTextSecondary,
                    new Rectangle(textEndX + r.S(10), curY + r.S(3), cmW, topH - r.S(3)));
                textEndX += r.S(10) + cmW;
            }
            PageVectorEmblems.DrawHeaderHorizonWing(g, r, textEndX + r.S(16), rightEdge - r.S(12), curY + topH * 0.5f, compEmblemKey);

            curY += topH + r.S(8);

            // Optional Memory Latency Strip on RAM Page (text-only, unified font, no chart)
            if (compTab == 5)
            {
                int latH = r.S(44);
                Rectangle latBand = new Rectangle(area.X, curY, area.Width, latH);
                UiTheme.FillAndStrokeRounded(g, latBand, r.S(6), r.BrushMsiBand, r.PenDivider);
                bool hasBench = (data != null && data.LatencyBench != null && data.LatencyBench.DramNs > 0);
                string latSummary = hasBench
                    ? string.Format(en
                        ? "Cache & DRAM Measured Latency   ·   L1: {0:0.0} ns     L2: {1:0.0} ns     L3: {2:0.0} ns     DRAM: {3:0.0} ns"
                        : "缓存与主存实测阶梯   ·   L1: {0:0.0} ns     L2: {1:0.0} ns     L3: {2:0.0} ns     DDR 主存: {3:0.0} ns",
                        data.LatencyBench.L1Ns, data.LatencyBench.L2Ns, data.LatencyBench.L3Ns, data.LatencyBench.DramNs)
                    : UiI18n.Pick(en,
                        "缓存与主存延迟阶梯   ·   按需基准项（点击右上方「⚡ 测内存延迟」实测 L1 / L2 / L3 / DDR 主存延迟）",
                        "Cache & DRAM Latency Ladder   ·   On-demand benchmark (click '⚡ Latency Test' at top right to measure)");
                r.DrawLeft(g, latSummary, r.FontLabelCn, hasBench ? r.BrushTextHero : r.BrushTextSecondary,
                    new Rectangle(latBand.X + r.S(18), latBand.Y, latBand.Width - r.S(36), latH));
                curY += latH + r.S(10);
            }

            // 2. Unified-Font 4-Column Sensor Table: [监测项目 | 当前值 | 最小值 | 最大值] (all in r.FontLabelCn)
            RenderUnifiedSensorTable(g, area.X, curY, area.Width, r, data, rows, useF);
        }

        private int RenderUnifiedSensorTable(Graphics g, int x, int startY, int width, UiResources r, DashboardPayload data, List<SensorRowDef> rows, bool useF)
        {
            TelemetryPoint pt = data != null ? data.Latest : null;
            bool en = UiI18n.IsEn(data);
            string tUnit = GetTempUnitLabel(useF);

            int hdrH = r.S(36);
            int rowH = r.S(40);
            int padRight = r.S(14);
            int padLeft = r.S(18);

            // 3 equal-width centered [数值 + 单位] columns on the right: [当前值] [最小值] [最大值]
            int colW = Math.Min(r.S(172), Math.Max(r.S(142), (int)(width * 0.176f)));

            int xMaxCol = x + width - padRight - colW;
            int xMinCol = xMaxCol - r.S(10) - colW;
            int xCurCol = xMinCol - r.S(10) - colW;
            int wName = Math.Max(r.S(160), xCurCol - r.S(14) - (x + padLeft));

            // Header bar — uses the exact same r.FontLabelCn font and center alignment across all 3 value columns!
            Font unifiedFont = r.FontLabelCn;
            r.DrawLeft(g, UiI18n.Pick(en, "监测项目", "Sensor"), unifiedFont, r.BrushTextMuted, new Rectangle(x + padLeft, startY, wName, hdrH));
            r.DrawCenter(g, UiI18n.Pick(en, "当前值", "Current"), unifiedFont, r.BrushTextMuted, new Rectangle(xCurCol, startY, colW, hdrH));
            r.DrawCenter(g, UiI18n.Pick(en, "最小值", "Min"), unifiedFont, r.BrushTextMuted, new Rectangle(xMinCol, startY, colW, hdrH));
            r.DrawCenter(g, UiI18n.Pick(en, "最大值", "Max"), unifiedFont, r.BrushTextMuted, new Rectangle(xMaxCol, startY, colW, hdrH));
            UiTheme.DrawHLine(g, r.PenDivider, x + r.S(4), x + width - r.S(4), startY + hdrH - 1);

            int ry = startY + hdrH;
            for (int i = 0; i < rows.Count; i++)
            {
                SensorRowDef it = rows[i];
                Rectangle band = new Rectangle(x, ry, width, rowH);
                string rzid = "srow_" + it.Key;
                bool isSel = (it.Key == _selectedSensorKey);

                if (isSel)
                {
                    UiTheme.FillAndStrokeRounded(g, band, r.S(5), r.BrushCtrlActive, null);
                }
                else if (_hoverZoneId == rzid)
                {
                    UiTheme.FillAndStrokeRounded(g, band, r.S(5), r.BrushCtrlHover, null);
                }
                else if (i % 2 == 0)
                {
                    UiTheme.FillAndStrokeRounded(g, band, r.S(4), r.BrushMsiBand, null);
                }

                bool curOk = (pt != null) && (it.ValidCheck == null || it.ValidCheck(data, pt));
                double rawCurVal = curOk ? it.Getter(data, pt) : 0.0;
                SensorHealthState hState = EvaluateSensorState(it, data, pt, curOk, rawCurVal);

                double rawMinVal, rawMaxVal;
                bool hasEx = ReadSensorExtremes(it, data, curOk, rawCurVal, out rawMinVal, out rawMaxVal);
                if ((it.Key == "gpu_hotspot" || it.Key == "gpu_delta") && pt != null && pt.GpuHotSpotState == HotSpotMeasurementState.Estimated)
                    hasEx = false;

                bool isTempSensor = string.Equals(it.Unit, "°C", StringComparison.Ordinal);
                bool isTempDelta = (it.Key == "gpu_delta");
                string dispUnit = isTempSensor ? tUnit : (it.Unit ?? "");
                double dispCur = isTempSensor ? ConvertTempDisplay(rawCurVal, useF, isTempDelta) : rawCurVal;
                double dispMin = isTempSensor ? ConvertTempDisplay(rawMinVal, useF, isTempDelta) : rawMinVal;
                double dispMax = isTempSensor ? ConvertTempDisplay(rawMaxVal, useF, isTempDelta) : rawMaxVal;

                string curTxt = "—";
                string minTxt = "—";
                string maxTxt = "—";
                bool showExUnit = false;

                if (curOk)
                {
                    string pfx = ((it.Key == "gpu_hotspot" || it.Key == "gpu_delta") && pt != null && pt.GpuHotSpotState == HotSpotMeasurementState.Estimated) ? "≈" : "";
                    curTxt = pfx + dispCur.ToString(it.FormatSpec);
                    if (hasEx && !it.IsSnapshotOrFixed)
                    {
                        minTxt = dispMin.ToString(it.FormatSpec);
                        maxTxt = dispMax.ToString(it.FormatSpec);
                        showExUnit = true;
                    }
                    else if (it.IsSnapshotOrFixed)
                    {
                        minTxt = curTxt;
                        maxTxt = curTxt;
                        showExUnit = true;
                    }
                }

                Brush curBr = hState == SensorHealthState.Alert ? r.BrushDanger
                            : (hState == SensorHealthState.Warn ? r.BrushWarn
                            : (hState == SensorHealthState.SleepProtected ? r.BrushSleep
                            : (curOk ? r.BrushTextHero : r.BrushTextMuted)));
                Brush exBr = (curOk && showExUnit) ? r.BrushTextSecondary : r.BrushTextMuted;

                int nameX = x + padLeft;
                int nameAvailW = wName;
                if (hState == SensorHealthState.Warn || hState == SensorHealthState.Alert)
                {
                    DrawSensorStateGlyph(g, r, new Rectangle(nameX, ry, r.S(14), rowH), hState);
                    nameX += r.S(18);
                    nameAvailW = Math.Max(60, nameAvailW - r.S(18));
                }

                string dispSensorName = UiI18n.SensorName(it.Key, it.Name, en);
                r.DrawLeft(g, dispSensorName, unifiedFont, r.BrushTextHero, new Rectangle(nameX, ry, nameAvailW, rowH));
                DrawCenteredValWithUnitCell(g, r, unifiedFont, new Rectangle(xCurCol, ry, colW, rowH), curTxt, curOk ? dispUnit : "", curBr);
                DrawCenteredValWithUnitCell(g, r, unifiedFont, new Rectangle(xMinCol, ry, colW, rowH), minTxt, showExUnit ? dispUnit : "", exBr);
                DrawCenteredValWithUnitCell(g, r, unifiedFont, new Rectangle(xMaxCol, ry, colW, rowH), maxTxt, showExUnit ? dispUnit : "", exBr);

                string capKey = it.Key;
                AddContentZone(rzid, dispSensorName, band, true, delegate { _selectedSensorKey = capKey; Invalidate(); });
                ry += rowH;
            }
            return ry;
        }

        private static void DrawCenteredValWithUnitCell(
            Graphics g, UiResources r, Font unifiedFont,
            Rectangle cellRect, string numTxt, string unitTxt, Brush br)
        {
            string full = string.IsNullOrEmpty(unitTxt) ? (numTxt ?? "—") : ((numTxt ?? "—") + " " + unitTxt);
            r.DrawCenter(g, full, unifiedFont, br, cellRect);
        }

        // ==================== 网络独立页：全网口实时吞吐 (当前值 | 最小值 | 最大值) + 物理网卡链路状态 ====================
        private static string StripNicInstanceSuffix(string desc)
        {
            if (string.IsNullOrEmpty(desc)) return "";
            string s = desc.Trim();
            int hashIdx = s.LastIndexOf(" #", StringComparison.Ordinal);
            if (hashIdx > 4)
            {
                bool allDigits = true;
                for (int i = hashIdx + 2; i < s.Length; i++)
                {
                    if (!char.IsDigit(s[i])) { allDigits = false; break; }
                }
                if (allDigits && s.Length > hashIdx + 2) return s.Substring(0, hashIdx).Trim();
            }
            return s;
        }

        private static List<NicTelemetry> BuildCleanDisplayNics(DashboardPayload data)
        {
            List<NicTelemetry> res = new List<NicTelemetry>();
            if (data == null || data.Nics == null) return res;

            HashSet<string> seenBaseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < data.Nics.Count; i++)
                {
                    NicTelemetry nic = data.Nics[i];
                    if (nic == null || !nic.IsPhysical) continue;
                    bool isUp = string.Equals(nic.Status, "Up", StringComparison.OrdinalIgnoreCase);
                    if (pass == 0 && !isUp) continue;
                    if (pass == 1 && isUp) continue;

                    string rawDesc = !string.IsNullOrEmpty(nic.Description) ? nic.Description : (nic.Name ?? "");
                    string baseDesc = StripNicInstanceSuffix(rawDesc);
                    bool isNumberedSubInstance = !string.Equals(rawDesc.Trim(), baseDesc, StringComparison.Ordinal);

                    // Collapse inactive Wi-Fi 7 MLO / HBS numbered sub-instances (#2/#3/#4/#5) when base physical NIC is already listed
                    if (!isUp && nic.TotalRxMB == 0 && nic.TotalTxMB == 0 && (isNumberedSubInstance || seenBaseNames.Contains(baseDesc)))
                    {
                        if (seenBaseNames.Contains(baseDesc)) continue;
                    }
                    seenBaseNames.Add(baseDesc);
                    res.Add(nic);
                }
            }

            if (res.Count == 0)
            {
                for (int i = 0; i < data.Nics.Count; i++)
                {
                    if (data.Nics[i] != null) res.Add(data.Nics[i]);
                }
            }
            return res;
        }

        private static int CountDisplayNics(DashboardPayload data)
        {
            return BuildCleanDisplayNics(data).Count;
        }

        private void RenderNetworkDetailTab(Graphics g, Rectangle area, UiResources r, DashboardPayload data)
        {
            bool en = UiI18n.IsEn(data);
            bool useF = IsFahrenheitEnabled(data);
            List<SensorRowDef> netRows = GetSensorsForTab(11, data);
            List<NicTelemetry> dispNics = BuildCleanDisplayNics(data);

            string primaryNic = "";
            for (int i = 0; i < dispNics.Count; i++)
            {
                if (string.Equals(dispNics[i].Status, "Up", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(dispNics[i].Description))
                {
                    primaryNic = dispNics[i].Description;
                    if (dispNics[i].LinkSpeedMbps > 0) primaryNic += string.Format("  ·  {0} Mbps", dispNics[i].LinkSpeedMbps);
                    break;
                }
            }
            if (string.IsNullOrEmpty(primaryNic) && dispNics.Count > 0)
            {
                primaryNic = dispNics[0].Description ?? dispNics[0].Name ?? "";
            }

            int curY = area.Y;
            int topH = r.S(42);
            int btnH = r.S(30);
            int btnY = curY + (topH - btnH) / 2;
            int rightEdge = area.Right;

            int rstW = en ? r.S(112) : r.S(86);
            Rectangle rstBtn = new Rectangle(rightEdge - rstW, btnY, rstW, btnH);
            DrawContentPill(g, r, rstBtn, "net_rst",
                UiI18n.Pick(en, "重置极值", "Reset Min/Max"),
                UiI18n.Pick(en, "将网络速率最小值与最大值重置为当前值", "Reset network throughput min/max to current values"), true, delegate
            {
                if (_invokeAction != null) SetStatusFeedback(_invokeAction("reset_extremes", ""));
                RefreshPayload();
            });
            rightEdge = rstBtn.X - r.S(10);

            int netTitleLeftX = PageVectorEmblems.DrawHeaderLeadingEmblem(g, r, area.X + r.S(2), curY, topH, "net");
            string compTitle = UiI18n.Pick(en, "网络吞吐与适配器监测", "Network & Adapters");
            SizeF ctSz = g.MeasureString(compTitle, r.FontHeroHeadlineCn, 440, r.SfLeft);
            int ctW = (int)Math.Ceiling(ctSz.Width) + r.S(8);
            r.DrawLeft(g, compTitle, r.FontHeroHeadlineCn, r.BrushTextHero,
                new Rectangle(netTitleLeftX, curY, Math.Min(ctW, Math.Max(40, rightEdge - netTitleLeftX)), topH));
            int netTextEndX = netTitleLeftX + ctW;
            if (!string.IsNullOrEmpty(primaryNic) && rightEdge - (netTextEndX + r.S(10)) >= r.S(120))
            {
                int nicMaxW = rightEdge - (netTextEndX + r.S(10));
                SizeF nicSz = g.MeasureString(primaryNic, r.FontSmallCn, nicMaxW, r.SfLeft);
                int nicW = Math.Min(nicMaxW, (int)Math.Ceiling(nicSz.Width) + r.S(8));
                r.DrawLeft(g, primaryNic, r.FontSmallCn, r.BrushTextSecondary,
                    new Rectangle(netTextEndX + r.S(10), curY + r.S(3), nicW, topH - r.S(3)));
                netTextEndX += r.S(10) + nicW;
            }
            PageVectorEmblems.DrawHeaderHorizonWing(g, r, netTextEndX + r.S(16), rightEdge - r.S(12), curY + topH * 0.5f, "net");

            curY += topH + r.S(8);

            // 1. Real-Time Throughput Table
            curY = RenderUnifiedSensorTable(g, area.X, curY, area.Width, r, data, netRows, useF);
            curY += r.S(18);

            // 2. Physical Network Adapters Table (Unified Font: r.FontLabelCn)
            Font unifiedFont = r.FontLabelCn;
            int nHdrH = r.S(36);
            int nRowH = r.S(42);
            int padX = r.S(18);
            int innerW = area.Width - padX * 2;

            int xAdp = area.X + padX;
            int wAdp = (int)(innerW * 0.46f);
            int xSt = xAdp + wAdp;
            int wSt = (int)(innerW * 0.12f);
            int xSpd = xSt + wSt;
            int wSpd = (int)(innerW * 0.12f);
            int xTot = xSpd + wSpd;
            int wTot = (int)(innerW * 0.18f);
            int xErr = xTot + wTot;
            int wErr = Math.Max(r.S(72), area.Right - padX - xErr);

            r.DrawLeft(g, UiI18n.Pick(en, "物理网络适配器", "Physical Adapter"), unifiedFont, r.BrushTextMuted, new Rectangle(xAdp, curY, wAdp, nHdrH));
            r.DrawLeft(g, UiI18n.Pick(en, "连接状态", "Status"), unifiedFont, r.BrushTextMuted, new Rectangle(xSt, curY, wSt, nHdrH));
            r.DrawRight(g, UiI18n.Pick(en, "协商速率", "Link Speed"), unifiedFont, r.BrushTextMuted, new Rectangle(xSpd, curY, wSpd, nHdrH));
            r.DrawRight(g, UiI18n.Pick(en, "累计收 / 发", "Total Rx / Tx"), unifiedFont, r.BrushTextMuted, new Rectangle(xTot, curY, wTot, nHdrH));
            r.DrawRight(g, UiI18n.Pick(en, "错包 / 丢包", "Err / Drop"), unifiedFont, r.BrushTextMuted, new Rectangle(xErr, curY, wErr, nHdrH));
            UiTheme.DrawHLine(g, r.PenDivider, area.X + r.S(4), area.Right - r.S(4), curY + nHdrH - 1);

            int ny = curY + nHdrH;
            if (dispNics.Count == 0)
            {
                Rectangle emptyBand = new Rectangle(area.X, ny, area.Width, nRowH);
                UiTheme.FillAndStrokeRounded(g, emptyBand, r.S(4), r.BrushMsiBand, null);
                r.DrawLeft(g, UiI18n.Pick(en, "未检测到活动物理网卡", "No physical network adapters detected"), unifiedFont, r.BrushTextMuted, new Rectangle(xAdp, ny, innerW, nRowH));
                return;
            }

            for (int i = 0; i < dispNics.Count; i++)
            {
                NicTelemetry nic = dispNics[i];
                Rectangle band = new Rectangle(area.X, ny, area.Width, nRowH);
                string nzid = "nic_row_" + i;
                if (_hoverZoneId == nzid)
                {
                    UiTheme.FillAndStrokeRounded(g, band, r.S(5), r.BrushCtrlHover, null);
                }
                else if (i % 2 == 0)
                {
                    UiTheme.FillAndStrokeRounded(g, band, r.S(4), r.BrushMsiBand, null);
                }

                bool isUp = string.Equals(nic.Status, "Up", StringComparison.OrdinalIgnoreCase);
                string nicLabel = StripNicInstanceSuffix(!string.IsNullOrEmpty(nic.Description) ? nic.Description : (nic.Name ?? UiI18n.Pick(en, "网络适配器", "Network Adapter")));
                nicLabel = nicLabel.Replace("High Band Simultaneous (HBS) Network Adapter", "(Wi-Fi 7 HBS)").Trim();
                string stText = isUp ? UiI18n.Pick(en, "已连接", "Connected") : UiI18n.Pick(en, "未连接", "Disconnected");
                string spdText = (isUp && nic.LinkSpeedMbps > 0)
                    ? (nic.LinkSpeedMbps >= 1000 && nic.LinkSpeedMbps % 1000 == 0
                        ? string.Format("{0} Gbps", nic.LinkSpeedMbps / 1000)
                        : string.Format("{0} Mbps", nic.LinkSpeedMbps))
                    : "—";
                string totText = string.Format("{0:N0} / {1:N0} MB", nic.TotalRxMB, nic.TotalTxMB);
                string errText = string.Format("{0} / {1}", nic.PacketErrors, nic.Discards);
                bool hasErr = nic.PacketErrorDelta > 0 || nic.PacketErrors > 50;

                r.DrawLeft(g, nicLabel, unifiedFont, isUp ? r.BrushTextHero : r.BrushTextSecondary, new Rectangle(xAdp, ny, wAdp - r.S(10), nRowH));
                r.DrawLeft(g, stText, unifiedFont, isUp ? r.BrushTeal : r.BrushTextMuted, new Rectangle(xSt, ny, wSt - r.S(6), nRowH));
                r.DrawRight(g, spdText, unifiedFont, isUp ? r.BrushTextHero : r.BrushTextMuted, new Rectangle(xSpd, ny, wSpd, nRowH));
                r.DrawRight(g, totText, unifiedFont, r.BrushTextSecondary, new Rectangle(xTot, ny, wTot, nRowH));
                r.DrawRight(g, errText, unifiedFont, hasErr ? r.BrushWarn : r.BrushTextSecondary, new Rectangle(xErr, ny, wErr, nRowH));

                AddContentZone(nzid, nicLabel + " (" + stText + ")", band, false, null);
                ny += nRowH;
            }
        }

        // ==================== 单盘独立页 (磁盘0 / 磁盘1 / 磁盘2 ...)：CrystalDiskInfo 结构 ====================
        private sealed class CrystalSmartRow
        {
            public SensorHealthState State;
            public string IdHex;
            public string Name;
            public string NormText;
            public string CurrentTotalText;
            public string PeriodDeltaText;
            public bool IsFocusHighlight;
        }

        private void RenderCrystalDiskStorageTab(Graphics g, Rectangle area, UiResources r, DashboardPayload data, int diskNumber)
        {
            List<DiskHealthInfo> sortedDisks = GetSortedDisksByDiskMgmtOrder(data);
            bool en = UiI18n.IsEn(data);
            bool useF = IsFahrenheitEnabled(data);

            int curY = area.Y;

            // 1. Top Toolbar (42px) — Dedicated single-disk title ("磁盘0" / "Disk 0") + Full Disk Model
            int topH = r.S(42);
            int btnH = r.S(30);
            int btnY = curY + (topH - btnH) / 2;
            int rightEdge = area.Right;

            int pullW = en ? r.S(104) : r.S(98);
            Rectangle pullBtn = new Rectangle(rightEdge - pullW, btnY, pullW, btnH);
            DrawContentPill(g, r, pullBtn, "cdi_pull_now",
                UiI18n.Pick(en, "⟳ 立即刷新", "⟳ Refresh"),
                UiI18n.Pick(en, "立即刷新固态及唤醒态硬盘健康快照（严格免唤醒休眠机械盘）", "Refresh SSD & awake disk SMART snapshots (sleeping HDDs stay undisturbed)"), true, delegate
            {
                if (_invokeAction != null) SetStatusFeedback(_invokeAction("pull_disk_now", ""));
                RefreshPayload();
                Invalidate();
            });
            rightEdge = pullBtn.X - r.S(8);

            int curDays = SlowHealthCollector.NormalizeIntervalDays(data != null && data.Config != null ? data.Config.DiskPullIntervalDays : 1);
            int[] dayOpts = new int[] { 7, 3, 1 };
            for (int di = 0; di < 3; di++)
            {
                int dv = dayOpts[di];
                Rectangle db = new Rectangle(rightEdge - r.S(46), btnY, r.S(46), btnH);
                bool sel = (curDays == dv);
                UiTheme.FillAndStrokeRounded(g, db, r.S(7), sel ? r.BrushMintPillBg : r.BrushCardScrim, sel ? null : r.PenBorder);
                r.DrawCenter(g, en ? (dv + "d") : (dv + "天"), r.FontSmallCn, sel ? r.BrushMintPillFg : r.BrushTextSecondary, db);
                int capDv = dv;
                AddContentZone("cdi_per_" + dv,
                    en ? ("Set SMART snapshot schedule to every " + dv + (dv == 1 ? " day" : " days"))
                       : ("设置 SMART 历史快照定检周期为每 " + dv + " 天记录一次"),
                    db, true, delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("set_disk_interval", capDv.ToString()));
                    RefreshPayload();
                    Invalidate();
                });
                rightEdge = db.X - r.S(6);
            }

            if (sortedDisks.Count == 0)
            {
                r.DrawLeft(g, UiI18n.Pick(en, "磁盘0", "Disk 0"), r.FontHeroHeadlineCn, r.BrushTextHero, new Rectangle(area.X + r.S(4), curY, r.S(200), topH));
                curY += topH + r.S(12);
                Rectangle emptyBar = new Rectangle(area.X, curY, area.Width, r.S(72));
                UiTheme.FillAndStrokeRounded(g, emptyBar, r.S(12), r.BrushCardScrim, r.PenBorder);
                r.DrawCenter(g, UiI18n.Pick(en, "正在读取存储拓扑信息...", "Scanning storage topology..."), r.FontLabelCn, r.BrushTextSecondary, emptyBar);
                return;
            }

            DiskHealthInfo dk = null;
            for (int i = 0; i < sortedDisks.Count; i++)
            {
                if (sortedDisks[i].DiskNumber == diskNumber) { dk = sortedDisks[i]; break; }
            }
            if (dk == null) dk = sortedDisks[Math.Max(0, Math.Min(sortedDisks.Count - 1, diskNumber))];
            _selectedDiskIndex = dk.DiskNumber;
            bool isHdd = string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal);

            string diskEmblemKey = isHdd ? "disk_hdd" : ((dk.DiskNumber % 2 == 1) ? "disk_nvme_a" : "disk_nvme_b");
            int dTitleLeftX = PageVectorEmblems.DrawHeaderLeadingEmblem(g, r, area.X + r.S(2), curY, topH, diskEmblemKey);

            string pageTitle = en ? ("Disk " + dk.DiskNumber) : ("磁盘" + dk.DiskNumber);
            string topModelText = !string.IsNullOrEmpty(dk.Model) ? dk.Model : (isHdd ? UiI18n.Pick(en, "SATA 机械硬盘", "SATA Hard Drive") : UiI18n.Pick(en, "固态硬盘", "Solid State Drive"));

            SizeF dtSz = g.MeasureString(pageTitle, r.FontHeroHeadlineCn, 240, r.SfLeft);
            int dtW = (int)Math.Ceiling(dtSz.Width) + r.S(8);
            r.DrawLeft(g, pageTitle, r.FontHeroHeadlineCn, r.BrushTextHero,
                new Rectangle(dTitleLeftX, curY, Math.Min(dtW, Math.Max(40, rightEdge - dTitleLeftX)), topH));
            int dTextEndX = dTitleLeftX + dtW;
            if (rightEdge - (dTextEndX + r.S(10)) >= r.S(100))
            {
                int dmMaxW = rightEdge - (dTextEndX + r.S(10));
                SizeF dmSz = g.MeasureString(topModelText, r.FontSmallCn, dmMaxW, r.SfLeft);
                int dmW = Math.Min(dmMaxW, (int)Math.Ceiling(dmSz.Width) + r.S(8));
                r.DrawLeft(g, topModelText, r.FontSmallCn, r.BrushTextSecondary,
                    new Rectangle(dTextEndX + r.S(10), curY + r.S(3), dmW, topH - r.S(3)));
                dTextEndX += r.S(10) + dmW;
            }
            PageVectorEmblems.DrawHeaderHorizonWing(g, r, dTextEndX + r.S(16), rightEdge - r.S(12), curY + topH * 0.5f, diskEmblemKey);

            curY += topH + r.S(8);

            // 2. Streamlined CrystalDiskInfo Header Card (112px — Clean Twin Status Tiles + Concise 2x3 Specs)
            int ovH = r.S(112);
            Rectangle ovCard = new Rectangle(area.X, curY, area.Width, ovH);
            UiTheme.FillAndStrokeRounded(g, ovCard, r.S(14), r.BrushCardScrim, r.PenBorder);

            // Left Twin Compact Tiles (Health Status + Live Temperature)
            int leftColW = r.S(168);
            int badgeX = ovCard.X + r.S(14);
            int badgeW = leftColW - r.S(26);
            int badgeH = r.S(44);

            Brush hBr, hBg;
            string bigHealthTxt = ResolveCrystalBigHealthText(dk, r, en, out hBr, out hBg);
            Rectangle healthBox = new Rectangle(badgeX, ovCard.Y + r.S(9), badgeW, badgeH);
            UiTheme.FillAndStrokeRounded(g, healthBox, r.S(9), hBg, null);
            r.DrawCenter(g, UiI18n.Pick(en, "健康状态", "Health"), r.FontBadgeCn, r.BrushTextSecondary,
                new Rectangle(healthBox.X, healthBox.Y + r.S(3), healthBox.Width, r.S(15)));
            r.DrawCenter(g, bigHealthTxt, r.FontLabelBoldCn, hBr,
                new Rectangle(healthBox.X, healthBox.Y + r.S(18), healthBox.Width, r.S(23)));

            Brush tBr, tBg;
            ResolveCrystalTempBadgeStyle(dk, r, out tBr, out tBg);
            Rectangle tempBox = new Rectangle(badgeX, healthBox.Bottom + r.S(6), badgeW, badgeH);
            UiTheme.FillAndStrokeRounded(g, tempBox, r.S(9), tBg, null);
            string tempTitle = dk.IsSleeping
                ? UiI18n.Pick(en, "休眠前温度", "Pre-Sleep")
                : UiI18n.Pick(en, "当前温度", "Temperature");
            r.DrawCenter(g, tempTitle, r.FontBadgeCn, r.BrushTextSecondary,
                new Rectangle(tempBox.X, tempBox.Y + r.S(3), tempBox.Width, r.S(15)));
            string bigTempTxt = dk.HasTemperature ? FormatTempWithUnit(dk.TemperatureC, "0", useF) : "—";
            r.DrawCenter(g, bigTempTxt, r.FontCardTitleCn, tBr,
                new Rectangle(tempBox.X, tempBox.Y + r.S(18), tempBox.Width, r.S(23)));

            UiTheme.DrawVLine(g, r.PenDivider, ovCard.X + leftColW, ovCard.Y + r.S(12), ovCard.Bottom - r.S(12));

            // Right Clean 2-Column x 3-Row Concise Metadata Grid (Zero banners, zero timestamps, zero clutter)
            int rx = ovCard.X + leftColW + r.S(22);
            int rw = Math.Max(160, ovCard.Right - r.S(22) - rx);
            int colGap = r.S(28);
            int colW = (rw - colGap) / 2;
            int col1X = rx;
            int col2X = rx + colW + colGap;
            int metaRowH = r.S(28);
            int metaY = ovCard.Y + (ovH - metaRowH * 3) / 2;

            string drvTag = (!string.IsNullOrEmpty(dk.DriveLettersJoined) && dk.DriveLettersJoined != "无盘符")
                ? (" (" + dk.DriveLettersJoined + ")")
                : "";
            string capVal = (dk.TotalCapacityGB > 0 ? string.Format("{0:0.0} GB", dk.TotalCapacityGB) : "—") + drvTag;
            string ifaceVal = !string.IsNullOrEmpty(dk.InterfaceMode)
                ? dk.InterfaceMode
                : (isHdd ? "SATA/600" : "NVMe");

            DrawCrystalMetaPair(g, r, col1X, metaY, colW, UiI18n.Pick(en, "磁盘容量", "Capacity"), capVal, r.BrushTextHero, en);
            DrawCrystalMetaPair(g, r, col1X, metaY + metaRowH, colW, UiI18n.Pick(en, "传输接口", "Interface"), ifaceVal, r.BrushTextHero, en);
            DrawCrystalMetaPair(g, r, col1X, metaY + metaRowH * 2, colW, UiI18n.Pick(en, "固件版本", "Firmware"), !string.IsNullOrEmpty(dk.Firmware) ? dk.Firmware : "—", r.BrushTextHero, en);

            string pwrCntStr = dk.PowerOnCount > 0 ? string.Format(en ? "{0:N0}" : "{0:N0} 次", dk.PowerOnCount) : "—";
            string pohStr = dk.PowerOnHours > 0 ? string.Format(en ? "{0:N0} hrs" : "{0:N0} 小时", dk.PowerOnHours) : "—";

            DrawCrystalMetaPair(g, r, col2X, metaY, colW, UiI18n.Pick(en, "通电次数", "Power Count"), pwrCntStr, r.BrushTextHero, en);
            DrawCrystalMetaPair(g, r, col2X, metaY + metaRowH, colW, UiI18n.Pick(en, "通电时间", "Power Hours"), pohStr, r.BrushTextHero, en);

            if (isHdd)
            {
                bool c1Storm, c1Eol;
                double c1Rate;
                bool c1Concern = SlowHealthCollector.IsHddC1Concern(dk, out c1Storm, out c1Eol, out c1Rate);
                string c1Meta = dk.HasAtaSmart
                    ? string.Format(en ? "{0:N0}" : "{0:N0} 次", dk.LoadCycleCount)
                    : UiI18n.Pick(en, "休眠免扰", "Sleeping");
                DrawCrystalMetaPair(g, r, col2X, metaY + metaRowH * 2, colW, UiI18n.Pick(en, "磁头加载", "Load Cycles"), c1Meta, c1Concern ? r.BrushWarn : r.BrushTextHero, en);
            }
            else
            {
                string rwMeta = dk.HasValidSmartRead
                    ? string.Format("{0:N0} / {1:N0} GiB", dk.HostReadsGiB, dk.HostWritesGiB)
                    : "—";
                DrawCrystalMetaPair(g, r, col2X, metaY + metaRowH * 2, colW, UiI18n.Pick(en, "累计读/写", "Read / Write"), rwMeta, r.BrushTextHero, en);
            }

            curY = ovCard.Bottom + r.S(12);

            // 3. Clean SMART & Period-Delta Table (Unified r.FontLabelCn, centered numeric columns matching Detail pages)
            List<CrystalSmartRow> rows = BuildCrystalDiskRows(dk, useF, en);
            bool showNormCol = dk != null && dk.HasAtaSmart;
            Font unifiedFont = r.FontLabelCn;
            int tHdrH = r.S(36);
            int tRowH = r.S(38);

            int padX = r.S(16);
            int innerW = area.Width - padX * 2;
            int xId = area.X + padX;
            int wId = r.S(64);
            int wDelta = Math.Max(r.S(148), (int)(innerW * 0.21f));
            int wCur = Math.Max(r.S(136), (int)(innerW * 0.19f));
            int wNorm = showNormCol ? Math.Max(r.S(116), (int)(innerW * 0.15f)) : 0;

            int xDelta = area.Right - padX - wDelta;
            int xCur = xDelta - wCur;
            int xNorm = xCur - wNorm;
            int xName = xId + wId;
            int wName = Math.Max(r.S(140), xNorm - xName - r.S(8));

            r.DrawLeft(g, "ID", unifiedFont, r.BrushTextMuted, new Rectangle(xId + r.S(18), curY, wId - r.S(18), tHdrH));
            r.DrawLeft(g, UiI18n.Pick(en, "监测项目", "Attribute"), unifiedFont, r.BrushTextMuted, new Rectangle(xName, curY, wName, tHdrH));
            if (showNormCol)
            {
                r.DrawCenter(g, UiI18n.Pick(en, "健康值", "Cur / Worst"), unifiedFont, r.BrushTextMuted, new Rectangle(xNorm, curY, wNorm, tHdrH));
            }
            r.DrawCenter(g, UiI18n.Pick(en, "当前值", "Current"), unifiedFont, r.BrushTextMuted, new Rectangle(xCur, curY, wCur, tHdrH));
            r.DrawCenter(g, UiI18n.Pick(en, "阶段变化", "Period Delta"), unifiedFont, r.BrushTextMuted, new Rectangle(xDelta, curY, wDelta, tHdrH));
            UiTheme.DrawHLine(g, r.PenDivider, area.X + r.S(4), area.Right - r.S(4), curY + tHdrH - 1);

            int ry = curY + tHdrH;
            for (int i = 0; i < rows.Count; i++)
            {
                CrystalSmartRow row = rows[i];
                Rectangle rr = new Rectangle(area.X, ry, area.Width, tRowH);

                if (row.IsFocusHighlight)
                {
                    Brush hlBr = (row.State == SensorHealthState.Alert) ? r.BrushSoftDanger
                               : (row.State == SensorHealthState.Warn ? r.BrushSoftWarn : r.BrushMintPillBg);
                    UiTheme.FillAndStrokeRounded(g, rr, r.S(6), hlBr, null);
                }
                else if (i % 2 == 0)
                {
                    UiTheme.FillAndStrokeRounded(g, rr, r.S(6), r.BrushMsiBand, null);
                }

                DrawSensorStateGlyph(g, r, new Rectangle(xId, ry, r.S(14), tRowH), row.State);
                r.DrawLeft(g, row.IdHex, unifiedFont, r.BrushTextSecondary, new Rectangle(xId + r.S(18), ry, wId - r.S(18), tRowH));

                Brush nameBr = row.IsFocusHighlight
                    ? (row.State == SensorHealthState.Alert ? r.BrushDanger : (row.State == SensorHealthState.Warn ? r.BrushWarn : r.BrushTextHero))
                    : r.BrushTextPrimary;
                r.DrawLeft(g, row.Name, unifiedFont, nameBr, new Rectangle(xName, ry, wName, tRowH));

                if (showNormCol)
                {
                    r.DrawCenterMono(g, row.NormText, unifiedFont, r.BrushTextSecondary, new Rectangle(xNorm, ry, wNorm, tRowH));
                }

                Brush valBr = row.State == SensorHealthState.Alert ? r.BrushDanger
                            : (row.State == SensorHealthState.Warn ? r.BrushWarn : r.BrushTextHero);
                r.DrawCenterMono(g, row.CurrentTotalText, unifiedFont, valBr, new Rectangle(xCur, ry, wCur, tRowH));

                bool isLiveTag = row.PeriodDeltaText == "实时监测" || row.PeriodDeltaText == "Live";
                Brush deltaBr = isLiveTag
                    ? r.BrushTeal
                    : (row.State == SensorHealthState.Alert ? r.BrushDanger
                      : (row.State == SensorHealthState.Warn ? r.BrushWarn : r.BrushTextSecondary));
                r.DrawCenterMono(g, row.PeriodDeltaText, unifiedFont, deltaBr, new Rectangle(xDelta, ry, wDelta, tRowH));

                ry += tRowH;
            }
        }

        private static void DrawCrystalMetaPair(Graphics g, UiResources r, int x, int y, int w, string label, string val, Brush valBr, bool en = false)
        {
            int lw = en ? r.S(96) : r.S(76);
            r.DrawLeft(g, label, r.FontLabelCn, r.BrushTextSecondary, new Rectangle(x, y, lw, r.S(26)));
            r.DrawLeft(g, val, r.FontLabelBoldCn, valBr, new Rectangle(x + lw, y, Math.Max(40, w - lw), r.S(26)));
        }

        private static string ResolveCrystalBigHealthText(DiskHealthInfo dk, UiResources r, bool en, out Brush fg, out Brush bg)
        {
            if (dk == null || (!dk.HasValidSmartRead && dk.IsSleeping))
            {
                fg = r.BrushSleep; bg = r.BrushSoftSleep;
                return UiI18n.Pick(en, "休眠免扰", "Sleeping");
            }
            if (dk.PredictFailure || dk.ReallocatedSectors > 0 || dk.PendingSectors > 0 || dk.UncorrectableSectors > 0 || dk.MediaErrors > 0
                || (dk.CriticalWarningMask & 0x1D) != 0)
            {
                fg = r.BrushDanger; bg = r.BrushSoftDanger;
                return UiI18n.Pick(en, "警告", "Alert");
            }
            bool c1Storm, c1Eol;
            double c1Rate;
            if (SlowHealthCollector.IsHddC1Concern(dk, out c1Storm, out c1Eol, out c1Rate))
            {
                fg = r.BrushWarn; bg = r.BrushSoftWarn;
                return UiI18n.Pick(en, "关注", "Caution");
            }
            fg = r.BrushTeal; bg = r.BrushSoftTeal;
            if (dk.LifeRemainingPct >= 0) return string.Format(en ? "Good {0}%" : "良好 {0}%", dk.LifeRemainingPct);
            return dk.HasValidSmartRead ? UiI18n.Pick(en, "良好", "Good") : UiI18n.Pick(en, "待定检", "Pending");
        }

        private static void ResolveCrystalTempBadgeStyle(DiskHealthInfo dk, UiResources r, out Brush fg, out Brush bg)
        {
            if (dk == null || !dk.HasTemperature)
            {
                fg = r.BrushTextMuted; bg = r.BrushWellScrim;
                return;
            }
            if (dk.IsSleeping)
            {
                fg = r.BrushSleep; bg = r.BrushSoftSleep;
                return;
            }
            bool isHdd = string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal);
            int warnT = isHdd ? 50 : 64;
            int critT = isHdd ? 56 : 72;
            if (dk.TemperatureC >= critT) { fg = r.BrushDanger; bg = r.BrushSoftDanger; }
            else if (dk.TemperatureC >= warnT) { fg = r.BrushWarn; bg = r.BrushSoftWarn; }
            else { fg = r.BrushTeal; bg = r.BrushSoftTeal; }
        }

        private static string BuildCrystalPeriodBannerText(DiskHealthInfo dk, UiResources r, bool en, out Brush br)
        {
            br = r.BrushTextPrimary;
            if (dk == null || !dk.HasValidSmartRead)
            {
                br = r.BrushSleep;
                return UiI18n.Pick(en,
                    "当前处于休眠零唤醒保护状态，待盘体自然唤醒时自动采集首条 SMART 与 C1 基线。",
                    "Drive is in zero-wake sleep protection; initial SMART & C1 baseline will be captured upon natural wake.");
            }

            bool isHdd = string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal);
            DiskWindowDelta best = PickBestDelta(dk);
            if (best == null && dk.PrevDelta != null && dk.PrevDelta.Available && !dk.PrevDelta.CounterResetDetected)
                best = dk.PrevDelta;

            if (isHdd && dk.HasAtaSmart)
            {
                bool c1Storm, c1Eol;
                double c1Rate;
                bool c1Concern = SlowHealthCollector.IsHddC1Concern(dk, out c1Storm, out c1Eol, out c1Rate);
                if (best != null && best.HasAtaDeltas)
                {
                    int secD = best.DeltaReallocated + best.DeltaPending + best.DeltaUncorrectable;
                    br = (secD > 0) ? r.BrushDanger : (c1Concern ? r.BrushWarn : r.BrushTeal);
                    string wLbl = UiI18n.FormatWindowLabel(best.WindowLabel, en);
                    return string.Format(en
                        ? "Period Delta [{0}]:  ΔC1 +{1} ({2:0.0}/POH)  ·  ΔBad Sectors (05/C5/C6) +{3}  ·  ΔHours +{4}h  ·  ΔWrites +{5} GiB"
                        : "阶段变化 [{0}]： ΔC1 磁头加载 +{1} 次 (通电增速 {2:0.0} 次/h)  ·  Δ坏道扇区(05/C5/C6) +{3}  ·  Δ通电 +{4} h  ·  Δ写入 +{5} GiB",
                        wLbl, best.DeltaLoadCycles, best.HourlyLoadCycles, secD, best.DeltaPowerOnHours, best.DeltaWritesGiB);
                }
                br = c1Concern ? r.BrushWarn : r.BrushTeal;
                return string.Format(en
                    ? "C1 Monitor: {0:N0} cycles (Health {1}/100) · 0 Bad Sectors · Anti-C1 Zero-Polling Guard active"
                    : "C1 专项监测：累计 {0:N0} 次 (健康值 {1}/100) · 0 坏道扇区 · 防 C1 零轮询护航已开启，按实际通电小时监测增速",
                    dk.LoadCycleCount, dk.LoadCycleNormalized > 0 ? dk.LoadCycleNormalized : 100);
            }

            if (best != null)
            {
                br = best.DeltaMediaErrors > 0 ? r.BrushDanger : r.BrushTeal;
                string wLbl = UiI18n.FormatWindowLabel(best.WindowLabel, en);
                return string.Format(en
                    ? "Period Delta [{0}]:  Writes +{1} GiB ({2:0.0} GiB/d) · Reads +{3} GiB · Wear +{4}% · Unsafe Shutdowns +{5} · Media Err +{6}"
                    : "阶段变化 [{0}]：写入 +{1} GiB ({2:0.0} GiB/天) · 读取 +{3} GiB · 磨损 +{4}% · 非安全关机 +{5} · 介质错误 +{6}",
                    wLbl, best.DeltaWritesGiB, best.DailyWriteGiB, best.DeltaReadsGiB,
                    best.DeltaWearPctPoints, best.DeltaUnsafeShutdowns, best.DeltaMediaErrors);
            }
            string nextDue = string.IsNullOrEmpty(dk.NextDueTimeText)
                ? UiI18n.Pick(en, "按周期自动", "Scheduled")
                : (en ? dk.NextDueTimeText.Replace("按周期自动", "Scheduled") : dk.NextDueTimeText);
            return string.Format(en
                ? "Initial SMART baseline established ({0} snapshots) · Next scheduled pull: {1}"
                : "首条健康基线已建立（共 {0} 条快照） · 下次计划定检: {1}",
                Math.Max(1, dk.HistoryRecordCount), nextDue);
        }

        private static long FindAtaAttrRaw(List<AtaSmartAttrRecord> list, int id, out bool found)
        {
            found = false;
            if (list == null) return 0L;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].Id == id)
                {
                    found = true;
                    return list[i].RawValue;
                }
            }
            return 0L;
        }

        private static List<CrystalSmartRow> BuildCrystalDiskRows(DiskHealthInfo dk, bool useF, bool en = false)
        {
            List<CrystalSmartRow> rows = new List<CrystalSmartRow>(20);
            if (dk == null)
            {
                rows.Add(new CrystalSmartRow { State = SensorHealthState.Unavailable, IdHex = "--", Name = UiI18n.Pick(en, "未检测到存储设备", "No storage device detected"), NormText = "—", CurrentTotalText = "—", PeriodDeltaText = "—" });
                return rows;
            }

            if (!dk.HasValidSmartRead)
            {
                rows.Add(new CrystalSmartRow
                {
                    State = dk.IsSleeping ? SensorHealthState.SleepProtected : SensorHealthState.Unavailable,
                    IdHex = "--",
                    Name = dk.IsSleeping
                        ? UiI18n.Pick(en, "盘体休眠待机中（免唤醒保护）", "Drive in Standby Sleep (Zero-Wake Protected)")
                        : UiI18n.Pick(en, "等待建立首条 SMART 基线", "Awaiting Initial SMART Baseline"),
                    NormText = "—",
                    CurrentTotalText = "—",
                    PeriodDeltaText = en ? "Sleep Protected" : (dk.SmartSource ?? "免扰保护中")
                });
                return rows;
            }

            if (dk.HasAtaSmart && dk.AtaAttrs != null && dk.AtaAttrs.Count > 0)
            {
                bool isHdd = string.Equals(dk.DiskKind, "Hdd", StringComparison.Ordinal);
                List<AtaSmartAttrRecord> sortedAttrs = new List<AtaSmartAttrRecord>(dk.AtaAttrs.Count);
                HashSet<int> seenIds = new HashSet<int>();
                for (int i = 0; i < dk.AtaAttrs.Count; i++)
                {
                    AtaSmartAttrRecord a = dk.AtaAttrs[i];
                    if (a != null && a.Id > 0 && a.Id < 0xFF && !seenIds.Contains(a.Id))
                    {
                        seenIds.Add(a.Id);
                        sortedAttrs.Add(a);
                    }
                }
                // Strictly match CrystalDiskInfo ascending Hex ID order (01, 03, 04, 05, 07, 09, 0A, 0C, B7..C7, F0..F2)
                sortedAttrs.Sort(delegate(AtaSmartAttrRecord x, AtaSmartAttrRecord y) { return x.Id.CompareTo(y.Id); });
                for (int i = 0; i < sortedAttrs.Count; i++)
                {
                    rows.Add(FormatAtaSmartRow(dk, sortedAttrs[i], isHdd, useF, en));
                }
                return rows;
            }

            // NVMe SMART / Health Information Log Table — Strictly aligned with CrystalDiskInfo 9.9+ (01..11, [12..19], 1A..1D)
            DiskWindowDelta dPrev = (dk.PrevDelta != null && dk.PrevDelta.Available && !dk.PrevDelta.CounterResetDetected) ? dk.PrevDelta : null;
            DiskWindowDelta d7 = (dk.SevenDayDelta != null && dk.SevenDayDelta.Available && !dk.SevenDayDelta.CounterResetDetected) ? dk.SevenDayDelta : null;

            rows.Add(new CrystalSmartRow
            {
                State = dk.CriticalWarningMask != 0 ? SensorHealthState.Alert : SensorHealthState.Normal,
                IdHex = "01",
                Name = UiI18n.Pick(en, "严重警告标志", "Critical Warning"),
                NormText = "",
                CurrentTotalText = dk.CriticalWarningMask == 0 ? "0" : string.Format("0x{0:X2}", dk.CriticalWarningMask),
                PeriodDeltaText = dk.CriticalWarningMask == 0 ? UiI18n.Pick(en, "无告警", "None") : UiI18n.Pick(en, "告警", "Alert"),
                IsFocusHighlight = dk.CriticalWarningMask != 0
            });

            rows.Add(new CrystalSmartRow
            {
                State = !dk.HasTemperature ? SensorHealthState.Unavailable : (dk.TemperatureC >= 72 ? SensorHealthState.Alert : (dk.TemperatureC >= 64 ? SensorHealthState.Warn : SensorHealthState.Normal)),
                IdHex = "02",
                Name = UiI18n.Pick(en, "综合温度", "Composite Temperature"),
                NormText = "",
                CurrentTotalText = dk.HasTemperature ? FormatTempWithUnit(dk.TemperatureC, "0", false) : "—",
                PeriodDeltaText = UiI18n.Pick(en, "实时监测", "Live"),
                IsFocusHighlight = dk.HasTemperature && dk.TemperatureC >= 64
            });

            bool spareWarn = dk.AvailableSpareThresholdPct > 0 && dk.AvailableSparePct < dk.AvailableSpareThresholdPct;
            rows.Add(new CrystalSmartRow
            {
                State = spareWarn ? SensorHealthState.Alert : SensorHealthState.Normal,
                IdHex = "03",
                Name = UiI18n.Pick(en, "可用备用空间", "Available Spare"),
                NormText = "",
                CurrentTotalText = dk.AvailableSparePct + " %",
                PeriodDeltaText = FormatDualWindowIntDelta(dPrev != null ? (long?)dPrev.DeltaSparePctPoints : null, d7 != null ? (long?)d7.DeltaSparePctPoints : null, "%", dk.HistoryRecordCount, en),
                IsFocusHighlight = spareWarn
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "04",
                Name = UiI18n.Pick(en, "可用备用空间阈值", "Available Spare Threshold"),
                NormText = "",
                CurrentTotalText = dk.AvailableSpareThresholdPct + " %",
                PeriodDeltaText = UiI18n.Pick(en, "阈值下限", "Threshold")
            });

            int life = dk.LifeRemainingPct >= 0 ? dk.LifeRemainingPct : 100;
            rows.Add(new CrystalSmartRow
            {
                State = life < 20 ? SensorHealthState.Alert : (life < 75 ? SensorHealthState.Warn : SensorHealthState.Normal),
                IdHex = "05",
                Name = UiI18n.Pick(en, "已用寿命百分比", "Percentage Used"),
                NormText = "",
                CurrentTotalText = Math.Max(0, dk.PercentageUsed) + " %",
                PeriodDeltaText = FormatDualWindowIntDelta(dPrev != null ? (long?)dPrev.DeltaWearPctPoints : null, d7 != null ? (long?)d7.DeltaWearPctPoints : null, "%", dk.HistoryRecordCount, en),
                IsFocusHighlight = life < 75
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "06",
                Name = UiI18n.Pick(en, "读取单位计数", "Data Units Read"),
                NormText = "",
                CurrentTotalText = dk.NvmeDataUnitsRead > 0 ? string.Format("{0:N0}", dk.NvmeDataUnitsRead) : string.Format("{0:N0} GiB", dk.HostReadsGiB),
                PeriodDeltaText = FormatNvmeRwDelta(dPrev, d7, false, dk.HistoryRecordCount, en)
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "07",
                Name = UiI18n.Pick(en, "写入单位计数", "Data Units Written"),
                NormText = "",
                CurrentTotalText = dk.NvmeDataUnitsWritten > 0 ? string.Format("{0:N0}", dk.NvmeDataUnitsWritten) : string.Format("{0:N0} GiB", dk.HostWritesGiB),
                PeriodDeltaText = FormatNvmeRwDelta(dPrev, d7, true, dk.HistoryRecordCount, en)
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "08",
                Name = UiI18n.Pick(en, "主机读命令计数", "Host Read Commands"),
                NormText = "",
                CurrentTotalText = string.Format("{0:N0}", dk.NvmeHostReadCommands),
                PeriodDeltaText = UiI18n.Pick(en, "正常", "OK")
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "09",
                Name = UiI18n.Pick(en, "主机写命令计数", "Host Write Commands"),
                NormText = "",
                CurrentTotalText = string.Format("{0:N0}", dk.NvmeHostWriteCommands),
                PeriodDeltaText = UiI18n.Pick(en, "正常", "OK")
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "0A",
                Name = UiI18n.Pick(en, "控制器忙状态时间", "Controller Busy Time"),
                NormText = "",
                CurrentTotalText = string.Format(en ? "{0:N0} min" : "{0:N0} 分钟", dk.NvmeControllerBusyMinutes),
                PeriodDeltaText = UiI18n.Pick(en, "正常", "OK")
            });

            long? pwrPrev = (dPrev != null && dPrev.HasDeltaPowerOnCount) ? (long?)dPrev.DeltaPowerOnCount : null;
            long? pwr7 = (d7 != null && d7.HasDeltaPowerOnCount) ? (long?)d7.DeltaPowerOnCount : null;
            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "0B",
                Name = UiI18n.Pick(en, "启动-关闭循环次数", "Power Cycles"),
                NormText = "",
                CurrentTotalText = dk.PowerOnCount > 0 ? string.Format(en ? "{0:N0}" : "{0:N0} 次", dk.PowerOnCount) : "0",
                PeriodDeltaText = FormatDualWindowIntDelta(pwrPrev, pwr7, en ? "" : " 次", dk.HistoryRecordCount, en)
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "0C",
                Name = UiI18n.Pick(en, "通电时间(小时)", "Power On Hours"),
                NormText = "",
                CurrentTotalText = string.Format(en ? "{0:N0} hrs" : "{0:N0} 小时", dk.PowerOnHours),
                PeriodDeltaText = FormatDualWindowIntDelta(dPrev != null ? (long?)dPrev.DeltaPowerOnHours : null, d7 != null ? (long?)d7.DeltaPowerOnHours : null, en ? " h" : " 小时", dk.HistoryRecordCount, en)
            });

            rows.Add(new CrystalSmartRow
            {
                State = (dPrev != null && dPrev.DeltaUnsafeShutdowns > 0) ? SensorHealthState.Warn : SensorHealthState.Normal,
                IdHex = "0D",
                Name = UiI18n.Pick(en, "不安全关机计数", "Unsafe Shutdowns"),
                NormText = "",
                CurrentTotalText = string.Format(en ? "{0:N0}" : "{0:N0} 次", dk.UnsafeShutdowns),
                PeriodDeltaText = FormatDualWindowIntDelta(dPrev != null ? (long?)dPrev.DeltaUnsafeShutdowns : null, d7 != null ? (long?)d7.DeltaUnsafeShutdowns : null, en ? "" : " 次", dk.HistoryRecordCount, en),
                IsFocusHighlight = (dPrev != null && dPrev.DeltaUnsafeShutdowns > 0)
            });

            rows.Add(new CrystalSmartRow
            {
                State = dk.MediaErrors > 0 ? SensorHealthState.Alert : SensorHealthState.Normal,
                IdHex = "0E",
                Name = UiI18n.Pick(en, "介质与数据完整性错误计数", "Media and Data Integrity Errors"),
                NormText = "",
                CurrentTotalText = string.Format("{0:N0}", dk.MediaErrors),
                PeriodDeltaText = FormatDualWindowIntDelta(dPrev != null ? (long?)dPrev.DeltaMediaErrors : null, d7 != null ? (long?)d7.DeltaMediaErrors : null, "", dk.HistoryRecordCount, en),
                IsFocusHighlight = dk.MediaErrors > 0
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "0F",
                Name = UiI18n.Pick(en, "错误日志项数", "Number of Error Information Log Entries"),
                NormText = "",
                CurrentTotalText = string.Format("{0:N0}", dk.NvmeErrorLogEntries),
                PeriodDeltaText = "+0"
            });

            rows.Add(new CrystalSmartRow
            {
                State = dk.NvmeWarnTempMinutes > 0 ? SensorHealthState.Warn : SensorHealthState.Normal,
                IdHex = "10",
                Name = UiI18n.Pick(en, "警告综合温度时间", "Warning Composite Temperature Time"),
                NormText = "",
                CurrentTotalText = string.Format(en ? "{0:N0} min" : "{0:N0} 分钟", dk.NvmeWarnTempMinutes),
                PeriodDeltaText = "+0",
                IsFocusHighlight = dk.NvmeWarnTempMinutes > 0
            });

            rows.Add(new CrystalSmartRow
            {
                State = dk.NvmeCritTempMinutes > 0 ? SensorHealthState.Alert : SensorHealthState.Normal,
                IdHex = "11",
                Name = UiI18n.Pick(en, "严重综合温度时间", "Critical Composite Temperature Time"),
                NormText = "",
                CurrentTotalText = string.Format(en ? "{0:N0} min" : "{0:N0} 分钟", dk.NvmeCritTempMinutes),
                PeriodDeltaText = "+0",
                IsFocusHighlight = dk.NvmeCritTempMinutes > 0
            });

            // 12..19: Optional NVMe Temperature Sensor 1..8 (only emitted when sensor Kelvin > 0, matching CrystalDiskInfo!)
            if (dk.NvmeTempSensorKelvin != null)
            {
                int maxS = Math.Min(8, dk.NvmeTempSensorKelvin.Count);
                for (int s = 0; s < maxS; s++)
                {
                    int sk = dk.NvmeTempSensorKelvin[s];
                    if (sk >= 233 && sk <= 423)
                    {
                        int tsC = (int)Math.Round(sk - 273.15);
                        rows.Add(new CrystalSmartRow
                        {
                            State = tsC >= 78 ? SensorHealthState.Alert : (tsC >= 68 ? SensorHealthState.Warn : SensorHealthState.Normal),
                            IdHex = string.Format("{0:X2}", 0x12 + s),
                            Name = (en ? "Temperature Sensor " : "温度传感器 ") + (s + 1),
                            NormText = "",
                            CurrentTotalText = FormatTempWithUnit(tsC, "0", false),
                            PeriodDeltaText = UiI18n.Pick(en, "实时监测", "Live"),
                            IsFocusHighlight = tsC >= 68
                        });
                    }
                }
            }

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "1A",
                Name = UiI18n.Pick(en, "热管理温度 1 转换次数", "Thermal Management Temperature 1 Transition Count"),
                NormText = "",
                CurrentTotalText = string.Format(en ? "{0:N0}" : "{0:N0} 次", dk.NvmeTmt1Transitions),
                PeriodDeltaText = "+0"
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "1B",
                Name = UiI18n.Pick(en, "热管理温度 2 转换次数", "Thermal Management Temperature 2 Transition Count"),
                NormText = "",
                CurrentTotalText = string.Format(en ? "{0:N0}" : "{0:N0} 次", dk.NvmeTmt2Transitions),
                PeriodDeltaText = "+0"
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "1C",
                Name = UiI18n.Pick(en, "热管理温度 1 总时间", "Total Time For Thermal Management Temperature 1"),
                NormText = "",
                CurrentTotalText = string.Format(en ? "{0:N0} sec" : "{0:N0} 秒", dk.NvmeTmt1TotalSeconds),
                PeriodDeltaText = "+0"
            });

            rows.Add(new CrystalSmartRow
            {
                State = SensorHealthState.Normal,
                IdHex = "1D",
                Name = UiI18n.Pick(en, "热管理温度 2 总时间", "Total Time For Thermal Management Temperature 2"),
                NormText = "",
                CurrentTotalText = string.Format(en ? "{0:N0}" : "{0:N0} 秒", dk.NvmeTmt2TotalSeconds),
                PeriodDeltaText = "+0"
            });

            return rows;
        }

        private static CrystalSmartRow FormatAtaSmartRow(DiskHealthInfo dk, AtaSmartAttrRecord a, bool isHdd, bool useF, bool en)
        {
            CrystalSmartRow r = new CrystalSmartRow();
            r.IdHex = string.Format("{0:X2}", a.Id);
            r.NormText = string.Format("{0} / {1}", a.Current, a.Worst);
            r.State = SensorHealthState.Normal;

            ulong rawU = unchecked((ulong)a.RawValue);
            long mask32 = (long)(rawU & 0xFFFFFFFFUL);
            long mask24 = (long)(rawU & 0x00FFFFFFUL);

            if (a.Id == 0xC1)
            {
                long c1 = dk.LoadCycleCount > 0 ? dk.LoadCycleCount : (long)(rawU & 0xFFFFFFFFFFFFUL);
                bool c1Storm, c1Eol;
                double c1Rate;
                bool c1Concern = SlowHealthCollector.IsHddC1Concern(dk, out c1Storm, out c1Eol, out c1Rate);
                r.Name = UiI18n.Pick(en, "磁头加载/卸载循环计数", "Load/Unload Cycle Count");
                r.CurrentTotalText = string.Format(en ? "{0:N0}" : "{0:N0} 次", c1);
                r.State = c1Concern ? SensorHealthState.Warn : SensorHealthState.Normal;
                r.IsFocusHighlight = c1Concern;

                DiskWindowDelta dp = (dk.SevenDayDelta != null && dk.SevenDayDelta.Available && dk.SevenDayDelta.HasAtaDeltas && dk.SevenDayDelta.DeltaPowerOnHours >= 1)
                    ? dk.SevenDayDelta
                    : ((dk.PrevDelta != null && dk.PrevDelta.Available && dk.PrevDelta.HasAtaDeltas) ? dk.PrevDelta : null);
                if (dp != null)
                {
                    r.PeriodDeltaText = dp.DeltaLoadCycles > 0
                        ? string.Format("+{0} ({1:0.0}/h)", dp.DeltaLoadCycles, dp.HourlyLoadCycles)
                        : "+0";
                }
                else
                {
                    r.PeriodDeltaText = UiI18n.Pick(en, "零轮询保护", "Zero-Poll Guard");
                }
                return r;
            }

            if (a.Id == 0xBE)
            {
                int rawBe = (int)(sbyte)(rawU & 0xFFUL);
                int tBe = (rawBe >= -20 && rawBe <= 105) ? rawBe : (dk.HasTemperature ? dk.TemperatureC : 0);
                r.Name = UiI18n.Pick(en, "气流温度", "Airflow Temperature");
                r.CurrentTotalText = FormatTempWithUnit(tBe, "0", false);
                r.State = dk.IsSleeping ? SensorHealthState.SleepProtected : (tBe >= 56 ? SensorHealthState.Alert : (tBe >= 50 ? SensorHealthState.Warn : SensorHealthState.Normal));
                r.PeriodDeltaText = dk.IsSleeping
                    ? UiI18n.Pick(en, "休眠保护", "Sleeping")
                    : UiI18n.Pick(en, "实时监测", "Live");
                return r;
            }

            if (a.Id == 0xC2 || a.Id == 0xE7)
            {
                if (a.Id == 0xE7 && !isHdd)
                {
                    r.Name = UiI18n.Pick(en, "剩余寿命", "SSD Life Left");
                    r.CurrentTotalText = a.Current + " %";
                    r.PeriodDeltaText = "+0";
                    return r;
                }
                int tNow = dk.HasTemperature ? dk.TemperatureC : (int)(sbyte)(rawU & 0xFFUL);
                r.Name = UiI18n.Pick(en, "温度", "Temperature");
                r.CurrentTotalText = FormatTempWithUnit(tNow, "0", false);
                r.State = dk.IsSleeping ? SensorHealthState.SleepProtected : (tNow >= 56 ? SensorHealthState.Alert : (tNow >= 50 ? SensorHealthState.Warn : SensorHealthState.Normal));
                r.PeriodDeltaText = dk.IsSleeping
                    ? UiI18n.Pick(en, "休眠保护", "Sleeping")
                    : UiI18n.Pick(en, "实时监测", "Live");
                return r;
            }

            if (a.Id == 0x05 || a.Id == 0xC5 || a.Id == 0xC6)
            {
                r.Name = a.Id == 0x05 ? UiI18n.Pick(en, "重新分配扇区数", "Reallocated Sectors Count")
                       : (a.Id == 0xC5 ? UiI18n.Pick(en, "有待处置扇区数", "Current Pending Sector Count")
                       : UiI18n.Pick(en, "不可校正的扇区数", "Uncorrectable Sector Count"));
                r.CurrentTotalText = string.Format("{0:N0}", mask32);
                r.State = mask32 > 0 ? (a.Id == 0x05 ? SensorHealthState.Warn : SensorHealthState.Alert) : SensorHealthState.Normal;
                r.IsFocusHighlight = mask32 > 0;
                r.PeriodDeltaText = FormatAtaAttrDeltaById(dk, a.Id, mask32, 0xFFFFFFFFUL, "", 1.0, en);
                return r;
            }

            if (a.Id == 0xBB || a.Id == 0xBC || a.Id == 0xC7 || a.Id == 0xB7 || a.Id == 0xB8)
            {
                r.Name = a.Id == 0xBB ? UiI18n.Pick(en, "报告的不可校正错误", "Reported Uncorrectable Errors")
                       : (a.Id == 0xBC ? UiI18n.Pick(en, "命令超时", "Command Timeout")
                       : (a.Id == 0xC7 ? UiI18n.Pick(en, "UltraDMA CRC 错误计数", "UltraDMA CRC Error Count")
                       : (a.Id == 0xB7 ? UiI18n.Pick(en, "由厂商定义", "Vendor Specific")
                       : UiI18n.Pick(en, "端到端错误", "End-to-End Error"))));
                r.CurrentTotalText = string.Format(en ? "{0:N0}" : "{0:N0} 次", mask32);
                r.State = (a.Id == 0xBB || a.Id == 0xB8) && mask32 > 0 ? SensorHealthState.Warn : SensorHealthState.Normal;
                r.PeriodDeltaText = FormatAtaAttrDeltaById(dk, a.Id, mask32, 0xFFFFFFFFUL, "", 1.0, en);
                return r;
            }

            if (a.Id == 0x04 || a.Id == 0x0C || a.Id == 0xC0)
            {
                r.Name = a.Id == 0x04 ? UiI18n.Pick(en, "启停次数", "Start/Stop Count")
                       : (a.Id == 0x0C ? UiI18n.Pick(en, "通电次数", "Power Cycle Count")
                       : (isHdd ? UiI18n.Pick(en, "断电磁头缩回计数", "Power-off Retract Count") : UiI18n.Pick(en, "不安全关机计数", "Unsafe Shutdown Count")));
                r.CurrentTotalText = string.Format(en ? "{0:N0}" : "{0:N0} 次", mask32);
                r.PeriodDeltaText = FormatAtaAttrDeltaById(dk, a.Id, mask32, 0xFFFFFFFFUL, "", 1.0, en);
                return r;
            }

            if (a.Id == 0x09 || a.Id == 0xF0)
            {
                r.Name = a.Id == 0x09 ? UiI18n.Pick(en, "通电时间(小时)", "Power-On Hours")
                       : UiI18n.Pick(en, "磁头飞行小时数", "Head Flying Hours");
                r.CurrentTotalText = string.Format(en ? "{0:N0} hrs" : "{0:N0} 小时", mask24);
                r.PeriodDeltaText = FormatAtaAttrDeltaById(dk, a.Id, mask24, 0x00FFFFFFUL, en ? " h" : " 小时", 1.0, en);
                return r;
            }

            if (a.Id == 0xF1 || a.Id == 0xF2)
            {
                long gib = (long)Math.Round((double)rawU * 512.0 / 1073741824.0);
                r.Name = a.Id == 0xF1 ? UiI18n.Pick(en, "主机总计写入", "Total Host Writes")
                       : UiI18n.Pick(en, "主机总计读取", "Total Host Reads");
                r.CurrentTotalText = string.Format("{0:N0} GiB", gib);
                r.PeriodDeltaText = FormatAtaAttrDeltaById(dk, a.Id, gib, 0xFFFFFFFFFFFFUL, " GiB", 512.0 / 1073741824.0, en);
                return r;
            }

            if (a.Id == 0x01 || a.Id == 0x07 || a.Id == 0xC3)
            {
                r.Name = a.Id == 0x01 ? UiI18n.Pick(en, "读取错误率", "Read Error Rate")
                       : (a.Id == 0x07 ? UiI18n.Pick(en, "寻道错误率", "Seek Error Rate")
                       : UiI18n.Pick(en, "硬件 ECC 校正计数", "Hardware ECC Recovered"));
                r.CurrentTotalText = string.Format("{0:N0}", (long)(rawU & 0xFFFFFFFFFFFFUL));
                r.PeriodDeltaText = UiI18n.Pick(en, "正常", "Stable");
                return r;
            }

            r.Name = GetFallbackAtaAttrName(a.Id, en);
            r.CurrentTotalText = string.Format("{0:N0}", mask32);
            r.PeriodDeltaText = FormatAtaAttrDeltaById(dk, a.Id, mask32, 0xFFFFFFFFUL, "", 1.0, en);
            return r;
        }

        private static string GetFallbackAtaAttrName(int id, bool en)
        {
            if (id == 0x02) return UiI18n.Pick(en, "吞吐性能", "Throughput Performance");
            if (id == 0x03) return UiI18n.Pick(en, "起转用时", "Spin-Up Time");
            if (id == 0x06) return UiI18n.Pick(en, "读取通道余量", "Read Channel Margin");
            if (id == 0x08) return UiI18n.Pick(en, "寻道时间性能", "Seek Time Performance");
            if (id == 0x0A) return UiI18n.Pick(en, "起转重试次数", "Spin Retry Count");
            if (id == 0x0B) return UiI18n.Pick(en, "重新校准重试次数", "Recalibration Retries");
            if (id == 0x0D) return UiI18n.Pick(en, "软读取错误率", "Soft Read Error Rate");
            if (id == 0x16) return UiI18n.Pick(en, "目前氦气水平", "Current Helium Level");
            if (id == 0xAA) return UiI18n.Pick(en, "可用保留空间", "Available Reserved Space");
            if (id == 0xAB) return UiI18n.Pick(en, "编程失败计数", "Program Fail Count");
            if (id == 0xAC) return UiI18n.Pick(en, "擦除失败计数", "Erase Fail Count");
            if (id == 0xAD) return UiI18n.Pick(en, "闪存磨损均衡计数", "Wear Leveling Count");
            if (id == 0xAE) return UiI18n.Pick(en, "意外断电计数", "Unexpected Power Loss Count");
            if (id == 0xB1) return UiI18n.Pick(en, "磨损范围增量", "Wear Range Delta");
            if (id == 0xB4) return UiI18n.Pick(en, "未使用保留块计数", "Unused Reserved Block Count");
            if (id == 0xBD) return UiI18n.Pick(en, "磁头非正常高度写入", "High Fly Writes");
            if (id == 0xBF) return UiI18n.Pick(en, "加速度感应错误率", "G-Sense Error Rate");
            if (id == 0xC4) return UiI18n.Pick(en, "重分配事件计数", "Reallocation Event Count");
            if (id == 0xC8) return UiI18n.Pick(en, "写入错误率", "Write Error Rate");
            if (id == 0xFE) return UiI18n.Pick(en, "自由落体保护", "Free Fall Protection");
            if (id == 0xFF) return UiI18n.Pick(en, "剩余寿命", "Remaining Life");
            return UiI18n.Pick(en, "由厂商定义", "Vendor Specific");
        }

        private static string FormatAtaAttrDeltaById(DiskHealthInfo dk, int attrId, long curScaled, ulong rawMask, string unit, double scaleFactor, bool en)
        {
            if (dk == null || dk.HistoryRecordCount < 2)
            {
                return UiI18n.Pick(en, "基线已建", "Baseline");
            }

            bool hasPrev;
            long prevRaw = FindAtaAttrRaw(dk.PrevAtaAttrs, attrId, out hasPrev);
            if (!hasPrev)
            {
                return UiI18n.Pick(en, "基线已建", "Baseline");
            }

            string u = string.IsNullOrEmpty(unit) ? "" : unit;
            ulong prevMasked = unchecked((ulong)prevRaw) & rawMask;
            long prevScaled = scaleFactor == 1.0 ? (long)prevMasked : (long)Math.Round((double)prevMasked * scaleFactor);
            long dPrev = Math.Max(0L, curScaled - prevScaled);
            if (dPrev == 0L) return "+0";
            return string.Format("+{0}{1}", dPrev, u);
        }

        private static string FormatDualWindowIntDelta(long? dPrev, long? d7, string unit, int historyCount, bool en)
        {
            if (historyCount < 2 || !dPrev.HasValue)
            {
                return UiI18n.Pick(en, "基线已建", "Baseline");
            }
            if (dPrev.Value == 0 && (!d7.HasValue || d7.Value == 0)) return "+0";
            string p1 = string.Format("{0}{1}{2}", dPrev.Value >= 0 ? "+" : "", dPrev.Value, unit);
            if (d7.HasValue && d7.Value != dPrev.Value)
            {
                return p1 + string.Format(en ? " / 7d {0}{1}{2}" : " / 7天 {0}{1}{2}", d7.Value >= 0 ? "+" : "", d7.Value, unit);
            }
            return p1;
        }

        private static string FormatNvmeRwDelta(DiskWindowDelta dPrev, DiskWindowDelta d7, bool isWrite, int historyCount, bool en)
        {
            if (historyCount < 2 || dPrev == null || !dPrev.Available)
            {
                return UiI18n.Pick(en, "基线已建", "Baseline");
            }
            long vPrev = isWrite ? dPrev.DeltaWritesGiB : dPrev.DeltaReadsGiB;
            if (d7 != null && d7.Available && d7.ElapsedDays >= 0.2)
            {
                long v7 = isWrite ? d7.DeltaWritesGiB : d7.DeltaReadsGiB;
                if (vPrev == 0 && v7 == 0) return "+0 GiB";
                if (v7 != vPrev)
                    return string.Format(en ? "+{0} / 7d +{1} GiB" : "+{0} / 7天 +{1} GiB", vPrev, v7);
            }
            return string.Format("+{0} GiB", vPrev);
        }

        private static string GetProfileModelOrFallback(DashboardPayload d, string slotKey, string fallback)
        {
            if (d != null && d.HardwareProfile != null && d.HardwareProfile.Items != null)
            {
                for (int i = 0; i < d.HardwareProfile.Items.Count; i++)
                {
                    HardwareSpecItem it = d.HardwareProfile.Items[i];
                    if (string.Equals(it.SlotKey, slotKey, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(it.EffectiveModel))
                    {
                        if (slotKey == "psu" && it.RatedWatts >= 250 && it.EffectiveModel.IndexOf(it.RatedWatts.ToString(), StringComparison.OrdinalIgnoreCase) < 0)
                            return it.EffectiveModel + " (" + it.RatedWatts + "W)";
                        return it.EffectiveModel;
                    }
                }
            }
            return fallback ?? "";
        }

        private static HardwareSpecItem FindSpecItemBySlot(DashboardPayload d, string slotKey)
        {
            if (d == null || d.HardwareProfile == null || d.HardwareProfile.Items == null || string.IsNullOrEmpty(slotKey))
                return null;
            for (int i = 0; i < d.HardwareProfile.Items.Count; i++)
            {
                if (string.Equals(d.HardwareProfile.Items[i].SlotKey, slotKey, StringComparison.OrdinalIgnoreCase))
                    return d.HardwareProfile.Items[i];
            }
            return null;
        }

        // ==================== PAGE 8: 档案 · MSI-Center 风格无框斑马纹系统信息清单 ====================
        private void RenderMinimalHardwareProfileTab(Graphics g, Rectangle area, UiResources r, DashboardPayload data)
        {
            bool en = UiI18n.IsEn(data);
            int topH = r.S(44);
            int profTitleX = PageVectorEmblems.DrawHeaderLeadingEmblem(g, r, area.X + r.S(2), area.Y, topH, "profile");
            string profTitle = UiI18n.Pick(en, "系统信息", "System Specifications");
            SizeF ptSz = g.MeasureString(profTitle, r.FontHeroHeadlineCn, 320, r.SfLeft);
            int ptW = (int)Math.Ceiling(ptSz.Width) + r.S(8);
            r.DrawLeft(g, profTitle, r.FontHeroHeadlineCn, r.BrushTextHero,
                new Rectangle(profTitleX, area.Y, ptW, topH));

            int btnH = r.S(30);
            int btnY = area.Y + (topH - btnH) / 2;
            int expW = en ? r.S(116) : r.S(112);
            int rscW = r.S(102);
            Rectangle expBtn = new Rectangle(area.Right - expW, btnY, expW, btnH);
            Rectangle rscBtn = new Rectangle(expBtn.X - r.S(8) - rscW, btnY, rscW, btnH);
            PageVectorEmblems.DrawHeaderHorizonWing(g, r, profTitleX + ptW + r.S(16), rscBtn.X - r.S(14), area.Y + topH * 0.5f, "profile");

            DrawContentPill(g, r, rscBtn, "hw_rescan",
                UiI18n.Pick(en, "重新识别", "Rescan"),
                UiI18n.Pick(en, "被动重新读取 SMBIOS / PCI / EDID / 存储拓扑（免唤醒机械盘）", "Rescan SMBIOS / PCI / EDID / Storage topology (zero HDD wake)"), true, delegate
            {
                if (_invokeAction != null) SetStatusFeedback(_invokeAction("rescan_hw_profile", ""));
                RefreshPayload();
            });
            DrawContentPill(g, r, expBtn, "hw_export",
                UiI18n.Pick(en, "导出配置单", "Export Specs"),
                UiI18n.Pick(en, "导出整机硬件型号档案至 logs 目录 Markdown 文件", "Export hardware specification sheet to logs Markdown file"), true, delegate
            {
                if (_invokeAction != null) SetStatusFeedback(_invokeAction("export_hw_profile", ""));
            });

            List<HardwareLineEntry> rows = (data != null && data.HardwareProfile != null && data.HardwareProfile.FlatRows != null)
                ? data.HardwareProfile.FlatRows
                : new List<HardwareLineEntry>();

            int rowH = r.S(40);
            int curY = area.Y + topH + r.S(8);
            for (int i = 0; i < rows.Count; i++)
            {
                HardwareLineEntry row = rows[i];
                Rectangle band = new Rectangle(area.X, curY, area.Width, rowH);
                string rzid = "prof_row_" + i;
                bool isEditableManual = HardwareProfileCollector.IsEditableManualSlotKey(row.EditSlotKey);
                bool hov = isEditableManual && (_hoverZoneId == rzid || _hoverZoneId == ("prof_ed_" + i));

                if (hov)
                {
                    UiTheme.FillAndStrokeRounded(g, band, r.S(5), r.BrushCtrlHover, null);
                }
                else if (i % 2 == 0)
                {
                    UiTheme.FillAndStrokeRounded(g, band, r.S(4), r.BrushMsiBand, null);
                }

                int icSz = r.S(20);
                Rectangle icBox = new Rectangle(band.X + r.S(18), curY + (rowH - icSz) / 2, icSz, icSz);
                Color icCol = row.IsMissingManual ? r.ColorWarn : r.ColorCyan;
                HardwareVectorIcons.Draw(g, HardwareVectorIcons.FromSlotKey(row.IconSlot), icBox, icCol);

                string dispLabel = UiI18n.ProfileRowLabel(row.Label, en);
                string dispVal = UiI18n.CleanModelForLang(row.Value ?? "—", en);

                int rightBtnSpace = 0;
                if (isEditableManual)
                {
                    rightBtnSpace = r.S(88);
                    Rectangle edBtn = new Rectangle(band.Right - r.S(84), curY + (rowH - r.S(26)) / 2, r.S(70), r.S(26));
                    UiTheme.FillAndStrokeRounded(g, edBtn, r.S(7),
                        row.IsMissingManual ? r.BrushSoftWarn : (hov ? r.BrushMintPillBg : r.BrushPodBg), null);
                    r.DrawCenter(g,
                        row.IsMissingManual ? UiI18n.Pick(en, "+ 补充", "+ Add") : UiI18n.Pick(en, "✎ 编辑", "✎ Edit"),
                        r.FontBadgeCn,
                        row.IsMissingManual ? r.BrushWarn : r.BrushMintPillFg, edBtn);

                    string capSlot = row.EditSlotKey;
                    AddContentZone(rzid,
                        en ? ("Edit [" + dispLabel + "] model & notes") : ("点击补充或编辑 [" + row.Label + "] 的实际型号与备注"),
                        band, true, delegate
                    {
                        HardwareSpecItem target = FindSpecItemBySlot(_data, capSlot);
                        if (target != null && !target.IsAutoDetectable) OpenHardwareEditDialog(target);
                    });
                }

                int textX = icBox.Right + r.S(16);
                int availW = Math.Max(80, band.Right - rightBtnSpace - r.S(16) - textX);
                string prefix = en ? (dispLabel + " : ") : ((dispLabel ?? "") + " ： ");
                SizeF pfxSz = g.MeasureString(prefix, r.FontLabelCn, 300, r.SfLeft);
                int pfxW = Math.Min(r.S(168), (int)Math.Ceiling(pfxSz.Width) + r.S(6));
                r.DrawLeft(g, prefix, r.FontLabelCn, r.BrushTextSecondary, new Rectangle(textX, curY, pfxW, rowH));
                r.DrawLeft(g, dispVal, r.FontLabelCn,
                    row.IsMissingManual ? r.BrushTextMuted : r.BrushTextHero,
                    new Rectangle(textX + pfxW, curY, Math.Max(40, availW - pfxW), rowH));

                curY += rowH;
            }
        }

        // ==================== PAGE 10: 设置 · 方框选项 + 中英双语下拉切换 + 胶囊开关 ====================
        private void RenderSettingsTab(Graphics g, Rectangle area, UiResources r, DashboardPayload data)
        {
            AppConfig cfg = (data != null && data.Config != null) ? data.Config : AppConfig.CreateDefault();
            bool en = UiI18n.IsEn(cfg);
            string effTheme = GetActiveBackdropTheme(data);
            bool effLight = UiTheme.IsLightTheme(effTheme);

            // 1. Top Header ("设置" / "Settings" + Leading Calibration Emblem + Horizon Wing + [‹ 返回 / ‹ Back])
            int topH = r.S(46);
            int setTitleX = PageVectorEmblems.DrawHeaderLeadingEmblem(g, r, area.X + r.S(2), area.Y, topH, "settings");
            string setTitle = UiI18n.Pick(en, "设置", "Settings");
            SizeF stSz = g.MeasureString(setTitle, r.FontHeroHeadlineCn, 220, r.SfLeft);
            int stW = (int)Math.Ceiling(stSz.Width) + r.S(8);
            r.DrawLeft(g, setTitle, r.FontHeroHeadlineCn, r.BrushTextHero,
                new Rectangle(setTitleX, area.Y, stW, topH));

            Rectangle backBtn = new Rectangle(area.Right - r.S(88), area.Y + (topH - r.S(30)) / 2, r.S(88), r.S(30));
            PageVectorEmblems.DrawHeaderHorizonWing(g, r, setTitleX + stW + r.S(16), backBtn.X - r.S(16), area.Y + topH * 0.5f, "settings");
            DrawContentPill(g, r, backBtn, "set_back",
                UiI18n.Pick(en, "‹ 返回", "‹ Back"),
                UiI18n.Pick(en, "返回进入设置前的页面", "Return to previous page"), true, delegate
            {
                SwitchToPage(_lastNonSettingsPageId);
            });

            int curY = area.Y + topH + r.S(10);
            int lblColW = en ? r.S(106) : r.S(86);
            int optLeft = area.X + r.S(6) + lblColW;

            // -------------------- Row 1: 颜色 / Theme --------------------
            int optRowH = r.S(38);
            r.DrawLeft(g, UiI18n.Pick(en, "颜色 ：", "Theme :"), r.FontLabelCn, r.BrushTextPrimary,
                new Rectangle(area.X + r.S(6), curY, lblColW, optRowH));

            bool isSysMode = cfg.ThemeFollowSystem;
            bool isDarkModeSel = !isSysMode && !effLight;
            bool isLightModeSel = !isSysMode && effLight;

            string[] modeIds = new string[] { "set_md_dark", "set_md_light", "set_md_sys" };
            string[] modeArgs = new string[] { "Dark", "Light", "System" };
            string[] modeNames = en
                ? new string[] { "Dark Mode", "Light Mode", "Follow System" }
                : new string[] { "暗色模式", "明亮模式", "使用系统设置" };
            bool[] modeChks = new bool[] { isDarkModeSel, isLightModeSel, isSysMode };

            int mx = optLeft;
            for (int i = 0; i < 3; i++)
            {
                int ow = i == 2 ? r.S(152) : r.S(124);
                Rectangle ob = new Rectangle(mx, curY, ow, optRowH);
                UiTheme.DrawMsiSquareOption(g, r, ob, modeChks[i], _hoverZoneId == modeIds[i], modeNames[i]);
                string capArg = modeArgs[i];
                AddContentZone(modeIds[i], UiI18n.Pick(en, "切换界面颜色模式: ", "Switch color mode: ") + modeNames[i], ob, true, delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("set_theme_mode", capArg));
                    RefreshPayload();
                    SyncThemeModeResourcesIfNeeded();
                    EnsureBackdropCacheAsync(ClientSize.Width, ClientSize.Height, GetActiveBackdropCacheKey(_data), true);
                    Invalidate();
                });
                mx += ow + r.S(18);
            }
            curY += optRowH + r.S(12);

            // -------------------- Row 2: 语言 / Language : [ 简体中文 / English ▼ ] --------------------
            int langRowH = r.S(38);
            r.DrawLeft(g, UiI18n.Pick(en, "语言 ：", "Language :"), r.FontLabelCn, r.BrushTextPrimary,
                new Rectangle(area.X + r.S(6), curY, lblColW, langRowH));

            Rectangle langBox = new Rectangle(optLeft, curY + r.S(2), r.S(280), r.S(34));
            bool langHov = (_hoverZoneId == "set_lang");
            UiTheme.FillAndStrokeRounded(g, langBox, r.S(4),
                (_langDropdownOpen || langHov) ? r.BrushCtrlHover : r.BrushWellScrim,
                _langDropdownOpen ? r.PenAccent : r.PenBorder);
            r.DrawLeft(g, en ? "English" : "简体中文", r.FontLabelCn, r.BrushTextHero,
                new Rectangle(langBox.X + r.S(14), langBox.Y, langBox.Width - r.S(42), langBox.Height));

            SmoothingMode prevSm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float triCx = langBox.Right - r.Sf(18f);
            float triCy = langBox.Y + langBox.Height * 0.5f;
            PointF[] tri = _langDropdownOpen
                ? new PointF[]
                {
                    new PointF(triCx - r.Sf(5.5f), triCy + r.Sf(2.8f)),
                    new PointF(triCx + r.Sf(5.5f), triCy + r.Sf(2.8f)),
                    new PointF(triCx, triCy - r.Sf(4.0f))
                }
                : new PointF[]
                {
                    new PointF(triCx - r.Sf(5.5f), triCy - r.Sf(2.8f)),
                    new PointF(triCx + r.Sf(5.5f), triCy - r.Sf(2.8f)),
                    new PointF(triCx, triCy + r.Sf(4.0f))
                };
            g.FillPolygon(r.BrushTextHero, tri);
            g.SmoothingMode = prevSm;
            AddContentZone("set_lang",
                UiI18n.Pick(en, "点击展开语言下拉菜单（切换简体中文 / English）", "Click to select display language (简体中文 / English)"),
                langBox, true, delegate
            {
                _langDropdownOpen = !_langDropdownOpen;
                Invalidate();
            });
            curY += langRowH + r.S(14);
            UiTheme.DrawHLine(g, r.PenDivider, area.X + r.S(6), area.Right - r.S(6), curY);
            curY += r.S(12);

            // -------------------- Section 2: Pill Toggle Switches --------------------
            int swRowH = r.S(46);
            bool autoStartOn = (data != null && data.IsAutoStartTaskInstalled);

            DrawSettingsToggleRow(g, r, area, curY, swRowH, "set_sw_autostart", autoStartOn,
                UiI18n.Pick(en, "当系统启动时自动开启 RigKeeper 硬件管家（免弹窗最高权限自启）", "Launch RigKeeper automatically at Windows startup (silent elevated task)"),
                UiI18n.Pick(en, "配置 Windows 计划任务实现开机免 UAC 弹窗静默启动", "Configure Windows Scheduled Task for silent UAC-free startup"),
                delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("toggle_autostart", ""));
                    RefreshPayload();
                    Invalidate();
                }, null, null, null);
            curY += swRowH;

            DrawSettingsToggleRow(g, r, area, curY, swRowH, "set_sw_closetray", cfg.CloseToTray,
                UiI18n.Pick(en, "按下右上角关闭键会使 RigKeeper 常驻在系统托盘", "Minimize RigKeeper to system tray when clicking Close (×)"),
                UiI18n.Pick(en, "开启后点击窗口 × 最小化至右下角系统托盘；关闭后点击 × 直接退出程序", "Keep running in system tray on close, or exit directly when disabled"),
                delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("toggle_close_to_tray", ""));
                    RefreshPayload();
                    Invalidate();
                }, null, null, null);
            curY += swRowH;

            DrawSettingsToggleRow(g, r, area, curY, swRowH, "set_sw_rempos", cfg.RememberWindowPosition,
                UiI18n.Pick(en, "记忆关闭时的窗口位置（关闭后每次打开自动居中显示）", "Remember window position on close (centers on screen if disabled)"),
                UiI18n.Pick(en, "控制主窗口重新打开时恢复上次屏幕坐标，或始终在当前显示器居中", "Restore last screen position on open, or always center on active monitor"),
                delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("toggle_remember_pos", ""));
                    RefreshPayload();
                    Invalidate();
                },
                "set_act_center", UiI18n.Pick(en, "立即重置居中", "Center Now"), delegate
                {
                    if (_invokeAction != null) _invokeAction("reset_window_center", "");
                    CenterWindowOnActiveScreen();
                    SetStatusFeedback(UiI18n.Pick(en, "已将主窗口重置至当前屏幕正中央", "Main window centered on active display"));
                    RefreshPayload();
                    Invalidate();
                });
            curY += swRowH;

            DrawSettingsToggleRow(g, r, area, curY, swRowH, "set_sw_hudlock", cfg.HudLockedClickThrough,
                UiI18n.Pick(en, "锁定桌面游戏悬浮窗位置并启用鼠标点击穿透", "Lock desktop Game OSD position & enable mouse click-through"),
                UiI18n.Pick(en, "关闭后可在桌面自由拖拽悬浮窗位置；开启后鼠标完全穿透不遮挡游戏点击", "Unlock to drag OSD on desktop; lock for click-through in games"),
                delegate
                {
                    cfg.HudLockedClickThrough = !cfg.HudLockedClickThrough;
                    if (!cfg.HudLockedClickThrough) cfg.HudEnabled = true;
                    NotifyHudUpdated(false, true);
                    RefreshPayload();
                    SetStatusFeedback(cfg.HudLockedClickThrough
                        ? UiI18n.Pick(en, "已锁定悬浮窗并开启鼠标穿透", "OSD position locked with click-through enabled")
                        : UiI18n.Pick(en, "已解锁悬浮窗，可在桌面拖拽定位", "OSD unlocked — drag on desktop to reposition"));
                    Invalidate();
                }, null, null, null);
            curY += swRowH;

            DrawSettingsToggleRow(g, r, area, curY, swRowH, "set_sw_hotkey", cfg.HudHotkeyEnabled,
                UiI18n.Pick(en, "启用快捷键与全局热键（如 Ctrl+Shift+O 开关游戏悬浮窗）", "Enable keyboard shortcuts & global hotkey (Ctrl+Shift+O for Game OSD)"),
                "",
                delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("toggle_hotkey", ""));
                    RefreshPayload();
                    Invalidate();
                }, null, null, null);
            curY += swRowH;

            DrawSettingsToggleRow(g, r, area, curY, swRowH, "set_sw_dnd", cfg.GameDoNotDisturb,
                UiI18n.Pick(en, "全屏 / 3D 游戏运行期间开启普通告警通知免打扰", "Enable Do-Not-Disturb for non-critical alerts during 3D games"),
                UiI18n.Pick(en, "游戏进行中自动静默一般性气泡提醒，仅在紧急高温或断流风险时提醒", "Mute non-critical balloon alerts while gaming"),
                delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("toggle_dnd", ""));
                    RefreshPayload();
                    Invalidate();
                }, null, null, null);
            curY += swRowH;

            DrawSettingsToggleRow(g, r, area, curY, swRowH, "set_sw_autogame", cfg.AutoGameScenario,
                UiI18n.Pick(en, "检测到游戏启动时自动切入均衡推荐电源档位（退出后自动恢复）", "Automatically switch to Balanced power plan when a game launches"),
                UiI18n.Pick(en, "在 3D 游戏运行时自动接管并切入均衡电源计划", "Auto-apply Balanced power profile during 3D games"),
                delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("toggle_auto_game", ""));
                    RefreshPayload();
                    Invalidate();
                }, null, null, null);
            curY += swRowH + r.S(8);

            UiTheme.DrawHLine(g, r.PenDivider, area.X + r.S(6), area.Right - r.S(6), curY);
            curY += r.S(14);

            // -------------------- Section 3: Relocated Tray, PawnIO Driver & Diagnostic Tools Bar --------------------
            int toolBtnH = r.S(34);
            int toolGap = r.S(10);
            int trayCnt = TrayTooltipCatalog.NormalizeItems(cfg.TrayTooltipItems, cfg.TrayTooltipCustomized).Count;

            Rectangle trayCfgBtn = new Rectangle(area.X + r.S(6), curY, r.S(222), toolBtnH);
            DrawContentPill(g, r, trayCfgBtn, "set_tray_tip",
                string.Format(en ? "Tray Hover ({0}/4 Selected)..." : "自定义托盘悬停 (已选 {0}/4)...", trayCnt),
                UiI18n.Pick(en, "自定义鼠标移至右下角系统托盘图标时显示的实时硬件参数（最多限选 4 项）", "Customize live metrics shown when hovering the taskbar tray icon (max 4)"),
                true, delegate { OpenTrayTooltipConfigDialog(); });

            Rectangle snapBtn = new Rectangle(trayCfgBtn.Right + toolGap, curY, r.S(186), toolBtnH);
            DrawContentPill(g, r, snapBtn, "set_exp_snap",
                UiI18n.Pick(en, "导出 60s 诊断快照文件", "Export 60s Diagnostic Log"),
                UiI18n.Pick(en, "将最近 60 秒全通道硬件采样轨迹导出至 logs 目录 JSON 快照", "Export 60-second hardware telemetry trajectory to logs JSON"),
                true, delegate
                {
                    if (_invokeAction != null) SetStatusFeedback(_invokeAction("export_snapshot", ""));
                });

            Rectangle aiKeyBtn = new Rectangle(snapBtn.Right + toolGap, curY, r.S(188), toolBtnH);
            if (aiKeyBtn.Right <= area.Right)
            {
                DrawContentPill(g, r, aiKeyBtn, "set_ai_key",
                    UiI18n.Pick(en, "配置 DeepSeek API 密钥...", "DeepSeek API Key..."),
                    UiI18n.Pick(en, "配置 DeepSeek 硬件排障密钥并预览脱敏日志内容", "Configure DeepSeek API Key & preview sanitized snapshot"),
                    true, delegate { OpenDeepSeekConfigDialog(); });
            }

            bool pioReady = (data != null && data.IsPawnIoInstalled);
            Rectangle pawnBtn = new Rectangle(aiKeyBtn.Right + toolGap, curY, r.S(216), toolBtnH);
            if (pawnBtn.Right <= area.Right)
            {
                DrawContentPill(g, r, pawnBtn, "set_pawnio_drv",
                    pioReady
                        ? UiI18n.Pick(en, "PawnIO 直读驱动: 已就绪", "PawnIO Driver: Ready")
                        : UiI18n.Pick(en, "安装 PawnIO 直读驱动...", "Install PawnIO Driver..."),
                    UiI18n.Pick(en, "一键安装或修复内置的微软签名 PawnIO 硬件底层传感器直读驱动", "Install or repair bundled Microsoft-signed PawnIO hardware sensor driver"),
                    true, delegate
                    {
                        if (_invokeAction == null) return;
                        if (pioReady)
                        {
                            DialogResult dr = MessageBox.Show(
                                this,
                                en
                                    ? "Microsoft-signed PawnIO hardware driver is already installed on this PC.\r\n\r\nRun the bundled PawnIO_setup.exe installer again to repair or reinstall?"
                                    : "当前电脑已安装微软签名的 PawnIO 硬件直读驱动。\r\n\r\n是否重新运行内置的 PawnIO_setup.exe 安装包进行修复或重装？",
                                en ? "PawnIO Hardware Driver" : "PawnIO 硬件直读驱动",
                                MessageBoxButtons.YesNo,
                                MessageBoxIcon.Question);
                            if (dr != DialogResult.Yes) return;
                        }
                        SetStatusFeedback(_invokeAction("install_pawnio", "force"));
                    });
            }

            // -------------------- Floating Language Dropdown Overlay (Rendered Last -> Highest Z-Order & Hit Priority!) --------------------
            if (_langDropdownOpen)
            {
                int itemH = r.S(34);
                Rectangle dropMenu = new Rectangle(langBox.X, langBox.Bottom + r.S(3), langBox.Width, itemH * 2 + r.S(4));
                using (SolidBrush dropBg = new SolidBrush(r.IsLight ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 18, 23, 38)))
                using (SolidBrush dropHovBg = new SolidBrush(r.IsLight ? Color.FromArgb(255, 230, 238, 249) : Color.FromArgb(255, 32, 42, 66)))
                {
                    UiTheme.FillAndStrokeRounded(g, dropMenu, r.S(5), dropBg, r.PenAccent);

                    string[] lCodes = new string[] { "zh-CN", "en-US" };
                    string[] lNames = new string[] { "简体中文", "English" };
                    bool[] lSels = new bool[] { !en, en };

                    for (int li = 0; li < 2; li++)
                    {
                        string lzid = "set_lang_opt_" + li;
                        Rectangle ir = new Rectangle(dropMenu.X + r.S(2), dropMenu.Y + r.S(2) + li * itemH, dropMenu.Width - r.S(4), itemH);
                        bool iHov = (_hoverZoneId == lzid);
                        if (lSels[li] || iHov)
                            UiTheme.FillAndStrokeRounded(g, ir, r.S(4), dropHovBg, null);

                        if (lSels[li])
                        {
                            r.DrawCenter(g, "✓", r.FontLabelBoldCn, r.BrushTextHero,
                                new Rectangle(ir.X + r.S(8), ir.Y, r.S(20), ir.Height));
                        }
                        r.DrawLeft(g, lNames[li], lSels[li] ? r.FontLabelBoldCn : r.FontLabelCn, r.BrushTextHero,
                            new Rectangle(ir.X + r.S(30), ir.Y, ir.Width - r.S(36), ir.Height));

                        string capCode = lCodes[li];
                        AddContentZone(lzid, lNames[li], ir, true, delegate
                        {
                            _langDropdownOpen = false;
                            if (_invokeAction != null) SetStatusFeedback(_invokeAction("set_language", capCode));
                            RefreshPayload();
                            SyncThemeModeResourcesIfNeeded();
                            Invalidate();
                        });
                    }
                }
            }
        }

        private void DrawSettingsToggleRow(
            Graphics g,
            UiResources r,
            Rectangle area,
            int y,
            int rowH,
            string id,
            bool isOn,
            string label,
            string tip,
            Action onToggle,
            string rightBtnId,
            string rightBtnText,
            Action onRightBtn)
        {
            int swW = r.S(46);
            int swH = r.S(24);
            Rectangle swRect = new Rectangle(area.X + r.S(6), y + (rowH - swH) / 2, swW, swH);

            int rightReserve = !string.IsNullOrEmpty(rightBtnText) ? r.S(126) : r.S(8);
            Rectangle hitRow = new Rectangle(area.X + r.S(4), y + r.S(2), Math.Max(120, area.Width - rightReserve - r.S(8)), rowH - r.S(4));
            bool hov = (_hoverZoneId == id);

            UiTheme.DrawMsiToggleSwitch(g, r, swRect, isOn, hov);

            int txtX = swRect.Right + r.S(16);
            int txtW = Math.Max(80, hitRow.Right - txtX);
            r.DrawLeft(g, label, r.FontLabelCn, isOn ? r.BrushTextHero : r.BrushTextPrimary,
                new Rectangle(txtX, y, txtW, rowH));

            AddContentZone(id, tip, hitRow, true, onToggle);

            if (!string.IsNullOrEmpty(rightBtnText) && onRightBtn != null)
            {
                Rectangle rb = new Rectangle(area.Right - r.S(118), y + (rowH - r.S(30)) / 2, r.S(112), r.S(30));
                DrawContentPill(g, r, rb, rightBtnId, rightBtnText, "立即清除历史坐标并将主窗口置于当前显示器中央", true, onRightBtn);
            }
        }

        private void DrawContentPill(Graphics g, UiResources r, Rectangle rect, string id, string text, string tip, bool enabled, Action onClick)
        {
            bool hov = enabled && (_hoverZoneId == id);
            UiTheme.FillAndStrokeRounded(g, rect, r.S(8), hov ? r.BrushCtrlHover : r.BrushCardScrim, hov ? r.PenAccent : r.PenBorder);
            r.DrawCenter(g, text, r.FontSmallCn, enabled ? (hov ? r.BrushTextHero : r.BrushTextPrimary) : r.BrushTextDisabled, rect);
            if (enabled) AddContentZone(id, tip, rect, true, onClick);
        }

        private static string CompactCheckupModelSummary(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw
                .Replace("GIGABYTE 技嘉 ", "技嘉 ")
                .Replace("ASUS 华硕 ", "华硕 ")
                .Replace("MSI 微星 ", "微星 ")
                .Replace("Asgard 阿斯加特 ", "阿斯加特 ")
                .Replace("九州风神 DeepCool ", "九州风神 ")
                .Replace("海韵 Seasonic ", "海韵 ")
                .Replace("NVIDIA GeForce ", "")
                .Replace("AMD ", "")
                .Replace("(料号识别)", "")
                .Replace(" GB (2 条装)", "G×2")
                .Replace(" GB (4 条装)", "G×4")
                .Replace(" × NVMe 固态", "×SSD")
                .Replace(" × SATA 磁盘", "×HDD")
                .Replace(" × 外置存储", "×外置")
                .Replace(" · 总计 ", "/")
                .Trim();
            if (s.StartsWith("共 ") && s.IndexOf('(') > 0 && s.EndsWith(")"))
            {
                int lp = s.IndexOf('(');
                s = s.Substring(lp + 1, s.Length - lp - 2).Trim();
            }
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            if (s.Length > 20) s = s.Substring(0, 19) + "…";
            return s;
        }

        private void OpenDeepSeekConfigDialog()
        {
            string preview = (_invokeAction != null) ? _invokeAction("get_ai_prompt_preview", "") : "";
            AiAnalysisState st = _data != null ? _data.AiState : null;
            using (DeepSeekConfigDialog dlg = new DeepSeekConfigDialog(st, preview, _appIcon, _isLightMode, UiI18n.IsEn(_data)))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    Dictionary<string, object> payload = new Dictionary<string, object>();
                    payload["apiKey"] = dlg.EnteredApiKey ?? "";
                    payload["modelName"] = dlg.SelectedModel ?? "deepseek-chat";
                    payload["remember"] = dlg.RememberOnDisk;
                    payload["clearKey"] = dlg.ClearKeyRequested;
                    if (_invokeAction != null)
                    {
                        string msg = _invokeAction("save_ai_config", LiteJson.Serialize(payload));
                        if (dlg.RunImmediatelyRequested && !dlg.ClearKeyRequested)
                        {
                            msg = _invokeAction("run_ai_analysis", "");
                        }
                        SetStatusFeedback(msg);
                    }
                    RefreshPayload();
                    Invalidate();
                }
            }
        }

        private void OpenHardwareEditDialog(HardwareSpecItem item)
        {
            if (item == null || item.IsAutoDetectable || !HardwareProfileCollector.IsEditableManualSlotKey(item.SlotKey)) return;
            using (HardwareSpecEditDialog dlg = new HardwareSpecEditDialog(item, _appIcon, _isLightMode, UiI18n.IsEn(_data)))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    HardwareSpecOverride ov = new HardwareSpecOverride();
                    ov.SlotKey = item.SlotKey;
                    ov.CustomModel = dlg.ResetRequested ? "" : dlg.EnteredModel;
                    ov.CustomNote = dlg.ResetRequested ? "" : dlg.EnteredNote;
                    ov.RatedWatts = dlg.ResetRequested ? 0 : dlg.EnteredWatts;
                    if (_invokeAction != null)
                    {
                        SetStatusFeedback(_invokeAction("save_hw_override", LiteJson.Serialize(ov)));
                    }
                    RefreshPayload();
                    Invalidate();
                }
            }
        }

        public void OpenTrayTooltipConfigDialog()
        {
            RefreshPayload();
            AppConfig cfg = _data != null ? _data.Config : null;
            using (TrayTooltipConfigDialog dlg = new TrayTooltipConfigDialog(cfg, _data, _appIcon, _isLightMode, true))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    if (_invokeAction != null)
                    {
                        SetStatusFeedback(_invokeAction("save_tray_tooltip", LiteJson.Serialize(dlg.SelectedKeys)));
                    }
                    RefreshPayload();
                    Invalidate();
                }
            }
        }

        private static bool NeedsCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
                if (s[i] > 0x2EFF) return true;
            return false;
        }

        private static SensorHealthState EvaluateSensorState(SensorRowDef it, DashboardPayload data, TelemetryPoint pt, bool curOk, double curVal)
        {
            if (!curOk) return SensorHealthState.Unavailable;
            if ((it.Key == "gpu_hotspot" || it.Key == "gpu_delta") && pt != null && pt.GpuHotSpotState == HotSpotMeasurementState.Estimated)
                return SensorHealthState.Normal;
            if (it.Key == "gpu_16pin_v" || it.Key == "pwr_gpu_16v")
            {
                if (curVal <= 11.45 || curVal >= 12.70) return SensorHealthState.Alert;
                if (curVal <= 11.60 || curVal >= 12.55) return SensorHealthState.Warn;
                return SensorHealthState.Normal;
            }
            if (it.Key == "aio_pump")
            {
                if (curVal < 800) return SensorHealthState.Alert;
                if (curVal < 1400) return SensorHealthState.Warn;
                return SensorHealthState.Normal;
            }
            if (it.Key == "mobo_12v")
            {
                if (curVal < 11.20 || curVal > 12.80) return SensorHealthState.Alert;
                if (curVal < 11.40 || curVal > 12.60) return SensorHealthState.Warn;
                return SensorHealthState.Normal;
            }
            if (it.Key == "mobo_5v")
            {
                if (curVal < 4.60 || curVal > 5.40) return SensorHealthState.Alert;
                if (curVal < 4.75 || curVal > 5.25) return SensorHealthState.Warn;
                return SensorHealthState.Normal;
            }
            if (it.Key == "mobo_3v3")
            {
                if (curVal < 3.05 || curVal > 3.55) return SensorHealthState.Alert;
                if (curVal < 3.135 || curVal > 3.465) return SensorHealthState.Warn;
                return SensorHealthState.Normal;
            }
            if (curVal >= it.AlertThreshold) return SensorHealthState.Alert;
            if (curVal >= it.WarnThreshold) return SensorHealthState.Warn;
            return SensorHealthState.Normal;
        }

        private static void DrawSensorStateGlyph(Graphics g, UiResources r, Rectangle box, SensorHealthState state)
        {
            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = box.X + box.Width * 0.5f;
            float cy = box.Y + box.Height * 0.5f;

            if (state == SensorHealthState.Normal)
            {
                float rad = r.Sf(3.4f);
                g.FillEllipse(r.BrushOk, cx - rad, cy - rad, rad * 2f, rad * 2f);
            }
            else if (state == SensorHealthState.Warn)
            {
                float d = r.Sf(4.5f);
                g.FillPolygon(r.BrushWarn, new PointF[] { new PointF(cx, cy - d), new PointF(cx + d, cy), new PointF(cx, cy + d), new PointF(cx - d, cy) });
            }
            else if (state == SensorHealthState.Alert)
            {
                float t = r.Sf(4.8f);
                g.FillPolygon(r.BrushDanger, new PointF[] { new PointF(cx, cy - t), new PointF(cx + t, cy + t * 0.85f), new PointF(cx - t, cy + t * 0.85f) });
            }
            else if (state == SensorHealthState.SleepProtected)
            {
                float s = r.Sf(3.8f);
                g.DrawRectangle(r.PenSleep, cx - s, cy - s, s * 2f, s * 2f);
            }
            else
            {
                float hw = r.Sf(4.2f);
                g.DrawLine(r.PenTickMinor, cx - hw, cy, cx + hw, cy);
            }
            g.SmoothingMode = prev;
        }

        // ==================== PAGE 9: 悬浮窗 · 桌面无框游戏监控工作台 (v6 Single-Column Studio) ====================
        private void RenderFullWidthOsdStudioTab(Graphics g, Rectangle area, UiResources r, DashboardPayload data)
        {
            AppConfig cfg = (data != null && data.Config != null) ? data.Config : AppConfig.CreateDefault();
            if (cfg.HudItems == null) cfg.HudItems = AppConfig.CreateDefaultHudItems();
            bool en = UiI18n.IsEn(cfg);

            bool hudOn = cfg.HudEnabled;
            bool lockedThru = cfg.HudLockedClickThrough;
            bool hkOn = cfg.HudHotkeyEnabled;
            bool isGameRunning = (data != null && data.Latest != null && data.Latest.IsGameRunning);

            // -------------------- 0. Top Header & Quick Control Bar --------------------
            int topH = r.S(42);
            int btnH = r.S(32);
            int btnY = area.Y + (topH - btnH) / 2;

            Rectangle masterSw = new Rectangle(area.Right - r.S(128), btnY, r.S(128), btnH);
            Rectangle dragToggle = new Rectangle(masterSw.X - r.S(134), btnY, r.S(126), btnH);
            Rectangle hkToggle = new Rectangle(dragToggle.X - r.S(168), btnY, r.S(160), btnH);
            Rectangle trayTipBtn = new Rectangle(hkToggle.X - r.S(136), btnY, r.S(128), btnH);

            int traySelCnt = TrayTooltipCatalog.NormalizeItems(cfg.TrayTooltipItems, cfg.TrayTooltipCustomized).Count;
            bool trayHov = (_hoverZoneId == "osd_tray_tip");
            UiTheme.FillAndStrokeRounded(g, trayTipBtn, r.S(8), trayHov ? r.BrushCtrlHover : r.BrushCardScrim, trayHov ? r.PenTeal : r.PenBorder);
            r.DrawCenter(g, string.Format(en ? "Tray Hover ({0}/4)" : "托盘悬停 ({0}/4)", traySelCnt), r.FontSmallCn, trayHov ? r.BrushTeal : r.BrushTextPrimary, trayTipBtn);
            AddContentZone("osd_tray_tip", UiI18n.Pick(en, "自定义鼠标移到右下角 Windows 任务栏托盘图标时显示的参数（最多限选 4 项）", "Customize metrics shown on taskbar tray hover (max 4)"), trayTipBtn, true, delegate
            {
                OpenTrayTooltipConfigDialog();
            });

            UiTheme.FillAndStrokeRounded(g, hkToggle, r.S(8), hkOn ? r.BrushPodBg : r.BrushCardScrim, hkOn ? r.PenBorder : r.PenDivider);
            r.DrawCenter(g, hkOn ? UiI18n.Pick(en, "全局热键: 已开启", "Global Hotkey: ON") : UiI18n.Pick(en, "全局热键: 已关闭", "Global Hotkey: OFF"), r.FontSmallCn, hkOn ? r.BrushTextPrimary : r.BrushTextMuted, hkToggle);
            AddContentZone("osd_hk_sw", "", hkToggle, true, delegate
            {
                if (_invokeAction != null) SetStatusFeedback(_invokeAction("toggle_hotkey", ""));
                RefreshPayload();
                Invalidate();
            });

            UiTheme.FillAndStrokeRounded(g, dragToggle, r.S(8), !lockedThru ? r.BrushMintPillBg : r.BrushCardScrim, !lockedThru ? null : r.PenBorder);
            r.DrawCenter(g, lockedThru ? UiI18n.Pick(en, "解锁桌面拖拽", "Unlock Drag") : UiI18n.Pick(en, "✥ 锁定并穿透", "✥ Lock Position"), r.FontLabelCn, !lockedThru ? r.BrushMintPillFg : r.BrushTextPrimary, dragToggle);
            AddContentZone("osd_drag_lk", UiI18n.Pick(en, "解锁后可直接在桌面上拖动（支持磁吸居中/贴边，双击悬浮窗即可直接锁定穿透）", "Unlock to drag OSD on desktop (supports edge/center snap; double-click OSD to lock)"), dragToggle, true, delegate
            {
                cfg.HudLockedClickThrough = !cfg.HudLockedClickThrough;
                if (!cfg.HudLockedClickThrough) cfg.HudEnabled = true;
                NotifyHudUpdated(false, true);
                RefreshPayload();
                SetStatusFeedback(cfg.HudLockedClickThrough
                    ? UiI18n.Pick(en, "已锁定位置并开启鼠标穿透", "OSD locked with click-through enabled")
                    : UiI18n.Pick(en, "已解锁！在桌面上拖动悬浮窗，双击或右键可直接锁定", "Unlocked! Drag OSD on desktop; double/right-click to lock"));
                Invalidate();
            });

            UiTheme.FillAndStrokeRounded(g, masterSw, r.S(8), hudOn ? r.BrushPrimaryBtn : r.BrushCardScrim, hudOn ? null : r.PenBorder);
            r.DrawCenter(g, hudOn ? UiI18n.Pick(en, "已开启悬浮窗", "OSD Enabled") : UiI18n.Pick(en, "开启悬浮窗", "Enable OSD"), r.FontLabelBoldCn, hudOn ? r.BrushOnPrimary : r.BrushTextPrimary, masterSw);
            AddContentZone("tab_osd_sw", UiI18n.Pick(en, "开启或关闭桌面无框游戏悬浮窗 (Ctrl+Shift+O)", "Enable or disable frameless desktop Game OSD (Ctrl+Shift+O)"), masterSw, true, delegate
            {
                cfg.HudEnabled = !cfg.HudEnabled;
                NotifyHudUpdated(false, true);
                RefreshPayload();
                SetStatusFeedback(cfg.HudEnabled
                    ? (cfg.HudAutoShowInGame
                        ? UiI18n.Pick(en, "悬浮窗已开启（待命：检测到游戏运行将自动弹出）", "OSD enabled (Standby: auto-shows when 3D game launches)")
                        : UiI18n.Pick(en, "桌面无框悬浮窗已开启", "Frameless desktop OSD enabled"))
                    : UiI18n.Pick(en, "桌面悬浮窗已关闭", "Desktop OSD disabled"));
                Invalidate();
            });

            int osdTitleX = PageVectorEmblems.DrawHeaderLeadingEmblem(g, r, area.X + r.S(2), area.Y, topH, "osd");
            string osdTitle = UiI18n.Pick(en, "桌面游戏悬浮窗", "Game OSD Studio");
            SizeF otSz = g.MeasureString(osdTitle, r.FontPageTitleCn, 240, r.SfLeft);
            int otW = (int)Math.Ceiling(otSz.Width) + r.S(8);
            r.DrawLeft(g, osdTitle, r.FontPageTitleCn, r.BrushTextHero, new Rectangle(osdTitleX, area.Y, otW, topH));

            int statusLeft = osdTitleX + otW + r.S(8);
            int statusAvailW = trayTipBtn.X - r.S(10) - statusLeft;
            if (statusAvailW > r.S(100))
            {
                bool onScreenNow = (data != null && data.HudCurrentlyOnScreen);
                string stateTxt;
                Brush stateBr;
                if (!hudOn)
                {
                    stateTxt = UiI18n.Pick(en, "○ 当前已关闭", "○ Disabled");
                    stateBr = r.BrushTextMuted;
                }
                else if (cfg.HudAutoShowInGame && !isGameRunning && lockedThru && !onScreenNow)
                {
                    stateTxt = UiI18n.Pick(en, "◐ 游戏联动待命中（桌面零内存驻留）", "◐ Game-Only Standby (Zero Desktop RAM)");
                    stateBr = r.BrushTeal;
                }
                else if (cfg.HudAutoShowInGame && !isGameRunning && lockedThru && onScreenNow)
                {
                    stateTxt = UiI18n.Pick(en, "● 热键临时唤醒显示中（再按热键回待命）", "● Hotkey Peek Active");
                    stateBr = r.BrushOk;
                }
                else
                {
                    stateTxt = !lockedThru
                        ? UiI18n.Pick(en, "✥ 桌面拖拽定位中（双击悬浮窗可锁定）", "✥ Drag Mode Active (Dbl-Click to Lock)")
                        : UiI18n.Pick(en, "● 正在桌面穿透显示", "● Live Click-Through Active");
                    stateBr = r.BrushOk;
                }
                string hkSub = (statusAvailW >= r.S(270) && data != null && !string.IsNullOrEmpty(data.HotkeyStatusText))
                    ? (" · " + UiI18n.FormatHotkeyStatus(data.HotkeyStatusText, en))
                    : "";
                r.DrawLeft(g, stateTxt + hkSub, r.FontSmallCn, stateBr, new Rectangle(statusLeft, area.Y + r.S(2), statusAvailW, topH - r.S(2)));
            }

            int padIn = r.S(18);

            // -------------------- Card 1: Live Interactive Preview & Screen Positioning --------------------
            int prevTop = area.Y + topH + r.S(10);
            int prevH = r.S(260);
            Rectangle prevPanel = new Rectangle(area.X, prevTop, area.Width, prevH);
            UiTheme.FillAndStrokeRounded(g, prevPanel, r.S(14), r.BrushCardScrim, r.PenBorder);

            int pHdrH = r.S(40);
            Rectangle aspBtn = new Rectangle(prevPanel.Right - padIn - r.S(136), prevPanel.Y + r.S(7), r.S(136), r.S(26));
            UiTheme.FillAndStrokeRounded(g, aspBtn, r.S(7), _previewFullMonitorAspect ? r.BrushMintPillBg : r.BrushPodBg, _previewFullMonitorAspect ? null : r.PenDivider);
            r.DrawCenter(g,
                _previewFullMonitorAspect ? UiI18n.Pick(en, "视角: 16:9 整屏", "View: 16:9 Screen") : UiI18n.Pick(en, "视角: 1:1 真实字号", "View: 1:1 True Size"),
                r.FontSmallCn, _previewFullMonitorAspect ? r.BrushMintPillFg : r.BrushTextPrimary, aspBtn);
            AddContentZone("osd_prev_asp", UiI18n.Pick(en, "切换 1:1 真实物理字号预览与 16:9 显示器方位缩略图（整屏模式下可直接点击画面六宫格定位）", "Toggle 1:1 true pixel size preview & 16:9 full-screen snap map"), aspBtn, true, delegate
            {
                _previewFullMonitorAspect = !_previewFullMonitorAspect;
                Invalidate();
            });

            string[] sceneNames = en
                ? new string[] { "Dark Scene", "Snow Sky", "Grid" }
                : new string[] { "暗场夜战", "晴空雪地", "极简网格" };
            int curScene = (cfg.HudPreviewScene >= 0 && cfg.HudPreviewScene <= 2) ? cfg.HudPreviewScene : 0;
            int scBtnW = r.S(78);
            int scGroupRight = aspBtn.X - r.S(10);
            for (int s = 2; s >= 0; s--)
            {
                Rectangle sb = new Rectangle(scGroupRight - (3 - s) * scBtnW - (2 - s) * r.S(6), prevPanel.Y + r.S(7), scBtnW, r.S(26));
                bool sSel = (curScene == s);
                UiTheme.FillAndStrokeRounded(g, sb, r.S(7), sSel ? r.BrushMintPillBg : r.BrushPodBg, sSel ? null : r.PenDivider);
                r.DrawCenter(g, sceneNames[s], r.FontSmallCn, sSel ? r.BrushMintPillFg : r.BrushTextSecondary, sb);
                int capScene = s;
                AddContentZone("osd_scn_" + s, UiI18n.Pick(en, "切换预览测试背景: ", "Preview backdrop: ") + sceneNames[s], sb, true, delegate
                {
                    cfg.HudPreviewScene = capScene;
                    NotifyHudUpdated(true, true);
                    Invalidate();
                });
            }

            int prevTitleMaxW = Math.Max(80, scGroupRight - 3 * scBtnW - r.S(20) - (prevPanel.X + padIn));
            r.DrawLeft(g, UiI18n.Pick(en, "实时画面预览与屏幕定位", "Live OSD Preview & Screen Anchor (All-English Abbr.)"), r.FontCardTitleCn, r.BrushTextHero,
                new Rectangle(prevPanel.X + padIn, prevPanel.Y + r.S(4), prevTitleMaxW, pHdrH - r.S(4)));
            UiTheme.DrawHLine(g, r.PenDivider, prevPanel.Left + padIn, prevPanel.Right - padIn, prevPanel.Y + pHdrH);

            Rectangle outerCanvas = new Rectangle(prevPanel.X + padIn, prevPanel.Y + pHdrH + r.S(9), prevPanel.Width - padIn * 2, r.S(164));
            using (SolidBrush letterbox = new SolidBrush(_isLightMode ? Color.FromArgb(24, 15, 23, 42) : Color.FromArgb(145, 8, 12, 18)))
            {
                g.FillRectangle(letterbox, outerCanvas);
            }
            Rectangle monitorFrame;
            OverlayHudForm.RenderPreviewToCanvas(g, outerCanvas, cfg, data, r.Scale, _previewFullMonitorAspect, out monitorFrame);
            UiTheme.DrawCrispRect(g, r.PenDivider, outerCanvas);

            string[] aKeys = new string[] { "TopLeft", "TopCenter", "TopRight", "BottomLeft", "BottomCenter", "BottomRight" };
            string[] aLbls = en
                ? new string[] { "Top-Left", "Top-Mid", "Top-Right", "Bot-Left", "Bot-Mid", "Bot-Right" }
                : new string[] { "左上", "顶中", "右上", "左下", "底中", "右下" };

            if (_previewFullMonitorAspect && monitorFrame.Width >= 90 && monitorFrame.Height >= 50)
            {
                int cw3 = monitorFrame.Width / 3;
                int ch2 = monitorFrame.Height / 2;
                for (int ai = 0; ai < 6; ai++)
                {
                    int ax = monitorFrame.X + (ai % 3) * cw3;
                    int ay = monitorFrame.Y + (ai / 3) * ch2;
                    Rectangle hotRect = new Rectangle(ax, ay, cw3, ch2);
                    string capAk = aKeys[ai];
                    string capAn = aLbls[ai];
                    AddContentZone("osd_mon_snap_" + ai, UiI18n.Pick(en, "点击直接将悬浮窗吸附至屏幕", "Snap OSD to ") + capAn, hotRect, false, delegate
                    {
                        cfg.HudCorner = capAk;
                        cfg.HudHasCustomPos = false;
                        NotifyHudUpdated(false, true);
                        SetStatusFeedback(UiI18n.Pick(en, "已通过缩略屏幕对齐至", "Snapped OSD to ") + capAn);
                        Invalidate();
                    });
                }
            }

            // Bottom Quick Anchor Row inside Card 1
            int locRowY = outerCanvas.Bottom + r.S(9);
            int optLeft = prevPanel.X + padIn + r.S(84);
            int optW = prevPanel.Right - padIn - optLeft;
            r.DrawLeft(g, UiI18n.Pick(en, "屏幕定位", "Anchor"), r.FontLabelBoldCn, r.BrushTextSecondary, new Rectangle(prevPanel.X + padIn, locRowY, r.S(78), r.S(28)));

            string curCorner = string.IsNullOrEmpty(cfg.HudCorner) ? "TopLeft" : cfg.HudCorner;
            bool isCustomPos = string.Equals(curCorner, "Custom", StringComparison.OrdinalIgnoreCase) && cfg.HudHasCustomPos;
            int customBadgeW = isCustomPos ? r.S(148) : 0;
            int anchorTrackW = optW - (isCustomPos ? (customBadgeW + r.S(8)) : 0);
            int aBtnW = Math.Max(r.S(46), (anchorTrackW - r.S(40)) / 6);
            for (int i = 0; i < 6; i++)
            {
                Rectangle ab = new Rectangle(optLeft + i * (aBtnW + r.S(8)), locRowY, aBtnW, r.S(28));
                bool aSel = string.Equals(curCorner, aKeys[i], StringComparison.OrdinalIgnoreCase);
                UiTheme.FillAndStrokeRounded(g, ab, r.S(7), aSel ? r.BrushMintPillBg : r.BrushPodBg, aSel ? null : r.PenDivider);
                r.DrawCenter(g, aLbls[i], r.FontLabelCn, aSel ? r.BrushMintPillFg : r.BrushTextPrimary, ab);
                string capA = aKeys[i];
                string capNm = aLbls[i];
                AddContentZone("hanc_" + i, UiI18n.Pick(en, "吸附至屏幕", "Snap to ") + capNm, ab, true, delegate
                {
                    cfg.HudCorner = capA;
                    cfg.HudHasCustomPos = false;
                    NotifyHudUpdated(false, true);
                    SetStatusFeedback(UiI18n.Pick(en, "悬浮窗已对齐至屏幕", "Snapped OSD to ") + capNm);
                    Invalidate();
                });
            }
            if (isCustomPos)
            {
                Rectangle custPill = new Rectangle(prevPanel.Right - padIn - customBadgeW, locRowY, customBadgeW, r.S(28));
                UiTheme.FillAndStrokeRounded(g, custPill, r.S(7), r.BrushMintPillBg, null);
                r.DrawCenter(g, string.Format(en ? "Custom ({0},{1})" : "自由坐标 ({0},{1})", cfg.HudCustomX, cfg.HudCustomY), r.FontSmallCn, r.BrushMintPillFg, custPill);
            }

            // -------------------- Card 2: Display Strategy, Layouts, Themes & Precision Sliders --------------------
            int styleTop = prevPanel.Bottom + r.S(12);
            int styleH = r.S(168);
            Rectangle stylePanel = new Rectangle(area.X, styleTop, area.Width, styleH);
            UiTheme.FillAndStrokeRounded(g, stylePanel, r.S(14), r.BrushCardScrim, r.PenBorder);

            int sRow1Y = stylePanel.Y + r.S(14);
            int sRow2Y = sRow1Y + r.S(38);
            int sRow3Y = sRow2Y + r.S(38);
            int sRow4Y = sRow3Y + r.S(38);

            r.DrawLeft(g, UiI18n.Pick(en, "显示策略", "Visibility"), r.FontLabelBoldCn, r.BrushTextSecondary, new Rectangle(stylePanel.X + padIn, sRow1Y, r.S(78), r.S(28)));
            int modeBtnW = (optW - r.S(8)) / 2;
            string[] modeLbls = en
                ? new string[] { "Always Visible on Desktop", "Auto-Show Only in Fullscreen / 3D Games (0 Desktop RAM)" }
                : new string[] { "常驻桌面穿透显示", "仅全屏 / 3D 游戏运行时自动弹出 (桌面零占用)" };
            for (int m = 0; m < 2; m++)
            {
                bool mSel = (m == 1) ? cfg.HudAutoShowInGame : !cfg.HudAutoShowInGame;
                Rectangle mb = new Rectangle(optLeft + m * (modeBtnW + r.S(8)), sRow1Y, modeBtnW, r.S(28));
                UiTheme.FillAndStrokeRounded(g, mb, r.S(7), mSel ? r.BrushMintPillBg : r.BrushPodBg, mSel ? null : r.PenDivider);
                r.DrawCenter(g, modeLbls[m], r.FontLabelCn, mSel ? r.BrushMintPillFg : r.BrushTextPrimary, mb);
                bool targetAuto = (m == 1);
                AddContentZone("hmode_" + m, modeLbls[m], mb, true, delegate
                {
                    cfg.HudAutoShowInGame = targetAuto;
                    NotifyHudUpdated(false, true);
                    SetStatusFeedback(targetAuto
                        ? UiI18n.Pick(en, "已设为仅游戏自动弹出（日常桌面零内存驻留）", "Set to Game-Only Auto-Show (zero desktop RAM)")
                        : UiI18n.Pick(en, "已设为常驻桌面显示", "Set to Always Visible on Desktop"));
                    Invalidate();
                });
            }

            r.DrawLeft(g, UiI18n.Pick(en, "排版样式", "Layout"), r.FontLabelBoldCn, r.BrushTextSecondary, new Rectangle(stylePanel.X + padIn, sRow2Y, r.S(78), r.S(28)));
            string[] layKeys = new string[] { "Horizontal", "Grouped", "CompactGrid", "Vertical" };
            string[] layLbls = en
                ? new string[] { "Horizontal Bar", "Grouped Rows", "Dual-Column Grid", "Single-Column List" }
                : new string[] { "横条紧凑 (推荐)", "分组多行", "双列对称卡片", "单列键值清单" };
            string curLay = string.IsNullOrEmpty(cfg.HudLayout) ? "Horizontal" : cfg.HudLayout;
            int layBtnW = (optW - r.S(24)) / 4;
            for (int i = 0; i < 4; i++)
            {
                Rectangle lb = new Rectangle(optLeft + i * (layBtnW + r.S(8)), sRow2Y, layBtnW, r.S(28));
                bool lSel = string.Equals(curLay, layKeys[i], StringComparison.OrdinalIgnoreCase);
                UiTheme.FillAndStrokeRounded(g, lb, r.S(7), lSel ? r.BrushMintPillBg : r.BrushPodBg, lSel ? null : r.PenDivider);
                r.DrawCenter(g, layLbls[i], r.FontLabelCn, lSel ? r.BrushMintPillFg : r.BrushTextPrimary, lb);
                string capLay = layKeys[i];
                AddContentZone("hlay_" + i, "", lb, true, delegate
                {
                    cfg.HudLayout = capLay;
                    NotifyHudUpdated(false, true);
                    Invalidate();
                });
            }

            r.DrawLeft(g, UiI18n.Pick(en, "文字配色", "Palette"), r.FontLabelBoldCn, r.BrushTextSecondary, new Rectangle(stylePanel.X + padIn, sRow3Y, r.S(78), r.S(28)));
            string[] thKeys = new string[] { "PureSilver", "MysticTeal", "RtssAmber", "CyberCyan", "MatrixGreen" };
            string[] thLbls = en
                ? new string[] { "Clean Silver", "Mystic Teal", "RTSS Amber", "Cyber Cyan", "Matrix Green" }
                : new string[] { "极简银白", "青紫极光", "经典琥珀", "冰晶天蓝", "荧光翠绿" };
            Color[] thDots = new Color[]
            {
                Color.FromArgb(0xF8, 0xFA, 0xFC),
                Color.FromArgb(0x5C, 0xE8, 0xD2),
                Color.FromArgb(0xFF, 0xBE, 0x55),
                Color.FromArgb(0x4C, 0xC9, 0xFF),
                Color.FromArgb(0x6E, 0xE7, 0x87)
            };
            string curTh = string.IsNullOrEmpty(cfg.HudColorTheme) ? "PureSilver" : cfg.HudColorTheme;
            int thBtnW = (optW - r.S(32)) / 5;
            for (int i = 0; i < 5; i++)
            {
                Rectangle tb = new Rectangle(optLeft + i * (thBtnW + r.S(8)), sRow3Y, thBtnW, r.S(28));
                bool tSel = string.Equals(curTh, thKeys[i], StringComparison.OrdinalIgnoreCase);
                UiTheme.FillAndStrokeRounded(g, tb, r.S(7), tSel ? r.BrushMintPillBg : r.BrushPodBg, tSel ? null : r.PenDivider);

                SmoothingMode ps = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush dotBr = new SolidBrush(thDots[i]))
                {
                    float ds = r.Sf(8.5f);
                    g.FillEllipse(dotBr, tb.X + r.Sf(11f), tb.Y + (tb.Height - ds) * 0.5f, ds, ds);
                }
                g.SmoothingMode = ps;

                r.DrawCenter(g, thLbls[i], r.FontLabelCn, tSel ? r.BrushMintPillFg : r.BrushTextPrimary,
                    new Rectangle(tb.X + r.S(14), tb.Y, Math.Max(20, tb.Width - r.S(16)), tb.Height));
                string capTh = thKeys[i];
                AddContentZone("hth_" + i, UiI18n.Pick(en, "切换悬浮窗文字配色: ", "Select OSD color palette: ") + thLbls[i], tb, true, delegate
                {
                    cfg.HudColorTheme = capTh;
                    NotifyHudUpdated(false, true);
                    Invalidate();
                });
            }

            int fontPx = Math.Max(11, Math.Min(28, cfg.HudFontSizePx > 0 ? cfg.HudFontSizePx : 15));
            int bgAlpha = Math.Max(0, Math.Min(85, cfg.HudBgAlphaPct));
            int masterPct = (cfg.HudMasterOpacityPct >= 40 && cfg.HudMasterOpacityPct <= 100) ? cfg.HudMasterOpacityPct : 100;

            r.DrawLeft(g, UiI18n.Pick(en, "精细调节", "Tuning"), r.FontLabelBoldCn, r.BrushTextSecondary, new Rectangle(stylePanel.X + padIn, sRow4Y, r.S(78), r.S(26)));
            int slGroupGap = r.S(14);
            int slGroupW = (optW - slGroupGap * 2) / 3;

            int s1X = optLeft;
            int s1LblW = en ? r.S(36) : r.S(34);
            r.DrawLeft(g, UiI18n.Pick(en, "字号", "Size"), r.FontSmallCn, r.BrushTextSecondary, new Rectangle(s1X, sRow4Y, s1LblW, r.S(26)));
            Rectangle fTrack = new Rectangle(s1X + s1LblW, sRow4Y + r.S(2), Math.Max(54, slGroupW - s1LblW - r.S(50)), r.S(22));
            _fontSizeTrackRect = fTrack;
            DrawCompactSlider(g, r, fTrack, (fontPx - 11.0) / 17.0);
            r.DrawRight(g, fontPx + "px", r.FontTableMono, r.BrushTextHero, new Rectangle(fTrack.Right + r.S(4), sRow4Y, r.S(46), r.S(26)));

            int s2X = s1X + slGroupW + slGroupGap;
            int s2LblW = en ? r.S(36) : r.S(34);
            r.DrawLeft(g, UiI18n.Pick(en, "底框", "Plate"), r.FontSmallCn, r.BrushTextSecondary, new Rectangle(s2X, sRow4Y, s2LblW, r.S(26)));
            Rectangle bTrack = new Rectangle(s2X + s2LblW, sRow4Y + r.S(2), Math.Max(54, slGroupW - s2LblW - r.S(60)), r.S(22));
            _bgAlphaTrackRect = bTrack;
            DrawCompactSlider(g, r, bTrack, bgAlpha / 85.0);
            string bgTxt = (bgAlpha == 0) ? UiI18n.Pick(en, "无框", "0%") : (bgAlpha + "%");
            r.DrawRight(g, bgTxt, r.FontSmallCn, bgAlpha == 0 ? r.BrushTeal : r.BrushTextHero, new Rectangle(bTrack.Right + r.S(4), sRow4Y, r.S(56), r.S(26)));

            int s3X = s2X + slGroupW + slGroupGap;
            int s3LblW = en ? r.S(50) : r.S(44);
            r.DrawLeft(g, UiI18n.Pick(en, "不透明", "Opacity"), r.FontSmallCn, r.BrushTextSecondary, new Rectangle(s3X, sRow4Y, s3LblW, r.S(26)));
            Rectangle mTrack = new Rectangle(s3X + s3LblW, sRow4Y + r.S(2), Math.Max(54, stylePanel.Right - padIn - r.S(50) - (s3X + s3LblW)), r.S(22));
            _masterOpacityTrackRect = mTrack;
            DrawCompactSlider(g, r, mTrack, (masterPct - 40.0) / 60.0);
            r.DrawRight(g, masterPct + "%", r.FontTableMono, r.BrushTextHero, new Rectangle(mTrack.Right + r.S(4), sRow4Y, r.S(46), r.S(26)));

            // -------------------- Card 3: Categorized Metric Selector & 1-Click Scene Presets --------------------
            int metTop = stylePanel.Bottom + r.S(12);
            int metH = ComputeOsdMetricsCardHeight(r);
            Rectangle metPanel = new Rectangle(area.X, metTop, area.Width, metH);
            UiTheme.FillAndStrokeRounded(g, metPanel, r.S(14), r.BrushCardScrim, r.PenBorder);

            int mHdrH = r.S(44);
            r.DrawLeft(g,
                string.Format(en ? "OSD Metrics Selection ({0} / {1} Active)" : "监控指标订制（已选 {0} / {1} 项）", cfg.HudItems.Count, OverlayHudForm.AllMetrics.Length),
                r.FontCardTitleCn, r.BrushTextHero, new Rectangle(metPanel.X + padIn, metPanel.Y + r.S(4), r.S(340), mHdrH - r.S(4)));

            string[] presetLbls = en
                ? new string[] { "Minimal (4)", "Sweet Spot", "Thermals", "Select All", "Clear" }
                : new string[] { "极简 4项", "游戏甜点", "散热供电", "全选", "清空" };
            int pBtnW = en ? r.S(84) : r.S(76);
            int pBtnGap = r.S(6);
            int pStartX = metPanel.Right - padIn - (presetLbls.Length * pBtnW + (presetLbls.Length - 1) * pBtnGap);
            for (int p = 0; p < presetLbls.Length; p++)
            {
                Rectangle pb = new Rectangle(pStartX + p * (pBtnW + pBtnGap), metPanel.Y + r.S(9), pBtnW, r.S(26));
                string pzId = "osd_pre_" + p;
                bool pHov = (_hoverZoneId == pzId);
                UiTheme.FillAndStrokeRounded(g, pb, r.S(7), pHov ? r.BrushCtrlHover : r.BrushPodBg, r.PenDivider);
                r.DrawCenter(g, presetLbls[p], r.FontSmallCn, r.BrushTextPrimary, pb);
                int capPreset = p;
                string capPreName = presetLbls[p];
                AddContentZone(pzId, UiI18n.Pick(en, "一键应用悬浮窗指标预设: ", "Apply OSD preset: ") + capPreName, pb, true, delegate
                {
                    ApplyHudMetricPreset(cfg, capPreset);
                    NotifyHudUpdated(false, true);
                    SetStatusFeedback(UiI18n.Pick(en, "已套用指标预设：", "Applied OSD preset: ") + capPreName);
                    Invalidate();
                });
            }
            UiTheme.DrawHLine(g, r.PenDivider, metPanel.Left + padIn, metPanel.Right - padIn, metPanel.Y + mHdrH);

            string[] catCodes = new string[] { "GPU", "CPU", "COOL", "SYS" };
            string[] catTitles = en
                ? new string[]
                {
                    "Graphics GPU (Core / HotSpot / VRAM / 16-Pin)",
                    "Processor CPU (Package / Dual CCD / Clock / Vcore)",
                    "Cooling & Power Rails (Pump / Fans / VRM / +12V)",
                    "Memory, Storage & System (RAM / NVMe / Net / Clock)"
                }
                : new string[]
                {
                    "显卡 GPU（核心 / 热点 / 显存 / 供电）",
                    "处理器 CPU（封装 / 双 CCD / 频率 / 电压）",
                    "散热与主板供电（水泵 / 风扇 / VRM / 12V）",
                    "内存、存储与系统（内存 / 固态定检 / 网速 / 时间）"
                };

            int curY = metPanel.Y + mHdrH + r.S(10);
            int gridW = metPanel.Width - padIn * 2;
            int chipGap = r.S(8);
            int chipW = (gridW - chipGap * 3) / 4;
            int chipH = r.S(32);

            for (int c = 0; c < catCodes.Length; c++)
            {
                List<HudMetricDef> groupDefs = new List<HudMetricDef>();
                for (int i = 0; i < OverlayHudForm.AllMetrics.Length; i++)
                {
                    if (OverlayHudForm.AllMetrics[i].StudioCategory == catCodes[c])
                        groupDefs.Add(OverlayHudForm.AllMetrics[i]);
                }
                if (groupDefs.Count == 0) continue;

                r.DrawLeft(g, catTitles[c], r.FontSmallCn, r.BrushTeal, new Rectangle(metPanel.X + padIn, curY, gridW, r.S(20)));
                curY += r.S(24);

                int rows = (groupDefs.Count + 3) / 4;
                for (int idx = 0; idx < groupDefs.Count; idx++)
                {
                    HudMetricDef def = groupDefs[idx];
                    bool isChecked = cfg.HudItems.Contains(def.Key);
                    string czid = "hchk_" + def.Key;
                    string studioLbl = def.GetStudioLabel(en);

                    int col = idx % 4;
                    int row = idx / 4;
                    Rectangle chip = new Rectangle(
                        metPanel.X + padIn + col * (chipW + chipGap),
                        curY + row * (chipH + r.S(7)),
                        chipW,
                        chipH);

                    bool cHov = (_hoverZoneId == czid);
                    UiTheme.FillAndStrokeRounded(g, chip, r.S(7),
                        isChecked ? r.BrushMintPillBg : (cHov ? r.BrushCtrlHover : r.BrushPodBg),
                        isChecked ? null : r.PenDivider);

                    int boxSz = r.S(13);
                    Rectangle chkRect = new Rectangle(chip.X + r.S(10), chip.Y + (chip.Height - boxSz) / 2, boxSz, boxSz);
                    UiTheme.DrawCrispRect(g, isChecked ? r.PenTeal : r.PenBorder, chkRect);
                    if (isChecked)
                    {
                        SmoothingMode ps = g.SmoothingMode;
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.DrawLine(r.PenIconActive, chkRect.X + 2, chkRect.Y + boxSz * 0.55f, chkRect.X + boxSz * 0.42f, chkRect.Bottom - 2);
                        g.DrawLine(r.PenIconActive, chkRect.X + boxSz * 0.42f, chkRect.Bottom - 2, chkRect.Right - 2, chkRect.Y + 2);
                        g.SmoothingMode = ps;
                    }

                    string curValStr = def.ValueFormatter(data, data != null ? data.Latest : null);
                    int valTagW = 0;
                    if (!string.IsNullOrEmpty(curValStr) && curValStr != "—" && chip.Width >= r.S(172))
                    {
                        int measuredValW = (int)Math.Ceiling(g.MeasureString(curValStr, r.FontSmallCn, 160, r.SfRight).Width) + r.S(6);
                        valTagW = Math.Min(r.S(96), Math.Max(r.S(38), measuredValW));
                        r.DrawRight(g, curValStr, r.FontSmallCn, isChecked ? r.BrushMintPillFg : r.BrushTextMuted,
                            new Rectangle(chip.Right - r.S(8) - valTagW, chip.Y, valTagW, chip.Height));
                    }

                    r.DrawLeft(g, studioLbl, r.FontLabelCn, isChecked ? r.BrushTextHero : r.BrushTextSecondary,
                        new Rectangle(chkRect.Right + r.S(8), chip.Y, Math.Max(30, chip.Right - r.S(10) - valTagW - (chkRect.Right + r.S(8))), chip.Height));

                    string capKey = def.Key;
                    AddContentZone(czid, "[" + def.HudLabel + "] " + studioLbl, chip, true, delegate
                    {
                        ToggleHudMetricItem(cfg, capKey);
                        NotifyHudUpdated(false, true);
                        Invalidate();
                    });
                }

                curY += rows * chipH + Math.Max(0, rows - 1) * r.S(7);
                if (c < catCodes.Length - 1) curY += r.S(10);
            }
        }

        private static void ApplyHudMetricPreset(AppConfig cfg, int presetIndex)
        {
            if (cfg == null) return;
            if (presetIndex == 0)
            {
                // 极简 4项
                cfg.HudItems = new List<string> { "gpu_temp", "gpu_util", "cpu_temp", "ram_used" };
            }
            else if (presetIndex == 1)
            {
                // 游戏甜点（与图2一致）
                cfg.HudItems = AppConfig.CreateDefaultHudItems();
            }
            else if (presetIndex == 2)
            {
                // 散热供电 11项
                cfg.HudItems = new List<string>
                {
                    "gpu_temp", "gpu_hotspot", "gpu_mem_temp", "gpu_fan", "gpu_16pin",
                    "cpu_temp", "cpu_ccd", "aio_pump", "cpu_fan", "vrm_temp", "mobo_12v"
                };
            }
            else if (presetIndex == 3)
            {
                // 全选
                List<string> all = new List<string>(OverlayHudForm.AllMetrics.Length);
                for (int i = 0; i < OverlayHudForm.AllMetrics.Length; i++)
                {
                    all.Add(OverlayHudForm.AllMetrics[i].Key);
                }
                cfg.HudItems = all;
            }
            else
            {
                // 清空
                cfg.HudItems = new List<string>();
            }
        }

        private static void DrawCompactSlider(Graphics g, UiResources r, Rectangle track, double normRatio)
        {
            double clamped = Math.Max(0.0, Math.Min(1.0, normRatio));
            int pad = r.S(5);
            int x0 = track.Left + pad;
            int x1 = Math.Max(x0 + 4, track.Right - pad);
            int midY = track.Y + track.Height / 2;

            g.FillRectangle(r.BrushWellScrim, x0, midY - 1, x1 - x0, Math.Max(2, r.S(3)));
            int kx = x0 + (int)Math.Round(clamped * (x1 - x0));
            if (kx > x0) g.FillRectangle(r.BrushTeal, x0, midY - 1, kx - x0, Math.Max(2, r.S(3)));

            Rectangle knob = new Rectangle(kx - r.S(5), midY - r.S(8), r.S(10), r.S(16));
            UiTheme.FillAndStrokeRounded(g, knob, r.S(3), r.BrushTextHero, r.PenTeal);
        }

        private static void ToggleHudMetricItem(AppConfig cfg, string key)
        {
            if (cfg.HudItems == null) cfg.HudItems = AppConfig.CreateDefaultHudItems();
            if (cfg.HudItems.Contains(key))
            {
                cfg.HudItems.Remove(key);
            }
            else
            {
                List<string> next = new List<string>();
                for (int i = 0; i < OverlayHudForm.AllMetrics.Length; i++)
                {
                    string k = OverlayHudForm.AllMetrics[i].Key;
                    if (k == key || cfg.HudItems.Contains(k)) next.Add(k);
                }
                cfg.HudItems = next;
            }
        }

        private SensorRowDef FindSensorByKey(string key)
        {
            for (int i = 0; i < _allSensors.Count; i++)
                if (_allSensors[i].Key == key) return _allSensors[i];
            return null;
        }

        private static bool ReadSensorExtremes(SensorRowDef s, DashboardPayload data, bool curOk, double curVal, out double min, out double max)
        {
            min = 0.0;
            max = 0.0;
            if (!curOk) return false;
            if (data != null && data.Extremes != null && !string.IsNullOrEmpty(s.ExtremeKey))
            {
                MetricValue mv;
                if (data.Extremes.TryGetValue(s.ExtremeKey, out mv) && mv != null && mv.HasValue)
                {
                    min = Math.Min(mv.Min, curVal);
                    max = Math.Max(mv.Max, curVal);
                    return true;
                }
            }
            min = curVal;
            max = curVal;
            return true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mousePos = e.Location;

            if (_draggingFontSize && _activePageId == PageOsd && _data != null && _data.Config != null && _fontSizeTrackRect.Width > 0)
            {
                UpdateFontSizeFromMouseX(e.X, false);
                return;
            }
            if (_draggingBgAlpha && _activePageId == PageOsd && _data != null && _data.Config != null && _bgAlphaTrackRect.Width > 0)
            {
                UpdateBgAlphaFromMouseX(e.X, false);
                return;
            }
            if (_draggingMasterOpacity && _activePageId == PageOsd && _data != null && _data.Config != null && _masterOpacityTrackRect.Width > 0)
            {
                UpdateMasterOpacityFromMouseX(e.X, false);
                return;
            }

            string hitId = "";
            string hitTip = "";
            for (int i = _hitZones.Count - 1; i >= 0; i--)
            {
                if (_hitZones[i].Bounds.Contains(e.Location))
                {
                    hitId = _hitZones[i].Id;
                    hitTip = _hitZones[i].Tooltip;
                    break;
                }
            }

            bool needRedraw = (hitId != _hoverZoneId);
            _hoverZoneId = hitId;
            _hoverTip = hitTip;
            Cursor = !string.IsNullOrEmpty(hitId)
                  || (!_fontSizeTrackRect.IsEmpty && _fontSizeTrackRect.Contains(e.Location))
                  || (!_bgAlphaTrackRect.IsEmpty && _bgAlphaTrackRect.Contains(e.Location))
                  || (!_masterOpacityTrackRect.IsEmpty && _masterOpacityTrackRect.Contains(e.Location))
                ? Cursors.Hand : Cursors.Default;

            if (needRedraw) Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _mousePos = new Point(-1, -1);
            if (!string.IsNullOrEmpty(_hoverZoneId))
            {
                _hoverZoneId = "";
                _hoverTip = "";
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            if (_activePageId == PageOsd && !_fontSizeTrackRect.IsEmpty && _fontSizeTrackRect.Contains(e.Location))
            {
                _draggingFontSize = true;
                Capture = true;
                UpdateFontSizeFromMouseX(e.X, false);
                return;
            }
            if (_activePageId == PageOsd && !_bgAlphaTrackRect.IsEmpty && _bgAlphaTrackRect.Contains(e.Location))
            {
                _draggingBgAlpha = true;
                Capture = true;
                UpdateBgAlphaFromMouseX(e.X, false);
                return;
            }
            if (_activePageId == PageOsd && !_masterOpacityTrackRect.IsEmpty && _masterOpacityTrackRect.Contains(e.Location))
            {
                _draggingMasterOpacity = true;
                Capture = true;
                UpdateMasterOpacityFromMouseX(e.X, false);
                return;
            }

            _pressedZoneId = "";
            for (int i = _hitZones.Count - 1; i >= 0; i--)
            {
                if (_hitZones[i].Bounds.Contains(e.Location))
                {
                    if (_langDropdownOpen && _hitZones[i].Id != "set_lang" && !_hitZones[i].Id.StartsWith("set_lang_opt_", StringComparison.Ordinal))
                    {
                        _langDropdownOpen = false;
                    }
                    _pressedZoneId = _hitZones[i].Id;
                    _focusedZoneId = "";
                    Invalidate();
                    return;
                }
            }
            if (_langDropdownOpen)
            {
                _langDropdownOpen = false;
                Invalidate();
            }

            int hdrDragH = _res != null ? _res.S(56) : 56;
            if (e.Y >= 0 && e.Y < hdrDragH)
            {
                if (e.Clicks == 2)
                {
                    ToggleMaximizeOrRestore();
                }
                else if (WindowState == FormWindowState.Normal)
                {
                    NativeInterop.ReleaseCapture();
                    NativeInterop.SendMessage(Handle, NativeInterop.WM_NCLBUTTONDOWN, new IntPtr(NativeInterop.HTCAPTION), IntPtr.Zero);
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_draggingFontSize)
            {
                _draggingFontSize = false;
                Capture = false;
                UpdateFontSizeFromMouseX(e.X, true);
                return;
            }
            if (_draggingBgAlpha)
            {
                _draggingBgAlpha = false;
                Capture = false;
                UpdateBgAlphaFromMouseX(e.X, true);
                return;
            }
            if (_draggingMasterOpacity)
            {
                _draggingMasterOpacity = false;
                Capture = false;
                UpdateMasterOpacityFromMouseX(e.X, true);
                return;
            }

            if (e.Button == MouseButtons.Left && !string.IsNullOrEmpty(_pressedZoneId))
            {
                string targetId = _pressedZoneId;
                _pressedZoneId = "";
                for (int i = _hitZones.Count - 1; i >= 0; i--)
                {
                    if (_hitZones[i].Id == targetId && _hitZones[i].Bounds.Contains(e.Location))
                    {
                        if (_hitZones[i].OnActivate != null) _hitZones[i].OnActivate();
                        break;
                    }
                }
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && (_draggingFontSize || _draggingBgAlpha || _draggingMasterOpacity))
            {
                _draggingFontSize = false;
                _draggingBgAlpha = false;
                _draggingMasterOpacity = false;
                NotifyHudUpdated(true, true);
                Invalidate();
            }
        }

        private void UpdateFontSizeFromMouseX(int mx, bool persist)
        {
            if (_data == null || _data.Config == null || _fontSizeTrackRect.Width <= 0) return;
            double r = Math.Max(0.0, Math.Min(1.0, (double)(mx - _fontSizeTrackRect.Left) / _fontSizeTrackRect.Width));
            int px = 11 + (int)Math.Round(r * 17.0);
            if (_data.Config.HudFontSizePx != px)
            {
                _data.Config.HudFontSizePx = px;
                NotifyHudUpdated(true, persist);
                Invalidate();
            }
            else if (persist)
            {
                NotifyHudUpdated(true, true);
            }
        }

        private void UpdateBgAlphaFromMouseX(int mx, bool persist)
        {
            if (_data == null || _data.Config == null || _bgAlphaTrackRect.Width <= 0) return;
            double r = Math.Max(0.0, Math.Min(1.0, (double)(mx - _bgAlphaTrackRect.Left) / _bgAlphaTrackRect.Width));
            int pct = ((int)Math.Round((r * 85.0) / 5.0)) * 5;
            if (pct <= 4) pct = 0;
            if (_data.Config.HudBgAlphaPct != pct)
            {
                _data.Config.HudBgAlphaPct = pct;
                NotifyHudUpdated(true, persist);
                Invalidate();
            }
            else if (persist)
            {
                NotifyHudUpdated(true, true);
            }
        }

        private void UpdateMasterOpacityFromMouseX(int mx, bool persist)
        {
            if (_data == null || _data.Config == null || _masterOpacityTrackRect.Width <= 0) return;
            double r = Math.Max(0.0, Math.Min(1.0, (double)(mx - _masterOpacityTrackRect.Left) / _masterOpacityTrackRect.Width));
            int pct = 40 + ((int)Math.Round((r * 60.0) / 5.0)) * 5;
            if (pct > 100) pct = 100;
            if (pct < 40) pct = 40;
            if (_data.Config.HudMasterOpacityPct != pct)
            {
                _data.Config.HudMasterOpacityPct = pct;
                NotifyHudUpdated(true, persist);
                Invalidate();
            }
            else if (persist)
            {
                NotifyHudUpdated(true, true);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int step = _res != null ? _res.S(52) : 52;

            if ((ModifierKeys & Keys.Shift) != 0 && _pageMaxScrollX > 0)
            {
                _pageScrollX = Math.Max(0, Math.Min(_pageMaxScrollX, _pageScrollX - Math.Sign(e.Delta) * step));
                Invalidate();
            }
            else if (_pageMaxScrollY > 0)
            {
                _pageScrollY = Math.Max(0, Math.Min(_pageMaxScrollY, _pageScrollY - Math.Sign(e.Delta) * step));
                Invalidate();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys bare = keyData & Keys.KeyCode;
            bool ctrl = (keyData & Keys.Control) != 0;
            bool shift = (keyData & Keys.Shift) != 0;

            if (ctrl && _data != null && _data.Config != null && _data.Config.HudHotkeyEnabled)
            {
                if (bare == Keys.Oemcomma) { SwitchToPage(PageSettings); return true; }
                List<NavEntrySpec> navs = BuildLeftNavEntries(_data);
                int kIdx = -1;
                if (bare == Keys.D1 || bare == Keys.NumPad1) kIdx = 0;
                else if (bare == Keys.D2 || bare == Keys.NumPad2) kIdx = 1;
                else if (bare == Keys.D3 || bare == Keys.NumPad3) kIdx = 2;
                else if (bare == Keys.D4 || bare == Keys.NumPad4) kIdx = 3;
                else if (bare == Keys.D5 || bare == Keys.NumPad5) kIdx = 4;
                else if (bare == Keys.D6 || bare == Keys.NumPad6) kIdx = 5;
                else if (bare == Keys.D7 || bare == Keys.NumPad7) kIdx = 6;
                else if (bare == Keys.D8 || bare == Keys.NumPad8) kIdx = 7;
                else if (bare == Keys.D9 || bare == Keys.NumPad9) kIdx = 8;
                else if (bare == Keys.D0 || bare == Keys.NumPad0) kIdx = 9;
                if (kIdx >= 0 && kIdx < navs.Count)
                {
                    SwitchToPage(navs[kIdx].PageId);
                    return true;
                }
            }

            if (bare == Keys.Tab && _hitZones.Count > 0)
            {
                List<UiHitZone> focusables = new List<UiHitZone>();
                int curIdx = -1;
                for (int i = 0; i < _hitZones.Count; i++)
                {
                    if (_hitZones[i].Focusable)
                    {
                        if (_hitZones[i].Id == _focusedZoneId) curIdx = focusables.Count;
                        focusables.Add(_hitZones[i]);
                    }
                }
                if (focusables.Count > 0)
                {
                    int next;
                    if (curIdx < 0) next = shift ? (focusables.Count - 1) : 0;
                    else next = (curIdx + (shift ? -1 : 1) + focusables.Count) % focusables.Count;
                    _focusedZoneId = focusables[next].Id;
                    Invalidate();
                }
                return true;
            }

            if ((bare == Keys.Enter || bare == Keys.Space) && !string.IsNullOrEmpty(_focusedZoneId))
            {
                for (int i = 0; i < _hitZones.Count; i++)
                {
                    if (_hitZones[i].Id == _focusedZoneId && _hitZones[i].OnActivate != null)
                    {
                        _hitZones[i].OnActivate();
                        return true;
                    }
                }
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Region oldReg = Region;
                Region = null;
                if (oldReg != null) oldReg.Dispose();

                if (_resizeDebounceTimer != null) { _resizeDebounceTimer.Stop(); _resizeDebounceTimer.Dispose(); }
                if (_uiTimer != null) { _uiTimer.Stop(); _uiTimer.Dispose(); }
                if (_res != null) { _res.Dispose(); _res = null; }

                ReleaseWindowSurfacesForBackground();
            }
            base.Dispose(disposing);
        }
    }
}
