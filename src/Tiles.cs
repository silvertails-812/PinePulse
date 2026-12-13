using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// 타일 그리기. 부드러움의 핵심:
//  - 새 표본이 오면(초당 4번) 차트 모양을 한 번 다시 짓는다. 가장 새 점은 오른쪽 끝 바깥에 둔다.
//  - 프레임마다(60~165fps)는 TranslateTransform.X 하나만 바꿔 차트를 왼쪽으로 미끄러뜨린다 → 다시 그리기 없음.
//  - 숫자는 직전 값 → 새 값 사이를 같은 비율로 보간해서, 차트 오른쪽 끝 높이와 항상 같다.
namespace PinePulse
{
    class Ring
    {
        double[] a; int head, n;
        public Ring(int cap) { a = new double[Math.Max(4, cap)]; }
        public int Count { get { return n; } }
        public int Cap { get { return a.Length; } }
        public long Total;                                                                 // 지금까지 넣은 개수 (점 솎기 기준을 고정하려고)
        public void Add(double v) { a[head] = v; head = (head + 1) % a.Length; if (n < a.Length) n++; Total++; }
        public double this[int i] { get { return a[(head - n + i + a.Length * 2) % a.Length]; } }    // 0 = 가장 오래된 것
        public double Last(int back) { return back < n ? this[n - 1 - back] : double.NaN; }
        public void CopyFrom(Ring o) { int m = Math.Min(o.n, a.Length); for (int i = o.n - m; i < o.n; i++) Add(o[i]); }
    }

