using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PulseGuard
{
    /// <summary>
    /// Bespoke Per-Page Hardware Vector Emblem & Circuit Crest Renderer (Dark & Light Dual-Suite).
    /// Replaces full-page background illustrations with crisp, self-contained jewel-gradient vector emblems
    /// and stepped PCB telemetry horizon traces tailored to each page's hardware identity.
    /// </summary>
    internal static class PageVectorEmblems
    {
        private struct EmblemPalette
        {
            public Color CoreGradStart;
            public Color CoreGradEnd;
            public Color WingPrimary;
            public Color WingSecondary;
        }

        private static EmblemPalette GetPalette(string key, bool isLight)
        {
            EmblemPalette p = new EmblemPalette();
            if (key == "checkup")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x05, 0x96, 0x69) : Color.FromArgb(232, 0x10, 0xB9, 0x81);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x4F, 0x46, 0xE5) : Color.FromArgb(232, 0x63, 0x66, 0xF1);
                p.WingPrimary   = isLight ? Color.FromArgb(0x0D, 0x94, 0x88) : Color.FromArgb(0x34, 0xD3, 0x99);
                p.WingSecondary = isLight ? Color.FromArgb(0x6D, 0x28, 0xD9) : Color.FromArgb(0x8B, 0x5C, 0xF6);
            }
            else if (key == "cpu")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x02, 0x84, 0xC7) : Color.FromArgb(232, 0x0E, 0xA5, 0xE9);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x1D, 0x4E, 0xD8) : Color.FromArgb(232, 0x4F, 0x46, 0xE5);
                p.WingPrimary   = isLight ? Color.FromArgb(0x02, 0x84, 0xC7) : Color.FromArgb(0x38, 0xBD, 0xF8);
                p.WingSecondary = isLight ? Color.FromArgb(0x25, 0x63, 0xEB) : Color.FromArgb(0x81, 0x8C, 0xF8);
            }
            else if (key == "gpu")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x7C, 0x3A, 0xED) : Color.FromArgb(232, 0x8B, 0x5C, 0xF6);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x08, 0x91, 0xB2) : Color.FromArgb(232, 0x06, 0xB6, 0xD4);
                p.WingPrimary   = isLight ? Color.FromArgb(0x6D, 0x28, 0xD9) : Color.FromArgb(0xA7, 0x8B, 0xFA);
                p.WingSecondary = isLight ? Color.FromArgb(0x08, 0x91, 0xB2) : Color.FromArgb(0x22, 0xD3, 0xEE);
            }
            else if (key == "cooler")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x08, 0x91, 0xB2) : Color.FromArgb(232, 0x06, 0xB6, 0xD4);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x25, 0x63, 0xEB) : Color.FromArgb(232, 0x3B, 0x82, 0xF6);
                p.WingPrimary   = isLight ? Color.FromArgb(0x08, 0x91, 0xB2) : Color.FromArgb(0x22, 0xD3, 0xEE);
                p.WingSecondary = isLight ? Color.FromArgb(0x25, 0x63, 0xEB) : Color.FromArgb(0x60, 0xA5, 0xFA);
            }
            else if (key == "ram")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x25, 0x63, 0xEB) : Color.FromArgb(232, 0x3B, 0x82, 0xF6);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x7C, 0x3A, 0xED) : Color.FromArgb(232, 0x8B, 0x5C, 0xF6);
                p.WingPrimary   = isLight ? Color.FromArgb(0x25, 0x63, 0xEB) : Color.FromArgb(0x60, 0xA5, 0xFA);
                p.WingSecondary = isLight ? Color.FromArgb(0xB4, 0x53, 0x09) : Color.FromArgb(0xFB, 0xBF, 0x24);
            }
            else if (key == "disk_hdd")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x1D, 0x4E, 0xD8) : Color.FromArgb(232, 0x3B, 0x82, 0xF6);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x7E, 0x22, 0xCE) : Color.FromArgb(232, 0x93, 0x33, 0xEA);
                p.WingPrimary   = isLight ? Color.FromArgb(0x1D, 0x4E, 0xD8) : Color.FromArgb(0x60, 0xA5, 0xFA);
                p.WingSecondary = isLight ? Color.FromArgb(0x7E, 0x22, 0xCE) : Color.FromArgb(0xC0, 0x84, 0xFC);
            }
            else if (key == "disk_nvme_b")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x0D, 0x94, 0x88) : Color.FromArgb(232, 0x14, 0xB8, 0xA6);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x43, 0x38, 0xCA) : Color.FromArgb(232, 0x63, 0x66, 0xF1);
                p.WingPrimary   = isLight ? Color.FromArgb(0x0D, 0x94, 0x88) : Color.FromArgb(0x2D, 0xD4, 0xBF);
                p.WingSecondary = isLight ? Color.FromArgb(0x43, 0x38, 0xCA) : Color.FromArgb(0x81, 0x8C, 0xF8);
            }
            else if (key == "disk_nvme_a")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x05, 0x96, 0x69) : Color.FromArgb(232, 0x10, 0xB9, 0x81);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x1D, 0x4E, 0xD8) : Color.FromArgb(232, 0x25, 0x63, 0xEB);
                p.WingPrimary   = isLight ? Color.FromArgb(0x05, 0x96, 0x69) : Color.FromArgb(0x34, 0xD3, 0x99);
                p.WingSecondary = isLight ? Color.FromArgb(0x1D, 0x4E, 0xD8) : Color.FromArgb(0x60, 0xA5, 0xFA);
            }
            else if (key == "power")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0xD9, 0x77, 0x06) : Color.FromArgb(232, 0xF5, 0x9E, 0x0B);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0xDC, 0x26, 0x26) : Color.FromArgb(232, 0xEF, 0x44, 0x44);
                p.WingPrimary   = isLight ? Color.FromArgb(0xD9, 0x77, 0x06) : Color.FromArgb(0xFB, 0xBF, 0x24);
                p.WingSecondary = isLight ? Color.FromArgb(0xE1, 0x1D, 0x48) : Color.FromArgb(0xFB, 0x71, 0x85);
            }
            else if (key == "net")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x02, 0x84, 0xC7) : Color.FromArgb(232, 0x06, 0xB6, 0xD4);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x05, 0x96, 0x69) : Color.FromArgb(232, 0x10, 0xB9, 0x81);
                p.WingPrimary   = isLight ? Color.FromArgb(0x02, 0x84, 0xC7) : Color.FromArgb(0x22, 0xD3, 0xEE);
                p.WingSecondary = isLight ? Color.FromArgb(0x05, 0x96, 0x69) : Color.FromArgb(0x34, 0xD3, 0x99);
            }
            else if (key == "profile")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x25, 0x63, 0xEB) : Color.FromArgb(232, 0x3B, 0x82, 0xF6);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x43, 0x38, 0xCA) : Color.FromArgb(232, 0x63, 0x66, 0xF1);
                p.WingPrimary   = isLight ? Color.FromArgb(0x25, 0x63, 0xEB) : Color.FromArgb(0x60, 0xA5, 0xFA);
                p.WingSecondary = isLight ? Color.FromArgb(0x47, 0x55, 0x69) : Color.FromArgb(0x94, 0xA3, 0xB8);
            }
            else if (key == "osd")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x0D, 0x94, 0x88) : Color.FromArgb(232, 0x14, 0xB8, 0xA6);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x4F, 0x46, 0xE5) : Color.FromArgb(232, 0x63, 0x66, 0xF1);
                p.WingPrimary   = isLight ? Color.FromArgb(0x0D, 0x94, 0x88) : Color.FromArgb(0x2D, 0xD4, 0xBF);
                p.WingSecondary = isLight ? Color.FromArgb(0x4F, 0x46, 0xE5) : Color.FromArgb(0x81, 0x8C, 0xF8);
            }
            else if (key == "settings")
            {
                p.CoreGradStart = isLight ? Color.FromArgb(238, 0x25, 0x63, 0xEB) : Color.FromArgb(232, 0x3B, 0x82, 0xF6);
                p.CoreGradEnd   = isLight ? Color.FromArgb(238, 0x0D, 0x94, 0x88) : Color.FromArgb(232, 0x14, 0xB8, 0xA6);
                p.WingPrimary   = isLight ? Color.FromArgb(0x25, 0x63, 0xEB) : Color.FromArgb(0x60, 0xA5, 0xFA);
                p.WingSecondary = isLight ? Color.FromArgb(0x0D, 0x94, 0x88) : Color.FromArgb(0x34, 0xD3, 0x99);
            }
            else
            {
                // home
                p.CoreGradStart = isLight ? Color.FromArgb(234, 0x25, 0x63, 0xEB) : Color.FromArgb(228, 0x12, 0xC2, 0xB9);
                p.CoreGradEnd   = isLight ? Color.FromArgb(234, 0x6D, 0x28, 0xD9) : Color.FromArgb(228, 0x4F, 0x46, 0xE5);
                p.WingPrimary   = isLight ? Color.FromArgb(0x25, 0x63, 0xEB) : Color.FromArgb(0x22, 0xD3, 0xEE);
                p.WingSecondary = isLight ? Color.FromArgb(0x7C, 0x3A, 0xED) : Color.FromArgb(0x63, 0x66, 0xF1);
            }
            return p;
        }

        // ==================== 1. Full-Width Centered Bilateral Crest (Home & Checkup) ====================
        public static void DrawCenteredPageCrest(Graphics g, UiResources res, Rectangle band, string key)
        {
            if (band.Width < 120 || band.Height < 24) return;

            SmoothingMode prev = g.SmoothingMode;
            PixelOffsetMode prevPx = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float cx = band.X + band.Width * 0.5f;
            float cy = band.Y + band.Height * 0.5f;
            float rCore = Math.Min(res.Sf(19.5f), band.Height * 0.44f);
            float rOuter = rCore + res.Sf(4.5f);

            EmblemPalette pal = GetPalette(key, res.IsLight);
            float wingStartOffset = rOuter + res.Sf(12f);
            float maxWingLen = Math.Min(res.Sf(270f), (band.Width * 0.5f) - wingStartOffset - res.Sf(16f));

            if (maxWingLen > res.Sf(48f))
            {
                DrawSteppedCircuitWing(g, res, cx - wingStartOffset, cy, -1, maxWingLen, pal);
                DrawSteppedCircuitWing(g, res, cx + wingStartOffset, cy, 1, maxWingLen, pal);
            }

            DrawEmblemCoreAndRing(g, res, cx, cy, rCore, rOuter, key, pal);

            g.SmoothingMode = prev;
            g.PixelOffsetMode = prevPx;
        }

        // ==================== 2. Header Leading Emblem + Dynamic Open-Span Horizon Wing ====================
        public static int DrawHeaderLeadingEmblem(Graphics g, UiResources res, int headerX, int headerY, int headerH, string key)
        {
            SmoothingMode prev = g.SmoothingMode;
            PixelOffsetMode prevPx = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float rCore = Math.Min(res.Sf(16.5f), headerH * 0.39f);
            float rOuter = rCore + res.Sf(3.8f);
            float cx = headerX + rOuter + res.Sf(2f);
            float cy = headerY + headerH * 0.5f;

            EmblemPalette pal = GetPalette(key, res.IsLight);
            DrawEmblemCoreAndRing(g, res, cx, cy, rCore, rOuter, key, pal);

            g.SmoothingMode = prev;
            g.PixelOffsetMode = prevPx;

            return headerX + (int)Math.Ceiling((rOuter + res.Sf(2f)) * 2f) + res.S(10);
        }

        public static void DrawHeaderHorizonWing(Graphics g, UiResources res, int startX, int maxRightX, float cy, string key)
        {
            float avail = maxRightX - startX;
            if (avail < res.Sf(68f)) return;

            SmoothingMode prev = g.SmoothingMode;
            PixelOffsetMode prevPx = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            EmblemPalette pal = GetPalette(key, res.IsLight);
            float wingLen = Math.Min(res.Sf(290f), avail);
            DrawSteppedCircuitWing(g, res, startX, cy, 1, wingLen, pal);

            g.SmoothingMode = prev;
            g.PixelOffsetMode = prevPx;
        }

        private static void DrawSteppedCircuitWing(Graphics g, UiResources res, float x0, float cy, int dir, float wingLen, EmblemPalette pal)
        {
            Color wingNear = Color.FromArgb(res.IsLight ? 145 : 182, pal.WingPrimary);
            Color wingMid  = Color.FromArgb(res.IsLight ? 72 : 94, pal.WingSecondary);
            Color wingFar  = Color.FromArgb(0, pal.WingSecondary);

            float x1 = x0 + dir * (wingLen * 0.42f);
            float x2 = x0 + dir * wingLen;
            float stepY = res.Sf(4.8f);

            RectangleF gradRect = dir < 0
                ? new RectangleF(x2 - 2f, cy - res.Sf(12f), (x0 - x2) + 4f, res.Sf(24f))
                : new RectangleF(x0 - 2f, cy - res.Sf(12f), (x2 - x0) + 4f, res.Sf(24f));

            using (LinearGradientBrush wBr = new LinearGradientBrush(
                gradRect,
                dir < 0 ? wingFar : wingNear,
                dir < 0 ? wingNear : wingFar,
                0f))
            using (Pen mainTrace = new Pen(wBr, Math.Max(1.25f, res.Sf(1.55f))))
            using (Pen subTrace = new Pen(wingMid, Math.Max(1.0f, res.Sf(1.1f))))
            using (SolidBrush nodeBr = new SolidBrush(wingNear))
            {
                mainTrace.StartCap = LineCap.Round;
                mainTrace.EndCap = LineCap.Round;

                g.DrawLine(mainTrace, x0, cy, x2, cy);

                float sxA = x0 + dir * res.Sf(8f);
                float sxB = x0 + dir * (wingLen * 0.28f);
                float sxC = sxB + dir * stepY;
                float sxD = x0 + dir * (wingLen * 0.58f);
                g.DrawLines(subTrace, new PointF[]
                {
                    new PointF(sxA, cy - stepY),
                    new PointF(sxB, cy - stepY),
                    new PointF(sxC, cy)
                });
                g.DrawLines(subTrace, new PointF[]
                {
                    new PointF(sxA, cy + stepY),
                    new PointF(sxB * 0.5f + sxD * 0.5f, cy + stepY),
                    new PointF(sxB * 0.5f + sxD * 0.5f + dir * stepY, cy)
                });

                float nd1 = res.Sf(2.4f);
                float nd2 = res.Sf(1.9f);
                g.FillEllipse(nodeBr, x0 - nd1, cy - nd1, nd1 * 2f, nd1 * 2f);
                g.FillEllipse(nodeBr, x1 - nd2, cy - nd2, nd2 * 2f, nd2 * 2f);
            }
        }

        // ==================== 3. Bespoke Jewel Medallion Shapes & Inner Hardware Vector Glyphs ====================
        private static void DrawEmblemCoreAndRing(Graphics g, UiResources res, float cx, float cy, float rCore, float rOuter, string key, EmblemPalette pal)
        {
            // Outer Segmented Radar Ring
            RectangleF outerBox = new RectangleF(cx - rOuter, cy - rOuter, rOuter * 2f, rOuter * 2f);
            using (Pen arcPen = new Pen(Color.FromArgb(res.IsLight ? 118 : 148, pal.WingPrimary), Math.Max(1.15f, res.Sf(1.45f))))
            {
                arcPen.StartCap = LineCap.Round;
                arcPen.EndCap = LineCap.Round;
                if (key == "cooler" || key == "disk_hdd" || key == "settings")
                {
                    g.DrawArc(arcPen, outerBox, -75f, 100f);
                    g.DrawArc(arcPen, outerBox, 45f, 100f);
                    g.DrawArc(arcPen, outerBox, 165f, 100f);
                }
                else
                {
                    g.DrawArc(arcPen, outerBox, -62f, 124f);
                    g.DrawArc(arcPen, outerBox, 118f, 124f);
                }
            }

            RectangleF coreGradBox = new RectangleF(cx - rCore - 1f, cy - rCore - 1f, (rCore + 1f) * 2f, (rCore + 1f) * 2f);
            using (LinearGradientBrush coreFill = new LinearGradientBrush(coreGradBox, pal.CoreGradStart, pal.CoreGradEnd, 135f))
            using (Pen rimPen = new Pen(Color.FromArgb(190, 255, 255, 255), Math.Max(1.05f, res.Sf(1.3f))))
            using (Pen glyphPen = new Pen(Color.White, Math.Max(1.45f, res.Sf(1.85f))))
            using (Pen glyphFine = new Pen(Color.FromArgb(225, 255, 255, 255), Math.Max(1.05f, res.Sf(1.25f))))
            {
                glyphPen.StartCap = LineCap.Round;
                glyphPen.EndCap = LineCap.Round;
                glyphPen.LineJoin = LineJoin.Round;
                glyphFine.StartCap = LineCap.Round;
                glyphFine.EndCap = LineCap.Round;
                glyphFine.LineJoin = LineJoin.Round;

                // Medallion Silhouette per Hardware Category
                if (key == "checkup")
                {
                    // Tapered Guardian Shield Silhouette
                    PointF[] sh = new PointF[]
                    {
                        new PointF(cx, cy - rCore * 1.02f),
                        new PointF(cx + rCore * 0.88f, cy - rCore * 0.52f),
                        new PointF(cx + rCore * 0.78f, cy + rCore * 0.34f),
                        new PointF(cx, cy + rCore * 1.04f),
                        new PointF(cx - rCore * 0.78f, cy + rCore * 0.34f),
                        new PointF(cx - rCore * 0.88f, cy - rCore * 0.52f)
                    };
                    g.FillPolygon(coreFill, sh);
                    g.DrawPolygon(rimPen, sh);
                }
                else if (key == "cooler" || key == "disk_hdd" || key == "settings")
                {
                    // Precision Circular Rotor / Platter / Dial Medallion
                    RectangleF cBox = new RectangleF(cx - rCore * 0.94f, cy - rCore * 0.94f, rCore * 1.88f, rCore * 1.88f);
                    g.FillEllipse(coreFill, cBox);
                    g.DrawEllipse(rimPen, cBox);
                }
                else if (key == "cpu" || key == "ram" || key == "disk_nvme_a" || key == "disk_nvme_b" || key == "profile" || key == "osd")
                {
                    // Chamfered Octagonal Silicon Package Medallion
                    float s = rCore * 0.88f;
                    float cut = s * 0.34f;
                    PointF[] oct = new PointF[]
                    {
                        new PointF(cx - s + cut, cy - s),
                        new PointF(cx + s - cut, cy - s),
                        new PointF(cx + s, cy - s + cut),
                        new PointF(cx + s, cy + s - cut),
                        new PointF(cx + s - cut, cy + s),
                        new PointF(cx - s + cut, cy + s),
                        new PointF(cx - s, cy + s - cut),
                        new PointF(cx - s, cy - s + cut)
                    };
                    g.FillPolygon(coreFill, oct);
                    g.DrawPolygon(rimPen, oct);
                }
                else
                {
                    // Hexagonal Telemetry / GPU / Power / Network Medallion
                    PointF[] hex = new PointF[6];
                    for (int i = 0; i < 6; i++)
                    {
                        double ang = (i * 60.0 - 30.0) * Math.PI / 180.0;
                        hex[i] = new PointF(cx + (float)Math.Cos(ang) * rCore, cy + (float)Math.Sin(ang) * rCore);
                    }
                    g.FillPolygon(coreFill, hex);
                    g.DrawPolygon(rimPen, hex);
                }

                // Inner Bespoke White Vector Glyph
                DrawInnerHardwareGlyph(g, cx, cy, rCore, key, glyphPen, glyphFine);
            }
        }

        private static void DrawInnerHardwareGlyph(Graphics g, float cx, float cy, float r, string key, Pen pen, Pen fine)
        {
            if (key == "checkup")
            {
                // Crisp Checkmark + Upper-Right AI 4-Point Sparkle
                g.DrawLines(pen, new PointF[]
                {
                    new PointF(cx - r * 0.38f, cy + r * 0.04f),
                    new PointF(cx - r * 0.08f, cy + r * 0.34f),
                    new PointF(cx + r * 0.42f, cy - r * 0.22f)
                });
                float sx = cx + r * 0.24f, sy = cy - r * 0.44f, sr = r * 0.16f;
                g.DrawLine(fine, sx - sr, sy, sx + sr, sy);
                g.DrawLine(fine, sx, sy - sr, sx, sy + sr);
            }
            else if (key == "cpu")
            {
                // IHS Die Square + Dual CCD Core Blocks + 8 LGA Pins
                float d = r * 0.42f;
                g.DrawRectangle(pen, cx - d, cy - d, d * 2f, d * 2f);
                g.DrawLine(fine, cx, cy - d + 1.5f, cx, cy + d - 1.5f);
                g.DrawLine(fine, cx - d + 1.5f, cy, cx + d - 1.5f, cy);
                float pIn = d + r * 0.08f, pOut = d + r * 0.24f;
                for (int i = -1; i <= 1; i += 2)
                {
                    float off = i * d * 0.52f;
                    g.DrawLine(fine, cx + off, cy - pOut, cx + off, cy - pIn);
                    g.DrawLine(fine, cx + off, cy + pIn, cx + off, cy + pOut);
                    g.DrawLine(fine, cx - pOut, cy + off, cx - pIn, cy + off);
                    g.DrawLine(fine, cx + pIn, cy + off, cx + pOut, cy + off);
                }
            }
            else if (key == "gpu")
            {
                // Isometric Ray-Tracing Prism + Refracted Beam
                PointF pTop = new PointF(cx - r * 0.04f, cy - r * 0.48f);
                PointF pL   = new PointF(cx - r * 0.48f, cy + r * 0.36f);
                PointF pR   = new PointF(cx + r * 0.42f, cy + r * 0.36f);
                g.DrawPolygon(pen, new PointF[] { pTop, pL, pR });
                g.DrawLine(fine, cx - r * 0.58f, cy + r * 0.06f, cx + r * 0.58f, cy - r * 0.18f);
                g.DrawLine(fine, cx + r * 0.14f, cy - r * 0.08f, cx + r * 0.56f, cy + r * 0.14f);
            }
            else if (key == "cooler")
            {
                // Central Rotor Hub + 5 Curved Impeller Blades
                float hr = r * 0.20f;
                g.DrawEllipse(pen, cx - hr, cy - hr, hr * 2f, hr * 2f);
                for (int b = 0; b < 5; b++)
                {
                    double a0 = (b * 72.0 - 90.0) * Math.PI / 180.0;
                    double a1 = a0 + 0.55;
                    PointF b0 = new PointF(cx + (float)Math.Cos(a0) * hr, cy + (float)Math.Sin(a0) * hr);
                    PointF b1 = new PointF(cx + (float)Math.Cos(a0 + 0.25) * r * 0.48f, cy + (float)Math.Sin(a0 + 0.25) * r * 0.48f);
                    PointF b2 = new PointF(cx + (float)Math.Cos(a1) * r * 0.62f, cy + (float)Math.Sin(a1) * r * 0.62f);
                    PointF b3 = new PointF(cx + (float)Math.Cos(a1 + 0.10) * r * 0.64f, cy + (float)Math.Sin(a1 + 0.10) * r * 0.64f);
                    g.DrawBezier(pen, b0, b1, b2, b3);
                }
            }
            else if (key == "ram")
            {
                // Twin Stacked DDR5 Modules + Gold-Finger Ticks
                float mw = r * 1.06f, mh = r * 0.28f;
                for (int m = 0; m < 2; m++)
                {
                    float my = (m == 0) ? (cy - r * 0.38f) : (cy + r * 0.08f);
                    g.DrawRectangle(pen, cx - mw * 0.5f, my, mw, mh);
                    g.DrawLine(fine, cx - mw * 0.22f, my + mh, cx - mw * 0.22f, my + mh + r * 0.10f);
                    g.DrawLine(fine, cx + mw * 0.22f, my + mh, cx + mw * 0.22f, my + mh + r * 0.10f);
                }
            }
            else if (key == "disk_hdd")
            {
                // Concentric Platter Track + Spindle + Actuator Seek Arm
                float pr = r * 0.54f;
                g.DrawArc(pen, cx - pr, cy - pr, pr * 2f, pr * 2f, -45f, 265f);
                g.FillEllipse(Brushes.White, cx - r * 0.13f, cy - r * 0.13f, r * 0.26f, r * 0.26f);
                g.DrawLine(pen, cx + r * 0.44f, cy + r * 0.44f, cx + r * 0.04f, cy + r * 0.08f);
                g.FillEllipse(Brushes.White, cx + r * 0.36f, cy + r * 0.36f, r * 0.16f, r * 0.16f);
            }
            else if (key == "disk_nvme_a" || key == "disk_nvme_b")
            {
                // M.2 SSD Outline + High-Speed Flash Bolt + M-Key Pins
                float sw = r * 1.04f, sh = r * 0.56f;
                g.DrawRectangle(pen, cx - sw * 0.5f, cy - sh * 0.5f, sw, sh);
                if (key == "disk_nvme_b")
                {
                    g.DrawLine(fine, cx - sw * 0.16f, cy - sh * 0.5f, cx - sw * 0.16f, cy + sh * 0.5f);
                    g.DrawLine(fine, cx + sw * 0.18f, cy - sh * 0.5f, cx + sw * 0.18f, cy + sh * 0.5f);
                    g.DrawLine(fine, cx - sw * 0.5f, cy, cx + sw * 0.5f, cy);
                }
                else
                {
                    g.DrawLines(fine, new PointF[]
                    {
                        new PointF(cx + r * 0.08f, cy - r * 0.20f),
                        new PointF(cx - r * 0.12f, cy + r * 0.02f),
                        new PointF(cx + r * 0.10f, cy + r * 0.02f),
                        new PointF(cx - r * 0.08f, cy + r * 0.20f)
                    });
                }
            }
            else if (key == "power")
            {
                // Precision High-Voltage Power Bolt
                PointF[] bolt = new PointF[]
                {
                    new PointF(cx + r * 0.12f, cy - r * 0.54f),
                    new PointF(cx - r * 0.32f, cy + r * 0.04f),
                    new PointF(cx + r * 0.04f, cy + r * 0.04f),
                    new PointF(cx - r * 0.12f, cy + r * 0.54f),
                    new PointF(cx + r * 0.32f, cy - r * 0.04f),
                    new PointF(cx - r * 0.04f, cy - r * 0.04f)
                };
                g.FillPolygon(Brushes.White, bolt);
            }
            else if (key == "net")
            {
                // Constellation Network Hub + 3 Linked Nodes
                PointF pTop = new PointF(cx, cy - r * 0.46f);
                PointF pBL  = new PointF(cx - r * 0.44f, cy + r * 0.32f);
                PointF pBR  = new PointF(cx + r * 0.44f, cy + r * 0.32f);
                PointF pMid = new PointF(cx, cy + r * 0.04f);
                g.DrawLine(fine, pMid, pTop);
                g.DrawLine(fine, pMid, pBL);
                g.DrawLine(fine, pMid, pBR);
                g.DrawPolygon(fine, new PointF[] { pTop, pBL, pBR });
                float nr = r * 0.14f;
                g.FillEllipse(Brushes.White, pMid.X - nr, pMid.Y - nr, nr * 2f, nr * 2f);
                g.FillEllipse(Brushes.White, pTop.X - nr * 0.85f, pTop.Y - nr * 0.85f, nr * 1.7f, nr * 1.7f);
                g.FillEllipse(Brushes.White, pBL.X - nr * 0.85f, pBL.Y - nr * 0.85f, nr * 1.7f, nr * 1.7f);
                g.FillEllipse(Brushes.White, pBR.X - nr * 0.85f, pBR.Y - nr * 0.85f, nr * 1.7f, nr * 1.7f);
            }
            else if (key == "profile")
            {
                // Hardware Spec Blueprint Card Lines + Chip Square
                float bw = r * 0.88f, bh = r * 0.96f;
                g.DrawRectangle(pen, cx - bw * 0.5f, cy - bh * 0.5f, bw, bh);
                g.DrawLine(fine, cx - bw * 0.28f, cy - bh * 0.18f, cx + bw * 0.28f, cy - bh * 0.18f);
                g.DrawLine(fine, cx - bw * 0.28f, cy + bh * 0.06f, cx + bw * 0.28f, cy + bh * 0.06f);
                g.DrawLine(fine, cx - bw * 0.28f, cy + bh * 0.28f, cx + bw * 0.10f, cy + bh * 0.28f);
            }
            else if (key == "osd")
            {
                // 16:9 HUD Viewfinder Corner Brackets + Center Crosshair Dot
                float w = r * 0.54f, h = r * 0.38f, k = r * 0.22f;
                g.DrawLines(pen, new PointF[] { new PointF(cx - w, cy - h + k), new PointF(cx - w, cy - h), new PointF(cx - w + k, cy - h) });
                g.DrawLines(pen, new PointF[] { new PointF(cx + w - k, cy - h), new PointF(cx + w, cy - h), new PointF(cx + w, cy - h + k) });
                g.DrawLines(pen, new PointF[] { new PointF(cx - w, cy + h - k), new PointF(cx - w, cy + h), new PointF(cx - w + k, cy + h) });
                g.DrawLines(pen, new PointF[] { new PointF(cx + w - k, cy + h), new PointF(cx + w, cy + h), new PointF(cx + w, cy + h - k) });
                float dr = r * 0.13f;
                g.FillEllipse(Brushes.White, cx - dr, cy - dr, dr * 2f, dr * 2f);
            }
            else if (key == "settings")
            {
                // Precision 8-Spoke Calibration Gear + Center Ring
                float rIn = r * 0.26f, rMid = r * 0.44f, rTip = r * 0.58f;
                g.DrawEllipse(pen, cx - rMid, cy - rMid, rMid * 2f, rMid * 2f);
                g.FillEllipse(Brushes.White, cx - rIn * 0.55f, cy - rIn * 0.55f, rIn * 1.1f, rIn * 1.1f);
                for (int t = 0; t < 8; t++)
                {
                    double a = (t * 45.0) * Math.PI / 180.0;
                    g.DrawLine(pen,
                        cx + (float)Math.Cos(a) * rMid, cy + (float)Math.Sin(a) * rMid,
                        cx + (float)Math.Cos(a) * rTip, cy + (float)Math.Sin(a) * rTip);
                }
            }
            else
            {
                // Home: Telemetry ECG Pulse Wave
                float wSpan = r * 0.62f;
                PointF[] wave = new PointF[]
                {
                    new PointF(cx - wSpan, cy + r * 0.05f),
                    new PointF(cx - wSpan * 0.42f, cy + r * 0.05f),
                    new PointF(cx - wSpan * 0.14f, cy - r * 0.44f),
                    new PointF(cx + wSpan * 0.18f, cy + r * 0.46f),
                    new PointF(cx + wSpan * 0.44f, cy - r * 0.04f),
                    new PointF(cx + wSpan, cy - r * 0.04f)
                };
                g.DrawLines(pen, wave);
            }
        }
    }
}
