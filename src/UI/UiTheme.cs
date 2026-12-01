using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace PulseGuard
{
    internal struct CardMetricRow
    {
        public string Label;
        public string Value;
        public Brush ValueBrush;

        public CardMetricRow(string label, string value, Brush valueBrush)
        {
            Label = label;
            Value = value;
            ValueBrush = valueBrush;
        }
    }

    internal static class UiTheme
    {
        // ==================== Dual Vector Theme Modes (Dark & Light · Zero Imported Wallpapers) ====================
        public static readonly string[] DarkBackdropKeys = new string[]
        {
            "Dark", "Aurora", "Midnight", "Obsidian", "MatteDark"
        };

        public static readonly string[] LightBackdropKeys = new string[]
        {
            "Light", "Glacier", "CloudSilk", "MistJade", "MatteLight"
        };

        public static readonly string[] AllBackdropKeys = new string[]
        {
            "Dark", "Light",
            "Aurora", "Midnight", "Obsidian", "MatteDark",
            "Glacier", "CloudSilk", "MistJade", "MatteLight"
        };

        public static bool IsLightTheme(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < LightBackdropKeys.Length; i++)
            {
                if (string.Equals(key, LightBackdropKeys[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsValidBackdropKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < AllBackdropKeys.Length; i++)
            {
                if (string.Equals(key, AllBackdropKeys[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static string GetThemeShortName(string key)
        {
            return IsLightTheme(key) ? "亮色" : "暗色";
        }

        public static string GetThemeFullLabel(string key)
        {
            return IsLightTheme(key) ? "明亮模式 · 专属矢量背景" : "暗色模式 · 专属矢量背景";
        }

        public static string NextWallpaperInSameMode(string cur)
        {
            return IsLightTheme(cur) ? "Light" : "Dark";
        }

        public static bool QuerySystemAppsUseLightTheme()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val != null)
                        {
                            return Convert.ToInt32(val) != 0;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static string ResolveEffectiveThemeKey(AppConfig cfg)
        {
            if (cfg == null) return "Dark";
            if (cfg.ThemeFollowSystem)
            {
                return QuerySystemAppsUseLightTheme() ? "Light" : "Dark";
            }
            return IsLightTheme(cfg.BackdropTheme) ? "Light" : "Dark";
        }

        // Default Dark Palette Static Constants (MSI-Center Deep Cosmic Slate + Clean Crisp Contrast)
        public static readonly Color OuterFrameBg = Color.FromArgb(0x0D, 0x10, 0x1C);
        public static readonly Color ChassisBg = Color.FromArgb(0x11, 0x14, 0x24);
        public static readonly Color WellBg = Color.FromArgb(0x0E, 0x12, 0x20);
        public static readonly Color PodBg = Color.FromArgb(0x19, 0x1F, 0x32);
        public static readonly Color HeaderHoverBg = Color.FromArgb(0x23, 0x2B, 0x42);
        public static readonly Color CrestFill = Color.FromArgb(0x1B, 0x22, 0x36);
        public static readonly Color GroupRowBg = Color.FromArgb(0x1D, 0x24, 0x38);

        public static readonly Color ChromeScrim = Color.FromArgb(234, 13, 16, 28);
        public static readonly Color CardScrim = Color.FromArgb(215, 22, 27, 44);
        public static readonly Color WellScrim = Color.FromArgb(195, 16, 20, 34);

        public static readonly Color TableRowOdd = Color.FromArgb(40, 24, 30, 48);
        public static readonly Color TableRowEven = Color.FromArgb(95, 30, 38, 58);
        public static readonly Color CtrlNormal = Color.FromArgb(205, 0x1D, 0x24, 0x38);
        public static readonly Color CtrlHover = Color.FromArgb(220, 0x26, 0x30, 0x4A);
        public static readonly Color CtrlActive = Color.FromArgb(228, 0x1E, 0x32, 0x56);
        public static readonly Color CloseHoverBg = Color.FromArgb(0xDC, 0x35, 0x45);

        public static readonly Color Border = Color.FromArgb(0x2A, 0x33, 0x4A);
        public static readonly Color Divider = Color.FromArgb(0x22, 0x2A, 0x3E);
        public static readonly Color BevelDark = Color.FromArgb(0x0A, 0x0D, 0x16);
        public static readonly Color BadgeBg = Color.FromArgb(220, 0x18, 0x20, 0x32);
        public static readonly Color BadgeBorder = Color.FromArgb(0x2E, 0x3A, 0x52);

        public static readonly Color TextHero = Color.FromArgb(0xF8, 0xFA, 0xFC);
        public static readonly Color TextPrimary = Color.FromArgb(0xE2, 0xE8, 0xF0);
        public static readonly Color TextSecondary = Color.FromArgb(0x94, 0xA3, 0xB8);
        public static readonly Color TextMuted = Color.FromArgb(0x64, 0x74, 0x8B);
        public static readonly Color TextDisabled = Color.FromArgb(0x47, 0x55, 0x69);

        public static readonly Color ZoneSafeLit = Color.FromArgb(0x3B, 0x76, 0xF6);
        public static readonly Color ZoneSafeDim = Color.FromArgb(0x24, 0x2B, 0x3E);
        public static readonly Color ZoneWorkLit = Color.FromArgb(0xF5, 0x9E, 0x0B);
        public static readonly Color ZoneWorkDim = Color.FromArgb(0x42, 0x34, 0x22);
        public static readonly Color ZoneRedLit = Color.FromArgb(0xF4, 0x3F, 0x5E);
        public static readonly Color ZoneRedDim = Color.FromArgb(0x48, 0x24, 0x30);

        public static readonly Color AccentCyan = Color.FromArgb(0x22, 0xD3, 0xEE);
        public static readonly Color AccentCyanDim = Color.FromArgb(0x1E, 0x32, 0x46);
        public static readonly Color AccentTeal = Color.FromArgb(0x20, 0xC9, 0x97);
        public static readonly Color FocusOutline = Color.FromArgb(0x60, 0xA5, 0xFA);
        public static readonly Color AccentViolet = Color.FromArgb(0x8B, 0x5C, 0xF6);
        public static readonly Color StatusOk = Color.FromArgb(0x10, 0xB9, 0x81);
        public static readonly Color StatusWarn = ZoneWorkLit;
        public static readonly Color StatusDanger = ZoneRedLit;
        public static readonly Color StatusSleep = Color.FromArgb(0x81, 0x8C, 0xF8);

        public static readonly Color WindowBg = ChassisBg;
        public static readonly Color AccentGpu = AccentTeal;

        // ==================== Crisp Native Typography (MSI Center / Windows 11 Segoe UI Variable + YaHei UI) ====================
        private static Font TryCreateFontChain(string[] families, float px, FontStyle style)
        {
            for (int i = 0; i < families.Length; i++)
            {
                try
                {
                    Font f = new Font(families[i], px, style, GraphicsUnit.Pixel);
                    if (string.Equals(f.Name, families[i], StringComparison.OrdinalIgnoreCase))
                        return f;
                    f.Dispose();
                }
                catch { }
            }
            return new Font("Segoe UI", px, style, GraphicsUnit.Pixel);
        }

        public static Font CreateDialHeroFont(float pxSize)
        {
            float px = Math.Max(18f, (float)Math.Round(pxSize));
            return TryCreateFontChain(
                new string[] { "Segoe UI Variable Display", "Microsoft YaHei UI", "Segoe UI" },
                px, FontStyle.Bold);
        }

        public static Font CreateMonoDataFont(float pxSize, bool bold)
        {
            float px = Math.Max(12f, (float)Math.Round(pxSize));
            return CreateEnglishTextFont(px, bold);
        }

        public static Font CreateLatinNumFont(float pxSize, bool semibold)
        {
            float px = Math.Max(12f, (float)Math.Round(pxSize));
            return CreateEnglishTextFont(px, semibold);
        }

        public static Font CreateEnglishDisplayFont(float pxSize, bool bold)
        {
            float px = Math.Max(14f, (float)Math.Round(pxSize));
            if (bold)
            {
                return TryCreateFontChain(
                    new string[] { "Segoe UI Variable Display", "Microsoft YaHei UI", "Segoe UI" },
                    px, FontStyle.Bold);
            }
            return TryCreateFontChain(
                new string[] { "Segoe UI Variable Display Semib", "Segoe UI Variable Display", "Segoe UI Semibold", "Segoe UI" },
                px, FontStyle.Regular);
        }

        public static Font CreateEnglishTextFont(float pxSize, bool semibold)
        {
            float px = Math.Max(11.5f, (float)Math.Round(pxSize));
            if (semibold)
            {
                return TryCreateFontChain(
                    new string[] { "Segoe UI Variable Text Semibold", "Segoe UI Semibold", "Microsoft YaHei UI" },
                    px, FontStyle.Regular);
            }
            return TryCreateFontChain(
                new string[] { "Segoe UI Variable Text", "Microsoft YaHei UI", "Segoe UI" },
                px, FontStyle.Regular);
        }

        public static Font CreateChineseUiFont(float pxSize, bool bold)
        {
            float px = Math.Max(12f, (float)Math.Round(pxSize));
            // Only apply GDI+ Bold at large title sizes (>= 17px) where AntiAliasGridFit keeps CJK counters open and crisp;
            // keep body/row text in native TrueType-hinted Microsoft YaHei UI Regular to prevent stroke smudging!
            FontStyle style = (bold && px >= 17f) ? FontStyle.Bold : FontStyle.Regular;
            try
            {
                return new Font("Microsoft YaHei UI", px, style, GraphicsUnit.Pixel);
            }
            catch
            {
                return new Font("Segoe UI", px, style, GraphicsUnit.Pixel);
            }
        }

        // ==================== Smooth Rounded & Geometric Primitives ====================
        public static GraphicsPath CreateRoundedPath(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int w = Math.Max(1, r.Width - 1);
            int h = Math.Max(1, r.Height - 1);
            int d = Math.Min(Math.Min(w, h), Math.Max(0, radius * 2));
            if (d <= 2)
            {
                p.AddRectangle(new Rectangle(r.X, r.Y, w, h));
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180f, 90f);
            p.AddArc(r.X + w - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.X + w - d, r.Y + h - d, d, d, 0f, 90f);
            p.AddArc(r.X, r.Y + h - d, d, d, 90f, 90f);
            p.CloseFigure();
            return p;
        }

        public static void FillAndStrokeRounded(Graphics g, Rectangle r, int radius, Brush fill, Pen border)
        {
            if (r.Width <= 2 || r.Height <= 2) return;
            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = CreateRoundedPath(r, radius))
            {
                if (fill != null) g.FillPath(fill, path);
                if (border != null) g.DrawPath(border, path);
            }
            g.SmoothingMode = prev;
        }

        public static GraphicsPath CreateChamferPath(Rectangle r, int cut)
        {
            return CreateRoundedPath(r, cut);
        }

        public static void FillAndStrokeChamfer(Graphics g, Rectangle r, int cut, Brush fill, Pen border)
        {
            FillAndStrokeRounded(g, r, cut, fill, border);
        }

        public static void DrawHLine(Graphics g, Pen pen, int x1, int x2, int y)
        {
            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            g.DrawLine(pen, x1, y, x2, y);
            g.SmoothingMode = prev;
        }

        public static void DrawVLine(Graphics g, Pen pen, int x, int y1, int y2)
        {
            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            g.DrawLine(pen, x, y1, x, y2);
            g.SmoothingMode = prev;
        }

        public static void DrawCrispRect(Graphics g, Pen pen, Rectangle r)
        {
            if (r.Width <= 1 || r.Height <= 1) return;
            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            g.SmoothingMode = prev;
        }

        // ==================== v6.0 Refined Glassmorphic Home Cards (2x3 Grid) ====================
        public static int GetCardInstrumentSplitX(UiResources res, Rectangle card)
        {
            int ideal = card.Width < res.S(460) ? (int)(card.Width * 0.385f) : res.S(192);
            int maxAllowed = card.Width - res.S(230);
            return card.X + Math.Max(res.S(150), Math.Min(ideal, maxAllowed));
        }

        public static void DrawHorizontalCardChrome(
            Graphics g,
            UiResources res,
            Rectangle card,
            bool hovered,
            HardwareIconKind icon,
            Color iconAccent,
            string title,
            string rightSubTag)
        {
            int rad = res.S(11);
            FillAndStrokeRounded(g, card, rad, res.BrushCardScrim, hovered ? res.PenTeal : res.PenBorder);
            if (!hovered)
            {
                DrawHLine(g, res.PenCardTopHighlight, card.Left + rad, card.Right - rad, card.Y + 1);
            }

            int hdrH = res.S(38);
            int badgeSz = res.S(26);
            Rectangle badgeRect = new Rectangle(card.X + res.S(13), card.Y + (hdrH - badgeSz) / 2 + res.S(1), badgeSz, badgeSz);
            using (SolidBrush tintBr = new SolidBrush(Color.FromArgb(res.IsLight ? 28 : 40, iconAccent)))
            {
                FillAndStrokeRounded(g, badgeRect, res.S(6), tintBr, null);
            }
            int icPad = res.S(4);
            Rectangle iconBox = new Rectangle(badgeRect.X + icPad, badgeRect.Y + icPad, badgeSz - icPad * 2, badgeSz - icPad * 2);
            HardwareVectorIcons.Draw(g, icon, iconBox, iconAccent);

            int rightTagW = 0;
            if (!string.IsNullOrEmpty(rightSubTag))
            {
                SizeF tagSz = g.MeasureString(rightSubTag, res.FontSmallCn, 400, res.SfRight);
                rightTagW = Math.Min((int)(card.Width * 0.44f), (int)Math.Ceiling(tagSz.Width) + res.S(6));
                Rectangle tagRect = new Rectangle(card.Right - res.S(14) - rightTagW, card.Y + res.S(3), rightTagW, hdrH - res.S(4));
                res.DrawRight(g, rightSubTag, res.FontSmallCn, res.BrushTextMuted, tagRect);
            }

            int titleX = badgeRect.Right + res.S(8);
            int titleW = Math.Max(40, card.Right - res.S(14) - rightTagW - titleX);
            res.DrawLeft(g, title, res.FontCardTitleCn, res.BrushTextHero,
                new Rectangle(titleX, card.Y + res.S(3), titleW, hdrH - res.S(4)));

            DrawHLine(g, res.PenDivider, card.Left + res.S(13), card.Right - res.S(13), card.Y + hdrH);
        }

        public static void DrawCardRightMetricsAndFooter(
            Graphics g,
            UiResources res,
            Rectangle card,
            int splitX,
            CardMetricRow[] rows,
            string footerText,
            Brush footerDotBrush,
            bool footerHighlight)
        {
            int hdrH = res.S(38);
            DrawVLine(g, res.PenDivider, splitX, card.Y + hdrH + res.S(10), card.Bottom - res.S(10));

            int rx = splitX + res.S(13);
            int rw = Math.Max(60, card.Right - res.S(13) - rx);

            int footerH = res.S(26);
            int footerY = card.Bottom - footerH - res.S(9);
            int rowsTop = card.Y + hdrH + res.S(6);
            int rowsAvailH = Math.Max(52, footerY - res.S(5) - rowsTop);
            int count = (rows != null && rows.Length > 0) ? Math.Min(3, rows.Length) : 3;
            int stepH = rowsAvailH / count;

            if (rows != null)
            {
                for (int i = 0; i < count; i++)
                {
                    int ry = rowsTop + i * stepH;
                    string lbl = rows[i].Label ?? "";
                    string val = rows[i].Value ?? "—";
                    Brush vBr = rows[i].ValueBrush ?? res.BrushTextHero;
                    Font vFont = HasCjk(val) ? res.FontLabelBoldCn : res.FontPodValueMono;

                    SizeF valSz = g.MeasureString(val, vFont, rw, res.SfRight);
                    int valW = Math.Min((int)(rw * 0.68f), (int)Math.Ceiling(valSz.Width) + res.S(4));
                    int lblW = Math.Max(28, rw - valW - res.S(4));

                    res.DrawLeft(g, lbl, res.FontLabelCn, res.BrushTextSecondary, new Rectangle(rx, ry, lblW, stepH));
                    res.DrawRight(g, val, vFont, vBr, new Rectangle(rx + rw - valW, ry, valW, stepH));

                    if (i + 1 < count)
                    {
                        DrawHLine(g, res.PenDivider, rx, rx + rw, ry + stepH - 1);
                    }
                }
            }

            Rectangle footRect = new Rectangle(rx, footerY, rw, footerH);
            Brush pillBg = footerDotBrush == res.BrushDanger ? res.BrushSoftDanger
                         : (footerDotBrush == res.BrushWarn ? res.BrushSoftWarn
                         : (footerHighlight ? res.BrushSoftTeal : res.BrushWellScrim));
            FillAndStrokeRounded(g, footRect, res.S(6), pillBg, null);

            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float dotR = res.Sf(3.1f);
            float dotCx = footRect.X + res.Sf(10f);
            float dotCy = footRect.Y + footRect.Height * 0.5f;
            g.FillEllipse(footerDotBrush ?? res.BrushTeal, dotCx - dotR, dotCy - dotR, dotR * 2f, dotR * 2f);
            g.SmoothingMode = prev;

            Rectangle footTxtRect = new Rectangle(footRect.X + res.S(18), footRect.Y, Math.Max(20, footRect.Width - res.S(22)), footRect.Height);
            Brush footTxtBr = footerDotBrush == res.BrushDanger ? res.BrushDanger
                            : (footerDotBrush == res.BrushWarn ? res.BrushWarn
                            : (footerHighlight ? res.BrushTeal : res.BrushTextSecondary));
            res.DrawLeft(g, footerText ?? "", res.FontSmallCn, footTxtBr, footTxtRect);
        }

        private static void DrawCenteredHeroAndUnit(
            Graphics g,
            UiResources res,
            float cx,
            float cy,
            float maxInnerWidth,
            string mainVal,
            string unitStr,
            Brush valBrush,
            Rectangle bottomCaptionBand,
            string bottomMouthText)
        {
            string vTxt = string.IsNullOrEmpty(mainVal) ? "—" : mainVal;
            Font heroFont = vTxt.Length >= 5 ? res.FontDialHeroCompact : res.FontDialHero;

            SizeF vSz = g.MeasureString(vTxt, heroFont, 300, res.SfLeft);
            SizeF uSz = string.IsNullOrEmpty(unitStr) ? SizeF.Empty : g.MeasureString(unitStr, res.FontUnitEn, 120, res.SfLeft);
            float gap = string.IsNullOrEmpty(unitStr) ? 0f : res.Sf(2.0f);
            float totalW = vSz.Width + gap + uSz.Width;

            if (totalW > maxInnerWidth && heroFont != res.FontDialHeroCompact)
            {
                heroFont = res.FontDialHeroCompact;
                vSz = g.MeasureString(vTxt, heroFont, 300, res.SfLeft);
                totalW = vSz.Width + gap + uSz.Width;
            }

            float startX = cx - totalW * 0.5f;
            int boxH = (int)Math.Ceiling(vSz.Height) + res.S(2);
            int topY = (int)Math.Round(cy - boxH * 0.5f + res.Sf(1.5f));

            Rectangle valBox = new Rectangle((int)Math.Round(startX), topY, (int)Math.Ceiling(vSz.Width) + res.S(4), boxH);
            res.DrawSmoothText(g, vTxt, heroFont, valBrush ?? res.BrushTextHero, valBox, res.SfLeft, true);

            if (!string.IsNullOrEmpty(unitStr))
            {
                int uH = (int)Math.Ceiling(uSz.Height) + res.S(2);
                int uY = topY + boxH - uH - res.S(3);
                Rectangle unitBox = new Rectangle((int)Math.Round(startX + vSz.Width + gap), uY, (int)Math.Ceiling(uSz.Width) + res.S(4), uH);
                res.DrawLeft(g, unitStr, res.FontUnitEn, res.BrushTextMuted, unitBox);
            }

            if (!string.IsNullOrEmpty(bottomMouthText) && bottomCaptionBand.Width > 20 && bottomCaptionBand.Height > 10)
            {
                Font mFont = HasCjk(bottomMouthText) ? res.FontSmallCn : res.FontDialScale;
                res.DrawCenter(g, bottomMouthText, mFont, res.BrushTextMuted, bottomCaptionBand);
            }
        }

        private static void ComputeDialPlacement(
            UiResources res,
            Rectangle card,
            int splitX,
            out float cx,
            out float cy,
            out float rRing,
            out Rectangle captionBand)
        {
            int hdrH = res.S(38);
            int dialLeft = card.X + res.S(6);
            int dialW = Math.Max(76, splitX - dialLeft - res.S(4));
            int captionH = res.S(21);
            int captionY = card.Bottom - captionH - res.S(7);
            captionBand = new Rectangle(dialLeft + res.S(4), captionY, Math.Max(40, dialW - res.S(8)), captionH);

            int availTop = card.Y + hdrH + res.S(6);
            int availH = Math.Max(66, captionY - res.S(2) - availTop);

            cx = dialLeft + dialW * 0.5f;
            float maxR = Math.Min(dialW * 0.5f - res.Sf(10f), (availH - res.Sf(6f)) / 1.72f);
            rRing = Math.Max(res.Sf(37f), Math.Min(res.Sf(50f), maxR));
            float usedSpan = 1.71f * rRing;
            float topEdge = availTop + res.Sf(3f) + Math.Max(0f, (availH - res.Sf(6f) - usedSpan) * 0.5f);
            cy = topEdge + rRing;
        }

        // ==================== Modern Clean Arc Gauge Card (Adaptive Dark & Light) ====================
        public static void DrawHorizontalSpeedometerCard(
            Graphics g,
            UiResources res,
            Rectangle card,
            bool hovered,
            HardwareIconKind icon,
            Color iconAccent,
            string title,
            string rightSubTag,
            double currentVal,
            bool hasValidValue,
            double maxScale,
            double zone1EndRatio,
            double zone2EndRatio,
            string[] fiveMajorLabels,
            string formattedMainVal,
            string unitStr,
            string bottomMouthText,
            CardMetricRow[] rows,
            string footerText,
            Brush footerDotBrush,
            bool footerHighlight)
        {
            DrawHorizontalCardChrome(g, res, card, hovered, icon, iconAccent, title, rightSubTag);
            int splitX = GetCardInstrumentSplitX(res, card);
            DrawCardRightMetricsAndFooter(g, res, card, splitX, rows, footerText, footerDotBrush, footerHighlight);

            float cx, cy, rArc;
            Rectangle captionBand;
            ComputeDialPlacement(res, card, splitX, out cx, out cy, out rArc, out captionBand);
            float strokeW = Math.Max(5.2f, res.Sf(6.8f));

            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float rDisc = rArc - strokeW * 0.55f;
            if (rDisc > 14f)
            {
                RectangleF discBox = new RectangleF(cx - rDisc, cy - rDisc, rDisc * 2f, rDisc * 2f);
                g.FillEllipse(res.BrushDialFace, discBox);
            }

            const float startDeg = 135f;
            const float totalSweep = 270f;
            const float gapHalf = 1.6f;

            float z1EndDeg = startDeg + (float)(zone1EndRatio * totalSweep);
            float z2EndDeg = startDeg + (float)(zone2EndRatio * totalSweep);
            float endDeg = startDeg + totalSweep;

            RectangleF arcBox = new RectangleF(cx - rArc, cy - rArc, rArc * 2f, rArc * 2f);
            DrawArcSegmentSafe(g, res.PenZoneSafeDim, arcBox, startDeg, (z1EndDeg - gapHalf) - startDeg);
            DrawArcSegmentSafe(g, res.PenZoneWorkDim, arcBox, z1EndDeg + gapHalf, (z2EndDeg - gapHalf) - (z1EndDeg + gapHalf));
            DrawArcSegmentSafe(g, res.PenZoneRedDim, arcBox, z2EndDeg + gapHalf, endDeg - (z2EndDeg + gapHalf));

            double normRatio = (hasValidValue && maxScale > 0.0) ? Math.Max(0.0, Math.Min(1.0, currentVal / maxScale)) : 0.0;
            float valDeg = startDeg + (float)(normRatio * totalSweep);

            if (hasValidValue && normRatio > 0.003)
            {
                Color activeCol = normRatio >= zone2EndRatio ? res.ColorDanger
                                : (normRatio >= zone1EndRatio ? res.ColorWarn : res.ColorTeal);
                using (Pen litPen = new Pen(activeCol, strokeW))
                {
                    litPen.StartCap = LineCap.Round;
                    litPen.EndCap = LineCap.Round;
                    g.DrawArc(litPen, arcBox, startDeg, (float)(normRatio * totalSweep));
                }
            }

            for (int t = 0; t <= 8; t++)
            {
                float deg = startDeg + (totalSweep * t) / 8f;
                bool major = (t % 2 == 0);
                DrawRadialTick(g, major ? res.PenTickMajor : res.PenTickMinor,
                    cx, cy, rArc + strokeW * 0.62f, rArc + strokeW * 0.62f + (major ? res.Sf(3.4f) : res.Sf(1.8f)), deg);
            }

            g.SmoothingMode = prev;

            Brush valBrush = res.BrushTextHero;
            if (hasValidValue)
            {
                if (normRatio >= zone2EndRatio) valBrush = res.BrushDanger;
                else if (normRatio >= zone1EndRatio) valBrush = res.BrushWarn;
            }
            DrawCenteredHeroAndUnit(g, res, cx, cy, (rArc - strokeW) * 1.74f, formattedMainVal, unitStr, valBrush, captionBand, bottomMouthText);
        }

        // ==================== Capacity / Score Progress Ring Card ====================
        public static void DrawHorizontalRingCard(
            Graphics g,
            UiResources res,
            Rectangle card,
            bool hovered,
            HardwareIconKind icon,
            Color iconAccent,
            string title,
            string rightSubTag,
            double ratioZeroToOne,
            bool hasValidValue,
            Color activeRingColor,
            string formattedMainVal,
            string unitStr,
            string bottomMouthText,
            CardMetricRow[] rows,
            string footerText,
            Brush footerDotBrush,
            bool footerHighlight)
        {
            DrawHorizontalCardChrome(g, res, card, hovered, icon, iconAccent, title, rightSubTag);
            int splitX = GetCardInstrumentSplitX(res, card);
            DrawCardRightMetricsAndFooter(g, res, card, splitX, rows, footerText, footerDotBrush, footerHighlight);

            float cx, cy, rRing;
            Rectangle captionBand;
            ComputeDialPlacement(res, card, splitX, out cx, out cy, out rRing, out captionBand);
            float strokeW = Math.Max(5.8f, res.Sf(7.4f));

            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float rDisc = rRing - strokeW * 0.55f;
            if (rDisc > 14f)
            {
                g.FillEllipse(res.BrushDialFace, cx - rDisc, cy - rDisc, rDisc * 2f, rDisc * 2f);
            }

            RectangleF ringBox = new RectangleF(cx - rRing, cy - rRing, rRing * 2f, rRing * 2f);
            const float startDeg = 135f;
            const float sweepMax = 270f;

            using (Pen dimPen = new Pen(res.ColorTrackDim, strokeW))
            {
                dimPen.StartCap = LineCap.Round;
                dimPen.EndCap = LineCap.Round;
                g.DrawArc(dimPen, ringBox, startDeg, sweepMax);
            }

            if (hasValidValue && ratioZeroToOne > 0.005)
            {
                double clamped = Math.Max(0.0, Math.Min(1.0, ratioZeroToOne));
                using (Pen litPen = new Pen(activeRingColor, strokeW))
                {
                    litPen.StartCap = LineCap.Round;
                    litPen.EndCap = LineCap.Round;
                    g.DrawArc(litPen, ringBox, startDeg, (float)(clamped * sweepMax));
                }
            }
            g.SmoothingMode = prev;

            Brush heroBr = res.BrushTextHero;
            if (hasValidValue)
            {
                if (activeRingColor == res.ColorDanger) heroBr = res.BrushDanger;
                else if (activeRingColor == res.ColorWarn) heroBr = res.BrushWarn;
            }
            DrawCenteredHeroAndUnit(g, res, cx, cy, (rRing - strokeW) * 1.75f, formattedMainVal, unitStr, heroBr, captionBand, bottomMouthText);
        }

        // ==================== Concentric Dual-Tachometer Cooler Card ====================
        public static void DrawHorizontalDualRingCard(
            Graphics g,
            UiResources res,
            Rectangle card,
            bool hovered,
            HardwareIconKind icon,
            Color iconAccent,
            string title,
            string rightSubTag,
            bool hasOuter,
            int outerRpm,
            int outerMaxRpm,
            bool outerAlert,
            bool hasInner,
            int innerRpm,
            int innerMaxRpm,
            bool innerAlert,
            string formattedMainVal,
            string unitStr,
            string bottomMouthText,
            CardMetricRow[] rows,
            string footerText,
            Brush footerDotBrush,
            bool footerHighlight)
        {
            DrawHorizontalCardChrome(g, res, card, hovered, icon, iconAccent, title, rightSubTag);
            int splitX = GetCardInstrumentSplitX(res, card);
            DrawCardRightMetricsAndFooter(g, res, card, splitX, rows, footerText, footerDotBrush, footerHighlight);

            float cx, cy, rOuter;
            Rectangle captionBand;
            ComputeDialPlacement(res, card, splitX, out cx, out cy, out rOuter, out captionBand);
            float outerW = Math.Max(4.8f, res.Sf(6.4f));
            float innerW = Math.Max(4.0f, res.Sf(5.4f));
            float rInner = rOuter - outerW * 0.5f - innerW * 0.5f - res.Sf(4.0f);

            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float rDisc = rInner - innerW * 0.55f;
            if (rDisc > 12f)
            {
                g.FillEllipse(res.BrushDialFace, cx - rDisc, cy - rDisc, rDisc * 2f, rDisc * 2f);
            }

            const float startDeg = 135f;
            const float sweepMax = 270f;
            RectangleF outBox = new RectangleF(cx - rOuter, cy - rOuter, rOuter * 2f, rOuter * 2f);
            RectangleF inBox = new RectangleF(cx - rInner, cy - rInner, rInner * 2f, rInner * 2f);

            using (Pen pOutDim = new Pen(res.ColorTrackDim, outerW))
            using (Pen pInDim = new Pen(res.ColorTrackSubDim, innerW))
            {
                pOutDim.StartCap = LineCap.Round; pOutDim.EndCap = LineCap.Round;
                pInDim.StartCap = LineCap.Round; pInDim.EndCap = LineCap.Round;
                g.DrawArc(pOutDim, outBox, startDeg, sweepMax);
                g.DrawArc(pInDim, inBox, startDeg, sweepMax);
            }

            if (hasOuter && outerRpm > 0 && outerMaxRpm > 0)
            {
                double r1 = Math.Max(0.02, Math.Min(1.0, (double)outerRpm / outerMaxRpm));
                using (Pen pOutLit = new Pen(outerAlert ? res.ColorDanger : res.ColorTeal, outerW))
                {
                    pOutLit.StartCap = LineCap.Round; pOutLit.EndCap = LineCap.Round;
                    g.DrawArc(pOutLit, outBox, startDeg, (float)(r1 * sweepMax));
                }
            }

            if (hasInner && innerRpm > 0 && innerMaxRpm > 0)
            {
                double r2 = Math.Max(0.02, Math.Min(1.0, (double)innerRpm / innerMaxRpm));
                using (Pen pInLit = new Pen(innerAlert ? res.ColorDanger : res.ColorCyan, innerW))
                {
                    pInLit.StartCap = LineCap.Round; pInLit.EndCap = LineCap.Round;
                    g.DrawArc(pInLit, inBox, startDeg, (float)(r2 * sweepMax));
                }
            }

            g.SmoothingMode = prev;

            Brush mainBr = (outerAlert || innerAlert) ? res.BrushDanger : res.BrushTextHero;
            DrawCenteredHeroAndUnit(g, res, cx, cy, (rInner - innerW) * 1.84f, formattedMainVal, unitStr, mainBr, captionBand, bottomMouthText);
        }

        private static bool HasCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
                if (s[i] > 0x2EFF) return true;
            return false;
        }

        private static void DrawArcSegmentSafe(Graphics g, Pen pen, RectangleF box, float startAngle, float sweepAngle)
        {
            if (sweepAngle <= 0.2f || box.Width <= 4f || box.Height <= 4f) return;
            g.DrawArc(pen, box, startAngle, sweepAngle);
        }

        private static void DrawRadialTick(Graphics g, Pen pen, float cx, float cy, float rInner, float rOuter, float angleDeg)
        {
            double rad = angleDeg * Math.PI / 180.0;
            float cos = (float)Math.Cos(rad);
            float sin = (float)Math.Sin(rad);
            g.DrawLine(pen, cx + cos * rInner, cy + sin * rInner, cx + cos * rOuter, cy + sin * rOuter);
        }

        // ==================== Smart Hardware Detection Brand Emblem & MSI-Style Gauges ====================
        public static void DrawSmartHardwareLogo(Graphics g, Rectangle box, bool warningBadge)
        {
            if (box.Width < 12 || box.Height < 12) return;
            SmoothingMode prev = g.SmoothingMode;
            PixelOffsetMode prevPx = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float sz = Math.Min(box.Width, box.Height);
            float ox = box.X + (box.Width - sz) * 0.5f;
            float oy = box.Y + (box.Height - sz) * 0.5f;
            float u = sz / 32.0f;

            // 1. Precision Squircle Base (Cyan-Teal -> Electric Indigo Gradient embodying Smart Tech + Hardware)
            Rectangle outerRect = new Rectangle((int)Math.Round(ox + 1.0f * u), (int)Math.Round(oy + 1.0f * u),
                Math.Max(10, (int)Math.Round(30.0f * u)), Math.Max(10, (int)Math.Round(30.0f * u)));
            int outerRad = Math.Max(3, (int)Math.Round(8.2f * u));

            using (GraphicsPath sqPath = CreateRoundedPath(outerRect, outerRad))
            using (LinearGradientBrush bgGrad = new LinearGradientBrush(
                new RectangleF(ox, oy, sz, sz),
                Color.FromArgb(0x10, 0xD2, 0xB8),
                Color.FromArgb(0x4A, 0x56, 0xF0),
                135f))
            using (Pen rimPen = new Pen(Color.FromArgb(120, 255, 255, 255), Math.Max(1.0f, 1.05f * u)))
            {
                g.FillPath(bgGrad, sqPath);
                g.DrawPath(rimPen, sqPath);
            }

            // 2. Silicon IC Processor Package + 8 Precision Contact Pins (2 per side)
            float pinW = Math.Max(1.25f, 1.85f * u);
            float dieW = Math.Max(1.35f, 1.85f * u);
            using (Pen pinPen = new Pen(Color.FromArgb(235, 255, 255, 255), pinW))
            using (Pen diePen = new Pen(Color.White, dieW))
            using (SolidBrush dieFill = new SolidBrush(Color.FromArgb(52, 8, 15, 36)))
            {
                pinPen.StartCap = LineCap.Round;
                pinPen.EndCap = LineCap.Round;
                diePen.LineJoin = LineJoin.Round;

                float[] pinOffsets = new float[] { 12.6f, 19.4f };
                for (int i = 0; i < 2; i++)
                {
                    float p = pinOffsets[i] * u;
                    // Top & Bottom IC pins
                    g.DrawLine(pinPen, ox + p, oy + 5.0f * u, ox + p, oy + 8.0f * u);
                    g.DrawLine(pinPen, ox + p, oy + 24.0f * u, ox + p, oy + 27.0f * u);
                    // Left & Right IC pins
                    g.DrawLine(pinPen, ox + 5.0f * u, oy + p, ox + 8.0f * u, oy + p);
                    g.DrawLine(pinPen, ox + 24.0f * u, oy + p, ox + 27.0f * u, oy + p);
                }

                Rectangle dieRect = new Rectangle(
                    (int)Math.Round(ox + 8.2f * u),
                    (int)Math.Round(oy + 8.2f * u),
                    Math.Max(6, (int)Math.Round(15.6f * u)),
                    Math.Max(6, (int)Math.Round(15.6f * u)));
                int dieRad = Math.Max(2, (int)Math.Round(3.4f * u));
                using (GraphicsPath diePath = CreateRoundedPath(dieRect, dieRad))
                {
                    g.FillPath(dieFill, diePath);
                    g.DrawPath(diePen, diePath);
                }
            }

            // 3. Intelligent Diagnostic Telemetry Pulse Wave inside the Silicon Die
            using (Pen pulsePen = new Pen(Color.White, Math.Max(1.4f, 1.95f * u)))
            {
                pulsePen.StartCap = LineCap.Round;
                pulsePen.EndCap = LineCap.Round;
                pulsePen.LineJoin = LineJoin.Round;
                PointF[] wave = new PointF[]
                {
                    new PointF(ox + 10.4f * u, oy + 16.6f * u),
                    new PointF(ox + 13.0f * u, oy + 16.6f * u),
                    new PointF(ox + 14.7f * u, oy + 12.4f * u),
                    new PointF(ox + 17.1f * u, oy + 20.2f * u),
                    new PointF(ox + 18.8f * u, oy + 16.0f * u),
                    new PointF(ox + 21.4f * u, oy + 16.0f * u)
                };
                g.DrawLines(pulsePen, wave);
            }

            // 4. Smart AI Detection Spark Node at Upper-Right of Die
            float sx = ox + 20.6f * u;
            float sy = oy + 11.4f * u;
            float srOut = 2.7f * u;
            float srIn = 0.85f * u;
            PointF[] spark = new PointF[8];
            for (int i = 0; i < 8; i++)
            {
                double ang = i * Math.PI / 4.0 - Math.PI / 2.0;
                float rr = (i % 2 == 0) ? srOut : srIn;
                spark[i] = new PointF(sx + (float)Math.Cos(ang) * rr, sy + (float)Math.Sin(ang) * rr);
            }
            using (SolidBrush sparkBr = new SolidBrush(Color.FromArgb(255, 196, 255, 246)))
            {
                g.FillPolygon(sparkBr, spark);
            }

            if (warningBadge)
            {
                float wd = Math.Max(7f, 9.5f * u);
                using (SolidBrush wb = new SolidBrush(StatusWarn))
                using (Pen wp = new Pen(Color.FromArgb(0x11, 0x14, 0x24), Math.Max(1.2f, 1.5f * u)))
                {
                    g.FillEllipse(wb, ox + sz - wd - 0.5f * u, oy + sz - wd - 0.5f * u, wd, wd);
                    g.DrawEllipse(wp, ox + sz - wd - 0.5f * u, oy + sz - wd - 0.5f * u, wd, wd);
                }
            }

            g.SmoothingMode = prev;
            g.PixelOffsetMode = prevPx;
        }

        public static void DrawBrandHexLogo(Graphics g, UiResources res, Rectangle box)
        {
            DrawSmartHardwareLogo(g, box, false);
        }

        // ==================== Home Overview Top Graphic Crest (Replaces "性能概览" Text) ====================
        public static void DrawHomeTelemetryCrest(Graphics g, UiResources res, Rectangle band)
        {
            PageVectorEmblems.DrawCenteredPageCrest(g, res, band, "home");
        }

        // ==================== Image 1 Style: Compact Smooth Gradient Circular Donut Gauge ====================
        public static void DrawMsiDonutGauge(
            Graphics g,
            UiResources res,
            Rectangle cell,
            bool hovered,
            string topTitle,
            string topRightSub,
            double ratioZeroToOne,
            bool hasValidValue,
            bool isWarn,
            bool isDanger,
            string centerMainVal,
            string centerUnit)
        {
            if (cell.Width < 60 || cell.Height < 80) return;

            using (SolidBrush podFill = new SolidBrush(res.IsLight
                ? Color.FromArgb(148, 255, 255, 255)
                : Color.FromArgb(20, 255, 255, 255)))
            {
                FillAndStrokeRounded(g, cell, res.S(14), hovered ? res.BrushCtrlHover : podFill, res.PenRowHairline);
            }

            int titleH = res.S(24);
            Rectangle titleRect = new Rectangle(cell.X + res.S(10), cell.Y + res.S(10), cell.Width - res.S(20), titleH);
            if (string.IsNullOrEmpty(topRightSub))
            {
                res.DrawCenter(g, topTitle ?? "", res.FontCardTitleCn, res.BrushTextHero, titleRect);
            }
            else
            {
                res.DrawLeft(g, topTitle ?? "", res.FontCardTitleCn, res.BrushTextHero, titleRect);
                res.DrawRight(g, topRightSub, res.FontSmallCn, res.BrushTextMuted, titleRect);
            }

            int ringAreaTop = titleRect.Bottom + res.S(4);
            int ringAreaH = Math.Max(54, cell.Bottom - res.S(10) - ringAreaTop);
            float maxDiam = Math.Min(res.Sf(136f), Math.Min(cell.Width - res.Sf(28f), ringAreaH - res.Sf(4f)));
            float strokeW = Math.Max(7.5f, maxDiam * 0.116f);
            float rRing = Math.Max(22f, (maxDiam - strokeW) * 0.5f);
            float cx = cell.X + cell.Width * 0.5f;
            float cy = ringAreaTop + ringAreaH * 0.5f;
            RectangleF arcBox = new RectangleF(cx - rRing, cy - rRing, rRing * 2f, rRing * 2f);

            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (Pen trackPen = new Pen(res.ColorDonutTrack, strokeW))
            {
                g.DrawEllipse(trackPen, arcBox);
            }

            if (hasValidValue && ratioZeroToOne > 0.004)
            {
                double clamped = Math.Max(0.012, Math.Min(1.0, ratioZeroToOne));
                Color cStart, cEnd;
                if (isDanger)
                {
                    cStart = Color.FromArgb(0xFB, 0x71, 0x85);
                    cEnd = Color.FromArgb(0xE1, 0x1D, 0x48);
                }
                else if (isWarn)
                {
                    cStart = Color.FromArgb(0xFB, 0xBF, 0x24);
                    cEnd = Color.FromArgb(0xEA, 0x58, 0x0C);
                }
                else if (res.IsLight)
                {
                    cStart = Color.FromArgb(0x25, 0x63, 0xEB);
                    cEnd = Color.FromArgb(0x7C, 0x3A, 0xED);
                }
                else
                {
                    cStart = Color.FromArgb(0x4F, 0x5B, 0xFF);
                    cEnd = Color.FromArgb(0xC0, 0x39, 0x9B);
                }

                RectangleF gradBox = new RectangleF(cx - rRing - strokeW, cy - rRing - strokeW, (rRing + strokeW) * 2f, (rRing + strokeW) * 2f);
                using (LinearGradientBrush gradBr = new LinearGradientBrush(gradBox, cStart, cEnd, 130f))
                using (Pen litPen = new Pen(gradBr, strokeW))
                {
                    litPen.StartCap = LineCap.Flat;
                    litPen.EndCap = LineCap.Flat;
                    g.DrawArc(litPen, arcBox, -90f, (float)(clamped * 360.0));
                }
            }

            g.SmoothingMode = prev;

            string vTxt = string.IsNullOrEmpty(centerMainVal) ? "—" : centerMainVal;
            Font heroFont = (vTxt.Length >= 5 || rRing < res.Sf(46f)) ? res.FontDialHeroCompact : res.FontDialHero;
            Brush valBr = isDanger ? res.BrushDanger : (isWarn ? res.BrushWarn : res.BrushTextHero);

            int numH = (int)Math.Round(heroFont.Size * 1.24f);
            int unitH = res.S(20);
            int totalStackH = string.IsNullOrEmpty(centerUnit) ? numH : (numH + unitH - res.S(5));
            int numTop = (int)Math.Round(cy - totalStackH * 0.5f - res.Sf(1.5f));

            Rectangle numBox = new Rectangle((int)(cx - rRing), numTop, (int)(rRing * 2f), numH);
            res.DrawSmoothText(g, vTxt, heroFont, valBr, numBox, res.SfCenter, true);

            if (!string.IsNullOrEmpty(centerUnit))
            {
                Rectangle unitBox = new Rectangle((int)(cx - rRing), numTop + numH - res.S(5), (int)(rRing * 2f), unitH);
                res.DrawSmoothText(g, centerUnit, res.FontUnitEn, res.BrushTextHero, unitBox, res.SfCenter, true);
            }
        }

        // ==================== Image 1 Bottom Style: Refined Number + Unit + Compact Progress Bar ====================
        public static void DrawMsiMetricBarBlock(
            Graphics g,
            UiResources res,
            Rectangle cell,
            bool hovered,
            string topTitle,
            string rightNote,
            string formattedVal,
            string unitStr,
            double ratioZeroToOne,
            bool hasValidValue,
            bool isWarn,
            bool isDanger)
        {
            if (cell.Width < 60 || cell.Height < 56) return;

            using (SolidBrush podFill = new SolidBrush(res.IsLight
                ? Color.FromArgb(148, 255, 255, 255)
                : Color.FromArgb(20, 255, 255, 255)))
            {
                FillAndStrokeRounded(g, cell, res.S(12), hovered ? res.BrushCtrlHover : podFill, res.PenRowHairline);
            }

            int padX = res.S(16);
            int innerW = Math.Max(40, cell.Width - padX * 2);

            // 1. Symmetric Progress Bar Geometry
            int barH = Math.Max(5, res.S(6));
            int barW = Math.Min(innerW, res.S(208));
            int barX = cell.X + (cell.Width - barW) / 2;
            int barY = cell.Bottom - barH - res.S(13);

            // 2. Centered Top Label Row (axially symmetric with value & bar)
            Rectangle lblRect = new Rectangle(cell.X + res.S(10), cell.Y + res.S(9), cell.Width - res.S(20), res.S(22));
            if (string.IsNullOrEmpty(rightNote))
            {
                res.DrawCenter(g, topTitle ?? "", res.FontCardTitleCn, res.BrushTextHero, lblRect);
            }
            else
            {
                res.DrawLeft(g, topTitle ?? "", res.FontCardTitleCn, res.BrushTextHero, new Rectangle(barX, lblRect.Y, barW, lblRect.Height));
                res.DrawRight(g, rightNote, res.FontSmallCn, res.BrushTextMuted, new Rectangle(barX, lblRect.Y, barW, lblRect.Height));
            }

            Rectangle trackRect = new Rectangle(barX, barY, barW, barH);
            FillAndStrokeRounded(g, trackRect, barH / 2, res.BrushBarTrack, null);

            if (hasValidValue && ratioZeroToOne > 0.005)
            {
                double clamped = Math.Max(0.03, Math.Min(1.0, ratioZeroToOne));
                int fillW = Math.Max(barH, (int)Math.Round(barW * clamped));
                Rectangle fillRect = new Rectangle(barX, barY, fillW, barH);
                Brush fillBr = isDanger ? res.BrushDanger : (isWarn ? res.BrushWarn : res.BrushAccentBar);
                FillAndStrokeRounded(g, fillRect, barH / 2, fillBr, null);
            }

            // 3. Centered Value + Baseline-Aligned Unit
            string vTxt = string.IsNullOrEmpty(formattedVal) ? "—" : formattedVal;
            int midTop = lblRect.Bottom + res.S(2);
            int midAvailH = Math.Max(28, barY - res.S(4) - midTop);
            Font heroFont = (midAvailH < res.S(40) || vTxt.Length >= 6) ? res.FontDialHeroCompact : res.FontDialHero;

            SizeF vSz = g.MeasureString(vTxt, heroFont, 320, res.SfLeft);
            SizeF uSz = string.IsNullOrEmpty(unitStr) ? SizeF.Empty : g.MeasureString(unitStr, res.FontUnitEn, 120, res.SfLeft);
            float gap = string.IsNullOrEmpty(unitStr) ? 0f : res.Sf(3f);
            float totalW = vSz.Width + gap + uSz.Width;

            float startX = cell.X + (cell.Width - totalW) * 0.5f;
            int vH = (int)Math.Ceiling(vSz.Height);
            int vY = midTop + (midAvailH - vH) / 2;

            Brush valBr = isDanger ? res.BrushDanger : (isWarn ? res.BrushWarn : res.BrushTextHero);
            res.DrawSmoothText(g, vTxt, heroFont, valBr,
                new RectangleF(startX, vY, vSz.Width + res.Sf(4f), vH), res.SfLeft, true);

            if (!string.IsNullOrEmpty(unitStr))
            {
                int uH = (int)Math.Ceiling(uSz.Height);
                float uY = vY + vH - uH - res.Sf(3.5f);
                res.DrawSmoothText(g, unitStr, res.FontUnitEn, res.BrushTextPrimary,
                    new RectangleF(startX + vSz.Width + gap, uY, uSz.Width + res.Sf(6f), uH + 2f), res.SfLeft, true);
            }
        }

        // ==================== Image 3 Style: Square Indicator Option & Pill Toggle Switch ====================
        public static void DrawMsiSquareOption(Graphics g, UiResources res, Rectangle bounds, bool isChecked, bool hovered, string label)
        {
            int boxSz = res.S(18);
            Rectangle sq = new Rectangle(bounds.X, bounds.Y + (bounds.Height - boxSz) / 2, boxSz, boxSz);
            FillAndStrokeRounded(g, sq, res.S(2), hovered ? res.BrushCtrlHover : res.BrushWellScrim, isChecked ? res.PenAccent : res.PenBorder);

            if (isChecked)
            {
                int inPad = res.S(4);
                Rectangle inner = new Rectangle(sq.X + inPad, sq.Y + inPad, sq.Width - inPad * 2, sq.Height - inPad * 2);
                g.FillRectangle(res.BrushAccentBar, inner);
            }

            Rectangle txtRect = new Rectangle(sq.Right + res.S(10), bounds.Y, Math.Max(20, bounds.Right - (sq.Right + res.S(10))), bounds.Height);
            res.DrawLeft(g, label ?? "", res.FontLabelCn, isChecked ? res.BrushTextHero : res.BrushTextPrimary, txtRect);
        }

        public static void DrawMsiToggleSwitch(Graphics g, UiResources res, Rectangle trackRect, bool isOn, bool hovered)
        {
            if (trackRect.Width < 24 || trackRect.Height < 14) return;
            Brush trackBr = isOn ? res.BrushAccentBar : (hovered ? res.BrushCtrlHover : res.BrushToggleOff);
            Pen trackPen = isOn ? null : res.PenBorder;
            FillAndStrokeRounded(g, trackRect, trackRect.Height / 2, trackBr, trackPen);

            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int pad = Math.Max(2, res.S(3));
            int thumbD = trackRect.Height - pad * 2;
            float tx = isOn ? (trackRect.Right - pad - thumbD) : (trackRect.X + pad);
            float ty = trackRect.Y + pad;
            g.FillEllipse(Brushes.White, tx, ty, thumbD, thumbD);
            g.SmoothingMode = prev;
        }

        public static void DrawAiSparklePill(Graphics g, UiResources res, Rectangle rect, string text)
        {
            if (rect.Width < 24 || rect.Height < 14) return;
            FillAndStrokeRounded(g, rect, rect.Height / 2, res.BrushAiPillBg, null);

            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float sx = rect.X + res.Sf(11.5f);
            float sy = rect.Y + rect.Height * 0.5f;
            float rOuter = res.Sf(4.6f);
            float rInner = res.Sf(1.5f);
            PointF[] star = new PointF[8];
            for (int i = 0; i < 8; i++)
            {
                double ang = i * Math.PI / 4.0 - Math.PI / 2.0;
                float rr = (i % 2 == 0) ? rOuter : rInner;
                star[i] = new PointF(sx + (float)Math.Cos(ang) * rr, sy + (float)Math.Sin(ang) * rr);
            }
            g.FillPolygon(res.BrushAiPillFg, star);
            g.SmoothingMode = prev;

            string lbl = string.IsNullOrEmpty(text) ? "AI" : text;
            Rectangle txtRect = new Rectangle(rect.X + res.S(18), rect.Y, Math.Max(10, rect.Width - res.S(22)), rect.Height);
            res.DrawCenter(g, lbl, res.FontBadgeCn, res.BrushAiPillFg, txtRect);
        }

        public static void DrawStatusCheckPill(Graphics g, UiResources res, Rectangle rect, string text, bool isWarn, bool isDanger, bool hovered)
        {
            if (rect.Width < 28 || rect.Height < 16) return;
            Brush bg = isDanger ? res.BrushSoftDanger : (isWarn ? res.BrushSoftWarn : res.BrushMintPillBg);
            Brush fg = isDanger ? res.BrushDanger : (isWarn ? res.BrushWarn : res.BrushMintPillFg);
            Pen bd = hovered ? (isDanger ? res.PenDanger : (isWarn ? res.PenWarnDash : res.PenTeal)) : null;
            FillAndStrokeRounded(g, rect, rect.Height / 2, bg, bd);

            SmoothingMode prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float ix = rect.X + res.Sf(13f);
            float iy = rect.Y + rect.Height * 0.5f;
            Color iconCol = isDanger ? res.ColorDanger : (isWarn ? res.ColorWarn : res.ColorOk);
            using (Pen ip = new Pen(iconCol, Math.Max(1.4f, res.Sf(1.55f))))
            {
                ip.StartCap = LineCap.Round;
                ip.EndCap = LineCap.Round;
                ip.LineJoin = LineJoin.Round;
                if (isWarn || isDanger)
                {
                    g.DrawLine(ip, ix, iy - res.Sf(4.2f), ix, iy + res.Sf(1.2f));
                    g.FillEllipse(fg, ix - res.Sf(1.1f), iy + res.Sf(3.4f), res.Sf(2.2f), res.Sf(2.2f));
                }
                else
                {
                    PointF[] chk = new PointF[]
                    {
                        new PointF(ix - res.Sf(4.0f), iy + res.Sf(0.4f)),
                        new PointF(ix - res.Sf(1.0f), iy + res.Sf(3.4f)),
                        new PointF(ix + res.Sf(4.4f), iy - res.Sf(2.8f))
                    };
                    g.DrawLines(ip, chk);
                }
            }
            g.SmoothingMode = prev;

            Rectangle txtRect = new Rectangle(rect.X + res.S(22), rect.Y, Math.Max(14, rect.Width - res.S(28)), rect.Height);
            res.DrawLeft(g, text ?? "", res.FontBadgeCn, fg, txtRect);
        }

        public static int MeasureStatusCheckPillWidth(Graphics g, UiResources res, string text)
        {
            if (string.IsNullOrEmpty(text)) return res.S(56);
            SizeF sz = g.MeasureString(text, res.FontBadgeCn, 400, res.SfLeft);
            return Math.Max(res.S(58), (int)Math.Ceiling(sz.Width) + res.S(34));
        }
    }

    internal sealed class UiResources : IDisposable
    {
        public readonly float Scale;
        public readonly bool IsLight;
        public readonly bool IsEnglish;

        public readonly Color ColorChassisBg;
        public readonly Color ColorTeal;
        public readonly Color ColorCyan;
        public readonly Color ColorOk;
        public readonly Color ColorWarn;
        public readonly Color ColorDanger;
        public readonly Color ColorSleep;
        public readonly Color ColorTextHero;
        public readonly Color ColorTextPrimary;
        public readonly Color ColorTextSecondary;
        public readonly Color ColorTextMuted;
        public readonly Color ColorTrackDim;
        public readonly Color ColorTrackSubDim;
        public readonly Color ColorDonutTrack;

        public readonly Font FontCrest;
        public readonly Font FontDialHero;
        public readonly Font FontDialHeroCompact;
        public readonly Font FontDialScale;
        public readonly Font FontPodValueMono;
        public readonly Font FontTableMono;
        public readonly Font FontUnitEn;

        public readonly Font FontHeroHeadlineCn;
        public readonly Font FontPageTitleCn;
        public readonly Font FontCardTitleCn;
        public readonly Font FontLabelBoldCn;
        public readonly Font FontLabelCn;
        public readonly Font FontSmallCn;
        public readonly Font FontBadgeCn;

        public readonly SolidBrush BrushChassisBg;
        public readonly SolidBrush BrushOuterFrame;
        public readonly SolidBrush BrushSidebarScrim;
        public readonly SolidBrush BrushNavActivePill;
        public readonly SolidBrush BrushChromeScrim;
        public readonly SolidBrush BrushCardScrim;
        public readonly SolidBrush BrushWellScrim;
        public readonly SolidBrush BrushWellBg;
        public readonly SolidBrush BrushPodBg;
        public readonly SolidBrush BrushHeaderHover;
        public readonly SolidBrush BrushCrestFill;
        public readonly SolidBrush BrushGroupRowBg;
        public readonly SolidBrush BrushTableOdd;
        public readonly SolidBrush BrushTableEven;
        public readonly SolidBrush BrushZebraOdd;
        public readonly SolidBrush BrushZebraEven;
        public readonly SolidBrush BrushDialFace;
        public readonly SolidBrush BrushBadgeBg;

        public readonly SolidBrush BrushCtrlNormal;
        public readonly SolidBrush BrushCtrlHover;
        public readonly SolidBrush BrushCtrlActive;
        public readonly SolidBrush BrushCloseHover;
        public readonly SolidBrush BrushPrimaryBtn;
        public readonly SolidBrush BrushPrimaryBtnHover;
        public readonly SolidBrush BrushOnPrimary;

        public readonly SolidBrush BrushMintPillBg;
        public readonly SolidBrush BrushMintPillFg;
        public readonly SolidBrush BrushAiPillBg;
        public readonly SolidBrush BrushAiPillFg;
        public readonly SolidBrush BrushMsiBand;
        public readonly SolidBrush BrushBarTrack;
        public readonly SolidBrush BrushAccentBar;
        public readonly SolidBrush BrushToggleOff;

        public readonly SolidBrush BrushSoftTeal;
        public readonly SolidBrush BrushSoftOk;
        public readonly SolidBrush BrushSoftWarn;
        public readonly SolidBrush BrushSoftDanger;
        public readonly SolidBrush BrushSoftSleep;

        public readonly SolidBrush BrushTextHero;
        public readonly SolidBrush BrushTextPrimary;
        public readonly SolidBrush BrushTextSecondary;
        public readonly SolidBrush BrushTextMuted;
        public readonly SolidBrush BrushTextDisabled;
        public readonly SolidBrush BrushPointerFill;

        public readonly SolidBrush BrushTeal;
        public readonly SolidBrush BrushCyan;
        public readonly SolidBrush BrushViolet;
        public readonly SolidBrush BrushOk;
        public readonly SolidBrush BrushWarn;
        public readonly SolidBrush BrushDanger;
        public readonly SolidBrush BrushSleep;

        public readonly Pen PenBorder;
        public readonly Pen PenCardTopHighlight;
        public readonly Pen PenDivider;
        public readonly Pen PenRowHairline;
        public readonly Pen PenBevelDark;
        public readonly Pen PenBadgeBorder;
        public readonly Pen PenTeal;
        public readonly Pen PenAccent;
        public readonly Pen PenFocus;
        public readonly Pen PenWarnDash;
        public readonly Pen PenDanger;
        public readonly Pen PenSleep;

        public readonly Pen PenZoneSafeLit;
        public readonly Pen PenZoneSafeDim;
        public readonly Pen PenZoneWorkLit;
        public readonly Pen PenZoneWorkDim;
        public readonly Pen PenZoneRedLit;
        public readonly Pen PenZoneRedDim;

        public readonly Pen PenTickMajor;
        public readonly Pen PenTickMinor;
        public readonly Pen PenPointerOutline;
        public readonly Pen PenIcon;
        public readonly Pen PenIconActive;

        public readonly StringFormat SfLeft;
        public readonly StringFormat SfRight;
        public readonly StringFormat SfCenter;
        public readonly StringFormat SfWrapLeft;

        public UiResources(float dpiScale)
            : this(dpiScale, false, false)
        {
        }

        public UiResources(float dpiScale, bool isLight)
            : this(dpiScale, isLight, false)
        {
        }

        public UiResources(float dpiScale, bool isLight, bool isEnglish)
        {
            if (dpiScale < 1.0f) dpiScale = 1.0f;
            Scale = dpiScale;
            IsLight = isLight;
            IsEnglish = isEnglish;

            FontCrest = UiTheme.CreateEnglishDisplayFont(16.5f * dpiScale, true);
            FontDialHero = UiTheme.CreateDialHeroFont(30.0f * dpiScale);
            FontDialHeroCompact = UiTheme.CreateDialHeroFont(25.0f * dpiScale);
            FontDialScale = UiTheme.CreateMonoDataFont(13.0f * dpiScale, false);
            FontPodValueMono = UiTheme.CreateMonoDataFont(15.0f * dpiScale, true);
            FontTableMono = UiTheme.CreateMonoDataFont(14.5f * dpiScale, false);
            FontUnitEn = UiTheme.CreateEnglishDisplayFont(14.5f * dpiScale, true);

            if (isEnglish)
            {
                FontHeroHeadlineCn = UiTheme.CreateEnglishDisplayFont(21.5f * dpiScale, true);
                FontPageTitleCn = UiTheme.CreateEnglishDisplayFont(19.5f * dpiScale, true);
                FontCardTitleCn = UiTheme.CreateEnglishTextFont(15.0f * dpiScale, false);
                FontLabelBoldCn = UiTheme.CreateEnglishTextFont(14.2f * dpiScale, true);
                FontLabelCn = UiTheme.CreateEnglishTextFont(14.2f * dpiScale, false);
                FontSmallCn = UiTheme.CreateEnglishTextFont(13.0f * dpiScale, false);
                FontBadgeCn = UiTheme.CreateEnglishTextFont(12.2f * dpiScale, true);
            }
            else
            {
                FontHeroHeadlineCn = UiTheme.CreateChineseUiFont(22.0f * dpiScale, true);
                FontPageTitleCn = UiTheme.CreateChineseUiFont(20.0f * dpiScale, true);
                FontCardTitleCn = UiTheme.CreateChineseUiFont(15.5f * dpiScale, false);
                FontLabelBoldCn = UiTheme.CreateChineseUiFont(14.5f * dpiScale, false);
                FontLabelCn = UiTheme.CreateChineseUiFont(14.5f * dpiScale, false);
                FontSmallCn = UiTheme.CreateChineseUiFont(13.0f * dpiScale, false);
                FontBadgeCn = UiTheme.CreateChineseUiFont(12.5f * dpiScale, false);
            }

            if (isLight)
            {
                ColorChassisBg = Color.FromArgb(0xF2, 0xF5, 0xFA);
                ColorTeal = Color.FromArgb(0x0D, 0x9B, 0x76);
                ColorCyan = Color.FromArgb(0x25, 0x63, 0xEB);
                ColorOk = Color.FromArgb(0x0B, 0x8F, 0x6A);
                ColorWarn = Color.FromArgb(0xC6, 0x69, 0x08);
                ColorDanger = Color.FromArgb(0xD6, 0x33, 0x3E);
                ColorSleep = Color.FromArgb(0x47, 0x59, 0xB8);

                ColorTextHero = Color.FromArgb(0x0F, 0x17, 0x2A);
                ColorTextPrimary = Color.FromArgb(0x1E, 0x29, 0x3B);
                ColorTextSecondary = Color.FromArgb(0x47, 0x55, 0x69);
                ColorTextMuted = Color.FromArgb(0x64, 0x74, 0x8B);

                ColorTrackDim = Color.FromArgb(0xDC, 0xE5, 0xF0);
                ColorTrackSubDim = Color.FromArgb(0xD6, 0xE4, 0xF2);
                ColorDonutTrack = Color.FromArgb(225, 0xDC, 0xE5, 0xF1);

                BrushChassisBg = new SolidBrush(ColorChassisBg);
                BrushOuterFrame = new SolidBrush(Color.FromArgb(0xE4, 0xEB, 0xF3));
                BrushSidebarScrim = new SolidBrush(Color.FromArgb(236, 0xE6, 0xEC, 0xF4));
                BrushNavActivePill = new SolidBrush(Color.FromArgb(255, 255, 255, 255));
                BrushChromeScrim = new SolidBrush(Color.FromArgb(236, 248, 250, 253));
                BrushCardScrim = new SolidBrush(Color.FromArgb(242, 255, 255, 255));
                BrushWellScrim = new SolidBrush(Color.FromArgb(195, 236, 242, 249));
                BrushWellBg = new SolidBrush(Color.FromArgb(0xED, 0xF2, 0xF8));
                BrushPodBg = new SolidBrush(Color.FromArgb(0xF5, 0xF8, 0xFC));
                BrushHeaderHover = new SolidBrush(Color.FromArgb(0xE6, 0xEE, 0xF7));
                BrushCrestFill = new SolidBrush(Color.FromArgb(0xE4, 0xED, 0xF6));
                BrushGroupRowBg = new SolidBrush(Color.FromArgb(210, 238, 244, 250));
                BrushTableOdd = new SolidBrush(Color.FromArgb(60, 255, 255, 255));
                BrushTableEven = new SolidBrush(Color.FromArgb(150, 236, 242, 250));
                BrushZebraOdd = new SolidBrush(Color.FromArgb(20, 255, 255, 255));
                BrushZebraEven = new SolidBrush(Color.FromArgb(175, 255, 255, 255));
                BrushDialFace = new SolidBrush(Color.FromArgb(220, 244, 248, 252));
                BrushBadgeBg = new SolidBrush(Color.FromArgb(220, 240, 245, 251));

                BrushCtrlNormal = new SolidBrush(Color.FromArgb(225, 255, 255, 255));
                BrushCtrlHover = new SolidBrush(Color.FromArgb(225, 228, 237, 248));
                BrushCtrlActive = new SolidBrush(Color.FromArgb(242, 218, 245, 236));
                BrushCloseHover = new SolidBrush(Color.FromArgb(0xE5, 0x39, 0x35));
                BrushPrimaryBtn = new SolidBrush(Color.FromArgb(0x25, 0x63, 0xEB));
                BrushPrimaryBtnHover = new SolidBrush(Color.FromArgb(0x1D, 0x4E, 0xD8));
                BrushOnPrimary = new SolidBrush(Color.White);

                BrushMintPillBg = new SolidBrush(Color.FromArgb(242, 0xDC, 0xF6, 0xED));
                BrushMintPillFg = new SolidBrush(Color.FromArgb(0x08, 0x7A, 0x5B));
                BrushAiPillBg = new SolidBrush(Color.FromArgb(246, 0xEE, 0xE8, 0xFF));
                BrushAiPillFg = new SolidBrush(Color.FromArgb(0x68, 0x42, 0xFF));
                BrushMsiBand = new SolidBrush(Color.FromArgb(185, 255, 255, 255));
                BrushBarTrack = new SolidBrush(Color.FromArgb(220, 0xDA, 0xE3, 0xF0));
                BrushAccentBar = new SolidBrush(Color.FromArgb(0x2F, 0x62, 0xF5));
                BrushToggleOff = new SolidBrush(Color.FromArgb(0xC8, 0xD3, 0xE2));

                BrushSoftTeal = new SolidBrush(Color.FromArgb(30, ColorTeal));
                BrushSoftOk = new SolidBrush(Color.FromArgb(28, ColorOk));
                BrushSoftWarn = new SolidBrush(Color.FromArgb(32, ColorWarn));
                BrushSoftDanger = new SolidBrush(Color.FromArgb(32, ColorDanger));
                BrushSoftSleep = new SolidBrush(Color.FromArgb(26, ColorSleep));

                BrushTextHero = new SolidBrush(ColorTextHero);
                BrushTextPrimary = new SolidBrush(ColorTextPrimary);
                BrushTextSecondary = new SolidBrush(ColorTextSecondary);
                BrushTextMuted = new SolidBrush(ColorTextMuted);
                BrushTextDisabled = new SolidBrush(Color.FromArgb(0x9E, 0xAB, 0xBC));
                BrushPointerFill = new SolidBrush(ColorTextHero);

                PenBorder = new Pen(Color.FromArgb(215, 214, 224, 236), 1.0f);
                PenCardTopHighlight = new Pen(Color.FromArgb(225, 255, 255, 255), 1.0f);
                PenDivider = new Pen(Color.FromArgb(210, 224, 232, 242), 1.0f);
                PenRowHairline = new Pen(Color.FromArgb(185, 230, 237, 245), 1.0f);
                PenBevelDark = new Pen(Color.FromArgb(190, 204, 218), 1.0f);
                PenBadgeBorder = new Pen(Color.FromArgb(205, 214, 228), 1.0f);
                PenAccent = new Pen(Color.FromArgb(0x2F, 0x62, 0xF5), Math.Max(1.2f, 1.35f * dpiScale));

                float arcW = Math.Max(4.8f, 6.4f * dpiScale);
                PenZoneSafeLit = new Pen(ColorTeal, arcW);
                PenZoneSafeDim = new Pen(Color.FromArgb(0xD8, 0xEB, 0xE6), arcW);
                PenZoneWorkLit = new Pen(ColorWarn, arcW);
                PenZoneWorkDim = new Pen(Color.FromArgb(0xF3, 0xE5, 0xCF), arcW);
                PenZoneRedLit = new Pen(ColorDanger, arcW);
                PenZoneRedDim = new Pen(Color.FromArgb(0xF6, 0xDC, 0xDE), arcW);

                PenTickMajor = new Pen(Color.FromArgb(0x64, 0x74, 0x8B), Math.Max(1.2f, 1.4f * dpiScale));
                PenTickMinor = new Pen(Color.FromArgb(0xB4, 0xC2, 0xD2), Math.Max(1.0f, 1.1f * dpiScale));
                PenPointerOutline = new Pen(Color.FromArgb(255, 255, 255), Math.Max(1.0f, 1.15f * dpiScale));
            }
            else
            {
                ColorChassisBg = UiTheme.ChassisBg;
                ColorTeal = UiTheme.AccentTeal;
                ColorCyan = UiTheme.AccentCyan;
                ColorOk = UiTheme.StatusOk;
                ColorWarn = UiTheme.StatusWarn;
                ColorDanger = UiTheme.StatusDanger;
                ColorSleep = UiTheme.StatusSleep;

                ColorTextHero = UiTheme.TextHero;
                ColorTextPrimary = UiTheme.TextPrimary;
                ColorTextSecondary = UiTheme.TextSecondary;
                ColorTextMuted = UiTheme.TextMuted;

                ColorTrackDim = UiTheme.ZoneSafeDim;
                ColorTrackSubDim = UiTheme.AccentCyanDim;
                ColorDonutTrack = Color.FromArgb(230, 0x28, 0x2F, 0x42);

                BrushChassisBg = new SolidBrush(UiTheme.ChassisBg);
                BrushOuterFrame = new SolidBrush(UiTheme.OuterFrameBg);
                BrushSidebarScrim = new SolidBrush(Color.FromArgb(232, 0x0D, 0x10, 0x1D));
                BrushNavActivePill = new SolidBrush(Color.FromArgb(235, 0x1C, 0x26, 0x3E));
                BrushChromeScrim = new SolidBrush(UiTheme.ChromeScrim);
                BrushCardScrim = new SolidBrush(UiTheme.CardScrim);
                BrushWellScrim = new SolidBrush(UiTheme.WellScrim);
                BrushWellBg = new SolidBrush(UiTheme.WellBg);
                BrushPodBg = new SolidBrush(UiTheme.PodBg);
                BrushHeaderHover = new SolidBrush(UiTheme.HeaderHoverBg);
                BrushCrestFill = new SolidBrush(UiTheme.CrestFill);
                BrushGroupRowBg = new SolidBrush(UiTheme.GroupRowBg);
                BrushTableOdd = new SolidBrush(UiTheme.TableRowOdd);
                BrushTableEven = new SolidBrush(UiTheme.TableRowEven);
                BrushZebraOdd = new SolidBrush(Color.FromArgb(12, 255, 255, 255));
                BrushZebraEven = new SolidBrush(Color.FromArgb(20, 255, 255, 255));
                BrushDialFace = new SolidBrush(Color.FromArgb(195, 13, 18, 28));
                BrushBadgeBg = new SolidBrush(UiTheme.BadgeBg);

                BrushCtrlNormal = new SolidBrush(UiTheme.CtrlNormal);
                BrushCtrlHover = new SolidBrush(UiTheme.CtrlHover);
                BrushCtrlActive = new SolidBrush(UiTheme.CtrlActive);
                BrushCloseHover = new SolidBrush(UiTheme.CloseHoverBg);
                BrushPrimaryBtn = new SolidBrush(Color.FromArgb(0x3B, 0x68, 0xF6));
                BrushPrimaryBtnHover = new SolidBrush(Color.FromArgb(0x4F, 0x7A, 0xFF));
                BrushOnPrimary = new SolidBrush(Color.White);

                BrushMintPillBg = new SolidBrush(Color.FromArgb(46, 0x20, 0xC9, 0x97));
                BrushMintPillFg = new SolidBrush(Color.FromArgb(0x5E, 0xEC, 0xC0));
                BrushAiPillBg = new SolidBrush(Color.FromArgb(52, 0x8B, 0x5C, 0xF6));
                BrushAiPillFg = new SolidBrush(Color.FromArgb(0xC8, 0xB6, 0xFF));
                BrushMsiBand = new SolidBrush(Color.FromArgb(22, 180, 198, 238));
                BrushBarTrack = new SolidBrush(Color.FromArgb(220, 0x24, 0x2B, 0x3E));
                BrushAccentBar = new SolidBrush(Color.FromArgb(0x3F, 0x62, 0xF5));
                BrushToggleOff = new SolidBrush(Color.FromArgb(0x34, 0x3E, 0x54));

                BrushSoftTeal = new SolidBrush(Color.FromArgb(36, ColorTeal));
                BrushSoftOk = new SolidBrush(Color.FromArgb(34, ColorOk));
                BrushSoftWarn = new SolidBrush(Color.FromArgb(38, ColorWarn));
                BrushSoftDanger = new SolidBrush(Color.FromArgb(40, ColorDanger));
                BrushSoftSleep = new SolidBrush(Color.FromArgb(34, ColorSleep));

                BrushTextHero = new SolidBrush(ColorTextHero);
                BrushTextPrimary = new SolidBrush(ColorTextPrimary);
                BrushTextSecondary = new SolidBrush(ColorTextSecondary);
                BrushTextMuted = new SolidBrush(ColorTextMuted);
                BrushTextDisabled = new SolidBrush(UiTheme.TextDisabled);
                BrushPointerFill = new SolidBrush(Color.FromArgb(0xF8, 0xFA, 0xFC));

                PenBorder = new Pen(Color.FromArgb(195, UiTheme.Border), 1.0f);
                PenCardTopHighlight = new Pen(Color.FromArgb(32, 255, 255, 255), 1.0f);
                PenDivider = new Pen(Color.FromArgb(180, UiTheme.Divider), 1.0f);
                PenRowHairline = new Pen(Color.FromArgb(130, 0x24, 0x2E, 0x42), 1.0f);
                PenBevelDark = new Pen(UiTheme.BevelDark, 1.0f);
                PenBadgeBorder = new Pen(UiTheme.BadgeBorder, 1.0f);
                PenAccent = new Pen(Color.FromArgb(0x4F, 0x7A, 0xFF), Math.Max(1.2f, 1.35f * dpiScale));

                float arcW = Math.Max(4.8f, 6.4f * dpiScale);
                PenZoneSafeLit = new Pen(UiTheme.ZoneSafeLit, arcW);
                PenZoneSafeDim = new Pen(UiTheme.ZoneSafeDim, arcW);
                PenZoneWorkLit = new Pen(UiTheme.ZoneWorkLit, arcW);
                PenZoneWorkDim = new Pen(UiTheme.ZoneWorkDim, arcW);
                PenZoneRedLit = new Pen(UiTheme.ZoneRedLit, arcW);
                PenZoneRedDim = new Pen(UiTheme.ZoneRedDim, arcW);

                PenTickMajor = new Pen(Color.FromArgb(0xAE, 0xBD, 0xCC), Math.Max(1.2f, 1.4f * dpiScale));
                PenTickMinor = new Pen(Color.FromArgb(0x58, 0x68, 0x7A), Math.Max(1.0f, 1.1f * dpiScale));
                PenPointerOutline = new Pen(Color.FromArgb(0x10, 0x15, 0x1C), Math.Max(1.0f, 1.15f * dpiScale));
            }

            PenZoneSafeDim.StartCap = LineCap.Round; PenZoneSafeDim.EndCap = LineCap.Round;
            PenZoneWorkDim.StartCap = LineCap.Round; PenZoneWorkDim.EndCap = LineCap.Round;
            PenZoneRedDim.StartCap = LineCap.Round; PenZoneRedDim.EndCap = LineCap.Round;

            BrushTeal = new SolidBrush(ColorTeal);
            BrushCyan = new SolidBrush(ColorCyan);
            BrushViolet = new SolidBrush(isLight ? Color.FromArgb(0x6D, 0x28, 0xD9) : UiTheme.AccentViolet);
            BrushOk = new SolidBrush(ColorOk);
            BrushWarn = new SolidBrush(ColorWarn);
            BrushDanger = new SolidBrush(ColorDanger);
            BrushSleep = new SolidBrush(ColorSleep);

            PenTeal = new Pen(ColorTeal, Math.Max(1.2f, 1.35f * dpiScale));
            PenFocus = new Pen(isLight ? ColorTeal : UiTheme.FocusOutline, Math.Max(1.1f, 1.3f * dpiScale));
            PenDanger = new Pen(ColorDanger, Math.Max(1.2f, 1.35f * dpiScale));
            PenSleep = new Pen(ColorSleep, Math.Max(1.1f, 1.25f * dpiScale));

            PenWarnDash = new Pen(ColorWarn, Math.Max(1.0f, 1.2f * dpiScale));
            PenWarnDash.DashPattern = new float[] { 4f * dpiScale, 3f * dpiScale };

            PenIcon = new Pen(ColorTextSecondary, Math.Max(1.5f, 1.6f * dpiScale));
            PenIcon.StartCap = LineCap.Round;
            PenIcon.EndCap = LineCap.Round;
            PenIcon.LineJoin = LineJoin.Round;

            PenIconActive = new Pen(ColorTeal, Math.Max(1.6f, 1.75f * dpiScale));
            PenIconActive.StartCap = LineCap.Round;
            PenIconActive.EndCap = LineCap.Round;
            PenIconActive.LineJoin = LineJoin.Round;

            SfLeft = new StringFormat(StringFormat.GenericTypographic);
            SfLeft.Alignment = StringAlignment.Near;
            SfLeft.LineAlignment = StringAlignment.Center;
            SfLeft.FormatFlags = StringFormatFlags.NoWrap;
            SfLeft.Trimming = StringTrimming.EllipsisCharacter;

            SfRight = new StringFormat(StringFormat.GenericTypographic);
            SfRight.Alignment = StringAlignment.Far;
            SfRight.LineAlignment = StringAlignment.Center;
            SfRight.FormatFlags = StringFormatFlags.NoWrap;
            SfRight.Trimming = StringTrimming.EllipsisCharacter;

            SfCenter = new StringFormat(StringFormat.GenericTypographic);
            SfCenter.Alignment = StringAlignment.Center;
            SfCenter.LineAlignment = StringAlignment.Center;
            SfCenter.FormatFlags = StringFormatFlags.NoWrap;
            SfCenter.Trimming = StringTrimming.EllipsisCharacter;

            SfWrapLeft = new StringFormat(StringFormat.GenericDefault);
            SfWrapLeft.Alignment = StringAlignment.Near;
            SfWrapLeft.LineAlignment = StringAlignment.Near;
            SfWrapLeft.FormatFlags = StringFormatFlags.LineLimit;
            SfWrapLeft.Trimming = StringTrimming.EllipsisCharacter;
        }

        public int S(int logicalPx) { return (int)Math.Round(logicalPx * Scale); }
        public float Sf(float logicalPx) { return logicalPx * Scale; }

        public void DrawSmoothText(Graphics g, string text, Font font, Brush brush, RectangleF bounds, StringFormat sf, bool antiAliasDisplay)
        {
            if (string.IsNullOrEmpty(text) || bounds.Width <= 1f || bounds.Height <= 1f) return;
            TextRenderingHint prev = g.TextRenderingHint;
            bool useSmoothAa = antiAliasDisplay || !IsLight || IsEnglish;
            g.TextRenderingHint = useSmoothAa ? TextRenderingHint.AntiAliasGridFit : TextRenderingHint.ClearTypeGridFit;
            g.DrawString(text, font, brush, bounds, sf);
            g.TextRenderingHint = prev;
        }

        public void DrawLeft(Graphics g, string text, Font font, Brush brush, Rectangle r)
        {
            DrawSmoothText(g, text, font, brush, r, SfLeft, font.Size >= 17.5f * Scale);
        }

        public void DrawRight(Graphics g, string text, Font font, Brush brush, Rectangle r)
        {
            DrawSmoothText(g, text, font, brush, r, SfRight, font.Size >= 17.5f * Scale);
        }

        public void DrawRightDisplay(Graphics g, string text, Font font, Brush brush, Rectangle r)
        {
            DrawSmoothText(g, text, font, brush, r, SfRight, true);
        }

        public void DrawCenter(Graphics g, string text, Font font, Brush brush, Rectangle r)
        {
            DrawSmoothText(g, text, font, brush, r, SfCenter, font.Size >= 17.5f * Scale);
        }

        public void DrawCenterMono(Graphics g, string text, Font font, Brush brush, Rectangle r)
        {
            DrawSmoothText(g, text, font, brush, r, SfCenter, false);
        }

        public void DrawWrapLeft(Graphics g, string text, Font font, Brush brush, Rectangle r)
        {
            DrawSmoothText(g, text, font, brush, r, SfWrapLeft, false);
        }

        public void Dispose()
        {
            FontCrest.Dispose();
            FontDialHero.Dispose();
            FontDialHeroCompact.Dispose();
            FontDialScale.Dispose();
            FontPodValueMono.Dispose();
            FontTableMono.Dispose();
            FontUnitEn.Dispose();

            FontHeroHeadlineCn.Dispose();
            FontPageTitleCn.Dispose();
            FontCardTitleCn.Dispose();
            FontLabelBoldCn.Dispose();
            FontLabelCn.Dispose();
            FontSmallCn.Dispose();
            FontBadgeCn.Dispose();

            BrushChassisBg.Dispose();
            BrushOuterFrame.Dispose();
            BrushSidebarScrim.Dispose();
            BrushNavActivePill.Dispose();
            BrushChromeScrim.Dispose();
            BrushCardScrim.Dispose();
            BrushWellScrim.Dispose();
            BrushWellBg.Dispose();
            BrushPodBg.Dispose();
            BrushHeaderHover.Dispose();
            BrushCrestFill.Dispose();
            BrushGroupRowBg.Dispose();
            BrushTableOdd.Dispose();
            BrushTableEven.Dispose();
            BrushZebraOdd.Dispose();
            BrushZebraEven.Dispose();
            BrushDialFace.Dispose();
            BrushBadgeBg.Dispose();

            BrushCtrlNormal.Dispose();
            BrushCtrlHover.Dispose();
            BrushCtrlActive.Dispose();
            BrushCloseHover.Dispose();
            BrushPrimaryBtn.Dispose();
            BrushPrimaryBtnHover.Dispose();
            BrushOnPrimary.Dispose();

            BrushMintPillBg.Dispose();
            BrushMintPillFg.Dispose();
            BrushAiPillBg.Dispose();
            BrushAiPillFg.Dispose();
            BrushMsiBand.Dispose();
            BrushBarTrack.Dispose();
            BrushAccentBar.Dispose();
            BrushToggleOff.Dispose();

            BrushSoftTeal.Dispose();
            BrushSoftOk.Dispose();
            BrushSoftWarn.Dispose();
            BrushSoftDanger.Dispose();
            BrushSoftSleep.Dispose();

            BrushTextHero.Dispose();
            BrushTextPrimary.Dispose();
            BrushTextSecondary.Dispose();
            BrushTextMuted.Dispose();
            BrushTextDisabled.Dispose();
            BrushPointerFill.Dispose();

            BrushTeal.Dispose();
            BrushCyan.Dispose();
            BrushViolet.Dispose();
            BrushOk.Dispose();
            BrushWarn.Dispose();
            BrushDanger.Dispose();
            BrushSleep.Dispose();

            PenBorder.Dispose();
            PenCardTopHighlight.Dispose();
            PenDivider.Dispose();
            PenRowHairline.Dispose();
            PenBevelDark.Dispose();
            PenBadgeBorder.Dispose();
            PenTeal.Dispose();
            PenAccent.Dispose();
            PenFocus.Dispose();
            PenWarnDash.Dispose();
            PenDanger.Dispose();
            PenSleep.Dispose();

            PenZoneSafeLit.Dispose();
            PenZoneSafeDim.Dispose();
            PenZoneWorkLit.Dispose();
            PenZoneWorkDim.Dispose();
            PenZoneRedLit.Dispose();
            PenZoneRedDim.Dispose();

            PenTickMajor.Dispose();
            PenTickMinor.Dispose();
            PenPointerOutline.Dispose();
            PenIcon.Dispose();
            PenIconActive.Dispose();

            SfLeft.Dispose();
            SfRight.Dispose();
            SfCenter.Dispose();
            SfWrapLeft.Dispose();
        }
    }
}
