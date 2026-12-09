using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("HybridBuild Launcher")]
[assembly: AssemblyDescription("Hardware-aware launcher for HybridBuild")]
[assembly: AssemblyProduct("HybridBuild")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace GTA6VictoryLauncher
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => ReportCrash(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ReportCrash(e.ExceptionObject as Exception);

            try
            {
                if (args != null && args.Length > 0 && args[0] == "--print-hw")
                {
                    var hw = HardwareProfile.Detect();
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hw-detect.txt"), hw.Describe());
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Ps5LauncherForm());
            }
            catch (Exception ex)
            {
                ReportCrash(ex);
            }
        }

        private static void ReportCrash(Exception ex)
        {
            string msg = ex != null ? ex.ToString() : "Unknown fatal error";
            try
            {
                string log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "launcher-crash.log");
                File.WriteAllText(log, DateTime.Now.ToString("u") + "\r\n" + msg + "\r\n");
            }
            catch { }
            try
            {
                MessageBox.Show("HybridBuild Launcher encountered an error:\n\n" + (ex != null ? ex.Message : msg)
                    + "\n\nDetails saved to launcher-crash.log", "HybridBuild Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
    }

    internal sealed class HardwareProfile
    {
        public string GpuName = "Unknown GPU";
        public uint VendorId;
        public long VramMb = 6144;
        public long RamGb = 16;
        public int CpuThreads = 8;
        public bool IsNvidia { get { return VendorId == 0x10DE; } }
        public bool IsRtx { get { return IsNvidia && GpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0; } }
        public int VramTier
        {
            get
            {
                if (VramMb <= 4600) return 4;
                if (VramMb <= 6800) return 6;
                if (VramMb <= 10500) return 8;
                return 12;
            }
        }
        public int ThinThreads { get { return Math.Max(2, Math.Min(8, CpuThreads / 2)); } }
        public int UnderThreads { get { return Math.Max(2, Math.Min(6, CpuThreads / 3)); } }
        public int LandThreads { get { return Math.Max(2, Math.Min(6, CpuThreads / 3)); } }

        public string ShortGpuTag()
        {
            string g = (GpuName ?? "GPU")
                .Replace("NVIDIA GeForce ", "")
                .Replace("AMD Radeon ", "")
                .Replace("Intel(R) ", "")
                .Replace(" Laptop GPU", "")
                .Trim();
            if (g.Length > 18) g = g.Substring(0, 18).Trim();
            return g.ToUpperInvariant();
        }

        public string ShortSummary()
        {
            string gpu = GpuName.Replace("NVIDIA GeForce ", "").Replace("AMD Radeon ", "").Replace(" Laptop GPU", "");
            return string.Format("HybridBuild · {0} · {1}GB VRAM · {2}GB RAM · {3}T [{4}GB Auto]",
                gpu, Math.Max(1, (int)Math.Round(VramMb / 1024.0)), RamGb, CpuThreads, VramTier);
        }

        public string Describe()
        {
            return string.Format("GPU={0}\r\nVendorId=0x{1:X4}\r\nVramMB={2}\r\nRamGB={3}\r\nCpuThreads={4}\r\nTier={5}GB\r\nIsNvidia={6}\r\nIsRtx={7}\r\nThin/Under/Land={8}/{9}/{10}\r\n",
                GpuName, VendorId, VramMb, RamGb, CpuThreads, VramTier, IsNvidia, IsRtx, ThinThreads, UnderThreads, LandThreads);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        private static long ReadVramMb(RegistryKey k)
        {
            object qw = k.GetValue("HardwareInformation.qwMemorySize");
            if (qw is long) return ((long)qw) >> 20;
            if (qw is ulong) return (long)(((ulong)qw) >> 20);
            if (qw is byte[] && ((byte[])qw).Length >= 8)
                return (long)(BitConverter.ToUInt64((byte[])qw, 0) >> 20);

            object dw = k.GetValue("HardwareInformation.MemorySize");
            if (dw is int) return ((uint)(int)dw) >> 20;
            if (dw is uint) return ((uint)dw) >> 20;
            if (dw is byte[] && ((byte[])dw).Length >= 4)
                return (long)(BitConverter.ToUInt32((byte[])dw, 0) >> 20);
            return 0;
        }

        private static uint ParseVendorId(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            var m = Regex.Match(id, @"VEN_([0-9A-Fa-f]{4})", RegexOptions.IgnoreCase);
            if (!m.Success) return 0;
            uint v;
            return uint.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        public static HardwareProfile Detect()
        {
            var hw = new HardwareProfile();
            hw.CpuThreads = Math.Max(2, Environment.ProcessorCount);

            try
            {
                var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                if (GlobalMemoryStatusEx(ref mem))
                    hw.RamGb = Math.Max(4, (long)Math.Round(mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0)));
            }
            catch { }

            try
            {
                const string dispKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
                using (var root = Registry.LocalMachine.OpenSubKey(dispKey))
                {
                    if (root != null)
                    {
                        long bestVram = -1;
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            if (sub.Length != 4 || !char.IsDigit(sub[0])) continue;
                            try
                            {
                                using (var k = root.OpenSubKey(sub))
                                {
                                    if (k == null) continue;
                                    string name = (k.GetValue("DriverDesc") as string ?? "").Trim();
                                    if (string.IsNullOrEmpty(name)) continue;
                                    if (name.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                    long mb = ReadVramMb(k);
                                    uint ven = ParseVendorId(k.GetValue("MatchingDeviceId") as string);
                                    if (mb > bestVram || (bestVram <= 0 && (ven == 0x10DE || ven == 0x1002)))
                                    {
                                        bestVram = mb;
                                        hw.GpuName = name;
                                        hw.VendorId = ven;
                                        hw.VramMb = mb > 0 ? mb : 4096;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            return hw;
        }
    }

    internal static class UiDraw
    {
        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // Floating PS5 top-bar text tab (zero box, clean white focus + thin underline)
    internal sealed class Ps5NavTab : Control
    {
        public bool Selected;
        private bool hovered;

        public Ps5NavTab(string text)
        {
            Text = text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 11.5f);
            Size = new Size(92, 36);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Color fg = Selected ? Color.White : (hovered ? Color.FromArgb(235, 255, 255, 255) : Color.FromArgb(155, 255, 255, 255));
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height - 4), fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (Selected)
            {
                using (var b = new SolidBrush(Color.White))
                using (var p = UiDraw.RoundRect(new Rectangle(Width / 2 - 14, Height - 4, 28, 3), 2))
                    g.FillPath(b, p);
            }
        }
    }

    // Authentic PS5 Home Row square tile with crisp white focus ring
    internal sealed class Ps5Tile : Control
    {
        public Image TileImage;
        public string Glyph;
        public bool Selected;
        private bool hovered;

        public Ps5Tile(int size)
        {
            Size = new Size(size, size);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 9f);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int pad = Selected ? 5 : 6;
            var inner = new Rectangle(pad, pad, Width - pad * 2, Height - pad * 2);

            if (Selected || hovered)
            {
                var ring = new Rectangle(2, 2, Width - 5, Height - 5);
                using (var rp = UiDraw.RoundRect(ring, 18))
                using (var glow = new Pen(Color.FromArgb(Selected ? 80 : 40, 255, 255, 255), 5f))
                using (var crisp = new Pen(Color.FromArgb(Selected ? 255 : 175, 255, 255, 255), Selected ? 2.2f : 1.4f))
                {
                    g.DrawPath(glow, rp);
                    g.DrawPath(crisp, rp);
                }
            }

            using (var ip = UiDraw.RoundRect(inner, 14))
            {
                if (TileImage != null)
                {
                    g.SetClip(ip);
                    g.DrawImage(TileImage, inner);
                    g.ResetClip();
                }
                else
                {
                    using (var fill = new SolidBrush(Color.FromArgb(Selected ? 155 : 115, 16, 20, 32)))
                    using (var border = new Pen(Color.FromArgb(55, 255, 255, 255), 1f))
                    {
                        g.FillPath(fill, ip);
                        g.DrawPath(border, ip);
                    }
                    if (!string.IsNullOrEmpty(Glyph))
                    {
                        using (var gf = new Font("Segoe UI Symbol", 18f))
                        {
                            TextRenderer.DrawText(g, Glyph, gf,
                                new Rectangle(inner.X, inner.Y + 6, inner.Width, inner.Height - 24),
                                Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                        }
                    }
                    if (!string.IsNullOrEmpty(Text))
                    {
                        TextRenderer.DrawText(g, Text, Font,
                            new Rectangle(inner.X, inner.Bottom - 24, inner.Width, 20),
                            Color.FromArgb(225, 240, 245, 255), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                }
            }
        }
    }

    // PS5 Pill Button (White solid Play button or Frosted translucent glass pill)
    internal sealed class Ps5Pill : Control
    {
        public bool White;
        public bool Danger;
        public int Radius = 24;
        private bool hovered;

        public Ps5Pill()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 11f);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var r = new Rectangle(2, 2, Width - 5, Height - 5);

            Color fill, fg, border;
            if (Danger)
            {
                fill = hovered ? Color.FromArgb(245, 239, 68, 68) : Color.FromArgb(220, 220, 38, 38);
                fg = Color.White;
                border = Color.FromArgb(160, 255, 255, 255);
            }
            else if (White)
            {
                fill = hovered ? Color.White : Color.FromArgb(238, 248, 250, 255);
                fg = Color.FromArgb(12, 15, 24);
                border = Color.White;
            }
            else
            {
                fill = hovered ? Color.FromArgb(95, 255, 255, 255) : Color.FromArgb(42, 255, 255, 255);
                fg = Color.White;
                border = hovered ? Color.FromArgb(200, 255, 255, 255) : Color.FromArgb(75, 255, 255, 255);
            }

            using (var p = UiDraw.RoundRect(r, Radius))
            using (var b = new SolidBrush(fill))
            using (var pen = new Pen(border, hovered ? 1.8f : 1.1f))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }

            TextRenderer.DrawText(g, Text, Font, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    // PS5 Quick-Settings Glass Sheet (right overlay)
    internal sealed class Ps5Sheet : Panel
    {
        public string Heading = "";

        public Ps5Sheet()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = UiDraw.RoundRect(r, 22))
            using (var bg = new SolidBrush(Color.FromArgb(195, 14, 17, 28)))
            using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255), 1.2f))
            {
                g.FillPath(bg, p);
                g.DrawPath(pen, p);
            }
            if (!string.IsNullOrEmpty(Heading))
            {
                TextRenderer.DrawText(g, Heading, new Font("Segoe UI Light", 16f),
                    new Rectangle(24, 18, Width - 48, 34), Color.White,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
            base.OnPaint(e);
        }
    }

    internal sealed class Ps5SwitchRow : Control
    {
        private bool on = true;
        private bool hovered;
        public bool Checked { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }

        public Ps5SwitchRow(string label, bool initial)
        {
            Text = label;
            on = initial;
            Size = new Size(372, 50);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 10.5f);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var p = UiDraw.RoundRect(r, 14))
            using (var b = new SolidBrush(Color.FromArgb(hovered ? 48 : 20, 255, 255, 255)))
            using (var pen = new Pen(Color.FromArgb(hovered ? 140 : 35, 255, 255, 255), hovered ? 1.4f : 1f))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(18, 0, Width - 90, Height),
                Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            var sw = new Rectangle(Width - 60, (Height - 24) / 2, 44, 24);
            using (var sp = UiDraw.RoundRect(sw, 12))
            using (var sb = new SolidBrush(on ? Color.White : Color.FromArgb(65, 255, 255, 255)))
                g.FillPath(sb, sp);
            int kx = on ? sw.Right - 21 : sw.X + 3;
            using (var kb = new SolidBrush(on ? Color.FromArgb(14, 17, 28) : Color.FromArgb(225, 230, 240)))
                g.FillEllipse(kb, kx, sw.Y + 3, 18, 18);
        }
    }

    internal sealed class Ps5RangeRow : Control
    {
        public int Min, Max;
        private int val;
        private bool drag, hovered;
        public event EventHandler ValueChanged;

        public int Value
        {
            get { return val; }
            set { int c = Math.Max(Min, Math.Min(Max, value)); if (val != c) { val = c; Invalidate(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); } }
        }

        public Ps5RangeRow(string label, int min, int max, int def)
        {
            Text = label; Min = min; Max = max; val = def;
            Size = new Size(372, 44);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 10f);
        }

        private Rectangle Track { get { return new Rectangle(112, Height / 2 - 2, Width - 178, 4); } }
        private void SetFromX(int x)
        {
            var tr = Track;
            float t = Math.Max(0f, Math.Min(1f, (float)(x - tr.X) / Math.Max(1, tr.Width)));
            Value = Min + (int)Math.Round(t * (Max - Min));
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { drag = true; SetFromX(e.X); } base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetFromX(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { drag = false; base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var p = UiDraw.RoundRect(r, 12))
            using (var b = new SolidBrush(Color.FromArgb(hovered || drag ? 42 : 18, 255, 255, 255)))
                g.FillPath(b, p);

            TextRenderer.DrawText(g, Text, Font, new Rectangle(14, 0, 96, Height),
                Color.FromArgb(238, 242, 252), TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            var tr = Track;
            using (var bg = new SolidBrush(Color.FromArgb(65, 255, 255, 255)))
            using (var bp = UiDraw.RoundRect(tr, 2))
                g.FillPath(bg, bp);

            float pct = (float)(val - Min) / Math.Max(1, Max - Min);
            var fr = new Rectangle(tr.X, tr.Y, Math.Max(4, (int)(tr.Width * pct)), tr.Height);
            using (var fg = new SolidBrush(Color.White))
            using (var fp = UiDraw.RoundRect(fr, 2))
                g.FillPath(fg, fp);

            int cx = tr.X + (int)(tr.Width * pct);
            using (var tb = new SolidBrush(Color.White))
                g.FillEllipse(tb, cx - 7, tr.Y - 5, 14, 14);

            TextRenderer.DrawText(g, (val / 100.0).ToString("0.00", CultureInfo.InvariantCulture),
                new Font("Consolas", 9f, FontStyle.Bold), new Rectangle(Width - 58, 0, 46, Height),
                Color.FromArgb(220, 230, 248), TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }

    // Double-buffered flicker-free PS5 progress bar
    internal sealed class Ps5ProgressBar : Control
    {
        public float Progress;      // 0..1 when Determinate
        public bool Indeterminate;
        public float Phase;

        public Ps5ProgressBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            DoubleBuffered = true;
            BackColor = Color.Transparent;
            Size = new Size(364, 14);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bar = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var bp = UiDraw.RoundRect(bar, 7))
            using (var bg = new SolidBrush(Color.FromArgb(65, 255, 255, 255)))
            using (var pen = new Pen(Color.FromArgb(95, 255, 255, 255), 1f))
            {
                g.FillPath(bg, bp);
                g.DrawPath(pen, bp);
            }

            if (Indeterminate)
            {
                int segW = 110;
                int x = (int)((Width + segW) * Phase) - segW;
                int x1 = Math.Max(1, x);
                int x2 = Math.Min(Width - 2, x + segW);
                if (x2 - x1 > 8)
                {
                    var seg = new Rectangle(x1, 1, x2 - x1, Height - 3);
                    using (var clip = UiDraw.RoundRect(bar, 7))
                    using (var fp = UiDraw.RoundRect(seg, 6))
                    using (var fg = new LinearGradientBrush(seg, Color.FromArgb(56, 224, 248), Color.White, 0f))
                    {
                        g.SetClip(clip);
                        g.FillPath(fg, fp);
                        g.ResetClip();
                    }
                }
            }
            else if (Progress > 0f)
            {
                float p = Math.Max(0.03f, Math.Min(1f, Progress));
                var fill = new Rectangle(1, 1, Math.Max(14, (int)((Width - 3) * p)), Height - 3);
                using (var fp = UiDraw.RoundRect(fill, 6))
                using (var fg = new LinearGradientBrush(fill, Color.FromArgb(56, 224, 248), Color.White, 0f))
                    g.FillPath(fg, fp);
            }
        }
    }

    internal sealed class Ps5LauncherForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private readonly string rootDir;
        private readonly string configFile;
        private readonly string graphicsFile;
        private Image bgImage;
        private Image logoImage;

        private string gameExePath = "";
        private string dlssMode = "performance";
        private string statusText = "";

        private Ps5NavTab navGames, navFixes, navGraphics, navShaders;
        private Ps5Tile tileGame, tileShaders, tileFixes, tileGraphics, tilePath;
        private Ps5Pill btnPlay, btnDlss;
        private Label lblClock;
        private System.Windows.Forms.Timer clockTimer;

        private Ps5Sheet sheetFixes, sheetGraphics, sheetShaders;
        private Ps5SwitchRow swLarp, swFps, swSeriesS, swSkin, swNoGrain, swWater, swMnk, swNoTexSkip, swFrameGen, swHwRt;
        private Ps5RangeRow rgSharpen, rgHighlight, rgShadow, rgContrast, rgVibrance, rgExposure, rgDenoise;

        private Panel warmProgressBox;
        private Ps5ProgressBar warmBar;
        private Label lblWarmCount;
        private Ps5Pill btnWarmPlayNow, btnWarmCancel;
        private int warmDone, warmTotal, warmTranslated;
        private DateTime warmStartedAt;
        private System.Windows.Forms.Timer warmAnimTimer;
        private Process warmProc;

        private Process runningGame;
        private bool loadingUi;
        private HardwareProfile hw;

        public Ps5LauncherForm()
        {
            rootDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            configFile = Path.Combine(rootDir, "launcher-config.txt");
            graphicsFile = Path.Combine(rootDir, "graphics-mod.txt");

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            DoubleBuffered = true;

            Text = "HybridBuild — Xbox Series Launcher";
            Size = new Size(1060, 596);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(10, 12, 20);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10f);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) ShowView(0); };
            MouseDown += (s, e) => { if (e.Button == MouseButtons.Left && (sheetFixes.Visible || sheetGraphics.Visible || sheetShaders.Visible)) ShowView(0); };

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            LoadArtwork();
            LoadConfig();
            hw = HardwareProfile.Detect();
            BuildUi();
            ApplyHardwareDefaults();
            LoadGraphicsMod();
            ShowView(0);

            clockTimer = new System.Windows.Forms.Timer { Interval = 10000 };
            clockTimer.Tick += (s, e) => lblClock.Text = DateTime.Now.ToString("h:mm tt");
            clockTimer.Start();
        }

        private void LoadArtwork()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream("bg.png"))
                    if (s != null) using (var tmp = Image.FromStream(s)) bgImage = new Bitmap(tmp);
                using (var s = asm.GetManifestResourceStream("logo.png"))
                    if (s != null) using (var tmp = Image.FromStream(s)) logoImage = new Bitmap(tmp);
            }
            catch { }
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, 0xA1, 0x2, 0); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var bounds = new Rectangle(0, 0, Width, Height);

            // 1. Crisp full-screen GTA VI artwork (authentic PS5 Home screen)
            if (bgImage != null)
            {
                float scale = Math.Max((float)Width / bgImage.Width, (float)Height / bgImage.Height);
                int w = (int)(bgImage.Width * scale);
                int h = (int)(bgImage.Height * scale);
                g.DrawImage(bgImage, (Width - w) / 2, (Height - h) / 2, w, h);
            }

            // 2. Subtle PS5 top + bottom-left cinematic vignette (keeps artwork vivid!)
            using (var topGrad = new LinearGradientBrush(new Rectangle(0, 0, Width, 150),
                Color.FromArgb(175, 6, 8, 16), Color.FromArgb(0, 6, 8, 16), LinearGradientMode.Vertical))
                g.FillRectangle(topGrad, 0, 0, Width, 150);

            using (var botGrad = new LinearGradientBrush(new Rectangle(0, Height - 270, Width, 270),
                Color.FromArgb(0, 6, 8, 16), Color.FromArgb(235, 6, 8, 16), LinearGradientMode.Vertical))
                g.FillRectangle(botGrad, 0, Height - 270, Width, 270);

            using (var leftGrad = new LinearGradientBrush(new Rectangle(0, 0, 520, Height),
                Color.FromArgb(145, 6, 8, 16), Color.FromArgb(0, 6, 8, 16), LinearGradientMode.Horizontal))
                g.FillRectangle(leftGrad, 0, 0, 520, Height);

            // 3. Bottom-left Game Hub badges + clean thin title
            DrawMiniPill(g, 52, 396, "HYBRIDBUILD");
            DrawMiniPill(g, 148, 396, (swSeriesS != null && swSeriesS.Checked) ? "SERIES S" : "SERIES X");
            DrawMiniPill(g, 228, 396, hw != null ? hw.ShortGpuTag() : "DX12");

            using (var titleFont = new Font("Segoe UI Light", 34f))
            using (var sh = new SolidBrush(Color.FromArgb(160, 0, 0, 0)))
            using (var fg = new SolidBrush(Color.White))
            {
                g.DrawString("HybridBuild", titleFont, sh, 50, 424);
                g.DrawString("HybridBuild", titleFont, fg, 48, 422);
            }

            if (!string.IsNullOrEmpty(statusText))
            {
                using (var sf = new Font("Segoe UI", 9f))
                using (var sb = new SolidBrush(Color.FromArgb(190, 220, 230, 248)))
                    g.DrawString(statusText, sf, sb, 54, 558);
            }

            // Hairline outer glass edge
            using (var pen = new Pen(Color.FromArgb(65, 255, 255, 255), 1f))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        private void DrawMiniPill(Graphics g, int x, int y, string txt)
        {
            using (var f = new Font("Segoe UI Semibold", 7.8f))
            {
                Size sz = TextRenderer.MeasureText(txt, f);
                var r = new Rectangle(x, y, sz.Width + 10, 20);
                using (var p = UiDraw.RoundRect(r, 5))
                using (var b = new SolidBrush(Color.FromArgb(65, 255, 255, 255)))
                using (var pen = new Pen(Color.FromArgb(115, 255, 255, 255), 1f))
                {
                    g.FillPath(b, p);
                    g.DrawPath(pen, p);
                }
                TextRenderer.DrawText(g, txt, f, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        private void BuildUi()
        {
            var drag = new Panel { Location = new Point(0, 0), Size = new Size(Width - 100, 58), BackColor = Color.Transparent };
            drag.MouseDown += DragWindow;

            // Top PS5 Nav
            navGames = new Ps5NavTab("Games") { Location = new Point(44, 16) };
            navFixes = new Ps5NavTab("Fixes") { Location = new Point(140, 16) };
            navGraphics = new Ps5NavTab("Graphics") { Location = new Point(236, 16) };
            navShaders = new Ps5NavTab("Shaders") { Location = new Point(332, 16) };
            navGames.Click += (s, e) => ShowView(0);
            navFixes.Click += (s, e) => ShowView(1);
            navGraphics.Click += (s, e) => ShowView(2);
            navShaders.Click += (s, e) => ShowView(3);
            Controls.AddRange(new Control[] { navGames, navFixes, navGraphics, navShaders });

            // Top-right clock + minimal window buttons
            lblClock = new Label
            {
                Text = DateTime.Now.ToString("h:mm tt"),
                Location = new Point(Width - 180, 20),
                Size = new Size(88, 28),
                BackColor = Color.Transparent,
                ForeColor = Color.FromArgb(235, 255, 255, 255),
                Font = new Font("Segoe UI Light", 13f),
                TextAlign = ContentAlignment.MiddleRight
            };
            var btnMin = new Ps5Pill { Text = "—", Location = new Point(Width - 82, 18), Size = new Size(30, 30), Radius = 15, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            btnMin.Click += (s, e) => WindowState = FormWindowState.Minimized;
            var btnClose = new Ps5Pill { Text = "✕", Location = new Point(Width - 44, 18), Size = new Size(30, 30), Radius = 15, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            btnClose.Click += (s, e) => Close();
            Controls.AddRange(new Control[] { lblClock, btnMin, btnClose, drag });
            drag.SendToBack();

            // PS5 Home Game Tile Row
            tileGame = new Ps5Tile(96) { TileImage = logoImage, Location = new Point(48, 76), Selected = true };
            tileFixes = new Ps5Tile(76) { Glyph = "⚙", Text = "Fixes", Location = new Point(158, 86) };
            tileGraphics = new Ps5Tile(76) { Glyph = "✦", Text = "Graphics", Location = new Point(246, 86) };
            tileShaders = new Ps5Tile(76) { Glyph = "⚡", Text = "Shaders", Location = new Point(334, 86) };
            tilePath = new Ps5Tile(76) { Glyph = "📁", Text = "Path", Location = new Point(422, 86) };

            tileGame.Click += (s, e) => ShowView(0);
            tileFixes.Click += (s, e) => ShowView(1);
            tileGraphics.Click += (s, e) => ShowView(2);
            tileShaders.Click += (s, e) => ShowView(3);
            tilePath.Click += (s, e) => BrowseGame();
            Controls.AddRange(new Control[] { tileGame, tileFixes, tileGraphics, tileShaders, tilePath });

            // Bottom-left PS5 Play Bar
            btnPlay = new Ps5Pill { Text = "Play Game", White = true, Location = new Point(52, 494), Size = new Size(216, 48), Radius = 24, Font = new Font("Segoe UI Semibold", 12f) };
            btnPlay.Click += (s, e) => TogglePlay();

            btnDlss = new Ps5Pill { Text = "DLSS · Performance", Location = new Point(282, 494), Size = new Size(184, 48), Radius = 24, Font = new Font("Segoe UI Semibold", 10f) };
            btnDlss.Click += (s, e) => CycleDlss();

            var btnQuickDots = new Ps5Pill { Text = "•••", Location = new Point(478, 494), Size = new Size(52, 48), Radius = 24, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            btnQuickDots.Click += (s, e) => ShowView(sheetFixes.Visible ? 0 : 1);

            Controls.AddRange(new Control[] { btnPlay, btnDlss, btnQuickDots });

            // Right-side PS5 Frosted Overlay Sheets
            var sheetRect = new Rectangle(612, 82, 412, 456);

            sheetFixes = new Ps5Sheet { Heading = "Fixes", Location = sheetRect.Location, Size = sheetRect.Size, Visible = false };
            swLarp = new Ps5SwitchRow("Fast Engine: LarpCity v1.3.0", true) { Location = new Point(20, 56), Size = new Size(372, 34) };
            swFps = new Ps5SwitchRow("Auto Hardware Optimizer", true) { Location = new Point(20, 94), Size = new Size(372, 34) };
            swSeriesS = new Ps5SwitchRow("Series S Mode (Lower VRAM)", true) { Location = new Point(20, 132), Size = new Size(372, 34) };
            swFrameGen = new Ps5SwitchRow("DLSS FrameGen 2x", false) { Location = new Point(20, 170), Size = new Size(372, 34) };
            swSkin = new Ps5SwitchRow("Black Skin Fix (Stable)", true) { Location = new Point(20, 208), Size = new Size(372, 34) };
            swNoGrain = new Ps5SwitchRow("No Grain & Reflections", true) { Location = new Point(20, 246), Size = new Size(372, 34) };
            swWater = new Ps5SwitchRow("Tiled Mips (<=8GB VRAM)", true) { Location = new Point(20, 284), Size = new Size(372, 34) };
            swNoTexSkip = new Ps5SwitchRow("No Texture Skip (Cutscenes)", true) { Location = new Point(20, 322), Size = new Size(372, 34) };
            swMnk = new Ps5SwitchRow("Mouse & Keyboard", true) { Location = new Point(20, 360), Size = new Size(372, 34) };
            swHwRt = new Ps5SwitchRow("HW Ray Tracing (RTX Cores)", true) { Location = new Point(20, 398), Size = new Size(372, 34) };
            sheetFixes.Controls.AddRange(new Control[] { swLarp, swFps, swSeriesS, swFrameGen, swSkin, swNoGrain, swWater, swNoTexSkip, swMnk, swHwRt });

            sheetGraphics = new Ps5Sheet { Heading = "Graphics", Location = sheetRect.Location, Size = sheetRect.Size, Visible = false };
            rgSharpen = new Ps5RangeRow("Sharpen", 0, 100, 12) { Location = new Point(20, 62) };
            rgHighlight = new Ps5RangeRow("Highlights", 0, 100, 85) { Location = new Point(20, 110) };
            rgShadow = new Ps5RangeRow("Shadows", 0, 20, 6) { Location = new Point(20, 158) };
            rgContrast = new Ps5RangeRow("Contrast", 80, 130, 102) { Location = new Point(20, 206) };
            rgVibrance = new Ps5RangeRow("Vibrance", 0, 40, 10) { Location = new Point(20, 254) };
            rgExposure = new Ps5RangeRow("Exposure", 60, 130, 94) { Location = new Point(20, 302) };
            rgDenoise = new Ps5RangeRow("Denoise (Grain)", 0, 100, 12) { Location = new Point(20, 350) };
            foreach (var r in new[] { rgSharpen, rgHighlight, rgShadow, rgContrast, rgVibrance, rgExposure, rgDenoise })
            {
                r.ValueChanged += (s, e) => { if (!loadingUi) SaveGraphicsMod(); };
                sheetGraphics.Controls.Add(r);
            }
            var btnReset = new Ps5Pill { Text = "Reset", Location = new Point(272, 402), Size = new Size(120, 40), Radius = 20, Font = new Font("Segoe UI Semibold", 9.5f) };
            btnReset.Click += (s, e) => ResetGraphics();
            sheetGraphics.Controls.Add(btnReset);

            sheetShaders = new Ps5Sheet { Heading = "Shaders", Location = sheetRect.Location, Size = sheetRect.Size, Visible = false };
            var btnWarmMission = new Ps5Pill { Text = "Warm Mission Shaders", White = true, Location = new Point(24, 72), Size = new Size(364, 46), Radius = 23 };
            btnWarmMission.Click += (s, e) => RunWarm("warm --used --jobs 4", "Warming mission shaders...");
            var btnWarm5k = new Ps5Pill { Text = "Warm +5,000 Shaders", Location = new Point(24, 128), Size = new Size(364, 46), Radius = 23 };
            btnWarm5k.Click += (s, e) => RunWarm("warm --jobs 4 --limit 5000", "Warming +5,000 shaders...");
            var btnWarmAll = new Ps5Pill { Text = "Warm ALL Shaders (Safe)", Location = new Point(24, 184), Size = new Size(364, 46), Radius = 23 };
            btnWarmAll.Click += (s, e) => RunWarm("warm --jobs 4", "Warming ALL shaders (safe 4 workers)...");
            var btnNvHeap = new Ps5Pill { Text = "Fix NVIDIA 1024MB Shader Heap (Admin)", Location = new Point(24, 240), Size = new Size(364, 42), Radius = 21, Font = new Font("Segoe UI Semibold", 9.5f) };
            btnNvHeap.Click += (s, e) => FixNvidiaShaderHeap();

            // Live PS5 Shader Progress Panel (flicker-free double-buffered bar)
            warmProgressBox = new Panel { Location = new Point(24, 294), Size = new Size(364, 146), BackColor = Color.Transparent, Visible = true };
            lblWarmCount = new Label
            {
                Text = "Shader cache ready — click above to warm",
                Location = new Point(0, 8),
                Size = new Size(364, 26),
                BackColor = Color.Transparent,
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 9.8f)
            };
            warmBar = new Ps5ProgressBar { Location = new Point(0, 42), Size = new Size(364, 14) };
            btnWarmPlayNow = new Ps5Pill { Text = "Play Now", White = true, Location = new Point(190, 72), Size = new Size(174, 44), Radius = 22, Font = new Font("Segoe UI Semibold", 10.5f), Visible = false };
            btnWarmPlayNow.Click += (s, e) => { StopWarm(); ShowView(0); TogglePlay(); };
            btnWarmCancel = new Ps5Pill { Text = "Stop", Location = new Point(0, 72), Size = new Size(174, 44), Radius = 22, Font = new Font("Segoe UI Semibold", 10.5f), Visible = false };
            btnWarmCancel.Click += (s, e) => StopWarm();
            warmProgressBox.Controls.AddRange(new Control[] { lblWarmCount, warmBar, btnWarmCancel, btnWarmPlayNow });

            warmAnimTimer = new System.Windows.Forms.Timer { Interval = 33 };
            warmAnimTimer.Tick += (s, e) =>
            {
                warmBar.Phase += 0.02f;
                if (warmBar.Phase > 1f) warmBar.Phase = 0f;
                if (warmProc != null && warmDone == 0)
                {
                    warmBar.Indeterminate = true;
                    int secs = (int)(DateTime.Now - warmStartedAt).TotalSeconds;
                    string nextTxt = warmTotal > 0
                        ? "Compiling " + warmTotal.ToString("N0") + " pipelines... (" + secs + "s)"
                        : (warmTranslated > 0
                            ? "Translating shaders (" + warmTranslated.ToString("N0") + ") · " + secs + "s"
                            : "Scanning shader cache... (" + secs + "s)");
                    if (lblWarmCount.Text != nextTxt) lblWarmCount.Text = nextTxt;
                }
                else
                {
                    warmBar.Indeterminate = false;
                    warmBar.Progress = warmTotal > 0 ? (float)warmDone / warmTotal : 0f;
                }
                warmBar.Invalidate();
            };

            sheetShaders.Controls.AddRange(new Control[] { btnWarmMission, btnWarm5k, btnWarmAll, btnNvHeap, warmProgressBox });

            foreach (var sh in new[] { sheetFixes, sheetGraphics, sheetShaders })
            {
                var btnBack = new Ps5Pill { Text = "← Back", Location = new Point(sh.Width - 102, 18), Size = new Size(82, 32), Radius = 16, Font = new Font("Segoe UI Semibold", 9f) };
                btnBack.Click += (s, e) => ShowView(0);
                sh.Controls.Add(btnBack);
            }

            Controls.AddRange(new Control[] { sheetFixes, sheetGraphics, sheetShaders });
        }

        private string FindLarpDir()
        {
            string desktopLarp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Larp");
            string[] cands = {
                Path.Combine(rootDir, "Larp"),
                Path.Combine(Path.GetDirectoryName(rootDir) ?? rootDir, "Larp"),
                desktopLarp
            };
            foreach (string d in cands)
                if (File.Exists(Path.Combine(d, "bin", "larp.exe")))
                    return d;
            return null;
        }

        private void EnsureHighPerfGpu(string exePath)
        {
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return;
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"))
                {
                    if (key != null) key.SetValue(exePath, "GpuPreference=2;", RegistryValueKind.String);
                }
            }
            catch { }
        }

        private void FixNvidiaShaderHeap()
        {
            string larpDir = FindLarpDir();
            if (larpDir == null)
            {
                MessageBox.Show("Larp folder not found. Place Larp next to HybridBuild-Launcher.exe or on your Desktop.", "Larp Not Found", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string larpExe = Path.Combine(larpDir, "bin", "larp.exe");
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = larpExe,
                    Arguments = "nv-profile --mb 1024",
                    WorkingDirectory = larpDir,
                    UseShellExecute = true,
                    Verb = "runas"
                });
                SetStatus("Applied 1024 MB NVIDIA shader heap");
            }
            catch (Exception ex)
            {
                SetStatus("Admin prompt cancelled: " + ex.Message);
            }
        }

        private void ApplyHardwareDefaults()
        {
            if (hw == null) return;
            swLarp.Checked = FindLarpDir() != null;
            int tier = hw.VramTier;
            swSeriesS.Checked = tier <= 8;
            swWater.Checked = tier <= 8;
            swHwRt.Checked = hw.IsRtx && tier >= 6;
            swFrameGen.Checked = false;
            if (!hw.IsRtx)
            {
                dlssMode = "off";
                btnDlss.Text = "DLSS · Off";
            }
            else if (tier <= 4)
            {
                dlssMode = "balanced";
                btnDlss.Text = "DLSS · Balanced";
            }
            else
            {
                dlssMode = "quality";
                btnDlss.Text = "DLSS · Quality";
            }
            SetStatus(hw.ShortSummary());
        }

        private void ShowView(int idx)
        {
            navGames.Selected = idx == 0; navFixes.Selected = idx == 1; navGraphics.Selected = idx == 2; navShaders.Selected = idx == 3;
            tileGame.Selected = idx == 0; tileFixes.Selected = idx == 1; tileGraphics.Selected = idx == 2; tileShaders.Selected = idx == 3;
            navGames.Invalidate(); navFixes.Invalidate(); navGraphics.Invalidate(); navShaders.Invalidate();
            tileGame.Invalidate(); tileFixes.Invalidate(); tileGraphics.Invalidate(); tileShaders.Invalidate();

            sheetFixes.Visible = idx == 1;
            sheetGraphics.Visible = idx == 2;
            sheetShaders.Visible = idx == 3;
        }

        private void SetStatus(string s) { statusText = s; Invalidate(new Rectangle(48, 552, 460, 30)); }

        private void CycleDlss()
        {
            string[] modes = { "performance", "balanced", "quality", "off" };
            string[] labels = { "DLSS · Performance", "DLSS · Balanced", "DLSS · Quality", "DLSS · Off" };
            int next = (Array.IndexOf(modes, dlssMode) + 1) % modes.Length;
            dlssMode = modes[next];
            btnDlss.Text = labels[next];
            btnDlss.Invalidate();
        }

        private string FindEngineExe(out bool isDarner)
        {
            isDarner = false;
            string local = Path.Combine(rootDir, "victory.exe");
            if (File.Exists(local)) return local;
            string rel = Path.Combine(rootDir, "target", "release", "victory.exe");
            return File.Exists(rel) ? rel : null;
        }

        private void BrowseGame()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Select game_scarlett_master.exe";
                dlg.Filter = "GTA VI (game_scarlett_master.exe)|game_scarlett_master.exe|Executables (*.exe)|*.exe";
                if (dlg.ShowDialog() == DialogResult.OK) { gameExePath = dlg.FileName; SaveConfig(); SetStatus("Path saved"); }
            }
        }

        private void LoadConfig()
        {
            if (File.Exists(configFile))
            {
                string saved = File.ReadAllText(configFile).Trim();
                if (!string.IsNullOrEmpty(saved)) { gameExePath = saved; return; }
            }
        }

        private void SaveConfig() { try { File.WriteAllText(configFile, gameExePath); } catch { } }

        private void LoadGraphicsMod()
        {
            if (!File.Exists(graphicsFile)) return;
            loadingUi = true;
            try
            {
                foreach (string raw in File.ReadAllLines(graphicsFile))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    double val;
                    if (!double.TryParse(line.Substring(eq + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val)) continue;
                    int iv = (int)Math.Round(val * 100.0);
                    if (key == "sharpen") rgSharpen.Value = iv;
                    else if (key == "highlight_tame") rgHighlight.Value = iv;
                    else if (key == "shadow_lift") rgShadow.Value = iv;
                    else if (key == "contrast") rgContrast.Value = iv;
                    else if (key == "vibrance") rgVibrance.Value = iv;
                    else if (key == "exposure") rgExposure.Value = iv;
                    else if (key == "denoise") rgDenoise.Value = iv;
                }
            }
            finally { loadingUi = false; }
        }

        private void ResetGraphics()
        {
            loadingUi = true;
            rgSharpen.Value = 12; rgHighlight.Value = 85; rgShadow.Value = 10;
            rgContrast.Value = 102; rgVibrance.Value = 10; rgExposure.Value = 100; rgDenoise.Value = 12;
            loadingUi = false;
            SaveGraphicsMod();
            SetStatus("Graphics reset");
        }

        private void SaveGraphicsMod()
        {
            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture, "sharpen={0:0.00}\r\n", rgSharpen.Value / 100.0);
            sb.AppendFormat(CultureInfo.InvariantCulture, "highlight_tame={0:0.00}\r\n", rgHighlight.Value / 100.0);
            sb.AppendFormat(CultureInfo.InvariantCulture, "shadow_lift={0:0.00}\r\n", rgShadow.Value / 100.0);
            sb.AppendFormat(CultureInfo.InvariantCulture, "contrast={0:0.00}\r\n", rgContrast.Value / 100.0);
            sb.AppendFormat(CultureInfo.InvariantCulture, "vibrance={0:0.00}\r\n", rgVibrance.Value / 100.0);
            sb.AppendFormat(CultureInfo.InvariantCulture, "exposure={0:0.00}\r\n", rgExposure.Value / 100.0);
            sb.AppendFormat(CultureInfo.InvariantCulture, "denoise={0:0.00}\r\n", rgDenoise.Value / 100.0);
            try { File.WriteAllText(graphicsFile, sb.ToString()); SetStatus("Graphics applied live"); } catch { }
        }

        private void StopWarm()
        {
            if (warmAnimTimer != null) warmAnimTimer.Stop();
            if (warmProc != null)
            {
                try { if (!warmProc.HasExited) warmProc.Kill(); } catch { }
                warmProc = null;
            }
            foreach (var name in new[] { "victory", "darner" })
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    if (runningGame == null || p.Id != runningGame.Id)
                        try { p.Kill(); } catch { }
                }
            }
            btnWarmCancel.Visible = false;
            btnWarmPlayNow.Visible = false;
            warmBar.Indeterminate = false;
            warmBar.Invalidate();
            lblWarmCount.Text = "Stopped — compiled shaders kept.";
            SetStatus("Shaders saved");
        }

        private void RunWarm(string warmArgs, string statusMsg)
        {
            bool isDarner;
            string exe = FindEngineExe(out isDarner);
            if (exe == null) { MessageBox.Show("No engine found next to HybridBuild-Launcher.exe.\n\nPlace victory.exe (or a Larp folder) in the same folder as this launcher.", "Engine Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            EnsureHighPerfGpu(exe);
            StopWarm();

            warmDone = 0;
            warmTotal = 0;
            warmTranslated = 0;
            warmStartedAt = DateTime.Now;
            lblWarmCount.Text = "Scanning shader cache...";
            warmBar.Indeterminate = true;
            warmBar.Progress = 0f;
            btnWarmCancel.Visible = true;
            btnWarmPlayNow.Visible = true;
            warmAnimTimer.Start();
            warmBar.Invalidate();
            ShowView(3);

            string pfx = isDarner ? "DARNER_" : "VICTORY_";
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = warmArgs,
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.EnvironmentVariables[pfx + "EARLY_DEPTH"] = swSkin.Checked ? "0" : "1";
            psi.EnvironmentVariables[pfx + "WATER_LIGHT"] = swWater.Checked ? "1" : "0";
            if (swHwRt.Checked) { psi.EnvironmentVariables[pfx + "HW_RT"] = "1"; }

            warmProc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var rxProg = new Regex(@"(\d+)\s+of\s+(\d+)", RegexOptions.Compiled);
            var rxToMake = new Regex(@"(\d+)\s+to\s+make", RegexOptions.Compiled);

            DataReceivedEventHandler onLine = (s, e) =>
            {
                if (string.IsNullOrEmpty(e.Data)) return;
                string line = e.Data;
                if (line.IndexOf("shader translated", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Interlocked.Increment(ref warmTranslated);
                    return;
                }
                var mProg = rxProg.Match(line);
                var mMake = rxToMake.Match(line);
                if (mProg.Success || mMake.Success)
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (mMake.Success)
                            {
                                int tm;
                                if (int.TryParse(mMake.Groups[1].Value, out tm))
                                {
                                    warmTotal = tm;
                                    lblWarmCount.Text = tm == 0 ? "All shaders already cached!" : ("0 / " + tm.ToString("N0") + " pipelines (0%)");
                                }
                            }
                            if (mProg.Success)
                            {
                                int d, t;
                                if (int.TryParse(mProg.Groups[1].Value, out d) && int.TryParse(mProg.Groups[2].Value, out t))
                                {
                                    warmDone = d; warmTotal = Math.Max(1, t);
                                    int pct = (int)Math.Round(100.0 * d / warmTotal);
                                    lblWarmCount.Text = d.ToString("N0") + " / " + warmTotal.ToString("N0") + " pipelines (" + pct + "%)";
                                }
                            }
                            warmBar.Indeterminate = false;
                            warmBar.Progress = warmTotal > 0 ? (float)warmDone / warmTotal : 0f;
                            warmBar.Invalidate();
                        }));
                    }
                    catch { }
                }
            };

            warmProc.OutputDataReceived += onLine;
            warmProc.ErrorDataReceived += onLine;
            warmProc.Exited += (s, e) =>
            {
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        warmAnimTimer.Stop();
                        if (warmTotal == 0) warmTotal = 1;
                        warmDone = warmTotal;
                        warmBar.Indeterminate = false;
                        warmBar.Progress = 1f;
                        warmBar.Invalidate();
                        btnWarmCancel.Visible = false;
                        btnWarmPlayNow.Visible = true;
                        lblWarmCount.Text = "100% — Shaders cached & ready!";
                        SetStatus("Shaders ready");
                        warmProc = null;
                    }));
                }
                catch { }
            };

            warmProc.Start();
            warmProc.BeginOutputReadLine();
            warmProc.BeginErrorReadLine();
            SetStatus(statusMsg);
        }

        private void SetRunning(bool running)
        {
            btnPlay.Text = running ? "Stop Game" : "Play Game";
            btnPlay.Danger = running;
            btnPlay.White = !running;
            btnPlay.Invalidate();
            SetStatus(running ? "Running" : "");
        }

        private void SyncLarpSettings(string larpDir, int tier)
        {
            string dataRoot = Path.Combine(larpDir, "data");
            string iniPath = Path.Combine(dataRoot, "7952987A", "settings.ini");
            if (!File.Exists(iniPath) && Directory.Exists(dataRoot))
            {
                foreach (string sub in Directory.GetDirectories(dataRoot))
                {
                    string cand = Path.Combine(sub, "settings.ini");
                    if (File.Exists(cand)) { iniPath = cand; break; }
                }
            }
            if (!File.Exists(iniPath)) return;

            string txt = File.ReadAllText(iniPath);
            bool isRtx = hw != null && hw.IsRtx;
            var updates = new Dictionary<string, string>();

            if (dlssMode == "off")
            {
                updates["upscaler"] = "off";
                updates["upscaler_mode"] = "default";
                updates["upscaler_sharpening"] = "default";
                updates["manual_mip_bias"] = "default";
            }
            else
            {
                updates["upscaler"] = isRtx ? "dlss" : "fsr";
                updates["upscaler_mode"] = dlssMode;
                if (rgSharpen != null && rgSharpen.Value > 15)
                {
                    double sh = Math.Max(0.1, Math.Min(1.0, Math.Round(rgSharpen.Value / 10.0) / 10.0));
                    updates["upscaler_sharpening"] = sh >= 0.99 ? "1" : sh.ToString("0.0", CultureInfo.InvariantCulture);
                }
                else
                {
                    updates["upscaler_sharpening"] = "off";
                }
                updates["manual_mip_bias"] = "-0.5";
            }

            if (rgExposure != null)
            {
                int diff = rgExposure.Value - 100;
                if (Math.Abs(diff) <= 6) updates["exposure"] = "default";
                else
                {
                    double ev = Math.Round((diff / 30.0) * 4.0) / 4.0;
                    ev = Math.Max(-1.0, Math.Min(1.0, ev));
                    updates["exposure"] = ev > 0 ? ("+" + ev.ToString("0.##", CultureInfo.InvariantCulture)) : ev.ToString("0.##", CultureInfo.InvariantCulture);
                }
            }

            updates["motion_blur"] = "off";
            updates["frame_generation"] = swFrameGen.Checked ? "2x" : "off";
            if (swFrameGen.Checked)
                updates["frame_generator"] = isRtx ? "dlss" : "fsr";
            updates["reflex"] = isRtx ? "boost" : "default";

            if (swFps.Checked)
            {
                // Keep Series S/X native volumetrics & soft shadows intact to avoid grain;
                // enable VRS + async compute + transfer queues + smooth streaming cap for higher, steadier FPS.
                updates["texture_detail"] = tier <= 4 ? "1 level down" : "full";
                updates["rt_directional_shadows"] = "medium";
                updates["vrs_enabled"] = "on";
                updates["async_compute_enabled"] = "on";
                updates["transfer_queues_enabled"] = "on";
                updates["max_tex_upgrades_per_frame"] = "5";
                updates["volumetrics_quality"] = "default";
                updates["volumetrics_lighting_quality"] = "default";
                updates["volumetrics_raymarch_resolution_unclamped"] = "default";
                updates["shadow_soft_shadows"] = "default";
                updates["bvh_quality"] = "default";
                updates["rt_local_shadows"] = "default";
                updates["rt_lod_light_shadows"] = "default";
                updates["shadow_grass_shadows"] = "default";
                updates["tree_tessellation_enabled"] = "default";
            }

            foreach (var kv in updates)
            {
                txt = Regex.Replace(txt, @"(?m)^" + Regex.Escape(kv.Key) + @"\s*=.*$", kv.Key + " = " + kv.Value);
            }
            File.WriteAllText(iniPath, txt);
        }

        private void TogglePlay()
        {
            if (runningGame != null && !runningGame.HasExited)
            {
                try { runningGame.Kill(); } catch { }
                foreach (var name in new[] { "larp", "victory", "darner" })
                    foreach (var p in Process.GetProcessesByName(name)) try { p.Kill(); } catch { }
                runningGame = null;
                SetRunning(false);
                return;
            }

            if (!File.Exists(gameExePath)) { BrowseGame(); if (!File.Exists(gameExePath)) return; }
            SaveConfig();
            SaveGraphicsMod();

            if (swLarp.Checked)
            {
                string larpDir = FindLarpDir();
                if (larpDir != null)
                {
                    try
                    {
                        File.WriteAllText(Path.Combine(larpDir, "game-dir.txt"), Path.GetDirectoryName(gameExePath));
                        int tier = hw != null ? hw.VramTier : 6;
                        string budget = tier <= 4 ? "2400" : (tier <= 6 ? "3400" : (tier <= 8 ? "3800" : "default"));
                        string optPath = Path.Combine(larpDir, "options.ini");
                        if (File.Exists(optPath))
                        {
                            string txt = File.ReadAllText(optPath);
                            txt = Regex.Replace(txt, @"(?m)^stream_budget\s*=.*$", "stream_budget = " + budget);
                            txt = Regex.Replace(txt, @"(?m)^frame_rate\s*=.*$", "frame_rate = 60");
                            File.WriteAllText(optPath, txt);
                        }
                        SyncLarpSettings(larpDir, tier);
                        EnsureHighPerfGpu(Path.Combine(larpDir, "bin", "larp.exe"));
                    }
                    catch { }

                    string cmdFile = Path.Combine(larpDir, swSeriesS.Checked ? "series-s.cmd" : "series-x.cmd");
                    if (File.Exists(cmdFile))
                    {
                        runningGame = Process.Start(new ProcessStartInfo
                        {
                            FileName = cmdFile,
                            WorkingDirectory = larpDir,
                            UseShellExecute = true
                        });
                    }
                    else
                    {
                        runningGame = Process.Start(new ProcessStartInfo
                        {
                            FileName = Path.Combine(larpDir, "bin", "larp.exe"),
                            WorkingDirectory = larpDir,
                            UseShellExecute = false
                        });
                    }
                    if (runningGame != null)
                    {
                        runningGame.EnableRaisingEvents = true;
                        runningGame.Exited += (s, e) => { try { BeginInvoke((Action)(() => SetRunning(false))); } catch { } };
                        SetRunning(true);
                    }
                    return;
                }
            }

            bool isDarner;
            string exe = FindEngineExe(out isDarner);
            if (exe == null) { MessageBox.Show("No engine found next to HybridBuild-Launcher.exe.\n\nPlace victory.exe (or a Larp folder) in the same folder as this launcher.", "Engine Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            EnsureHighPerfGpu(exe);

            string pfx = isDarner ? "DARNER_" : "VICTORY_";
            var args = new List<string> { "play", "\"" + gameExePath + "\"" };
            if (swSeriesS.Checked)
            {
                args.Add("--series-s");
            }
            else
            {
                args.Add("--res"); args.Add("1080to1440");
            }
            args.Add("--fps"); args.Add(swFrameGen.Checked ? "60" : "30");
            string slDir = Path.Combine(rootDir, "nvidia-sdk", "Streamline", "bin", "x64");
            if (dlssMode != "off" && File.Exists(Path.Combine(slDir, "sl.interposer.dll")))
            {
                args.Add("--dlss"); args.Add(dlssMode);
                if (swFrameGen.Checked) { args.Add("--framegen"); args.Add("2"); }
                args.Add("--set"); args.Add(pfx + "DLSS_PRESET=" + (swNoGrain.Checked ? "m" : "k"));
                args.Add("--set"); args.Add("\"" + pfx + "STREAMLINE_DIR=" + slDir + "\"");
            }
            if (swMnk.Checked) { args.Add("--set"); args.Add(pfx + "MNK=1"); args.Add("--set"); args.Add(pfx + "MOUSE_INVERT_Y=0"); }
            if (swSkin.Checked)
            {
                args.Add("--set"); args.Add(pfx + "EARLY_DEPTH=0");
                if (!isDarner) { args.Add("--set"); args.Add("VICTORY_WC_NO_BACK_MIN_KB=8192"); }
            }
            if (swNoTexSkip.Checked)
            {
                args.Add("--set"); args.Add(pfx + "TEXTURE_NO_WAIT=0");
                if (!isDarner) { args.Add("--set"); args.Add("VICTORY_CHARACTER_WAIT=1"); }
            }

            if (isDarner)
            {
                string[] darnerSets = {
                    "DARNER_HW_RT=0", "DARNER_BVH_BUILDER=0",
                    "DARNER_LEAVE_OUT=02384a60fda6f2d0,731a39171b568298,f22a76fcb967ee59,34fb51b8a0312e82,7b2c3c1db2298f44,6d7fe7745ab9c6d8",
                    "DARNER_DATA_DIR=" + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "data")
                };
                foreach (string kv in darnerSets) { args.Add("--set"); args.Add("\"" + kv + "\""); }
            }
            else if (swFps.Checked)
            {
                int tier = hw != null ? hw.VramTier : 6;
                long ramGb = hw != null ? hw.RamGb : 16;
                int thin = hw != null ? hw.ThinThreads : 6;
                int under = hw != null ? hw.UnderThreads : 4;
                int land = hw != null ? hw.LandThreads : 4;

                var fpsSets = new List<string> {
                    "VICTORY_POOL_SMALL=1",
                    "VICTORY_SPARE_FLOOR=1",
                    "VICTORY_TEXTURE_KEEP_FREE_MB=0",
                    "VICTORY_WINDOW_KB=" + (ramGb <= 18 ? "256" : "1024"),
                    "VICTORY_PORT_CONSTANTS=0", "VICTORY_SWEEP_AHEAD=0",
                    "VICTORY_TEXTURE_HASH_EVERY=64",
                    "VICTORY_TEXSPK_PASS_MS=8", "VICTORY_D3D12_BACKGROUND=0", "VICTORY_INDIRECT_MERGE=1",
                    "VICTORY_JOIN_PARTS=16",
                    "VICTORY_THIN_THREADS=" + thin,
                    "VICTORY_UNDER_THREADS=" + under,
                    "VICTORY_LAND_THREADS=" + land,
                    "VICTORY_SUBMIT_PRIORITY=2", "VICTORY_PLACED_ORDER=1",
                    "VICTORY_LATE_WAIT_LISTS=512", "VICTORY_CARD_STEPS_JOIN=4096",
                    "VICTORY_WC_NO_BACK=1",
                    "VICTORY_LEAVE_OUT=02384a60fda6f2d0,731a39171b568298"
                };

                if (tier <= 4)
                {
                    fpsSets.AddRange(new[] {
                        "VICTORY_SLOT_EVICT=1", "VICTORY_SLOT_EVICT_PERCENT=70", "VICTORY_SLOT_EVICT_LOW_PERCENT=58", "VICTORY_SLOT_EVICT_MB=384",
                        "VICTORY_TEXTURE_BUDGET_MB=850", "VICTORY_TEXTURE_SOFT_MB=650", "VICTORY_TEXTURE_MAX=1024",
                        "VICTORY_TEXTURE_ROOM_PERCENT=70", "VICTORY_CARD_BUFFERS_MIN_KB=4096", "VICTORY_CARD_ROOM_FOR_TARGETS_MB=384"
                    });
                }
                else if (tier <= 6)
                {
                    fpsSets.AddRange(new[] {
                        "VICTORY_SLOT_EVICT=1", "VICTORY_SLOT_EVICT_PERCENT=76", "VICTORY_SLOT_EVICT_LOW_PERCENT=64", "VICTORY_SLOT_EVICT_MB=384",
                        "VICTORY_TEXTURE_BUDGET_MB=1100", "VICTORY_TEXTURE_SOFT_MB=850", "VICTORY_TEXTURE_MAX=1024",
                        "VICTORY_TEXTURE_ROOM_PERCENT=76", "VICTORY_CARD_BUFFERS_MIN_KB=4096", "VICTORY_CARD_ROOM_FOR_TARGETS_MB=448"
                    });
                }
                else if (tier <= 8)
                {
                    fpsSets.AddRange(new[] {
                        "VICTORY_SLOT_EVICT=1", "VICTORY_SLOT_EVICT_PERCENT=85", "VICTORY_SLOT_EVICT_LOW_PERCENT=75", "VICTORY_SLOT_EVICT_MB=256",
                        "VICTORY_TEXTURE_BUDGET_MB=2200", "VICTORY_TEXTURE_SOFT_MB=1600",
                        "VICTORY_TEXTURE_ROOM_PERCENT=85", "VICTORY_CARD_BUFFERS_MIN_KB=1024", "VICTORY_CARD_ROOM_FOR_TARGETS_MB=512"
                    });
                }
                else
                {
                    fpsSets.AddRange(new[] {
                        "VICTORY_SLOT_EVICT=0",
                        "VICTORY_TEXTURE_ROOM_PERCENT=92", "VICTORY_CARD_BUFFERS_MIN_KB=512", "VICTORY_CARD_ROOM_FOR_TARGETS_MB=512"
                    });
                }

                foreach (string kv in fpsSets) { args.Add("--set"); args.Add(kv); }
                if (!swHwRt.Checked) { args.Add("--set"); args.Add("VICTORY_RT_SKIP_DEAD=1"); }
            }
            if (swNoGrain.Checked)
            {
                string[] gfxSets = {
                    pfx + "AMBIENT=1.15", pfx + "AMBIENT_AIR=0.25", pfx + "AMBIENT_SHADE=0.15,0.35",
                    pfx + "AMBIENT_ONCE=1", pfx + "AMBIENT_SPECULAR=0.45,0", pfx + "AMBIENT_SPECULAR_BOUND=1",
                    pfx + "AMBIENT_CHROMA_SCRUB=1", pfx + "PROBE_NEUTRAL=0.35", pfx + "RAYMISS_KEEP=1"
                };
                foreach (string kv in gfxSets) { args.Add("--set"); args.Add(kv); }
            }
            if (swWater.Checked && !isDarner)
            {
                args.Add("--set"); args.Add("VICTORY_LEVELS_ON_DEMAND=1");
            }
            if (swHwRt.Checked)
            {
                args.Add("--set"); args.Add(pfx + "HW_RT=1");
                args.Add("--set"); args.Add(pfx + "AMBIENT_RT=0.7,1.5");
            }
            args.Add("--set"); args.Add("\"" + pfx + "GRAPHICS_FILE=" + graphicsFile + "\"");

            runningGame = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = string.Join(" ", args),
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false
            });

            if (runningGame != null)
            {
                runningGame.EnableRaisingEvents = true;
                runningGame.Exited += (s, e) => { try { BeginInvoke((Action)(() => SetRunning(false))); } catch { } };
                if (swFps.Checked)
                {
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { Thread.Sleep(2500); if (runningGame != null && !runningGame.HasExited) runningGame.PriorityClass = ProcessPriorityClass.High; } catch { }
                    });
                }
                SetRunning(true);
            }
        }
    }
}
