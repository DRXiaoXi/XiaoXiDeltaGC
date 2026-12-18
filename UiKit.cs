using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace XiaoXiDeltaGC
{
    internal static class Theme
    {
        // Layered Tactical Dark Telemetry Palette
        public static readonly Color BgDark = Color.FromArgb(11, 15, 23);          // #0B0F17 Deep Obsidian Canvas
        public static readonly Color CardBg = Color.FromArgb(18, 25, 35);          // #121923 Primary Card Surface
        public static readonly Color CardBgAlt = Color.FromArgb(24, 34, 48);       // #182230 Elevated Surface / Header
        public static readonly Color SurfaceHover = Color.FromArgb(30, 43, 61);    // #1E2B3D Row / Control Hover
        public static readonly Color SurfaceSelected = Color.FromArgb(34, 54, 78); // #22364E Selected Row
        public static readonly Color CardBorder = Color.FromArgb(36, 50, 68);      // #243244 Subtle Card Border
        public static readonly Color BorderStrong = Color.FromArgb(54, 74, 99);    // #364A63 Focus / Hover Border

        public static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);   // #F1F5F9
        public static readonly Color TextSecondary = Color.FromArgb(148, 163, 184); // #94A3B8
        public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);     // #64748B

        public static readonly Color AccentGreen = Color.FromArgb(34, 197, 94);     // #22C55E
        public static readonly Color AccentGreenHover = Color.FromArgb(22, 163, 74);
        public static readonly Color AccentCyan = Color.FromArgb(56, 189, 248);     // #38BDF8
        public static readonly Color AccentCyanHover = Color.FromArgb(14, 165, 233);
        public static readonly Color AccentPurple = Color.FromArgb(167, 139, 250);  // #A78BFA (AI Copilot)
        public static readonly Color WarnAmber = Color.FromArgb(245, 158, 11);      // #F59E0B
        public static readonly Color DangerRed = Color.FromArgb(239, 68, 68);       // #EF4444

        // Soft semantic badge backgrounds (high readability, zero visual glare)
        public static readonly Color SoftGreenBg = Color.FromArgb(19, 46, 35);
        public static readonly Color SoftCyanBg = Color.FromArgb(17, 42, 60);
        public static readonly Color SoftPurpleBg = Color.FromArgb(38, 28, 62);
        public static readonly Color SoftAmberBg = Color.FromArgb(54, 38, 16);
        public static readonly Color SoftRedBg = Color.FromArgb(58, 22, 26);
        public static readonly Color SoftNeutralBg = Color.FromArgb(28, 38, 52);

        public static readonly Color BtnNeutral = Color.FromArgb(28, 39, 54);
        public static readonly Color BtnNeutralHover = Color.FromArgb(40, 55, 75);

        public static Color ColorForLatency(double ms)
        {
            if (ms < 16.0) return AccentGreen;
            if (ms < 25.0) return WarnAmber;
            return DangerRed;
        }

        public static Color ColorForHealth(HealthLevel level)
        {
            switch (level)
            {
                case HealthLevel.Excellent: return AccentGreen;
                case HealthLevel.Good: return AccentCyan;
                case HealthLevel.Elevated: return WarnAmber;
                case HealthLevel.Severe: return DangerRed;
                default: return TextSecondary;
            }
        }

        public static Color SoftBgForColor(Color accent)
        {
            if (accent == AccentGreen) return SoftGreenBg;
            if (accent == AccentCyan) return SoftCyanBg;
            if (accent == AccentPurple) return SoftPurpleBg;
            if (accent == WarnAmber) return SoftAmberBg;
            if (accent == DangerRed) return SoftRedBg;
            return SoftNeutralBg;
        }

        public static GraphicsPath CreateRoundRect(Rectangle r, int radius)
        {
            int d = Math.Max(2, radius * 2);
            var path = new GraphicsPath();
            if (r.Width < d || r.Height < d)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal static class UxThemeHelper
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyDarkScrollbars(Control ctrl)
        {
            if (ctrl == null || ctrl.IsDisposed) return;
            Action apply = () =>
            {
                try
                {
                    if (!ctrl.IsDisposed && ctrl.IsHandleCreated)
                        SetWindowTheme(ctrl.Handle, "DarkMode_Explorer", null);
                }
                catch { }
            };
            if (ctrl.IsHandleCreated) apply();
            ctrl.HandleCreated += (s, e) => apply();
        }

        public static void ApplyDarkTitleBar(Form form)
        {
            if (form == null || !form.IsHandleCreated) return;
            try
            {
                int val = 1;
                if (DwmSetWindowAttribute(form.Handle, 20, ref val, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, 19, ref val, sizeof(int));
            }
            catch { }
        }
    }

    internal sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder { get { return Theme.BorderStrong; } }
        public override Color MenuItemBorder { get { return Theme.BorderStrong; } }
        public override Color MenuItemSelected { get { return Theme.SurfaceHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.SurfaceHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.SurfaceHover; } }
        public override Color MenuStripGradientBegin { get { return Theme.CardBg; } }
        public override Color MenuStripGradientEnd { get { return Theme.CardBg; } }
        public override Color ToolStripDropDownBackground { get { return Theme.CardBgAlt; } }
        public override Color ImageMarginGradientBegin { get { return Theme.CardBgAlt; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.CardBgAlt; } }
        public override Color ImageMarginGradientEnd { get { return Theme.CardBgAlt; } }
        public override Color SeparatorDark { get { return Theme.CardBorder; } }
        public override Color SeparatorLight { get { return Theme.CardBorder; } }
    }

    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.TextPrimary : Theme.TextMuted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var pen = new Pen(Theme.CardBorder, 1f))
                e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            using (var pen = new Pen(Theme.BorderStrong, 1f))
                e.Graphics.DrawRectangle(pen, r);
        }
    }

    internal static class DarkContextMenuFactory
    {
        public static ContextMenuStrip Create()
        {
            var m = new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(),
                BackColor = Theme.CardBgAlt,
                ForeColor = Theme.TextPrimary,
                ShowImageMargin = false,
                Font = new Font("Microsoft YaHei UI", 8.6f)
            };
            return m;
        }
    }

    internal sealed class RoundedCardPanel : Panel
    {
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }
        public Color TopAccentColor { get; set; }
        public Color LeftAccentColor { get; set; }
        public int CornerRadius { get; set; }

        public RoundedCardPanel()
        {
            FillColor = Theme.CardBg;
            BorderColor = Theme.CardBorder;
            TopAccentColor = Color.Transparent;
            LeftAccentColor = Color.Transparent;
            CornerRadius = 8;
            BackColor = Theme.CardBg;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.BgDark);

            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (var path = Theme.CreateRoundRect(rect, CornerRadius))
            using (var br = new SolidBrush(FillColor))
            {
                g.FillPath(br, path);

                if (TopAccentColor != Color.Transparent)
                {
                    var oldClip = g.Clip;
                    g.SetClip(path, CombineMode.Intersect);
                    using (var abr = new SolidBrush(TopAccentColor))
                        g.FillRectangle(abr, 0, 0, Width, 3);
                    g.Clip = oldClip;
                }
                if (LeftAccentColor != Color.Transparent)
                {
                    var oldClip = g.Clip;
                    g.SetClip(path, CombineMode.Intersect);
                    using (var abr = new SolidBrush(LeftAccentColor))
                        g.FillRectangle(abr, 0, 0, 4, Height);
                    g.Clip = oldClip;
                }

                if (BorderColor != Color.Transparent)
                {
                    using (var pen = new Pen(BorderColor, 1f))
                        g.DrawPath(pen, path);
                }
            }
        }
    }

    internal sealed class StatusPillLabel : Control
    {
        public Color PillBackColor { get; set; }
        public Color PillForeColor { get; set; }
        public Color PillBorderColor { get; set; }
        public int CornerRadius { get; set; }

        public StatusPillLabel()
        {
            PillBackColor = Theme.SoftNeutralBg;
            PillForeColor = Theme.TextSecondary;
            PillBorderColor = Theme.CardBorder;
            CornerRadius = 10;
            Font = new Font("Microsoft YaHei UI", 7.6f, FontStyle.Bold);
            Size = new Size(56, 20);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetStatus(string text, Color accent)
        {
            Text = text ?? "";
            PillForeColor = accent;
            PillBackColor = Theme.SoftBgForColor(accent);
            PillBorderColor = Color.FromArgb(105, accent.R, accent.G, accent.B);
            int w = MeasureIdealWidth(38, 160);
            int h = Math.Max(19, Font.Height + 6);
            if (Width != w || Height != h) Size = new Size(w, h);
            Invalidate();
        }

        public int MeasureIdealWidth(int minWidth, int maxWidth)
        {
            Size sz = TextRenderer.MeasureText(Text ?? "", Font);
            return Math.Max(minWidth, Math.Min(maxWidth, sz.Width + 14));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Theme.CardBg;
            var rcp = Parent as RoundedCardPanel;
            if (rcp != null) parentBg = rcp.FillColor;
            else if (Parent != null) parentBg = Parent.BackColor;
            g.Clear(parentBg);

            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            int r = Math.Min(CornerRadius, rect.Height / 2);
            using (var path = Theme.CreateRoundRect(rect, r))
            using (var br = new SolidBrush(PillBackColor))
            {
                g.FillPath(br, path);
                if (PillBorderColor != Color.Transparent)
                {
                    using (var pen = new Pen(PillBorderColor, 1f))
                        g.DrawPath(pen, path);
                }
            }
            TextRenderer.DrawText(g, Text, Font, rect, PillForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class FlatButton : Button
    {
        private bool _hover;
        private bool _pressed;
        public Color NormalColor { get; set; }
        public Color HoverColor { get; set; }
        public Color BorderColor { get; set; }
        public Color HoverBorderColor { get; set; }
        public int CornerRadius { get; set; }
        public bool IsSelected { get; set; }

        public FlatButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            CornerRadius = 6;
            NormalColor = Theme.BtnNeutral;
            HoverColor = Theme.BtnNeutralHover;
            BorderColor = Theme.CardBorder;
            HoverBorderColor = Theme.BorderStrong;
            ForeColor = Theme.TextPrimary;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { _pressed = true; Invalidate(); base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { _pressed = false; Invalidate(); base.OnMouseUp(mevent); }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            var g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.BgDark);

            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            Color fill;
            if (!Enabled) fill = Color.FromArgb(26, 34, 46);
            else if (IsSelected) fill = HoverColor;
            else if (_pressed) fill = Color.FromArgb(Math.Max(0, HoverColor.R - 12), Math.Max(0, HoverColor.G - 12), Math.Max(0, HoverColor.B - 12));
            else if (_hover) fill = HoverColor;
            else fill = NormalColor;

            Color bdr = !Enabled ? Theme.CardBorder : ((_hover || IsSelected) && HoverBorderColor != Color.Transparent ? HoverBorderColor : BorderColor);

            using (var path = Theme.CreateRoundRect(rect, CornerRadius))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
                if (bdr != Color.Transparent)
                {
                    using (var pen = new Pen(bdr, 1f))
                        g.DrawPath(pen, path);
                }
            }

            Color textCol = Enabled ? ForeColor : Theme.TextMuted;
            TextRenderer.DrawText(g, Text, Font, rect, textCol, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class DarkProgressBar : Control
    {
        private int _value;
        public int Minimum { get; set; }
        public int Maximum { get; set; }
        public int Value
        {
            get { return _value; }
            set
            {
                int v = Math.Max(Minimum, Math.Min(Maximum, value));
                if (v != _value) { _value = v; Invalidate(); }
            }
        }
        public Color FillColor { get; set; }

        public DarkProgressBar()
        {
            Minimum = 0;
            Maximum = 100;
            FillColor = Theme.AccentCyan;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.BgDark);

            int h = Math.Min(Height, 10);
            int y = (Height - h) / 2;
            var track = new Rectangle(0, y, Math.Max(2, Width - 1), Math.Max(4, h - 1));
            int r = track.Height / 2;
            using (var path = Theme.CreateRoundRect(track, r))
            using (var tbr = new SolidBrush(Theme.CardBgAlt))
            using (var pen = new Pen(Theme.CardBorder, 1f))
            {
                g.FillPath(tbr, path);
                g.DrawPath(pen, path);
            }

            double frac = Maximum > Minimum ? (double)(_value - Minimum) / (Maximum - Minimum) : 0.0;
            int fw = (int)Math.Round(track.Width * frac);
            if (fw >= 4)
            {
                var fillRect = new Rectangle(track.X, track.Y, fw, track.Height);
                using (var fpath = Theme.CreateRoundRect(fillRect, r))
                using (var fbr = new LinearGradientBrush(fillRect, Theme.AccentCyan, Theme.AccentGreen, LinearGradientMode.Horizontal))
                {
                    g.FillPath(fbr, fpath);
                }
            }
        }
    }

    internal sealed class DarkComboBox : ComboBox
    {
        private const int WM_PAINT = 0x000F;
        private const int WM_PRINT = 0x0317;
        private bool _hover;

        public DarkComboBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            BackColor = Theme.CardBg;
            ForeColor = Theme.TextPrimary;
            ItemHeight = 20;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count)
            {
                using (var br = new SolidBrush(Theme.CardBg))
                    e.Graphics.FillRectangle(br, e.Bounds);
                return;
            }
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color bg = sel ? Theme.SurfaceSelected : Theme.CardBgAlt;
            using (var br = new SolidBrush(bg))
                e.Graphics.FillRectangle(br, e.Bounds);

            string txt = GetItemText(Items[e.Index]);
            var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 10), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, txt, Font, r, sel ? Theme.TextPrimary : Theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WM_PAINT)
            {
                using (var g = Graphics.FromHwnd(Handle))
                    PaintDarkChrome(g);
            }
            else if (m.Msg == WM_PRINT && m.WParam != IntPtr.Zero)
            {
                using (var g = Graphics.FromHdc(m.WParam))
                    PaintDarkChrome(g);
            }
        }

        private void PaintDarkChrome(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int btnW = SystemInformation.VerticalScrollBarWidth + 4;
            var btnRect = new Rectangle(Width - btnW, 1, btnW - 1, Height - 2);
            using (var bg = new SolidBrush(_hover || DroppedDown ? Theme.CardBgAlt : Theme.CardBg))
                g.FillRectangle(bg, btnRect);

            int cx = btnRect.X + btnRect.Width / 2;
            int cy = btnRect.Y + btnRect.Height / 2;
            using (var pen = new Pen(_hover || DroppedDown ? Theme.AccentCyan : Theme.TextSecondary, 1.5f))
            {
                g.DrawLine(pen, cx - 4, cy - 2, cx, cy + 2);
                g.DrawLine(pen, cx, cy + 2, cx + 4, cy - 2);
            }

            using (var bpen = new Pen(Focused || DroppedDown ? Theme.AccentCyan : (_hover ? Theme.BorderStrong : Theme.CardBorder), 1f))
                g.DrawRectangle(bpen, 0, 0, Width - 1, Height - 1);
            using (var mpen = new Pen(Theme.CardBg, 1f))
                g.DrawRectangle(mpen, 1, 1, Width - 3, Height - 3);
        }
    }

    internal sealed class TabPillButton : Button
    {
        private bool _hover;
        public bool IsActive { get; set; }
        public string BadgeText { get; set; }
        public Color BadgeColor { get; set; }

        public TabPillButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            BadgeColor = Theme.WarnAmber;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            var g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.BgDark);

            var pillRect = new Rectangle(2, 2, Math.Max(4, Width - 5), Math.Max(4, Height - 5));
            Color bg = IsActive ? Theme.CardBgAlt : (_hover ? Theme.CardBg : Color.Transparent);
            if (bg != Color.Transparent)
            {
                using (var path = Theme.CreateRoundRect(pillRect, 7))
                using (var br = new SolidBrush(bg))
                {
                    g.FillPath(br, path);
                    if (IsActive)
                    {
                        using (var pen = new Pen(Theme.BorderStrong, 1f))
                            g.DrawPath(pen, path);
                    }
                }
            }

            if (IsActive)
            {
                using (var accent = new SolidBrush(Theme.AccentCyan))
                    g.FillRectangle(accent, 14, Height - 4, Math.Max(12, Width - 28), 2);
            }

            Color fg = IsActive ? Theme.TextPrimary : (_hover ? Theme.TextPrimary : Theme.TextSecondary);
            bool hasBadge = !string.IsNullOrEmpty(BadgeText);
            using (var f = new Font("Microsoft YaHei UI", 8.8f, IsActive ? FontStyle.Bold : FontStyle.Regular))
            {
                if (!hasBadge)
                {
                    TextRenderer.DrawText(g, Text, f, pillRect, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                else
                {
                    using (var bf = new Font("Microsoft YaHei UI", 7.2f, FontStyle.Bold))
                    {
                        Size tSz = TextRenderer.MeasureText(Text, f);
                        Size bSz = TextRenderer.MeasureText(BadgeText, bf);
                        int bw = Math.Max(18, bSz.Width + 8);
                        int bh = 16;
                        int totalW = Math.Min(pillRect.Width - 8, tSz.Width + 4 + bw);
                        int sx = pillRect.X + Math.Max(4, (pillRect.Width - totalW) / 2);
                        var tr = new Rectangle(sx, pillRect.Y, Math.Max(10, totalW - bw - 2), pillRect.Height);
                        TextRenderer.DrawText(g, Text, f, tr, fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                        var brRect = new Rectangle(tr.Right + 2, pillRect.Y + (pillRect.Height - bh) / 2, bw, bh);
                        using (var bp = Theme.CreateRoundRect(brRect, bh / 2))
                        using (var bbg = new SolidBrush(Theme.SoftBgForColor(BadgeColor)))
                        using (var bpen = new Pen(Color.FromArgb(110, BadgeColor.R, BadgeColor.G, BadgeColor.B), 1f))
                        {
                            g.FillPath(bbg, bp);
                            g.DrawPath(bpen, bp);
                        }
                        TextRenderer.DrawText(g, BadgeText, bf, brRect, BadgeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                }
            }
        }
    }

    internal sealed class DarkListView : ListView
    {
        private int _hoverRow = -1;
        private int _sortCol = -1;
        private bool _sortAsc = true;
        private readonly ContextMenuStrip _ctx;
        private int _lastRightClickCol = 0;
        private bool _stretchingLastCol;
        private int _minLastColWidth = 80;

        public bool AllowColumnSort { get; set; }

        public DarkListView()
        {
            DoubleBuffered = true;
            View = View.Details;
            FullRowSelect = true;
            HideSelection = false;
            OwnerDraw = true;
            BackColor = Theme.CardBg;
            ForeColor = Theme.TextPrimary;
            BorderStyle = BorderStyle.None;
            AllowColumnSort = true;

            // Increase row height cleanly via transparent ImageList
            var rowSizer = new ImageList { ImageSize = new Size(1, 25) };
            SmallImageList = rowSizer;

            UxThemeHelper.ApplyDarkScrollbars(this);

            _ctx = DarkContextMenuFactory.Create();
            _ctx.Items.Add("复制当前单元格", null, (s, e) => CopySelectedCell());
            _ctx.Items.Add("复制整行内容", null, (s, e) => CopySelectedRows());
            ContextMenuStrip = _ctx;
        }

        public void SetDpiRowHeight(float dpiScale)
        {
            int h = Math.Max(22, (int)Math.Round(25 * dpiScale));
            if (SmallImageList != null) SmallImageList.Dispose();
            SmallImageList = new ImageList { ImageSize = new Size(1, h) };
        }

        public void StretchLastColumn()
        {
            if (_stretchingLastCol || Columns.Count == 0 || ClientSize.Width <= 40) return;
            _stretchingLastCol = true;
            try
            {
                int prevW = 0;
                for (int i = 0; i < Columns.Count - 1; i++) prevW += Columns[i].Width;
                int lastIdx = Columns.Count - 1;
                if (_minLastColWidth <= 80 && Columns[lastIdx].Width > _minLastColWidth)
                    _minLastColWidth = Columns[lastIdx].Width;
                int target = Math.Max(_minLastColWidth, ClientSize.Width - prevW - 2);
                if (Math.Abs(Columns[lastIdx].Width - target) >= 2)
                    Columns[lastIdx].Width = target;
            }
            catch { }
            finally { _stretchingLastCol = false; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            StretchLastColumn();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            StretchLastColumn();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var hit = HitTest(e.Location);
            int idx = hit.Item != null ? hit.Item.Index : -1;
            if (idx != _hoverRow)
            {
                int old = _hoverRow;
                _hoverRow = idx;
                if (old >= 0 && old < Items.Count) Invalidate(Items[old].Bounds);
                if (_hoverRow >= 0 && _hoverRow < Items.Count) Invalidate(Items[_hoverRow].Bounds);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverRow >= 0 && _hoverRow < Items.Count)
            {
                int old = _hoverRow;
                _hoverRow = -1;
                Invalidate(Items[old].Bounds);
            }
            else _hoverRow = -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                var hit = HitTest(e.Location);
                if (hit.Item != null && hit.SubItem != null)
                {
                    _lastRightClickCol = hit.Item.SubItems.IndexOf(hit.SubItem);
                }
            }
        }

        protected override void OnColumnClick(ColumnClickEventArgs e)
        {
            base.OnColumnClick(e);
            if (!AllowColumnSort || Items.Count <= 1) return;
            if (_sortCol == e.Column) _sortAsc = !_sortAsc;
            else { _sortCol = e.Column; _sortAsc = true; }
            ListViewItemSorter = new SmartColumnComparer(_sortCol, _sortAsc);
            Sort();
            Invalidate();
        }

        public void ResetSortState()
        {
            _sortCol = -1;
            _sortAsc = true;
            ListViewItemSorter = null;
        }

        private void CopySelectedCell()
        {
            if (SelectedItems.Count == 0) return;
            var it = SelectedItems[0];
            int col = (_lastRightClickCol >= 0 && _lastRightClickCol < it.SubItems.Count) ? _lastRightClickCol : 0;
            string txt = it.SubItems[col].Text;
            if (!string.IsNullOrEmpty(txt))
            {
                try { Clipboard.SetText(txt); } catch { }
            }
        }

        private void CopySelectedRows()
        {
            if (SelectedItems.Count == 0) return;
            var lines = new List<string>();
            foreach (ListViewItem it in SelectedItems)
            {
                var cols = new List<string>();
                for (int i = 0; i < it.SubItems.Count; i++) cols.Add(it.SubItems[i].Text);
                lines.Add(string.Join("\t", cols));
            }
            try { Clipboard.SetText(string.Join(Environment.NewLine, lines)); } catch { }
        }

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            using (var bg = new SolidBrush(Theme.CardBgAlt))
            using (var pen = new Pen(Theme.CardBorder, 1f))
            {
                e.Graphics.FillRectangle(bg, e.Bounds);
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
            }
            string hdr = e.Header.Text;
            if (AllowColumnSort && e.ColumnIndex == _sortCol)
                hdr += _sortAsc ? " ▲" : " ▼";
            var rect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 12), e.Bounds.Height);
            Color fg = (AllowColumnSort && e.ColumnIndex == _sortCol) ? Theme.AccentCyan : Theme.TextSecondary;
            using (var hf = new Font(Font.FontFamily, Math.Max(8.0f, Font.Size - 0.2f), FontStyle.Bold))
            {
                TextRenderer.DrawText(e.Graphics, hdr, hf, rect, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e) { }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            Color bgCol;
            if (e.Item.Selected) bgCol = Theme.SurfaceSelected;
            else if (e.ItemIndex == _hoverRow) bgCol = Theme.SurfaceHover;
            else bgCol = (e.ItemIndex % 2 == 0) ? Theme.CardBg : Color.FromArgb(15, 21, 30);

            using (var bg = new SolidBrush(bgCol))
                e.Graphics.FillRectangle(bg, e.Bounds);

            if (e.Item.Selected && e.ColumnIndex == 0)
            {
                using (var acc = new SolidBrush(Theme.AccentCyan))
                    e.Graphics.FillRectangle(acc, e.Bounds.X, e.Bounds.Y + 2, 3, Math.Max(2, e.Bounds.Height - 4));
            }

            // Subtle bottom divider
            using (var div = new Pen(Color.FromArgb(24, 34, 48), 1f))
                e.Graphics.DrawLine(div, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

            Color fgCol = e.SubItem.ForeColor != Color.Empty ? e.SubItem.ForeColor : Theme.TextPrimary;
            int padLeft = (e.ColumnIndex == 0) ? 9 : 8;
            var rect = new Rectangle(e.Bounds.X + padLeft, e.Bounds.Y, Math.Max(0, e.Bounds.Width - padLeft - 4), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Font, rect, fgCol, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private sealed class SmartColumnComparer : IComparer
        {
            private readonly int _col;
            private readonly bool _asc;

            public SmartColumnComparer(int col, bool asc) { _col = col; _asc = asc; }

            public int Compare(object x, object y)
            {
                var a = x as ListViewItem;
                var b = y as ListViewItem;
                string sa = (a != null && _col < a.SubItems.Count) ? a.SubItems[_col].Text : "";
                string sb = (b != null && _col < b.SubItems.Count) ? b.SubItems[_col].Text : "";

                double da, db;
                bool na = TryExtractLeadingNumber(sa, out da);
                bool nb = TryExtractLeadingNumber(sb, out db);
                int cmp;
                if (na && nb) cmp = da.CompareTo(db);
                else cmp = string.Compare(sa, sb, StringComparison.OrdinalIgnoreCase);
                return _asc ? cmp : -cmp;
            }

            private static bool TryExtractLeadingNumber(string s, out double val)
            {
                val = 0;
                if (string.IsNullOrWhiteSpace(s)) return false;
                string t = s.Trim();
                int start = 0;
                while (start < t.Length && (t[start] == '~' || t[start] == '+' || t[start] == '⚠')) start++;
                int end = start;
                bool hasDigit = false;
                while (end < t.Length && (char.IsDigit(t[end]) || t[end] == '.' || (t[end] == '-' && end == start) || t[end] == ','))
                {
                    if (char.IsDigit(t[end])) hasDigit = true;
                    end++;
                }
                if (!hasDigit || end <= start) return false;
                string num = t.Substring(start, end - start).Replace(",", "");
                return double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out val);
            }
        }
    }
}
