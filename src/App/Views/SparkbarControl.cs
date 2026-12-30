using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using Apsil.Agent.App.Theme;

namespace Apsil.Agent.App.Views
{
    public sealed class SparkbarPin
    {
        public int EventIndex { get; set; }
        public double RelSec { get; set; }
        public double? EndRelSec { get; set; }
        public string Kind { get; set; }
        public string Label { get; set; }
        public bool IsManualBookmark { get; set; }
    }

    /// <summary>
    /// Interactive horizontal replay timeline bar (00:00 -> DurationSec) with clickable
    /// Okabe-Ito color-coded pins, combat episode spans, and distinct death markers synced with ReplaysView.
    /// </summary>
    public sealed class SparkbarControl : Control
    {
        private readonly List<SparkbarPin> _pins = new List<SparkbarPin>();
        private readonly List<Rectangle> _pinRects = new List<Rectangle>();
        private double _durationSec = 1.0;
        private int _selectedIndex = -1;
        private int _hoverIndex = -1;
        private bool _colorblind;
        private string _kindFilter = "all";
        private ApsilFonts _fonts;

        public event Action<int> EventSelected;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public double DurationSec
        {
            get => _durationSec;
            set { _durationSec = Math.Max(1.0, value); Invalidate(); }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int SelectedEventIndex
        {
            get => _selectedIndex;
            set { if (_selectedIndex != value) { _selectedIndex = value; Invalidate(); } }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ColorblindMode
        {
            get => _colorblind;
            set { if (_colorblind != value) { _colorblind = value; Invalidate(); } }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string KindFilter
        {
            get => _kindFilter;
            set { string v = string.IsNullOrWhiteSpace(value) ? "all" : value.Trim().ToLowerInvariant(); if (_kindFilter != v) { _kindFilter = v; Invalidate(); } }
        }

        public SparkbarControl()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.Hand;
            BackColor = ApsilPalette.BgCanvas;
            MinimumSize = new Size(160, 42);
            Height = 46;
        }

        public void SetFonts(ApsilFonts fonts) { _fonts = fonts; Invalidate(); }

        public void SetData(double durationSec, IList<SparkbarPin> pins)
        {
            _durationSec = Math.Max(1.0, durationSec);
            _pins.Clear();
            if (pins != null)
            {
                for (int i = 0; i < pins.Count; i++)
                {
                    if (pins[i] != null) _pins.Add(pins[i]);
                }
            }
            _selectedIndex = -1;
            _hoverIndex = -1;
            RecomputePinRects();
            Invalidate();
        }

        public int HitTestPin(Point pt)
        {
            RecomputePinRects();
            List<SparkbarPin> vis = GetVisiblePins();
            int bestIdx = -1;
            int bestDist = int.MaxValue;
            for (int i = 0; i < _pinRects.Count && i < vis.Count; i++)
            {
                Rectangle hit = Rectangle.Inflate(_pinRects[i], UiScale.S(this, 4), UiScale.S(this, 8));
                if (hit.Contains(pt))
                {
                    int cx = _pinRects[i].X + _pinRects[i].Width / 2;
                    int d = Math.Abs(pt.X - cx);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIdx = vis[i].EventIndex;
                    }
                }
            }
            return bestIdx;
        }

        public int VisiblePinCount => GetVisiblePins().Count;

        private List<SparkbarPin> GetVisiblePins()
        {
            List<SparkbarPin> list = new List<SparkbarPin>(_pins.Count);
            for (int i = 0; i < _pins.Count; i++)
            {
                SparkbarPin p = _pins[i];
                if (_kindFilter == "all" || string.Equals(p.Kind, _kindFilter, StringComparison.OrdinalIgnoreCase))
                    list.Add(p);
            }
            return list;
        }

        private void RecomputePinRects()
        {
            _pinRects.Clear();
            int padX = UiScale.S(this, 10);
            int trackW = Math.Max(16, Width - padX * 2);
            int trackY = UiScale.S(this, 16);
            int pinW = Math.Max(3, UiScale.S(this, 5));
            int pinH = UiScale.S(this, 16);
            double dur = Math.Max(1.0, _durationSec);
            List<SparkbarPin> vis = GetVisiblePins();
            for (int i = 0; i < vis.Count; i++)
            {
                SparkbarPin p = vis[i];
                double frac = Math.Max(0.0, Math.Min(1.0, p.RelSec / dur));
                int cx = padX + (int)Math.Round(trackW * frac);
                if (p.EndRelSec.HasValue && p.EndRelSec.Value > p.RelSec + 0.5)
                {
                    double endFrac = Math.Max(frac, Math.Min(1.0, p.EndRelSec.Value / dur));
                    int endX = padX + (int)Math.Round(trackW * endFrac);
                    int spanW = Math.Max(pinW, endX - cx);
                    _pinRects.Add(new Rectangle(cx, trackY - UiScale.S(this, 2), spanW, UiScale.S(this, 14)));
                }
                else if (string.Equals(p.Kind, "death", StringComparison.OrdinalIgnoreCase))
                {
                    _pinRects.Add(new Rectangle(cx - pinW / 2, trackY - UiScale.S(this, 6), Math.Max(pinW, UiScale.S(this, 6)), UiScale.S(this, 20)));
                }
                else
                {
                    _pinRects.Add(new Rectangle(cx - pinW / 2, trackY - UiScale.S(this, 3), pinW, pinH));
                }
            }
        }

        private Color PinColor(SparkbarPin p)
        {
            string kind = p != null ? p.Kind : string.Empty;
            if (string.Equals(kind, "death", StringComparison.OrdinalIgnoreCase)) return ApsilPalette.ErrColor(_colorblind);
            if (string.Equals(kind, "combat", StringComparison.OrdinalIgnoreCase)) return ApsilPalette.WarnColor(_colorblind);
            if (string.Equals(kind, "bookmark", StringComparison.OrdinalIgnoreCase)) return ApsilPalette.AccentBrightColor(_colorblind);
            return ApsilPalette.InfoColor(_colorblind);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            RecomputePinRects();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = HitTestPin(e.Location);
            if (hit != _hoverIndex) { _hoverIndex = hit; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1) { _hoverIndex = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int hit = HitTestPin(e.Location);
            if (hit >= 0)
            {
                _selectedIndex = hit;
                Invalidate();
                EventSelected?.Invoke(hit);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RecomputePinRects();

            int padX = UiScale.S(this, 10);
            int trackY = UiScale.S(this, 16);
            int trackH = UiScale.S(this, 10);
            int trackW = Math.Max(16, Width - padX * 2);
            Rectangle track = new Rectangle(padX, trackY, trackW, trackH);

            using (SolidBrush bg = new SolidBrush(ApsilPalette.Surface2)) g.FillRectangle(bg, track);
            using (Pen bd = new Pen(ApsilPalette.BorderStrong, 1f)) g.DrawRectangle(bd, track);

            List<SparkbarPin> vis = GetVisiblePins();
            // Two passes so death & manual bookmark pins render crisply on top of transitions/combat bands
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < vis.Count && i < _pinRects.Count; i++)
                {
                    SparkbarPin p = vis[i];
                    bool isHighPrio = string.Equals(p.Kind, "death", StringComparison.OrdinalIgnoreCase) || p.IsManualBookmark;
                    if ((pass == 0 && isHighPrio) || (pass == 1 && !isHighPrio)) continue;

                    Rectangle pr = _pinRects[i];
                    bool sel = p.EventIndex == _selectedIndex;
                    bool hov = p.EventIndex == _hoverIndex;
                    Color col = PinColor(p);
                    bool isSpan = p.EndRelSec.HasValue && p.EndRelSec.Value > p.RelSec + 0.5 && pr.Width > UiScale.S(this, 8);
                    using (SolidBrush br = new SolidBrush(isSpan ? Color.FromArgb(185, col) : col))
                        g.FillRectangle(br, pr);

                    if (string.Equals(p.Kind, "death", StringComparison.OrdinalIgnoreCase))
                    {
                        int cx = pr.X + pr.Width / 2;
                        int r = Math.Max(2, UiScale.S(this, 3));
                        Point[] diamond = { new Point(cx, pr.Y - r), new Point(cx + r, pr.Y), new Point(cx, pr.Y + r), new Point(cx - r, pr.Y) };
                        using (SolidBrush db = new SolidBrush(col)) g.FillPolygon(db, diamond);
                    }

                    if (sel || hov)
                    {
                        using (Pen outline = new Pen(sel ? Color.White : ApsilPalette.TextPrimary, sel ? 1.8f : 1.0f))
                            g.DrawRectangle(outline, Rectangle.Inflate(pr, 1, 1));
                    }
                }
            }

            Font timeFont = _fonts != null ? _fonts.MonoSmall : Font;
            int labelY = trackY + trackH + UiScale.S(this, 5);
            int labelH = Math.Max(12, Height - labelY);
            TextRenderer.DrawText(g, "00:00", timeFont, new Rectangle(padX, labelY, UiScale.S(this, 60), labelH), ApsilPalette.TextMuted, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, FormatMmSs(_durationSec), timeFont, new Rectangle(Width - padX - UiScale.S(this, 60), labelY, UiScale.S(this, 60), labelH), ApsilPalette.TextMuted, TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
        }

        public static string FormatMmSs(double sec)
        {
            int s = Math.Max(0, (int)Math.Round(sec));
            int m = s / 60;
            int rem = s % 60;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", m, rem);
        }
    }
}
