using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PulseGuard
{
    public enum HardwareIconKind
    {
        Cpu = 0,
        Gpu = 1,
        Motherboard = 2,
        Ram = 3,
        Storage = 4,
        Cooler = 5,
        Psu = 6,
        Chassis = 7,
        Display = 8,
        CaseFan = 9,
        NavHome = 10,
        NavDetails = 11,
        NavCheckup = 12,
        NavProfile = 13,
        NavOsd = 14,
        HealthShield = 15,
        NicPort = 16,
        SettingsGear = 17
    }

    /// <summary>
    /// Crisp normalized 24x24 GDI+ vector icon library for PC hardware components and navigation.
    /// Replaces text category tags with recognizable hardware silhouettes (CPU die, dual-fan GPU, DIMM, M.2, AIO, PSU, Case).
    /// </summary>
    internal static class HardwareVectorIcons
    {
        public static HardwareIconKind FromSlotKey(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey)) return HardwareIconKind.Cpu;
            switch (slotKey.ToLowerInvariant())
            {
                case "cpu": return HardwareIconKind.Cpu;
                case "gpu": return HardwareIconKind.Gpu;
                case "mobo": return HardwareIconKind.Motherboard;
                case "ram": return HardwareIconKind.Ram;
                case "storage": return HardwareIconKind.Storage;
                case "cooler": return HardwareIconKind.Cooler;
                case "psu": return HardwareIconKind.Psu;
                case "chassis": return HardwareIconKind.Chassis;
                case "display_net": return HardwareIconKind.Display;
                case "case_fans": return HardwareIconKind.CaseFan;
                case "health": return HardwareIconKind.HealthShield;
                case "nic": return HardwareIconKind.NicPort;
                default: return HardwareIconKind.Cpu;
            }
        }

        public static void Draw(Graphics g, HardwareIconKind kind, Rectangle bounds, Color strokeColor)
        {
            Draw(g, kind, bounds, strokeColor, Color.FromArgb(44, strokeColor));
        }

        public static void Draw(Graphics g, HardwareIconKind kind, Rectangle bounds, Color strokeColor, Color accentFill)
        {
            if (bounds.Width < 10 || bounds.Height < 10) return;
            SmoothingMode prevSmooth = g.SmoothingMode;
            PixelOffsetMode prevOffset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float size = Math.Min(bounds.Width, bounds.Height);
            float ox = bounds.X + (bounds.Width - size) * 0.5f;
            float oy = bounds.Y + (bounds.Height - size) * 0.5f;
            float u = size / 24.0f;
            float penW = Math.Max(1.45f, 1.75f * u);
            float thinW = Math.Max(1.15f, 1.35f * u);

            using (Pen mainPen = new Pen(strokeColor, penW))
            using (Pen subPen = new Pen(strokeColor, thinW))
            using (SolidBrush fillBr = new SolidBrush(accentFill))
            using (SolidBrush solidStrokeBr = new SolidBrush(strokeColor))
            {
                mainPen.StartCap = LineCap.Round;
                mainPen.EndCap = LineCap.Round;
                mainPen.LineJoin = LineJoin.Round;
                subPen.StartCap = LineCap.Round;
                subPen.EndCap = LineCap.Round;
                subPen.LineJoin = LineJoin.Round;

                switch (kind)
                {
                    case HardwareIconKind.Cpu:
                        DrawCpuChip(g, ox, oy, u, mainPen, subPen, fillBr);
                        break;
                    case HardwareIconKind.Gpu:
                        DrawDualFanGpu(g, ox, oy, u, mainPen, subPen, fillBr);
                        break;
                    case HardwareIconKind.Motherboard:
                        DrawMotherboard(g, ox, oy, u, mainPen, subPen, fillBr);
                        break;
                    case HardwareIconKind.Ram:
                        DrawRamStick(g, ox, oy, u, mainPen, subPen, fillBr);
                        break;
                    case HardwareIconKind.Storage:
                        DrawNvmeDrive(g, ox, oy, u, mainPen, subPen, fillBr);
                        break;
                    case HardwareIconKind.Cooler:
                    case HardwareIconKind.CaseFan:
                        DrawFanCooler(g, ox, oy, u, mainPen, subPen, fillBr, kind == HardwareIconKind.Cooler);
                        break;
                    case HardwareIconKind.Psu:
                        DrawPowerSupply(g, ox, oy, u, mainPen, subPen, solidStrokeBr);
                        break;
                    case HardwareIconKind.Chassis:
                        DrawPcChassis(g, ox, oy, u, mainPen, subPen, fillBr);
                        break;
                    case HardwareIconKind.Display:
                        DrawMonitor(g, ox, oy, u, mainPen, subPen);
                        break;
                    case HardwareIconKind.NavHome:
                        DrawNavGauge(g, ox, oy, u, mainPen, solidStrokeBr);
                        break;
                    case HardwareIconKind.NavDetails:
                        DrawNavTable(g, ox, oy, u, mainPen, subPen);
                        break;
                    case HardwareIconKind.NavCheckup:
                        DrawNavCheckup(g, ox, oy, u, mainPen, subPen);
                        break;
                    case HardwareIconKind.NavProfile:
                        DrawCpuChip(g, ox, oy, u, mainPen, subPen, fillBr);
                        break;
                    case HardwareIconKind.NavOsd:
                        DrawMonitor(g, ox, oy, u, mainPen, subPen);
                        break;
                    case HardwareIconKind.HealthShield:
                        DrawHealthShield(g, ox, oy, u, mainPen, subPen, fillBr);
                        break;
                    case HardwareIconKind.NicPort:
                        DrawNicPort(g, ox, oy, u, mainPen, subPen, fillBr);
                        break;
                    case HardwareIconKind.SettingsGear:
                        DrawSettingsGear(g, ox, oy, u, mainPen, subPen);
                        break;
                }
            }

            g.SmoothingMode = prevSmooth;
            g.PixelOffsetMode = prevOffset;
        }

        private static void DrawHealthShield(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush fillBr)
        {
            PointF[] shield = new PointF[]
            {
                new PointF(ox + 12.0f * u, oy + 2.8f * u),
                new PointF(ox + 19.6f * u, oy + 5.8f * u),
                new PointF(ox + 18.8f * u, oy + 13.4f * u),
                new PointF(ox + 12.0f * u, oy + 21.0f * u),
                new PointF(ox + 5.2f * u, oy + 13.4f * u),
                new PointF(ox + 4.4f * u, oy + 5.8f * u)
            };
            g.FillPolygon(fillBr, shield);
            g.DrawPolygon(mainPen, shield);
            PointF[] pulse = new PointF[]
            {
                new PointF(ox + 7.6f * u, oy + 12.0f * u),
                new PointF(ox + 10.0f * u, oy + 12.0f * u),
                new PointF(ox + 11.3f * u, oy + 8.8f * u),
                new PointF(ox + 13.1f * u, oy + 15.0f * u),
                new PointF(ox + 14.3f * u, oy + 12.0f * u),
                new PointF(ox + 16.5f * u, oy + 12.0f * u)
            };
            g.DrawLines(subPen, pulse);
        }

        private static void DrawNicPort(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush fillBr)
        {
            DrawRoundRect(g, mainPen, ox + 3.5f * u, oy + 4.5f * u, 17.0f * u, 15.0f * u, 1.8f * u);
            g.FillRectangle(fillBr, ox + 6.5f * u, oy + 7.5f * u, 11.0f * u, 6.8f * u);
            g.DrawRectangle(subPen, ox + 6.5f * u, oy + 7.5f * u, 11.0f * u, 6.8f * u);
            g.DrawRectangle(subPen, ox + 9.2f * u, oy + 14.3f * u, 5.6f * u, 2.5f * u);
            for (int i = 0; i < 4; i++)
            {
                float px = ox + (8.2f + i * 2.5f) * u;
                g.DrawLine(subPen, px, oy + 7.8f * u, px, oy + 10.6f * u);
            }
        }

        private static void DrawCpuChip(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush fillBr)
        {
            // Outer IC package (6..18) + inner silicon die (9.5..14.5) + 3 pins on each side
            DrawRoundRect(g, mainPen, ox + 5.5f * u, oy + 5.5f * u, 13f * u, 13f * u, 2.2f * u);
            g.FillRectangle(fillBr, ox + 9.5f * u, oy + 9.5f * u, 5f * u, 5f * u);
            g.DrawRectangle(subPen, ox + 9.5f * u, oy + 9.5f * u, 5f * u, 5f * u);

            float[] pins = new float[] { 8.5f, 12.0f, 15.5f };
            for (int i = 0; i < 3; i++)
            {
                float p = pins[i] * u;
                g.DrawLine(subPen, ox + p, oy + 2.5f * u, ox + p, oy + 5.3f * u);
                g.DrawLine(subPen, ox + p, oy + 18.7f * u, ox + p, oy + 21.5f * u);
                g.DrawLine(subPen, ox + 2.5f * u, oy + p, ox + 5.3f * u, oy + p);
                g.DrawLine(subPen, ox + 18.7f * u, oy + p, ox + 21.5f * u, oy + p);
            }
        }

        private static void DrawDualFanGpu(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush fillBr)
        {
            // Left PCIe I/O bracket
            g.DrawLine(mainPen, ox + 2.5f * u, oy + 5.0f * u, ox + 2.5f * u, oy + 19.5f * u);
            g.DrawLine(mainPen, ox + 1.5f * u, oy + 5.0f * u, ox + 3.5f * u, oy + 5.0f * u);

            // GPU shroud rectangle
            DrawRoundRect(g, mainPen, ox + 3.8f * u, oy + 6.2f * u, 18.2f * u, 10.6f * u, 1.8f * u);

            // Bottom PCIe x16 gold-finger connector tab
            g.FillRectangle(fillBr, ox + 7.2f * u, oy + 16.9f * u, 9.5f * u, 2.2f * u);
            g.DrawLine(subPen, ox + 7.2f * u, oy + 19.1f * u, ox + 16.7f * u, oy + 19.1f * u);

            // Dual Cooling Fans (Left fan @ x=8.8, Right fan @ x=16.8, y=11.5)
            float[] fxs = new float[] { 8.8f, 16.8f };
            float fy = oy + 11.5f * u;
            float fr = 3.3f * u;
            for (int i = 0; i < 2; i++)
            {
                float fx = ox + fxs[i] * u;
                g.DrawEllipse(subPen, fx - fr, fy - fr, fr * 2f, fr * 2f);
                g.DrawLine(subPen, fx - fr * 0.65f, fy - fr * 0.65f, fx + fr * 0.65f, fy + fr * 0.65f);
                g.DrawLine(subPen, fx + fr * 0.65f, fy - fr * 0.65f, fx - fr * 0.65f, fy + fr * 0.65f);
            }
        }

        private static void DrawMotherboard(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush fillBr)
        {
            DrawRoundRect(g, mainPen, ox + 3.5f * u, oy + 3.0f * u, 17.0f * u, 18.0f * u, 1.8f * u);
            // CPU Socket
            g.FillRectangle(fillBr, ox + 6.8f * u, oy + 6.2f * u, 5.5f * u, 5.5f * u);
            g.DrawRectangle(subPen, ox + 6.8f * u, oy + 6.2f * u, 5.5f * u, 5.5f * u);
            // 2 vertical DDR DIMM slots
            g.DrawLine(subPen, ox + 15.2f * u, oy + 5.8f * u, ox + 15.2f * u, oy + 12.5f * u);
            g.DrawLine(subPen, ox + 17.6f * u, oy + 5.8f * u, ox + 17.6f * u, oy + 12.5f * u);
            // Horizontal PCIe x16 slot + PCH heatsink
            g.DrawLine(mainPen, ox + 6.2f * u, oy + 15.6f * u, ox + 14.8f * u, oy + 15.6f * u);
            g.DrawRectangle(subPen, ox + 15.5f * u, oy + 15.2f * u, 2.8f * u, 2.8f * u);
        }

        private static void DrawRamStick(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush fillBr)
        {
            // Horizontal DIMM PCB (2.5..21.5, y=7..15.5)
            DrawRoundRect(g, mainPen, ox + 2.2f * u, oy + 6.8f * u, 19.6f * u, 8.8f * u, 1.4f * u);
            // 4 DRAM IC chips
            for (int i = 0; i < 4; i++)
            {
                float cx = ox + (4.5f + i * 4.2f) * u;
                g.FillRectangle(fillBr, cx, oy + 9.0f * u, 2.6f * u, 4.2f * u);
                g.DrawRectangle(subPen, cx, oy + 9.0f * u, 2.6f * u, 4.2f * u);
            }
            // Gold edge contact strip with key notch
            g.DrawLine(subPen, ox + 4.0f * u, oy + 17.6f * u, ox + 10.6f * u, oy + 17.6f * u);
            g.DrawLine(subPen, ox + 13.0f * u, oy + 17.6f * u, ox + 20.0f * u, oy + 17.6f * u);
        }

        private static void DrawNvmeDrive(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush fillBr)
        {
            // M.2 2280 stick silhouette with left connector tab and right screw notch
            DrawRoundRect(g, mainPen, ox + 4.2f * u, oy + 7.2f * u, 17.2f * u, 9.6f * u, 1.6f * u);
            g.DrawLine(mainPen, ox + 2.2f * u, oy + 9.2f * u, ox + 4.2f * u, oy + 9.2f * u);
            g.DrawLine(mainPen, ox + 2.2f * u, oy + 14.8f * u, ox + 4.2f * u, oy + 14.8f * u);
            g.DrawLine(subPen, ox + 2.2f * u, oy + 9.2f * u, ox + 2.2f * u, oy + 14.8f * u);
            // Controller + NAND chip
            g.FillRectangle(fillBr, ox + 6.8f * u, oy + 9.5f * u, 4.2f * u, 5.0f * u);
            g.DrawRectangle(subPen, ox + 6.8f * u, oy + 9.5f * u, 4.2f * u, 5.0f * u);
            g.DrawRectangle(subPen, ox + 13.0f * u, oy + 9.5f * u, 5.2f * u, 5.0f * u);
        }

        private static void DrawFanCooler(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush fillBr, bool withAioTubes)
        {
            DrawRoundRect(g, mainPen, ox + 3.5f * u, oy + 3.5f * u, 17.0f * u, 17.0f * u, 3.2f * u);
            float cx = ox + 12.0f * u;
            float cy = oy + 12.0f * u;
            float rHub = 2.3f * u;
            g.FillEllipse(fillBr, cx - rHub, cy - rHub, rHub * 2f, rHub * 2f);
            g.DrawEllipse(subPen, cx - rHub, cy - rHub, rHub * 2f, rHub * 2f);

            // 4 curved impeller arcs
            float rBlade = 5.8f * u;
            for (int i = 0; i < 4; i++)
            {
                float ang = i * 90f + 18f;
                g.DrawArc(subPen, cx - rBlade, cy - rBlade, rBlade * 2f, rBlade * 2f, ang, 48f);
            }
            if (withAioTubes)
            {
                g.DrawLine(subPen, ox + 8.5f * u, oy + 1.8f * u, ox + 8.5f * u, oy + 3.5f * u);
                g.DrawLine(subPen, ox + 15.5f * u, oy + 1.8f * u, ox + 15.5f * u, oy + 3.5f * u);
            }
        }

        private static void DrawPowerSupply(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush boltBr)
        {
            DrawRoundRect(g, mainPen, ox + 2.8f * u, oy + 5.2f * u, 18.4f * u, 13.6f * u, 2.0f * u);
            // Left PSU fan grille lines
            g.DrawLine(subPen, ox + 5.5f * u, oy + 8.5f * u, ox + 10.2f * u, oy + 8.5f * u);
            g.DrawLine(subPen, ox + 5.5f * u, oy + 12.0f * u, ox + 10.2f * u, oy + 12.0f * u);
            g.DrawLine(subPen, ox + 5.5f * u, oy + 15.5f * u, ox + 10.2f * u, oy + 15.5f * u);

            // Crisp lightning bolt on right half
            PointF[] bolt = new PointF[]
            {
                new PointF(ox + 16.2f * u, oy + 7.4f * u),
                new PointF(ox + 12.8f * u, oy + 12.4f * u),
                new PointF(ox + 15.3f * u, oy + 12.4f * u),
                new PointF(ox + 14.0f * u, oy + 16.8f * u),
                new PointF(ox + 18.0f * u, oy + 11.4f * u),
                new PointF(ox + 15.5f * u, oy + 11.4f * u)
            };
            g.FillPolygon(boltBr, bolt);
        }

        private static void DrawPcChassis(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen, Brush fillBr)
        {
            // Mid-tower tempered glass PC case
            DrawRoundRect(g, mainPen, ox + 5.0f * u, oy + 2.8f * u, 14.0f * u, 17.6f * u, 1.8f * u);
            // Side glass window
            g.FillRectangle(fillBr, ox + 7.2f * u, oy + 5.4f * u, 7.6f * u, 10.8f * u);
            g.DrawRectangle(subPen, ox + 7.2f * u, oy + 5.4f * u, 7.6f * u, 10.8f * u);
            // Front mesh intake bar + feet
            g.DrawLine(subPen, ox + 16.8f * u, oy + 5.4f * u, ox + 16.8f * u, oy + 17.5f * u);
            g.DrawLine(mainPen, ox + 7.0f * u, oy + 21.4f * u, ox + 9.2f * u, oy + 21.4f * u);
            g.DrawLine(mainPen, ox + 14.8f * u, oy + 21.4f * u, ox + 17.0f * u, oy + 21.4f * u);
        }

        private static void DrawMonitor(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen)
        {
            DrawRoundRect(g, mainPen, ox + 2.8f * u, oy + 4.2f * u, 18.4f * u, 12.2f * u, 1.8f * u);
            g.DrawLine(subPen, ox + 12.0f * u, oy + 16.4f * u, ox + 12.0f * u, oy + 19.8f * u);
            g.DrawLine(mainPen, ox + 8.0f * u, oy + 19.8f * u, ox + 16.0f * u, oy + 19.8f * u);
        }

        private static void DrawNavGauge(Graphics g, float ox, float oy, float u, Pen mainPen, Brush dotBr)
        {
            // Clean 2x2 bento overview icon (Kaspersky-inspired dashboard glyph)
            DrawRoundRect(g, mainPen, ox + 3.8f * u, oy + 3.8f * u, 6.8f * u, 6.8f * u, 1.8f * u);
            DrawRoundRect(g, mainPen, ox + 3.8f * u, oy + 13.4f * u, 6.8f * u, 6.8f * u, 1.8f * u);
            DrawRoundRect(g, mainPen, ox + 13.4f * u, oy + 13.4f * u, 6.8f * u, 6.8f * u, 1.8f * u);
            g.FillEllipse(dotBr, ox + 13.6f * u, oy + 4.0f * u, 6.4f * u, 6.4f * u);
        }

        private static void DrawNavTable(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen)
        {
            DrawRoundRect(g, mainPen, ox + 3.5f * u, oy + 4.2f * u, 17.0f * u, 15.6f * u, 1.8f * u);
            g.DrawLine(subPen, ox + 3.5f * u, oy + 9.4f * u, ox + 20.5f * u, oy + 9.4f * u);
            g.DrawLine(subPen, ox + 3.5f * u, oy + 14.6f * u, ox + 20.5f * u, oy + 14.6f * u);
            g.DrawLine(subPen, ox + 12.0f * u, oy + 9.4f * u, ox + 12.0f * u, oy + 19.8f * u);
        }

        private static void DrawNavCheckup(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen)
        {
            // Crisp security/health shield with checkmark
            PointF[] shield = new PointF[]
            {
                new PointF(ox + 12.0f * u, oy + 2.8f * u),
                new PointF(ox + 19.4f * u, oy + 5.7f * u),
                new PointF(ox + 18.6f * u, oy + 13.4f * u),
                new PointF(ox + 12.0f * u, oy + 20.8f * u),
                new PointF(ox + 5.4f * u, oy + 13.4f * u),
                new PointF(ox + 4.6f * u, oy + 5.7f * u)
            };
            g.DrawPolygon(mainPen, shield);
            PointF[] check = new PointF[]
            {
                new PointF(ox + 8.7f * u, oy + 11.8f * u),
                new PointF(ox + 11.1f * u, oy + 14.3f * u),
                new PointF(ox + 15.6f * u, oy + 9.4f * u)
            };
            g.DrawLines(mainPen, check);
        }

        private static void DrawSettingsGear(Graphics g, float ox, float oy, float u, Pen mainPen, Pen subPen)
        {
            float cx = ox + 12.0f * u;
            float cy = oy + 12.0f * u;
            float rInner = 3.2f * u;
            float rRoot = 6.4f * u;
            float rTip = 8.9f * u;

            PointF[] gear = new PointF[32];
            for (int i = 0; i < 8; i++)
            {
                double baseAng = (i * 45.0) * Math.PI / 180.0;
                double a0 = baseAng - 0.23;
                double a1 = baseAng - 0.14;
                double a2 = baseAng + 0.14;
                double a3 = baseAng + 0.23;
                gear[i * 4 + 0] = new PointF(cx + (float)Math.Cos(a0) * rRoot, cy + (float)Math.Sin(a0) * rRoot);
                gear[i * 4 + 1] = new PointF(cx + (float)Math.Cos(a1) * rTip, cy + (float)Math.Sin(a1) * rTip);
                gear[i * 4 + 2] = new PointF(cx + (float)Math.Cos(a2) * rTip, cy + (float)Math.Sin(a2) * rTip);
                gear[i * 4 + 3] = new PointF(cx + (float)Math.Cos(a3) * rRoot, cy + (float)Math.Sin(a3) * rRoot);
            }
            g.DrawPolygon(subPen, gear);
            g.DrawEllipse(mainPen, cx - rInner, cy - rInner, rInner * 2f, rInner * 2f);
        }

        private static void DrawRoundRect(Graphics g, Pen pen, float x, float y, float w, float h, float r)
        {
            float d = Math.Min(Math.Min(w, h) * 0.5f, r) * 2f;
            if (d <= 1f)
            {
                g.DrawRectangle(pen, x, y, w, h);
                return;
            }
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddArc(x, y, d, d, 180f, 90f);
                p.AddArc(x + w - d, y, d, d, 270f, 90f);
                p.AddArc(x + w - d, y + h - d, d, d, 0f, 90f);
                p.AddArc(x, y + h - d, d, d, 90f, 90f);
                p.CloseFigure();
                g.DrawPath(pen, p);
            }
        }
    }
}
