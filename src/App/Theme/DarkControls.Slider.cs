using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Apsil.Agent.App.Theme
{
    /// <summary>
    /// Flat dark-mode slider control replacing Win32 TrackBar (zero light chrome, Okabe-Ito accent).
    /// Supports mouse click/drag, arrow keys, Home/End, and mouse wheel stepping.
    /// </summary>
    public class DarkSlider : Control
    {
        private int _minimum;
        private int _maximum = 100;
        private int _value = 50;
        private int _smallChange = 5;
        private int _largeChange = 10;
        private bool _colorblindMode;
        private bool _hovered;
        private bool _dragging;

        public event EventHandler ValueChanged;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Minimum
        {
            get => _minimum;
            set { _minimum = value; if (_maximum < _minimum) _maximum = _minimum; Value = _value; Invalidate(); }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Maximum
        {
            get => _maximum;
            set { _maximum = value; if (_minimum > _maximum) _minimum = _maximum; Value = _value; Invalidate(); }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Value
        {
            get => _value;
            set
            {
                int c = Math.Max(_minimum, Math.Min(_maximum, value));
                if (_value != c)
                {
                    _value = c;
                    Invalidate();
                    ValueChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int SmallChange { get => _smallChange; set => _smallChange = Math.Max(1, value); }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int LargeChange { get => _largeChange; set => _largeChange = Math.Max(1, value); }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ColorblindMode
        {
            get => _colorblindMode;
            set { if (_colorblindMode != value) { _colorblindMode = value; Invalidate(); } }
        }

        public DarkSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            Size = new Size(140, 24);
            Height = 24;
            BackColor = ApsilPalette.Surface1;
            TabStop = true;
        }

        private RectangleF GetTrackRect()
        {
            float pad = UiScale.Sf(this, 8f);
            float trackH = UiScale.Sf(this, 4f);
            float w = Math.Max(12f, Width - pad * 2f);
            return new RectangleF(pad, (Height - trackH) * 0.5f, w, trackH);
        }

        private void SetFromMouseX(int mouseX)
        {
            RectangleF tr = GetTrackRect();
            double frac = (mouseX - tr.Left) / Math.Max(1.0, tr.Width);
            frac = Math.Max(0.0, Math.Min(1.0, frac));
            int next = _minimum + (int)Math.Round(frac * (_maximum - _minimum));
            Value = next;
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Enabled && e.Button == MouseButtons.Left)
            {
                Focus();
                _dragging = true;
                Capture = true;
                SetFromMouseX(e.X);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging && Enabled) SetFromMouseX(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Enabled && e.Delta != 0)
            {
                Value = _value + (e.Delta > 0 ? _smallChange : -_smallChange);
                if (e is HandledMouseEventArgs h) h.Handled = true;
            }
            base.OnMouseWheel(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Up || keyData == Keys.Down ||
                keyData == Keys.Home || keyData == Keys.End || keyData == Keys.PageUp || keyData == Keys.PageDown)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled)
            {
                if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) { Value = _value - _smallChange; e.Handled = true; }
                else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) { Value = _value + _smallChange; e.Handled = true; }
                else if (e.KeyCode == Keys.PageDown) { Value = _value - _largeChange; e.Handled = true; }
                else if (e.KeyCode == Keys.PageUp) { Value = _value + _largeChange; e.Handled = true; }
                else if (e.KeyCode == Keys.Home) { Value = _minimum; e.Handled = true; }
                else if (e.KeyCode == Keys.End) { Value = _maximum; e.Handled = true; }
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(DarkDrawing.ResolveOpaqueParentBackColor(this, BackColor));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            RectangleF tr = GetTrackRect();
            double span = Math.Max(1.0, _maximum - _minimum);
            float frac = (float)Math.Max(0.0, Math.Min(1.0, (_value - _minimum) / span));
            float thumbX = tr.Left + tr.Width * frac;
            float thumbR = UiScale.Sf(this, _dragging ? 7.0f : (_hovered ? 6.5f : 5.8f));

            Color accent = ApsilPalette.AccentColor(_colorblindMode);
            Color accentBright = ApsilPalette.AccentBrightColor(_colorblindMode);
            Color trackBg = ApsilPalette.Surface2;
            Color fillCol = Enabled ? accent : ApsilPalette.TextMuted;

            using (GraphicsPath tp = DarkDrawing.RoundedRect(tr, tr.Height * 0.5f))
            using (SolidBrush tb = new SolidBrush(trackBg))
            using (Pen tpen = new Pen(ApsilPalette.BorderStrong, 1f))
            {
                g.FillPath(tb, tp);
                g.DrawPath(tpen, tp);
            }

            if (frac > 0.002f)
            {
                RectangleF fill = new RectangleF(tr.Left, tr.Top, Math.Max(tr.Height, tr.Width * frac), tr.Height);
                using (GraphicsPath fp = DarkDrawing.RoundedRect(fill, tr.Height * 0.5f))
                using (SolidBrush fb = new SolidBrush(fillCol))
                    g.FillPath(fb, fp);
            }

            if (Focused && Enabled)
            {
                float halo = thumbR + UiScale.Sf(this, 3.0f);
                using (SolidBrush hb = new SolidBrush(Color.FromArgb(60, accentBright)))
                    g.FillEllipse(hb, thumbX - halo, Height * 0.5f - halo, halo * 2f, halo * 2f);
            }

            Color knobCol = !Enabled ? ApsilPalette.TextMuted : (_dragging || _hovered ? accentBright : ApsilPalette.TextPrimary);
            using (SolidBrush kb = new SolidBrush(knobCol))
            using (Pen kp = new Pen(ApsilPalette.BgCanvas, 1.5f))
            {
                RectangleF kr = new RectangleF(thumbX - thumbR, Height * 0.5f - thumbR, thumbR * 2f, thumbR * 2f);
                g.FillEllipse(kb, kr);
                g.DrawEllipse(kp, kr);
            }
        }
    }

    /// <summary>
    /// Compact owner-drawn toggle chip replacing Win32 CheckBox (Okabe-Ito compliant active tint).
    /// </summary>
    public class DarkCheckChip : Control
    {
        private bool _checked;
        private bool _colorblindMode;
        private bool _hovered;
        private Color _accentColor = Color.Empty;

        public event EventHandler CheckedChanged;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Checked
        {
            get => _checked;
            set { if (_checked != value) { _checked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); } }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ColorblindMode
        {
            get => _colorblindMode;
            set { if (_colorblindMode != value) { _colorblindMode = value; Invalidate(); } }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color AccentColor
        {
            get => _accentColor;
            set { if (_accentColor != value) { _accentColor = value; Invalidate(); } }
        }

        public DarkCheckChip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            Size = new Size(92, 26);
            BackColor = ApsilPalette.Surface1;
            ForeColor = ApsilPalette.TextPrimary;
            TabStop = true;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            Size ts = TextRenderer.MeasureText(Text ?? string.Empty, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            return new Size(ts.Width + UiScale.S(this, 22), Math.Max(UiScale.S(this, 24), ts.Height + UiScale.S(this, 8)));
        }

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

            Color accent = _accentColor.IsEmpty ? ApsilPalette.AccentColor(_colorblindMode) : _accentColor;
            Color bg = !Enabled ? ApsilPalette.Surface1
                : (_checked ? ApsilPalette.PillBg(accent) : (_hovered ? ApsilPalette.SurfaceHover : ApsilPalette.Surface2));
            Color border = !Enabled ? ApsilPalette.Border
                : (Focused ? accent : (_checked ? ApsilPalette.PillBorder(accent) : (_hovered ? ApsilPalette.BorderStrong : ApsilPalette.Border)));
            Color fg = !Enabled ? ApsilPalette.TextMuted : (_checked ? ApsilPalette.TextPrimary : ApsilPalette.TextSecondary);

            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            using (GraphicsPath path = DarkDrawing.RoundedRect(rect, UiScale.Sf(this, 4f)))
            using (SolidBrush br = new SolidBrush(bg))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }

            float dotSz = UiScale.Sf(this, 5.5f);
            float dotX = UiScale.Sf(this, 7f);
            float dotY = (Height - dotSz) * 0.5f;
            using (SolidBrush db = new SolidBrush(_checked && Enabled ? accent : ApsilPalette.BorderStrong))
                g.FillEllipse(db, dotX, dotY, dotSz, dotSz);

            int textX = (int)Math.Round(dotX + dotSz + UiScale.Sf(this, 5f));
            Rectangle tr = new Rectangle(textX, 0, Math.Max(1, Width - textX - UiScale.S(this, 5)), Height);
            TextRenderer.DrawText(g, Text, Font, tr, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