    static class Draw
    {
        public static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI, Malgun Gothic"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        public static readonly Typeface FaceBold = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI, Malgun Gothic"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        public static readonly Typeface FaceTitle = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI, Malgun Gothic"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        public static readonly Typeface Icons = new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        public static double Dip = 1, Scale = 1;
        public static FormattedText Text(string s, Typeface f, double size, Color c, double maxW)
        {
            FormattedText t = new FormattedText(s ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, size, Brush(c), Dip);
            if (maxW > 4) { t.MaxTextWidth = maxW; t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis; }
            return t;
        }
        static Dictionary<uint, SolidColorBrush> brushes = new Dictionary<uint, SolidColorBrush>();
        public static SolidColorBrush Brush(Color c)
        {
            uint k = (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B); SolidColorBrush b;
            if (!brushes.TryGetValue(k, out b)) { b = new SolidColorBrush(c); b.Freeze(); brushes[k] = b; }
            return b;
        }
        public static Color A(Color c, double a) { return Color.FromArgb((byte)Math.Round(255 * Math.Max(0, Math.Min(1, a))), c.R, c.G, c.B); }
        public static Color Mix(Color a, Color b, double t) { return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t)); }
        public static Pen Pen(Color c, double w) { Pen p = new Pen(Brush(c), w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
        public static Brush Fill(Color c, double top, double bottom)
        {
            LinearGradientBrush g = new LinearGradientBrush(A(c, top), A(c, bottom), 90); g.Freeze(); return g;
        }
        // 눈금 좋은 최댓값 (1·2·2.5·5·10 배수)
        public static double Nice(double v)
        {
            if (v <= 0 || double.IsNaN(v)) return 1; double e = Math.Pow(10, Math.Floor(Math.Log10(v))), f = v / e;
            return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10) * e;
        }
    }

    // 창 쪽에서 타일이 필요로 하는 것
    interface IHost
    {
        Theme Th { get; }
        Settings St { get; }
        Ring Hist(string key);
        Snapshot Last { get; }
        double Frac { get; }
        int Points { get; }
        double IntervalSec { get; }
    }

    class TileView : FrameworkElement
    {
        public readonly TileDef Def; readonly IHost host;
        readonly VisualCollection kids; readonly DrawingVisual bgV = new DrawingVisual(), plainV = new DrawingVisual(), textV = new DrawingVisual(), hoverV = new DrawingVisual();
        // 움직이는 차트: 칸(clip) 안에 BitmapCache 된 그림을 두고 slide 로 옮긴다 → 프레임마다 GPU 가 그림만 옮김 (모양 다시 계산 없음)
        readonly ContainerVisual chartHost = new ContainerVisual(); readonly List<DrawingVisual> scrollers = new List<DrawingVisual>(); List<Rect> regionRects = new List<Rect>();
        readonly TranslateTransform slide = new TranslateTransform();
        double scale = 1, step = 1; Rect chart; string lastValue; int status, statusRun; double hoverX = -1; List<ProcRow> procsDrawn;
        public TileView(TileDef d, IHost h)
        {
            Def = d; host = h; kids = new VisualCollection(this) { bgV, chartHost, textV, hoverV };
            SnapsToDevicePixels = true; Cursor = Cursors.Arrow;
            bgV.CacheMode = new BitmapCache { EnableClearType = false };              // 카드·제목은 그림으로 굳혀 둔다 (프레임마다 글자 다시 그리기 없음)
            if (Program.Exp == 5) textV.CacheMode = new BitmapCache { EnableClearType = false };
            MouseMove += delegate(object s, MouseEventArgs e) { hoverX = e.GetPosition(this).X; RenderHover(); };
            MouseLeave += delegate { hoverX = -1; RenderHover(); };
        }
        protected override int VisualChildrenCount { get { return kids.Count; } }
        protected override Visual GetVisualChild(int i) { return kids[i]; }
        public double PrefHeight = 92;                                                     // 줄의 다른 타일이 더 크면 그 높이로 늘어난다
        protected override Size MeasureOverride(Size s) { return new Size(double.IsInfinity(s.Width) ? 200 : s.Width, PrefHeight); }
        protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); Layout(); RenderAll(); }

        public static double HeightFor(TileDef d, int density)
        {
            if (density == 0) return 44;
            if (density == 2) return d.Kind == Kind.Cores ? 168 : d.Kind == Kind.ProcCpu || d.Kind == Kind.ProcMem ? 168 : 140;
            return d.Kind == Kind.Cores ? 112 : d.Kind == Kind.ProcCpu || d.Kind == Kind.ProcMem ? 112 : 92;
        }

        int Density { get { return host.St.Density; } }
        Color Hue { get { Color[] h = host.Th.Hues; return h[Math.Min(Def.Hue, h.Length - 1)]; } }
        Color HueB { get { return Drawing2(Hue); } }
        Color Drawing2(Color c) { return host.Th.Light ? Draw.Mix(c, Color.FromRgb(0x20, 0x26, 0x33), 0.45) : Draw.Mix(c, Colors.White, 0.5); }

        // 값 글자가 차지할 최대 폭 (단위별) — 제목은 그 나머지만 쓴다
        double ValueRoom
        {
            get
            {
                double k = Density == 0 ? 0.87 : 1; if (Def.Kind == Kind.Text) return 120;
                if (Def.Kind == Kind.ProcCpu || Def.Kind == Kind.ProcMem) return Density == 0 ? 120 : 0;
                switch (Def.Kind == Kind.Dual && host.St.NetBytes && Def.Unit == Unit.Bits ? Unit.Bps : Def.Unit)
                { case Unit.Pct: return 44 * k; case Unit.Temp: return 46 * k; case Unit.Bits: case Unit.Bps: return 92 * k; case Unit.MHz: return 72 * k; case Unit.Watt: return 56 * k; case Unit.Bytes: return 70 * k; case Unit.Rpm: return 84 * k; default: return 64 * k; }
            }
        }
        // 작게: " · RTX 4060" 꼬리를 뗀 이름
        string ShortTitle { get { int i = Def.Title.IndexOf(" · "); return Density == 0 && i > 0 ? Def.Title.Substring(0, i) : Def.Title; } }
        void Layout()
        {
            double w = ActualWidth, h = ActualHeight; if (w < 10) return;
            bool list = Def.Kind == Kind.ProcCpu || Def.Kind == Kind.ProcMem;
            if (Density == 0) chart = new Rect(10, h - 13, Math.Max(1, w - 20), 8);                         // 작게: 아래쪽 얇은 띠
            else if (list) chart = new Rect(12, 36, Math.Max(1, w - 24), 0);
            else if (Density == 2) chart = new Rect(12, Def.Kind == Kind.Cores ? 84 : 80, Math.Max(1, w - 24), 0);
            else chart = new Rect(12, 48, w - 24, 0);
            if (Density != 0) chart.Height = Math.Max(10, h - chart.Y - 10);
            int pts = Math.Max(3, host.Points);
            if (Def.Kind == Kind.Cores) { int c, r; CoreGrid(out c, out r); step = (chart.Width / c - 2) / (pts - 2); }
            else step = chart.Width / (pts - 2);
        }
        List<Rect> CoreCells()
        {
            if (chart.IsEmpty || double.IsNaN(chart.Width) || chart.Width < 4 || chart.Height < 4) return new List<Rect>();        // 아직 배치 전(Rect.Empty)이면 그리지 않음
            int cols, rows; CoreGrid(out cols, out rows); double gap = 3, cw = (chart.Width - gap * (cols - 1)) / cols, ch = (chart.Height - gap * (rows - 1)) / rows; List<Rect> l = new List<Rect>();
            for (int i = 0; i < Def.CoreKeys.Length; i++) { int cx = i % cols, cy = i / cols; l.Add(new Rect(Math.Round(chart.X + cx * (cw + gap)), Math.Round(chart.Y + cy * (ch + gap)), Math.Max(2, Math.Floor(cw)), Math.Max(2, Math.Floor(ch)))); }
            return l;
        }
        void BuildRegions()
        {
            List<Rect> want = new List<Rect>();
            if ((Def.Kind == Kind.Line || Def.Kind == Kind.Dual) && !IsLevel) want.Add(Density == 0 ? new Rect(chart.X, chart.Y - 1, chart.Width, chart.Height + 1) : new Rect(chart.X, chart.Y - 2, chart.Width, chart.Height + 2));
            bool same = want.Count == regionRects.Count; for (int i = 0; same && i < want.Count; i++) if (want[i] != regionRects[i]) same = false;
            if (same && chartHost.Children.Count > 0) return;
            regionRects = want; chartHost.Children.Clear(); scrollers.Clear();
            foreach (Rect r in want)
            {
                RectangleGeometry clip = new RectangleGeometry(r); clip.Freeze();
                ContainerVisual reg = new ContainerVisual { Clip = clip };
                // 바깥(mover)이 움직이고 안쪽(dv)은 그대로 캐시 → 캐시를 다시 만들지 않음
                ContainerVisual mover = new ContainerVisual { Transform = slide };
                DrawingVisual dv = new DrawingVisual(); if (Program.Exp != 4) dv.CacheMode = new BitmapCache { EnableClearType = false, SnapsToDevicePixels = false, RenderAtScale = 1 };
                mover.Children.Add(dv); reg.Children.Add(mover); chartHost.Children.Add(reg); scrollers.Add(dv);
            }
            chartHost.Children.Add(plainV);
        }
        void CoreGrid(out int cols, out int rows)
        {
            int n = Math.Max(1, Def.CoreKeys.Length); double ar = chart.Width / Math.Max(1, chart.Height);
            cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(n * ar * 0.9))); if (cols > n) cols = n; rows = (int)Math.Ceiling(n / (double)cols);
        }

        public void RenderAll() { if (ActualWidth < 10 || ActualHeight < 10) return; Layout(); BuildRegions(); RenderBg(); RenderChart(); lastValue = null; RenderText(true); RenderHover(); }

        // ───────── 바탕 카드 (테마·크기 바뀔 때만) ─────────
        void RenderBg()
        {
            Theme th = host.Th; double w = ActualWidth, h = ActualHeight; if (w < 2) return;
            using (DrawingContext dc = bgV.RenderOpen())
            {
                Rect r = new Rect(0.5, 0.5, w - 1, h - 1); double rad = Density == 0 ? 8 : 10;
                Color border = status == 2 ? th.Crit : status == 1 ? th.Warn : th.Line;
                if (status == 2) r = new Rect(1, 1, w - 2, h - 2);
                dc.DrawRoundedRectangle(Draw.Brush(th.Card), Draw.Pen(status > 0 ? Draw.A(border, 0.9) : border, status == 2 ? 2 : 1), r, rad, rad);     // 위험은 2px — 색이 안 보여도 굵기로 구분
                if (th.Gloss) dc.DrawRoundedRectangle(Draw.Fill(Colors.White, 0.10, 0.0), null, new Rect(1, 1, w - 2, Math.Min(24, h / 3)), rad - 1, rad - 1);
                if (Density == 0)
                {
                    FormattedText g = Draw.Text(char.ConvertFromUtf32(Def.Glyph), Draw.Icons, 12, Hue, 0); dc.DrawText(g, new Point(11, 17 - g.Height / 2));
                    FormattedText ti = Draw.Text(ShortTitle, Draw.FaceTitle, 12, th.Sub, w - 30 - ValueRoom - 8); dc.DrawText(ti, new Point(30, 17 - ti.Height / 2));
                    if (IsLevel) dc.DrawRoundedRectangle(Draw.Brush(Draw.A(th.Line, 0.8)), null, new Rect(chart.X, chart.Y + 2, chart.Width, 4), 2, 2);
                    else if (Def.Kind != Kind.ProcCpu && Def.Kind != Kind.ProcMem && Def.Kind != Kind.Text)
                        dc.DrawRoundedRectangle(Draw.Brush(Draw.A(th.Line, th.Light ? 0.45 : 0.4)), null, new Rect(chart.X - 1, chart.Y - 1, chart.Width + 2, chart.Height + 2), 3, 3);
                }
                else
                {
                    FormattedText g = Draw.Text(char.ConvertFromUtf32(Def.Glyph), Draw.Icons, 12.5, Hue, 0); dc.DrawText(g, new Point(12, 12));
                    bool list = Def.Kind == Kind.ProcCpu || Def.Kind == Kind.ProcMem;
                    dc.DrawText(Draw.Text(Def.Title, Draw.FaceTitle, 12, th.Sub, w - 31 - (Density == 2 || list ? 12 : ValueRoom + 8)), new Point(31, 10));
                    if (Def.Kind == Kind.Cores) { Pen box = Draw.Pen(Draw.A(th.Line, 0.9), 1); foreach (Rect c in CoreCells()) dc.DrawRoundedRectangle(null, box, new Rect(c.X + 0.5, c.Y + 0.5, c.Width - 1, c.Height - 1), 3, 3); }
                    if (host.St.Grid && Def.Kind != Kind.ProcCpu && Def.Kind != Kind.ProcMem && Def.Kind != Kind.Text && Def.Kind != Kind.Cores)
                    {
                        Pen gp = Draw.Pen(Draw.A(th.Line, th.Light ? 0.8 : 0.55), 1);
                        for (int i = 1; i <= 3; i++) { double y = Math.Round(chart.Top + chart.Height * i / 4) + 0.5; dc.DrawLine(gp, new Point(chart.Left, y), new Point(chart.Right, y)); }
                        dc.DrawLine(Draw.Pen(th.Line, 1), new Point(chart.Left, Math.Round(chart.Bottom) + 0.5), new Point(chart.Right, Math.Round(chart.Bottom) + 0.5));
                    }
                }
            }
        }

        // ───────── 차트 (새 표본마다 한 번) ─────────
        public void OnSample()
        {
            if (Def.Kind == Kind.ProcCpu || Def.Kind == Kind.ProcMem) { Snapshot s = host.Last; List<ProcRow> l = s == null ? null : Def.Kind == Kind.ProcCpu ? s.TopCpu : s.TopMem; if (l != procsDrawn) { procsDrawn = l; RenderChart(); } }
            else RenderChart();
            UpdateStatus();
            if (hoverX >= 0) RenderHover();
        }
        void UpdateStatus()
        {
            int ns = 0;
            if (host.St.Alerts && !double.IsNaN(Def.Warn))
            {
                Ring r = host.Hist(Def.KeyA); double v = 0; int n = 0; for (int i = 0; i < 4 && i < r.Count; i++) { double x = r.Last(i); if (!double.IsNaN(x)) { v += x; n++; } }
                if (n > 0) { v /= n; ns = !double.IsNaN(Def.Crit) && v >= Def.Crit ? 2 : v >= Def.Warn ? 1 : 0; if (status > 0 && ns == 0 && v >= Def.Warn - 3) ns = 1; if (status == 2 && ns == 1 && v >= Def.Crit - 3) ns = 2; }  // 내려갈 때 3 만큼 여유 (깜빡임 방지)
            }
            if (ns != status) { statusRun++; if (statusRun >= 2 || ns > status) { status = ns; statusRun = 0; RenderBg(); lastValue = null; } } else statusRun = 0;
        }

        void RenderChart()
        {
            if (ActualWidth < 10) return; BuildRegions();
            switch (Def.Kind)
            {
                case Kind.Line: if (IsLevel) { using (DrawingContext dc = plainV.RenderOpen()) LevelBar(dc); break; } if (scrollers.Count > 0) using (DrawingContext dc = scrollers[0].RenderOpen()) Series(dc, host.Hist(Def.KeyA), null, chart, step); break;
                case Kind.Dual: if (scrollers.Count > 0) using (DrawingContext dc = scrollers[0].RenderOpen()) Series(dc, host.Hist(Def.KeyA), host.Hist(Def.KeyB), chart, step); break;
                case Kind.Cores: using (DrawingContext dc = plainV.RenderOpen()) { if (Density == 0) CoreBars(dc); else Cores(dc); } break;
                case Kind.ProcCpu: case Kind.ProcMem: using (DrawingContext dc = plainV.RenderOpen()) { if (Density > 0) ProcList(dc); } break;
            }
        }

        double axisLo;
        double AxisMax(Ring a, Ring b)
        {
            if (Def.Max > 0) return Def.Max;
            if (Def.Unit == Unit.Temp)
            {   // 온도: 실제 범위에 맞춘 축 (0~100 고정이면 평평한 판으로만 보임). 10도 단위, 최소 폭 30도
                double lo = double.MaxValue, hi = double.MinValue; int pts2 = host.Points;
                for (int i = 0; i < pts2 && i < a.Count; i++) { double v = a.Last(i); if (double.IsNaN(v)) continue; lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                if (lo > hi) { axisLo = 0; return 100; }
                axisLo = Math.Max(0, Math.Floor((lo - 8) / 10) * 10); return Math.Max(axisLo + 30, Math.Ceiling((hi + 5) / 10) * 10);
            }
            axisLo = 0;
            double m = Def.Floor; int pts = host.Points;
            for (int i = 0; i < pts && i < a.Count; i++) { double v = a.Last(i); if (v > m) m = v; if (b != null) { v = b.Last(i); if (v > m) m = v; } }
            double target = Def.Unit == Unit.Bits ? Draw.Nice(m * 8 * 1.08) / 8 : Draw.Nice(m * 1.08);
            scale = target > scale ? target : scale + (target - scale) * 0.25;                  // 올라갈 땐 바로, 내려갈 땐 천천히
            return scale;
        }

        static Dictionary<string, Pen> dashPens = new Dictionary<string, Pen>();
        static Pen DashPen(Color c, double w) { string key = c.ToString() + w; Pen hit; if (dashPens.TryGetValue(key, out hit)) return hit; if (dashPens.Count > 64) dashPens.Clear(); Pen p = new Pen(Draw.Brush(c), w) { LineJoin = PenLineJoin.Round, DashStyle = new DashStyle(new double[] { 2.2, 1.6 }, 0), DashCap = PenLineCap.Flat }; p.Freeze(); dashPens[key] = p; return p; }
        void Series(DrawingContext dc, Ring a, Ring b, Rect r, double st)
        {
            double max = AxisMax(a, b); Color hue = Hue; bool area = host.St.ChartStyle == 0 || Density == 0; double lw = Density == 0 ? 1.2 : 1.75;
            if (b != null) Path(dc, b, r, st, max, null, DashPen(Draw.A(HueB, Density == 0 ? 0.55 : 0.8), lw * 0.9), axisLo);
            Path(dc, a, r, st, max, area ? Draw.Fill(hue, Density == 0 ? 0.55 : host.Th.Light ? 0.22 : 0.32, Density == 0 ? 0.25 : 0.0) : null, Draw.Pen(hue, lw), axisLo);
        }

        // 가장 새 점 = 오른쪽 끝 + step. 값이 없으면(NaN) 선을 끊는다
        void Path(DrawingContext dc, Ring h, Rect r, double st, double max, Brush fill, Pen pen, double min)
        {
            int n = h.Count; if (n < 2) return; int pts = Math.Min(n, host.Points + 1);
            int every = Math.Max(1, (int)Math.Floor(0.75 / Math.Max(1e-6, st * Draw.Scale)));            // 화면 1px 보다 촘촘하면 점을 솎는다 (위치 기준 고정 → 흔들림 없음)
            StreamGeometry line = new StreamGeometry(), areaG = fill != null ? new StreamGeometry() : null;
            double bottom = r.Bottom - 0.5, hgt = r.Height - (Density == 0 ? 1 : 1.5);
            using (StreamGeometryContext lc = line.Open())
            {
                StreamGeometryContext ac = areaG != null ? areaG.Open() : null;
                bool open = false; double firstX = 0, lastX = 0;
                for (int k = pts - 1; k >= 0; k--)
                {
                    if (every > 1 && k > 1 && (h.Total - 1 - k) % every != 0) continue;
                    double v = h.Last(k); double x = r.Right + st - k * st;
                    if (double.IsNaN(v)) { if (open && ac != null) { ac.LineTo(new Point(lastX, bottom), false, false); ac.LineTo(new Point(firstX, bottom), false, false); } open = false; continue; }
                    double y = bottom - Math.Max(0, Math.Min(1, (v - min) / Math.Max(1e-9, max - min))) * hgt; Point p = new Point(x, y);
                    if (!open) { lc.BeginFigure(p, false, false); if (ac != null) { ac.BeginFigure(new Point(x, bottom), true, true); ac.LineTo(p, false, false); } firstX = x; open = true; }
                    else { lc.LineTo(p, true, true); if (ac != null) ac.LineTo(p, false, false); }
                    lastX = x;
                }
                if (open && ac != null) { ac.LineTo(new Point(lastX, bottom), false, false); }
                if (ac != null) ac.Close();
            }
            line.Freeze(); if (areaG != null) { areaG.Freeze(); dc.DrawGeometry(fill, null, areaG); }
            dc.DrawGeometry(null, pen, line);
        }

        // 코어 칸은 한 칸 폭이 좁아 한 표본 이동이 0.1px 정도 → 미끄러뜨려도 안 보이니 표본마다 한 번만 그린다
        void Cores(DrawingContext dc)
        {
            Theme th = host.Th; Color hue = Hue; Brush fill = Draw.Fill(hue, th.Light ? 0.25 : 0.38, 0.04); Pen pen = Draw.Pen(hue, Density == 0 ? 1 : 1.25);
            List<Rect> cells = CoreCells();
            for (int i = 0; i < Def.CoreKeys.Length && i < cells.Count; i++)
            {
                Rect c = cells[i]; Rect inner = new Rect(c.X + 1, c.Y + 1, Math.Max(1, c.Width - 2), Math.Max(1, c.Height - 2)); double cst = inner.Width / Math.Max(1, host.Points - 2);
                dc.PushClip(new RectangleGeometry(inner)); Path(dc, host.Hist(Def.CoreKeys[i]), new Rect(inner.X - cst, inner.Y, inner.Width, inner.Height), cst, 100, fill, pen, 0); dc.Pop();
            }
        }

        // 작게 모드의 '수준'(메모리·온도·배터리·용량): 띠 차트 대신 채워지는 막대 — 프레임마다 ScaleX 만 바꿔 부드럽게
        bool IsLevel { get { return Density == 0 && Def.Kind == Kind.Line && (Def.Unit == Unit.Temp || (Def.Unit == Unit.Pct && (Def.Id == "mem" || Def.Id == "mem.commit" || Def.Id == "bat" || Def.Id.StartsWith("vol") || Def.Id.EndsWith(".mem")))); } }
        readonly ScaleTransform level = new ScaleTransform(0, 1);
        void LevelBar(DrawingContext dc)
        {
            Rect r = new Rect(chart.X, chart.Y + 2, chart.Width, 4); level.CenterX = r.X;
            dc.PushTransform(level); dc.DrawRoundedRectangle(Draw.Brush(Hue), null, r, 2, 2); dc.Pop();
        }
        // 작게: 코어마다 막대 하나
        void CoreBars(DrawingContext dc)
        {
            int n = Def.CoreKeys.Length; double gap = 1.5, bw = Math.Max(0.5, (chart.Width - gap * (n - 1)) / n); Brush b = Draw.Brush(Hue);
            for (int i = 0; i < n; i++) { double v = host.Hist(Def.CoreKeys[i]).Last(0); if (double.IsNaN(v)) continue; double hh = Math.Max(1, chart.Height * v / 100); dc.DrawRectangle(b, null, new Rect(chart.X + i * (bw + gap), chart.Bottom - hh, bw, hh)); }
        }
        void ProcList(DrawingContext dc)
        {
            Theme th = host.Th; List<ProcRow> l = procsDrawn; if (l == null || l.Count == 0) { dc.DrawText(Draw.Text("모으는 중…", Draw.Face, 11.5, th.Dim, 0), new Point(chart.X, chart.Y)); return; }
            int rows = Math.Max(1, (int)Math.Floor((chart.Height + 4) / 22.0)); double rh = 22; Color hue = Hue;
            double top = Def.Kind == Kind.ProcCpu ? Math.Max(1, l[0].CpuPct) : Math.Max(1, l[0].WorkingSet);
            for (int i = 0; i < rows && i < l.Count; i++)
            {
                ProcRow p = l[i]; double y = chart.Y + i * rh; double frac = Def.Kind == Kind.ProcCpu ? p.CpuPct / Math.Max(top, 10) : p.WorkingSet / top;
                // 이름·값 한 줄 + 그 아래 얇은 막대 (막대가 글자를 가로지르지 않게)
                string val = Def.Kind == Kind.ProcCpu ? Fmt.Value(p.CpuPct, Unit.Pct) : Fmt.Bytes(p.WorkingSet);
                FormattedText vt = Draw.Text(val, Draw.FaceBold, 11.5, th.Text, 0); dc.DrawText(vt, new Point(chart.Right - vt.Width, y));
                dc.DrawText(Draw.Text(p.Name + (p.Threads > 1 ? "  ×" + p.Threads : ""), Draw.Face, 11.5, th.Text, chart.Width - vt.Width - 12), new Point(chart.X, y));
                dc.DrawRoundedRectangle(Draw.Brush(Draw.A(th.Line, 0.6)), null, new Rect(chart.X, y + 16, chart.Width, 2.5), 1.25, 1.25);
                dc.DrawRoundedRectangle(Draw.Brush(hue), null, new Rect(chart.X, y + 16, Math.Max(2.5, chart.Width * Math.Min(1, frac)), 2.5), 1.25, 1.25);
            }
        }

        // ───────── 프레임마다: 미끄러뜨리기 + 숫자 ─────────
        public void Frame(double frac, bool textTick)
        {
            if (IsLevel) { double v = Shown(Def.KeyA); level.ScaleX = double.IsNaN(v) ? 0 : Math.Max(0.01, Math.Min(1, v / (Def.Max > 0 ? Def.Max : 100))); }
            else if (Def.Kind == Kind.Line || Def.Kind == Kind.Dual) slide.X = -frac * step;
            if (textTick) RenderText(false);
        }
        // 프레임마다 움직이는 속도 (화면 px/초) — 창이 필요한 fps 를 정할 때 씀
        public double Speed { get { return Def.Kind == Kind.Line || Def.Kind == Kind.Dual ? step * Draw.Scale / host.IntervalSec : 0; } }

        double Shown(string key)
        {
            Ring r = host.Hist(key); double a = r.Last(1), b = r.Last(0);
            if (double.IsNaN(a)) return b; if (double.IsNaN(b)) return double.NaN; return a + (b - a) * host.Frac;
        }

        void RenderText(bool force)
        {
            if (ActualWidth < 10) return; Theme th = host.Th; Snapshot s = host.Last; string value, detail = s == null ? null : s.Str(Def.DetailKey); double w = ActualWidth;
            switch (Def.Kind)
            {
                case Kind.Dual: value = Fmt.Value(Shown(Def.KeyA), UnitFor()); detail = Def.LabelA + " " + value + "  ·  " + Def.LabelB + " " + Fmt.Value(Shown(Def.KeyB), UnitFor()); value = Density == 0 ? "↓" + Fmt.Short(Shown(Def.KeyA), UnitFor()) + "  ↑" + Fmt.Short(Shown(Def.KeyB), UnitFor()) : value; break;
                case Kind.Cores:
                    {
                        double mx = 0; int at = 0; for (int i = 0; i < Def.CoreKeys.Length; i++) { double v = Shown(Def.CoreKeys[i]); if (v > mx) { mx = v; at = i; } }
                        value = Fmt.Value(Shown("cpu"), Unit.Pct); detail = "가장 바쁜 코어 " + at + " · " + Fmt.Value(mx, Unit.Pct); break;
                    }
                case Kind.ProcCpu: case Kind.ProcMem:
                    {
                        List<ProcRow> l = s == null ? null : Def.Kind == Kind.ProcCpu ? s.TopCpu : s.TopMem;
                        value = l == null || l.Count == 0 ? "" : Density == 0 ? l[0].Name + " " + (Def.Kind == Kind.ProcCpu ? Fmt.Value(l[0].CpuPct, Unit.Pct) : Fmt.Bytes(l[0].WorkingSet)) : ""; detail = null; break;
                    }
                case Kind.Text: value = s == null ? "—" : s.Str(Def.Id + ".v") ?? "—"; break;
                default: value = Fmt.Value(Shown(Def.KeyA), Def.Unit); if (double.IsNaN(Shown(Def.KeyA)) && Def.NeedsHelper) detail = "LibreHardwareMonitor 를 켜면 보여요"; break;
            }
            if (Def.Unit == Unit.Temp && double.IsNaN(Shown(Def.KeyA)) && detail == null) detail = "읽을 수 없음";
            string key = value + "|" + detail + "|" + status; if (!force && key == lastValue) return; lastValue = key;
            using (DrawingContext dc = textV.RenderOpen())
            {
                Color vc = th.Text; FormattedText warn = status > 0 ? Draw.Text(char.ConvertFromUtf32(status == 2 ? 0xEA39 : 0xE7BA), Draw.Icons, Density == 0 ? 11 : 12, status == 2 ? th.Crit : th.Warn, 0) : null;
                if (Density == 0)
                {
                    bool list = Def.Kind == Kind.ProcCpu || Def.Kind == Kind.ProcMem;
                    FormattedText v = Draw.Text(value, list ? Draw.Face : Draw.FaceBold, list ? 12 : 13, vc, list ? w * 0.6 : 90); double x = w - 11 - v.Width, cy = list ? ActualHeight / 2 : 17; dc.DrawText(v, new Point(x, cy - v.Height / 2));
                    if (warn != null) dc.DrawText(warn, new Point(x - warn.Width - 5, cy - warn.Height / 2));
                }
                else if (Density == 2)
                {
                    FormattedText v = Draw.Text(value, Draw.FaceBold, 24, vc, w - 24); dc.DrawText(v, new Point(12, 28));
                    if (warn != null) dc.DrawText(warn, new Point(14 + v.Width + 6, 38));
                    if (detail != null) DetailText(dc, detail, new Point(12, 58), w - 24);
                }
                else
                {
                    FormattedText v = Draw.Text(value, Draw.FaceBold, 15, vc, w * 0.6); double x = w - 12 - v.Width; dc.DrawText(v, new Point(x, 7));
                    if (warn != null) dc.DrawText(warn, new Point(x - warn.Width - 5, 11));
                    if (detail != null) DetailText(dc, detail, new Point(12, 28), w - 24);
                }
            }
        }
        Unit UnitFor() { return Def.Unit == Unit.Bits && host.St.NetBytes ? Unit.Bps : Def.Unit; }
        Color DetailColor { get { return Draw.Mix(host.Th.Sub, host.Th.Dim, 0.4); } }
        void DetailText(DrawingContext dc, string detail, Point at, double maxW)
        {
            Theme th = host.Th;
            if (Def.Kind == Kind.Dual)
            {   // 범례: 색 점 + 이름 (색만으로 구분하지 않기)
                dc.DrawEllipse(Draw.Brush(Hue), null, new Point(at.X + 4, at.Y + 8), 3.5, 3.5);
                string[] p = detail.Split(new[] { "  ·  " }, StringSplitOptions.None);
                FormattedText a = Draw.Text(p[0], Draw.Face, 11.5, DetailColor, maxW * 0.55 - 14); dc.DrawText(a, new Point(at.X + 12, at.Y));
                double bx = at.X + 12 + a.Width + 14;
                if (p.Length > 1) { dc.DrawLine(DashPen(HueB, 2), new Point(bx, at.Y + 8), new Point(bx + 9, at.Y + 8)); dc.DrawText(Draw.Text(p[1], Draw.Face, 11.5, DetailColor, at.X + maxW - bx - 13), new Point(bx + 13, at.Y)); }
                return;
            }
            dc.DrawText(Draw.Text(detail, Draw.Face, 11.5, DetailColor, maxW), at);
        }

        // ───────── 마우스를 올리면: 세로선 + "n초 전 · 값" ─────────
        void RenderHover()
        {
            using (DrawingContext dc = hoverV.RenderOpen())
            {
                if (hoverX < 0 || Density == 0 || (Def.Kind != Kind.Line && Def.Kind != Kind.Dual) || hoverX < chart.Left || hoverX > chart.Right) return;
                Theme th = host.Th; double k = (chart.Right + step - host.Frac * step - hoverX) / step; int back = (int)Math.Round(k);
                Ring a = host.Hist(Def.KeyA); double v = a.Last(back); if (double.IsNaN(v) && back >= a.Count) return;
                double x = chart.Right + step - host.Frac * step - back * step;
                dc.DrawLine(Draw.Pen(Draw.A(th.Text, 0.45), 1), new Point(Math.Round(x) + 0.5, chart.Top), new Point(Math.Round(x) + 0.5, chart.Bottom));
                double ago = back * host.IntervalSec; string t = (ago < 1 ? "지금" : ago.ToString("0") + "초 전") + "  " + Fmt.Value(v, UnitFor());
                if (Def.Kind == Kind.Dual) t = (ago < 1 ? "지금" : ago.ToString("0") + "초 전") + "  " + Def.LabelA + " " + Fmt.Value(v, UnitFor()) + " · " + Def.LabelB + " " + Fmt.Value(host.Hist(Def.KeyB).Last(back), UnitFor());
                FormattedText ft = Draw.Text(t, Draw.Face, 11, th.Text, 0); double bw = ft.Width + 12, bx = Math.Max(chart.Left, Math.Min(chart.Right - bw, x - bw / 2));
                dc.DrawRoundedRectangle(Draw.Brush(Draw.A(th.Bg, 0.92)), Draw.Pen(th.Line, 1), new Rect(bx, chart.Top - 2, bw, ft.Height + 4), 5, 5);
                dc.DrawText(ft, new Point(bx + 6, chart.Top));
            }
        }
    }

    // 타일 배치: 열 수만큼 같은 폭으로 줄 세우기. 한 줄 높이 = 그 줄에서 가장 높은 타일
    class TileGrid : System.Windows.Controls.Panel
    {
        public int Cols = 2; public double Gap = 6;
        protected override Size MeasureOverride(Size avail)
        {
            int n = InternalChildren.Count; if (n == 0) return new Size(0, 0); int c = Math.Max(1, Math.Min(Cols, n));
            double w = double.IsInfinity(avail.Width) ? 220 * c : avail.Width, tw = (w - Gap * (c - 1)) / c, h = 0, row = 0;
            for (int i = 0; i < n; i++) { UIElement e = InternalChildren[i]; e.Measure(new Size(tw, double.PositiveInfinity)); row = Math.Max(row, e.DesiredSize.Height); if (i % c == c - 1 || i == n - 1) { h += row + (i == n - 1 ? 0 : Gap); row = 0; } }
            return new Size(w, h);
        }
        protected override Size ArrangeOverride(Size fin)
        {
            int n = InternalChildren.Count; if (n == 0) return fin; int c = Math.Max(1, Math.Min(Cols, n)); double tw = Math.Max(1, Math.Floor((fin.Width - Gap * (c - 1)) / c)), y = 0;
            for (int i = 0; i < n; i += c)
            {
                double row = 0; for (int j = i; j < i + c && j < n; j++) row = Math.Max(row, InternalChildren[j].DesiredSize.Height);
                int inRow = Math.Min(c, n - i); double rw = inRow == c ? tw : Math.Max(1, Math.Floor((fin.Width - Gap * (inRow - 1)) / inRow));   // 마지막 줄이 덜 차면 남은 폭을 나눠 가진다
                for (int j = i; j < i + inRow; j++) { double x = (j - i) * (rw + Gap); double ww = j - i == inRow - 1 ? fin.Width - x : rw; InternalChildren[j].Arrange(new Rect(x, y, ww, row)); }
                y += row + Gap;
            }
            return fin;
        }
    }

    // 로고: 솔잎 초록 스퀴클 + 흰 맥박 선 (PineDock 로고와 같은 색)
    static class Brand
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        static BitmapSource logo;
        public static BitmapSource Logo(int px)
        {
            if (logo != null) return logo; DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0x5B, 0xE0, 0xAE), Color.FromRgb(0x14, 0x6B, 0x55), 70), null, new Rect(10, 10, 236, 236), 64, 64);
                StreamGeometry g = new StreamGeometry();
                using (StreamGeometryContext c = g.Open())
                {
                    c.BeginFigure(new Point(40, 140), false, false);
                    Point[] p = { new Point(84, 140), new Point(102, 104), new Point(124, 184), new Point(148, 66), new Point(170, 150), new Point(184, 128), new Point(216, 128) };
                    foreach (Point q in p) c.LineTo(q, true, true);
                }
                Pen pen = new Pen(Brushes.White, 20) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawGeometry(null, pen, g);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), null, new Rect(64, 204, 128, 12), 6, 6);
            }
            RenderTargetBitmap r = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32); r.Render(dv); r.Freeze(); logo = r; return r;
        }
        public static System.Drawing.Icon TrayIcon()
        {
            try
            {
                BitmapSource src = new TransformedBitmap(Logo(256), new ScaleTransform(32.0 / 256, 32.0 / 256));
                PngBitmapEncoder e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(src)); MemoryStream ms = new MemoryStream(); e.Save(ms); ms.Position = 0;
                using (System.Drawing.Bitmap bm = new System.Drawing.Bitmap(ms)) { IntPtr hi = bm.GetHicon(); try { return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(hi).Clone(); } finally { DestroyIcon(hi); } }   // 핸들을 복사해 두고 원본은 바로 해제 (누수 방지)
            }
            catch { return System.Drawing.SystemIcons.Application; }
        }
    }
}
