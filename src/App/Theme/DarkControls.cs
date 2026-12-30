using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Apsil.Agent.App.Theme
{
    public enum DarkButtonVariant { Primary, Secondary, Danger, Ghost }

    internal static class DarkDrawing
    {
        public static Color ResolveOpaqueParentBackColor(Control c, Color fallback)
        {
            Control cur = c != null ? c.Parent : null;
            while (cur != null)
            {
                if (cur.BackColor != Color.Transparent && cur.BackColor.A == 255)
                    return cur.BackColor;
                cur = cur.Parent;
            }
            return fallback;
        }

        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2f;
            if (d <= 0f || r.Width <= 0f || r.Height <= 0f) { path.AddRectangle(r); return path; }
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 180f, 90f);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>Flat owner-drawn button (Primary Amber / Secondary Carbon / Danger / Ghost).</summary>
    public class DarkButton : Button
    {
        private DarkButtonVariant _variant = DarkButtonVariant.Secondary;
        private bool _colorblindMode;
        private int _cornerRadius = 5;
        private Color _customAccentColor = Color.Empty;
        private bool _hovered;
        private bool _pressed;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public DarkButtonVariant Variant { get => _variant; set { if (_variant != value) { _variant = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ColorblindMode { get => _colorblindMode; set { if (_colorblindMode != value) { _colorblindMode = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int CornerRadius { get => _cornerRadius; set { int n = Math.Max(0, value); if (_cornerRadius != n) { _cornerRadius = n; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color CustomAccentColor { get => _customAccentColor; set { if (_customAccentColor != value) { _customAccentColor = value; Invalidate(); } } }

        public DarkButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            BackColor = ApsilPalette.Surface2;
            ForeColor = ApsilPalette.TextPrimary;
            Height = 32;
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(DarkDrawing.ResolveOpaqueParentBackColor(this, ApsilPalette.BgCanvas));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            ResolveColors(out Color bg, out Color border, out Color fg);
            var rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            using (GraphicsPath path = DarkDrawing.RoundedRect(rect, _cornerRadius))
            {
                using (var br = new SolidBrush(bg)) g.FillPath(br, path);
                if (border.A > 0) using (var pen = new Pen(border, 1f)) g.DrawPath(pen, path);
            }

            if (Focused && Enabled && ShowFocusCues)
            {
                var fr = new RectangleF(2.5f, 2.5f, Math.Max(1f, Width - 5f), Math.Max(1f, Height - 5f));
                Color ring = _variant == DarkButtonVariant.Primary ? ApsilPalette.OnAmberText : ApsilPalette.AccentColor(_colorblindMode);
                using (GraphicsPath fp = DarkDrawing.RoundedRect(fr, Math.Max(1, _cornerRadius - 2)))
                using (var pen = new Pen(Color.FromArgb(140, ring), 1f)) g.DrawPath(pen, fp);
            }

            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            var tr = new Rectangle(Padding.Left + 6, Padding.Top, Math.Max(1, Width - Padding.Horizontal - 12), Math.Max(1, Height - Padding.Vertical));
            TextRenderer.DrawText(g, Text, Font, tr, fg, flags);
        }

        private void ResolveColors(out Color bg, out Color border, out Color fg)
        {
            Color accent = _customAccentColor.IsEmpty ? ApsilPalette.AccentBrightColor(_colorblindMode) : _customAccentColor;
            if (!Enabled)
            {
                bg = ApsilPalette.Blend(ApsilPalette.Surface1, ApsilPalette.Surface2, 0.45f);
                border = ApsilPalette.Border;
                fg = ApsilPalette.TextMuted;
                return;
            }
            switch (_variant)
            {
                case DarkButtonVariant.Primary:
                    bg = _pressed ? ApsilPalette.Blend(accent, ApsilPalette.BgCanvas, 0.2f)
                        : (_hovered ? ApsilPalette.Blend(accent, Color.White, 0.14f) : accent);
                    border = _hovered ? ApsilPalette.Blend(accent, Color.White, 0.25f) : ApsilPalette.Blend(accent, ApsilPalette.BgCanvas, 0.1f);
                    fg = ApsilPalette.ContrastText(bg);
                    break;
                case DarkButtonVariant.Danger:
                    Color dBase = ApsilPalette.DangerBg(_colorblindMode);
                    bg = _pressed ? ApsilPalette.Blend(dBase, ApsilPalette.BgCanvas, 0.25f)
                        : (_hovered ? ApsilPalette.DangerHoverBg(_colorblindMode) : dBase);
                    border = ApsilPalette.Blend(dBase, Color.White, 0.15f);
                    fg = ApsilPalette.TextPrimary;
                    break;
                case DarkButtonVariant.Ghost:
                    bg = _pressed ? ApsilPalette.SurfacePressed
                        : (_hovered ? ApsilPalette.Surface2 : DarkDrawing.ResolveOpaqueParentBackColor(this, ApsilPalette.BgCanvas));
                    border = _hovered ? ApsilPalette.Border : Color.Transparent;
                    fg = _hovered ? ApsilPalette.TextPrimary : ApsilPalette.TextSecondary;
                    break;
                default:
                    bg = _pressed ? ApsilPalette.SurfacePressed
                        : (_hovered ? ApsilPalette.SurfaceHover : ApsilPalette.Surface2);
                    border = _hovered ? ApsilPalette.AccentColor(_colorblindMode) : ApsilPalette.BorderStrong;
                    fg = ApsilPalette.TextPrimary;
                    break;
            }
        }
    }

    /// <summary>Owner-drawn dark ComboBox with 1px border and subtle chevron (zero light Win32 chrome).</summary>
    public class DarkComboBox : ComboBox
    {
        private const int WmPaint = 0x000F;
        private const int WmNcPaint = 0x0085;
        private Color _borderColor = ApsilPalette.Border;
        private Color _accentColor = ApsilPalette.Amber;
        private bool _colorblindMode;
        private bool _hovered;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color BorderColor { get => _borderColor; set { if (_borderColor != value) { _borderColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color AccentColor { get => _accentColor; set { if (_accentColor != value) { _accentColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ColorblindMode { get => _colorblindMode; set { if (_colorblindMode != value) { _colorblindMode = value; Invalidate(); } } }

        public DarkComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            BackColor = ApsilPalette.InputBg;
            ForeColor = ApsilPalette.TextPrimary;
            IntegralHeight = false;
            SyncScaledItemHeight();
        }

        private void SyncScaledItemHeight()
        {
            int fh = Font != null ? Font.Height : 14;
            ItemHeight = Math.Max(UiScale.S(this, 20), fh + UiScale.S(this, 4));
        }

        protected override void OnFontChanged(EventArgs e) { SyncScaledItemHeight(); base.OnFontChanged(e); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { SyncScaledItemHeight(); Invalidate(); base.OnDpiChangedAfterParent(e); }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count)
            {
                using (var br = new SolidBrush(BackColor)) e.Graphics.FillRectangle(br, e.Bounds);
                return;
            }
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            bool inEdit = (e.State & DrawItemState.ComboBoxEdit) == DrawItemState.ComboBoxEdit;
            Color accent = _colorblindMode ? ApsilPalette.AccentColor(true) : _accentColor;
            Color bg = !Enabled ? ApsilPalette.Surface1
                : (selected && !inEdit ? ApsilPalette.Blend(ApsilPalette.Surface2, accent, 0.25f) : (inEdit ? BackColor : ApsilPalette.Surface1));
            Color fg = !Enabled ? ApsilPalette.TextMuted : (selected && !inEdit ? ApsilPalette.TextPrimary : ForeColor);

            using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);
            var tr = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 10), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, tr, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if ((m.Msg == WmPaint || m.Msg == WmNcPaint) && IsHandleCreated && Width > 4 && Height > 4)
                PaintDarkChrome();
        }

        private void PaintDarkChrome()
        {
            Color accent = _colorblindMode ? ApsilPalette.AccentColor(true) : _accentColor;
            Color border = (Focused || DroppedDown) ? accent : (_hovered ? ApsilPalette.BorderStrong : _borderColor);
            int arrowW = UiScale.S(this, 22);
            using (Graphics g = Graphics.FromHwnd(Handle))
            {
                var arrowRect = new Rectangle(Math.Max(1, Width - arrowW - 1), 1, arrowW, Math.Max(1, Height - 2));
                using (var bg = new SolidBrush(Enabled ? ApsilPalette.Surface2 : ApsilPalette.Surface1)) g.FillRectangle(bg, arrowRect);
                using (var bp = new Pen(border, 1f))
                {
                    g.DrawRectangle(bp, 0, 0, Width - 1, Height - 1);
                    g.DrawLine(bp, arrowRect.X, 1, arrowRect.X, Height - 2);
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float cx = arrowRect.X + (arrowRect.Width * 0.5f), cy = Height * 0.5f;
                float ch = UiScale.Sf(this, 4f);
                float cv1 = UiScale.Sf(this, 1.5f);
                float cv2 = UiScale.Sf(this, 2.5f);
                Color ac = !Enabled ? ApsilPalette.TextMuted : ((Focused || DroppedDown) ? accent : ApsilPalette.TextSecondary);
                using (var ap = new Pen(ac, UiScale.Sf(this, 1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(ap, cx - ch, cy - cv1, cx, cy + cv2);
                    g.DrawLine(ap, cx, cy + cv2, cx + ch, cy - cv1);
                }
            }
        }
    }

    /// <summary>Flat amber/slate pill toggle switch with optional right-side label.</summary>
    public class DarkToggleSwitch : Control
    {
        private bool _checked;
        private bool _colorblindMode;
        private Color _activeColor = Color.Empty;
        private bool _hovered;

        public event EventHandler CheckedChanged;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Checked
        {
            get => _checked;
            set { if (_checked != value) { _checked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); } }
        }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ColorblindMode { get => _colorblindMode; set { if (_colorblindMode != value) { _colorblindMode = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color ActiveColor { get => _activeColor; set { if (_activeColor != value) { _activeColor = value; Invalidate(); } } }

        public DarkToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            Size = new Size(38, 22);
            ForeColor = ApsilPalette.TextPrimary;
            BackColor = ApsilPalette.Surface1;
            TabStop = true;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            int trackW = UiScale.S(this, 36);
            int pad = UiScale.S(this, 10);
            int minH = Math.Max(UiScale.S(this, 22), UiScale.S(this, 18) + UiScale.S(this, 4));
            if (string.IsNullOrEmpty(Text)) return new Size(trackW + UiScale.S(this, 2), minH);
            Size ts = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            return new Size(trackW + pad + ts.Width, Math.Max(minH, ts.Height + UiScale.S(this, 4)));
        }

        protected override void OnDpiChangedAfterParent(EventArgs e) { Invalidate(); base.OnDpiChangedAfterParent(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnClick(EventArgs e) { if (Enabled) { Focus(); Checked = !Checked; } base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) { Checked = !Checked; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(DarkDrawing.ResolveOpaqueParentBackColor(this, BackColor));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float trackW = UiScale.Sf(this, 36f), trackH = UiScale.Sf(this, 18f), knobSize = UiScale.Sf(this, 12f), inset = UiScale.Sf(this, 3f);
            var track = new RectangleF(1f, (Height - trackH) * 0.5f, trackW, trackH);
            Color active = _activeColor.IsEmpty ? ApsilPalette.AccentColor(_colorblindMode) : _activeColor;
            Color trackBg = !Enabled ? ApsilPalette.Surface1 : (_checked ? active : ApsilPalette.Surface2);
            Color border = !Enabled ? ApsilPalette.Border
                : (Focused ? active : (_checked ? ApsilPalette.Blend(active, Color.White, 0.15f) : (_hovered ? ApsilPalette.BorderStrong : ApsilPalette.Border)));
            Color knob = !Enabled ? ApsilPalette.TextMuted : (_checked ? ApsilPalette.OnAmberText : ApsilPalette.TextSecondary);

            using (GraphicsPath path = DarkDrawing.RoundedRect(track, trackH * 0.5f))
            {
                using (var br = new SolidBrush(trackBg)) g.FillPath(br, path);
                using (var pen = new Pen(border, 1f)) g.DrawPath(pen, path);
            }
            float kx = _checked ? (track.Right - knobSize - inset) : (track.X + inset);
            using (var kb = new SolidBrush(knob)) g.FillEllipse(kb, kx, track.Y + ((trackH - knobSize) * 0.5f), knobSize, knobSize);

            if (!string.IsNullOrEmpty(Text))
            {
                int textX = (int)Math.Round(trackW) + UiScale.S(this, 9);
                var tr = new Rectangle(textX, 0, Math.Max(1, Width - textX - 1), Height);
                TextRenderer.DrawText(g, Text, Font, tr, Enabled ? ForeColor : ApsilPalette.TextMuted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>Rounded status badge with colored LED dot and crisp text.</summary>
    public class DarkPill : Control
    {
        private Color _dotColor = ApsilPalette.TextMuted;
        private Color _pillBackColor = ApsilPalette.Surface2;
        private Color _pillBorderColor = ApsilPalette.Border;
        private Color _pillTextColor = ApsilPalette.TextPrimary;
        private bool _showDot = true;
        private bool _pulseActive;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color DotColor { get => _dotColor; set { if (_dotColor != value) { _dotColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color PillBackColor { get => _pillBackColor; set { if (_pillBackColor != value) { _pillBackColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color PillBorderColor { get => _pillBorderColor; set { if (_pillBorderColor != value) { _pillBorderColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color PillTextColor { get => _pillTextColor; set { if (_pillTextColor != value) { _pillTextColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ShowDot { get => _showDot; set { if (_showDot != value) { _showDot = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool PulseActive { get => _pulseActive; set { if (_pulseActive != value) { _pulseActive = value; Invalidate(); } } }

        public DarkPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(120, 24);
            BackColor = ApsilPalette.BgCanvas;
        }

        public void SetStatus(string text, Color stateColor, bool showDot = true)
        {
            string nextText = text ?? string.Empty;
            Color nextBg = ApsilPalette.PillBg(stateColor);
            Color nextBorder = ApsilPalette.PillBorder(stateColor);
            Color nextFg = ApsilPalette.Blend(ApsilPalette.TextPrimary, stateColor, 0.25f);
            if (Text == nextText && _dotColor == stateColor && _pillBackColor == nextBg &&
                _pillBorderColor == nextBorder && _pillTextColor == nextFg && _showDot == showDot) return;
            _dotColor = stateColor; _pillBackColor = nextBg; _pillBorderColor = nextBorder;
            _pillTextColor = nextFg; _showDot = showDot; Text = nextText;
            Invalidate();
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            Size ts = TextRenderer.MeasureText(Text ?? string.Empty, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            int pad = UiScale.S(this, 20);
            int dotW = _showDot ? UiScale.S(this, 14) : 0;
            return new Size(Math.Max(UiScale.S(this, 48), ts.Width + pad + dotW), Math.Max(UiScale.S(this, 22), ts.Height + UiScale.S(this, 8)));
        }

        protected override void OnDpiChangedAfterParent(EventArgs e) { Invalidate(); base.OnDpiChangedAfterParent(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(DarkDrawing.ResolveOpaqueParentBackColor(this, BackColor));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            using (GraphicsPath path = DarkDrawing.RoundedRect(rect, rect.Height * 0.5f))
            {
                using (var br = new SolidBrush(_pillBackColor)) g.FillPath(br, path);
                using (var pen = new Pen(_pillBorderColor, 1f)) g.DrawPath(pen, path);
            }

            int textX = UiScale.S(this, 10);
            if (_showDot)
            {
                float ds = UiScale.Sf(this, 6.5f);
                float dx = UiScale.Sf(this, 9.5f);
                float dy = (Height - ds) * 0.5f;
                float haloPad = UiScale.Sf(this, 2.5f);
                if (_pulseActive) using (var h = new SolidBrush(Color.FromArgb(65, _dotColor))) g.FillEllipse(h, dx - haloPad, dy - haloPad, ds + haloPad * 2f, ds + haloPad * 2f);
                using (var db = new SolidBrush(_dotColor)) g.FillEllipse(db, dx, dy, ds, ds);
                textX = UiScale.S(this, 21);
            }
            var tr = new Rectangle(textX, 0, Math.Max(1, Width - textX - UiScale.S(this, 9)), Height);
            TextRenderer.DrawText(g, Text, Font, tr, _pillTextColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Carbon card surface (#141820) with 1px fine border and optional section title.</summary>
    public class DarkCardPanel : Panel
    {
        private string _title = string.Empty;
        private Color _cardBackColor = ApsilPalette.Surface1;
        private Color _borderColor = ApsilPalette.Border;
        private Color _titleColor = ApsilPalette.TextSecondary;
        private Color _accentBarColor = Color.Empty;
        private Font _titleFont;
        private int _cornerRadius = 6;
        private int _cardPadding = 12;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Title { get => _title; set { string n = value ?? string.Empty; if (_title != n) { _title = n; SyncPadding(); Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color CardBackColor { get => _cardBackColor; set { if (_cardBackColor != value) { _cardBackColor = value; BackColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color BorderColor { get => _borderColor; set { if (_borderColor != value) { _borderColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color TitleColor { get => _titleColor; set { if (_titleColor != value) { _titleColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color AccentBarColor { get => _accentBarColor; set { if (_accentBarColor != value) { _accentBarColor = value; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Font TitleFont { get => _titleFont; set { if (_titleFont != value) { _titleFont = value; SyncPadding(); Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int CornerRadius { get => _cornerRadius; set { int n = Math.Max(0, value); if (_cornerRadius != n) { _cornerRadius = n; Invalidate(); } } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int CardPadding { get => _cardPadding; set { int n = Math.Max(0, value); if (_cardPadding != n) { _cardPadding = n; SyncPadding(); Invalidate(); } } }

        public DarkCardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = _cardBackColor;
            SyncPadding();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e) { SyncPadding(); Invalidate(); base.OnDpiChangedAfterParent(e); }

        private int ResolveHeaderHeight()
        {
            if (string.IsNullOrEmpty(_title)) return 0;
            Font f = _titleFont ?? Font;
            int fh = f != null ? f.Height : UiScale.S(this, 16);
            return Math.Max(UiScale.S(this, 22), fh + UiScale.S(this, 6));
        }

        private void SyncPadding()
        {
            int pad = UiScale.S(this, _cardPadding);
            Padding = new Padding(pad, pad + ResolveHeaderHeight(), pad, pad);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(DarkDrawing.ResolveOpaqueParentBackColor(this, ApsilPalette.BgCanvas));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            using (GraphicsPath path = DarkDrawing.RoundedRect(rect, UiScale.Sf(this, _cornerRadius)))
            {
                using (var br = new SolidBrush(_cardBackColor)) g.FillPath(br, path);
                using (var pen = new Pen(_borderColor, 1f)) g.DrawPath(pen, path);
            }
            if (!string.IsNullOrEmpty(_title))
            {
                int pad = UiScale.S(this, _cardPadding);
                int headerH = ResolveHeaderHeight();
                int textX = pad;
                if (!_accentBarColor.IsEmpty)
                {
                    int barW = UiScale.S(this, 3);
                    int barH = Math.Max(UiScale.S(this, 12), headerH - UiScale.S(this, 8));
                    using (var bar = new SolidBrush(_accentBarColor)) g.FillRectangle(bar, pad, pad + Math.Max(0, (headerH - barH) / 2), barW, barH);
                    textX += UiScale.S(this, 8);
                }
                var tr = new Rectangle(textX, pad - 1, Math.Max(1, Width - textX - pad), Math.Max(UiScale.S(this, 18), headerH - UiScale.S(this, 2)));
                TextRenderer.DrawText(g, _title.ToUpperInvariant(), _titleFont ?? Font, tr, _titleColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
