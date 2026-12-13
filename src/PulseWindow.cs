using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

// 작은 모니터 창: 제목 막대 + 타일 격자. 테두리·둥근 모서리는 DWM 이 그린다 (투명 창 안 씀 → GPU 합성 그대로)
namespace PinePulse
{
    class PulseWindow : Window, IHost
    {
        public Settings St_; public Theme Th_; public Sampler Sm; readonly bool tool;
        Dictionary<string, Ring> hist = new Dictionary<string, Ring>(); Snapshot last; double lastArrive = -1, frac = 1;
        Stopwatch clock = Stopwatch.StartNew(); readonly Ring empty = new Ring(4);
        Border root; Grid header; TileGrid grid; List<TileView> views = new List<TileView>(); Dictionary<string, TileDef> defs = new Dictionary<string, TileDef>();
        System.Windows.Forms.NotifyIcon tray; bool loopOn; double lastFrameT, lastTextT; DateTime dockStamp; DispatcherTimer slowTimer, saveTimer;
        public int FrameCount; public bool ShotMode { get { return tool; } }

        public Theme Th { get { return Th_; } }
        public Settings St { get { return St_; } }
        public Snapshot Last { get { return last; } }
        public double Frac { get { return frac; } }
        public int Points { get { return Program.PointsOverride > 0 ? Program.PointsOverride : Math.Max(8, St_.Span * 1000 / EffInterval + 2); } }
        // 배터리로 쓸 때 아끼기: 재는 간격 최소 0.5초, 화면 갱신 최대 15fps
        public bool Saving { get { return St_.BatterySaver && !tool && SystemParameters.PowerLineStatus == PowerLineStatus.Offline; } }
        public int EffInterval { get { return Saving ? Math.Max(500, St_.Interval) : St_.Interval; } }
        public double IntervalSec { get { return EffInterval / 1000.0; } }
        public Ring Hist(string key) { Ring r; return key != null && hist.TryGetValue(key, out r) ? r : empty; }

        public PulseWindow(Settings st, Sampler sm, bool tool)
        {
            St_ = st; Sm = sm; this.tool = tool;
            foreach (TileDef d in sm.Catalog) defs[d.Id] = d;
            if (!st.TilesSet) { st.Tiles.Clear(); foreach (TileDef d in sm.Catalog) if (d.DefaultOn) st.Tiles.Add(d.Id); }
            Title = "PinePulse"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize; ShowInTaskbar = false; Topmost = st.Topmost;
            FontFamily = Ui.Font; UseLayoutRounding = true; SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            if (Program.Exp != 7) WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6, 0, 6, 0), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            root = new Border(); Content = root;
            DockPanel dp = new DockPanel(); root.Child = dp;
            header = MakeHeader(); DockPanel.SetDock(header, Dock.Top); dp.Children.Add(header);
            grid = new TileGrid { Margin = new Thickness(8) }; dp.Children.Add(grid);
            ApplyTheme(); BuildTiles(); PlaceInitial();
            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left && !tool) { try { DragMove(); } catch { } SnapToEdges(); SaveSoon(); } };
            MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowMenu(TileAt(e.OriginalSource as DependencyObject), false); };
            SizeChanged += delegate(object s, SizeChangedEventArgs e) { if (e.WidthChanged) Relayout(false); };
            IsVisibleChanged += delegate { UpdateLoop(); ResumeDraw(); }; StateChanged += delegate { UpdateLoop(); ResumeDraw(); };
            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle; Win.SetWindowLong(h, Win.GWL_EXSTYLE, Win.GetWindowLong(h, Win.GWL_EXSTYLE) | Win.WS_EX_TOOLWINDOW);
                Win.Round(h, Th_.Line); ApplyLayer(); RegisterKeys(); HwndSource.FromHwnd(h).AddHook(WndProc); RestorePlace();
            };
            Draw.Dip = VisualTreeHelper.GetDpi(this).PixelsPerDip; Draw.Scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            DpiChanged += delegate(object s, DpiChangedEventArgs e) { Draw.Dip = e.NewDpi.PixelsPerDip; Draw.Scale = e.NewDpi.DpiScaleX; foreach (TileView v in views) v.RenderAll(); };
            sm.Sampled += delegate(Snapshot snap) { Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action<Snapshot>(OnSample), snap); };
            if (!tool) { MakeTray(); dockStamp = Theme.DockStamp(); }
            slowTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) }; slowTimer.Tick += delegate { SlowTick(); }; slowTimer.Start();
            // 모니터를 뽑거나 배율을 바꾸면 창을 화면 안으로
            EventHandler disp = delegate { Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(KeepInside)); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += disp;
            Closed += delegate { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= disp; };
            Closed += delegate { if (tray != null) { tray.Visible = false; tray.Dispose(); } };
        }

        // ───────── 제목 막대 ─────────
        Border pinBtn, docBtn; public List<Issue> Issues = new List<Issue>();
        readonly Dictionary<string, DateTime> toasted = new Dictionary<string, DateTime>();
        Grid MakeHeader()
        {
            Grid g = new Grid { Height = 30, Background = Brushes.Transparent }; g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel l = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            l.Children.Add(new Image { Source = Brand.Logo(64), Width = 14, Height = 14, Margin = new Thickness(0, 0, 8, 0) });
            l.Children.Add(new TextBlock { Text = "PinePulse", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Tag = "title" });
            g.Children.Add(l);
            StackPanel r = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 4, 0) };
            docBtn = HBtn(0xE9D9, "문제 진단", delegate { DoctorWin.Open(this); }); r.Children.Add(docBtn);
            r.Children.Add(HBtn(0xE713, "설정", delegate { SettingsWin.Open(this, 0); }));
            pinBtn = HBtn(0xE718, "항상 위", delegate { St_.Topmost = !St_.Topmost; Topmost = St_.Topmost; PaintHeader(); St_.Save(); }); r.Children.Add(pinBtn);
            r.Children.Add(HBtn(0xE921, "숨기기 (Ctrl+Alt+P)", delegate { Hide(); }));
            Grid.SetColumn(r, 1); g.Children.Add(r);
            return g;
        }
        Border HBtn(int glyph, string tip, Action a)
        {
            TextBlock t = new TextBlock { Text = char.ConvertFromUtf32(glyph), FontFamily = Ui.IconFont, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Border b = new Border { Width = 28, Height = 24, CornerRadius = new CornerRadius(6), Child = t, Background = Brushes.Transparent, ToolTip = tip, Cursor = Cursors.Hand, Margin = new Thickness(1, 0, 1, 0) };
            b.MouseEnter += delegate { b.Background = Draw.Brush(Draw.A(Th_.Text, 0.09)); }; b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; a(); };
            return b;
        }
        void PaintHeader()
        {
            header.Background = Draw.Brush(Th_.Head); header.Visibility = St_.Header ? Visibility.Visible : Visibility.Collapsed;
            foreach (object o in AllLogical(header)) { TextBlock t = o as TextBlock; if (t != null) t.Foreground = Draw.Brush(t.Tag as string == "title" ? Th_.Sub : Th_.Sub); }
            if (docBtn != null) { TextBlock dt = (TextBlock)docBtn.Child; int lv = 0; foreach (Issue i in Issues) lv = Math.Max(lv, i.Level); dt.Foreground = Draw.Brush(lv == 2 ? Th_.Crit : lv == 1 ? Th_.Warn : Th_.Dim); docBtn.ToolTip = lv == 0 ? "문제 진단 — 문제 없음" : "문제 진단 — " + Issues.Count + "건 확인 필요"; docBtn.Visibility = St_.Doctor ? Visibility.Visible : Visibility.Collapsed; }
            if (pinBtn != null) { TextBlock pt = (TextBlock)pinBtn.Child; pt.Text = char.ConvertFromUtf32(St_.Topmost ? 0xE841 : 0xE718); pt.Foreground = Draw.Brush(St_.Topmost ? Th_.Hues[0] : Th_.Dim); }
        }
        static IEnumerable<object> AllLogical(DependencyObject d) { foreach (object o in LogicalTreeHelper.GetChildren(d)) { yield return o; DependencyObject c = o as DependencyObject; if (c != null) foreach (object x in AllLogical(c)) yield return x; } }

        // ───────── 테마·타일 ─────────
        public void ApplyTheme()
        {
            Th_ = Theme.Get(Theme.Resolve(St_.Theme)); Fmt.Fahrenheit = St_.Fahrenheit;
            root.Background = Draw.Brush(Th_.Bg); Background = Draw.Brush(Th_.Bg); PaintHeader();
            IntPtr h = new WindowInteropHelper(this).Handle; if (h != IntPtr.Zero) { Win.Round(h, Th_.Line); ApplyLayer(); }
            foreach (TileView v in views) v.RenderAll();
        }
        public void ApplyLayer() { IntPtr h = new WindowInteropHelper(this).Handle; if (h != IntPtr.Zero && !tool) Win.Layer(h, St_.Opacity / 100.0 * Th_.Opacity, St_.ClickThrough); }

        public void BuildTiles()
        {
            grid.Children.Clear(); views.Clear(); HashSet<string> want = new HashSet<string>();
            foreach (string id in St_.Tiles) { TileDef d; if (!defs.TryGetValue(id, out d)) continue; want.Add(id); TileView v = new TileView(d, this) { PrefHeight = TileView.HeightFor(d, St_.Density) }; views.Add(v); grid.Children.Add(v); }
            HashSet<string> low = new HashSet<string>();
            if (St_.Doctor && !tool) { foreach (string k in Doctor.NeededKeys(Sm, false)) want.Add(k); foreach (string k in Doctor.NeededKeys(Sm, true)) if (!want.Contains(k)) low.Add(k); }   // 진단에 필요한 값은 타일을 꺼 두어도 잰다 (비싼 것은 4초 주기)
            Sm.WantLow = low; Sm.Want = want; Relayout(true);
        }
        public void ResizeHistory()
        {
            int cap = Points + 4; List<string> keys = new List<string>(hist.Keys);
            foreach (string k in keys) { Ring o = hist[k]; if (o.Cap == cap) continue; Ring n = new Ring(cap); n.CopyFrom(o); hist[k] = n; }
        }

        double MinTile { get { return St_.Density == 0 ? 168 : St_.Density == 2 ? 260 : 206; } }
        double Chrome { get { return 16; } }
        public int ColsNow { get { return grid.Cols; } }
        // 열 수 정하기: 자동이면 창 폭에서, 고정이면 설정값, 한 줄이면 타일 수
        public void Relayout(bool resetWidth)
        {
            int n = Math.Max(1, views.Count); double gap = grid.Gap;
            if (resetWidth)
            {
                int c = St_.Cols == 9 ? n : St_.Cols > 0 ? Math.Min(St_.Cols, n) : 0;
                if (c > 0) Width = c * MinTile + (c - 1) * gap + Chrome + 12;
                else if (St_.W > 0 && !double.IsNaN(St_.W)) Width = St_.W;
                else Width = Math.Min(2, n) * MinTile + gap + Chrome + 12;
            }
            double inner = Math.Max(80, Width - Chrome);
            int cols = St_.Cols == 9 ? n : St_.Cols > 0 ? Math.Min(St_.Cols, n) : Math.Max(1, Math.Min(n, (int)Math.Floor((inner + gap) / (MinTile + gap))));
            grid.Cols = cols; grid.InvalidateMeasure(); grid.Measure(new Size(Width, double.PositiveInfinity));   // DesiredSize 에 여백(Margin 8×2)이 이미 들어 있음
            double h = grid.DesiredSize.Height + (St_.Header ? 30 : 0); if (views.Count == 0) h = (St_.Header ? 30 : 0) + 60;
            MinWidth = Math.Min(MinTile * 0.8, 160) + Chrome; MinHeight = h; MaxHeight = h; Height = h;
            if (views.Count == 0) ShowEmptyHint(); else HideEmptyHint();
        }
        TextBlock emptyHint;
        void ShowEmptyHint() { if (emptyHint == null) { emptyHint = Ui.T("보여 줄 항목이 없어요. 우클릭 → 항목 고르기", 12, Th_.Sub); emptyHint.Margin = new Thickness(14); emptyHint.TextAlignment = TextAlignment.Center; ((DockPanel)root.Child).Children.Add(emptyHint); } }
        void HideEmptyHint() { if (emptyHint != null) { ((DockPanel)root.Child).Children.Remove(emptyHint); emptyHint = null; } }

        // ───────── 표본 도착 (UI 스레드) ─────────
        public void Feed(string key, double v, int n) { Ring r; if (!hist.TryGetValue(key, out r)) { r = new Ring(Math.Max(n + 4, Points + 4)); hist[key] = r; } for (int i = 0; i < n; i++) r.Add(v); }   // 시험용
        bool drawStale;
        void ResumeDraw() { if (drawStale && IsVisible && WindowState != WindowState.Minimized) { drawStale = false; foreach (TileView v in views) { v.RenderAll(); v.Frame(frac, true); } } }
        public void OnSample(Snapshot s)
        {
            int cap = Points + 4;
            foreach (KeyValuePair<string, double> kv in s.V) { Ring r; if (!hist.TryGetValue(kv.Key, out r)) { r = new Ring(cap); hist[kv.Key] = r; } r.Add(kv.Value); }
            last = s; lastArrive = clock.Elapsed.TotalSeconds; frac = St_.Smooth == 0 ? 1 : 0;
            if (!IsVisible || WindowState == WindowState.Minimized) { drawStale = true; UpdateLoop(); return; }          // 숨겨져 있으면 값만 쌓고 그리지 않는다 (CPU·배터리 절약)
            foreach (TileView v in views) { v.OnSample(); v.Frame(frac, true); }
            UpdateLoop();
        }

        // ───────── 프레임 루프: 보일 때만 돈다 ─────────
        void UpdateLoop()
        {
            bool want = IsVisible && WindowState != WindowState.Minimized && St_.Smooth > 0 && lastArrive >= 0;
            if (want == loopOn) return; loopOn = want;
            if (want) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
        }
        // 모니터 주사율을 재서 그 약수로만 갱신한다 (165Hz 에서 60fps 를 맞추려 하면 2·3 프레임이 섞여 떨림 → 55fps 로 고르게)
        double lastRt = -1, vsyncDt = 1 / 60.0; int vsyncN, tickN; public double RefreshHz { get { return 1 / vsyncDt; } } public int FrameEvery = 1;
        void OnFrame(object s, EventArgs e)
        {
            RenderingEventArgs re = e as RenderingEventArgs; double rt = re != null ? re.RenderingTime.TotalSeconds : clock.Elapsed.TotalSeconds;
            if (rt == lastRt) return;                                                   // 같은 프레임에 두 번 오는 경우
            if (lastRt > 0) { double d = rt - lastRt; if (d > 0.002 && d < 0.05) { vsyncDt = vsyncDt * 0.97 + d * 0.03; vsyncN++; } }
            lastRt = rt;
            double target = Saving ? AutoFps : St_.Smooth == 2 ? 60 : St_.Smooth == 3 ? 1000 : AutoFps;
            FrameEvery = Math.Max(1, (int)Math.Round(RefreshHz / target));
            if (++tickN % FrameEvery != 0) return;
            double t = clock.Elapsed.TotalSeconds; lastFrameT = t; FrameCount++;
            double f = (t - lastArrive) / IntervalSec; frac = f < 0 ? 0 : f > 1 ? 1 : f;
            bool textTick = t - lastTextT >= 1.0 / 31; if (textTick) lastTextT = t;
            if (Program.Exp == 1) return; if (Program.Exp == 2) textTick = false;
            for (int i = 0; i < views.Count; i++) views[i].Frame(frac, textTick);
        }

        // 자동: 가장 빨리 움직이는 차트가 프레임마다 0.25px 이하로 움직일 만큼만 (18~24fps). 1분 차트면 보통 15~20fps
        public double AutoFps { get { double sp = 0; foreach (TileView v in views) sp = Math.Max(sp, v.Speed); return Saving ? Math.Max(10, Math.Min(15, sp / 0.25)) : Math.Max(18, Math.Min(24, sp / 0.25)); } }
        bool wasSaving;
        public void ApplyInterval() { Sm.IntervalMs = EffInterval; ResizeHistory(); foreach (TileView v in views) v.RenderAll(); }
        void SlowTick()
        {
            bool sv = Saving; if (sv != wasSaving) { wasSaving = sv; ApplyInterval(); }
            if (St_.Doctor && !tool) { Issues = Doctor.Evaluate(this, last); PaintHeader(); NotifyIssues(); } else if (Issues.Count > 0) { Issues = new List<Issue>(); PaintHeader(); }
            if (tray != null && last != null) { string tip = "PinePulse — CPU " + Fmt.Value(last.Get("cpu"), Unit.Pct) + " · 메모리 " + Fmt.Value(last.Get("mem"), Unit.Pct); tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip; }
            if (!tool && St_.Theme == 0) { DateTime d = Theme.DockStamp(); if (d != dockStamp) { dockStamp = d; ApplyTheme(); } }
        }

        // 위험이 새로 생기면 트레이 알림 한 번 (같은 문제는 15분 안에는 다시 안 띄움)
        void NotifyIssues()
        {
            if (tray == null || !St_.Alerts) return;
            foreach (Issue i in Issues)
            {
                if (i.Level < 2) continue; DateTime t; if (toasted.TryGetValue(i.Id, out t) && DateTime.Now - t < TimeSpan.FromMinutes(15)) continue;
                toasted[i.Id] = DateTime.Now; tray.ShowBalloonTip(5000, "PinePulse — " + i.Title, "원인과 해결 방법은 트레이 메뉴 → 문제 진단에서 볼 수 있어요.", System.Windows.Forms.ToolTipIcon.Warning); break;
            }
        }

        // ───────── 위치 ─────────
        void PlaceInitial()
        {
            Rect wa = SystemParameters.WorkArea; WindowStartupLocation = WindowStartupLocation.Manual;
            Left = wa.Right - Width - 16; Top = wa.Top + 16;                                  // 기본: 주 모니터 오른쪽 위 (저장 위치는 창이 생긴 뒤 픽셀로 옮김)
        }
        // 저장된 픽셀 위치가 지금 연결된 모니터 안에 충분히 보이면 그리로, 아니면 기본 자리
        void RestorePlace()
        {
            IntPtr h = new WindowInteropHelper(this).Handle; if (h == IntPtr.Zero || tool || double.IsNaN(St_.X) || double.IsNaN(St_.Y)) return;
            Win.RECT cur; Win.GetWindowRect(h, out cur); int w = cur.R - cur.L, ht = cur.B - cur.T;
            Win.RECT want = new Win.RECT { L = (int)St_.X, T = (int)St_.Y, R = (int)St_.X + w, B = (int)St_.Y + ht };
            Win.RECT probe = new Win.RECT { L = want.L + 40, T = want.T + 10, R = want.L + 80, B = want.T + 30 };       // 제목 쪽 일부가 보여야 함
            if (Win.MonitorFromRect(ref probe, 0) == IntPtr.Zero) return;
            Win.MoveTo(h, want.L, want.T); KeepInside();
        }
        // 모니터를 뽑았거나 배율이 바뀌어 창이 화면 밖으로 나가면 가장 가까운 모니터 안으로
        void KeepInside()
        {
            IntPtr h = new WindowInteropHelper(this).Handle; if (h == IntPtr.Zero) return;
            Win.RECT r; Win.GetWindowRect(h, out r); Win.RECT wk = Win.Work(Win.MonitorFromWindow(h, 2));
            int w = r.R - r.L, ht = r.B - r.T, x = r.L, y = r.T;
            if (x + w > wk.R) x = wk.R - w; if (x < wk.L) x = wk.L; if (y + ht > wk.B) y = wk.B - ht; if (y < wk.T) y = wk.T;
            if (x != r.L || y != r.T) Win.MoveTo(h, x, y);
        }
        double DpiX { get { return VisualTreeHelper.GetDpi(this).DpiScaleX; } }
        // 화면 가장자리 14px(DIP) 안쪽으로 놓으면 붙인다 — 그 창이 있는 모니터의 작업 영역 기준, 픽셀로 계산
        void SnapToEdges()
        {
            IntPtr h = new WindowInteropHelper(this).Handle; if (h == IntPtr.Zero) return;
            double k = DpiX; Win.RECT r; Win.GetWindowRect(h, out r); Win.RECT wk = Win.Work(Win.MonitorFromWindow(h, 2));
            int m = (int)Math.Round(8 * k), snap = (int)Math.Round(14 * k), w = r.R - r.L, ht = r.B - r.T, x = r.L, y = r.T;
            if (Math.Abs(x - (wk.L + m)) < snap || x < wk.L) x = wk.L + m; if (Math.Abs(x + w - (wk.R - m)) < snap || x + w > wk.R) x = wk.R - m - w;
            if (Math.Abs(y - (wk.T + m)) < snap || y < wk.T) y = wk.T + m; if (Math.Abs(y + ht - (wk.B - m)) < snap || y + ht > wk.B) y = wk.B - m - ht;
            if (x != r.L || y != r.T) Win.MoveTo(h, x, y);
        }
        void SavePlace() { IntPtr h = new WindowInteropHelper(this).Handle; if (h == IntPtr.Zero || tool) return; Win.RECT r; Win.GetWindowRect(h, out r); St_.X = r.L; St_.Y = r.T; }
        void SaveSoon()
        {
            if (tool) return;
            if (saveTimer == null) { saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) }; saveTimer.Tick += delegate { saveTimer.Stop(); SavePlace(); if (St_.Cols == 0) St_.W = Width; St_.Save(); }; }
            saveTimer.Stop(); saveTimer.Start();
        }

        // ───────── 단축키·창 메시지 ─────────
        void RegisterKeys()
        {
            if (tool) return; IntPtr h = new WindowInteropHelper(this).Handle; Win.UnregisterHotKey(h, 1); Win.UnregisterHotKey(h, 2);
            HotkeyFailed = false; HotkeyFailText = "";
            if (St_.Hotkey)
            {
                if (!Win.RegisterHotKey(h, 1, 0x1 | 0x2 | 0x4000, 0x50)) { HotkeyFailed = true; HotkeyFailText = "Ctrl+Alt+P"; }
                if (!Win.RegisterHotKey(h, 2, 0x1 | 0x2 | 0x4 | 0x4000, 0x50)) { HotkeyFailed = true; HotkeyFailText += (HotkeyFailText.Length > 0 ? ", " : "") + "Ctrl+Alt+Shift+P"; }
            }
        }
        public bool HotkeyFailed; public string HotkeyFailText = ""; static bool tipShown;
        public void ReRegisterKeys() { RegisterKeys(); }
        IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x312) { int id = w.ToInt32(); if (id == 1) ToggleShow(); else if (id == 2) SetClickThrough(!St_.ClickThrough); handled = true; }
            else if (msg == 0x232) SaveSoon();                                                    // WM_EXITSIZEMOVE: 크기 바꾸기 끝
            return IntPtr.Zero;
        }
        public void ToggleShow() { if (IsVisible) Hide(); else { Show(); Activate(); } }
        public void SetClickThrough(bool on)
        {
            St_.ClickThrough = on; ApplyLayer(); St_.Save();
            if (tray != null && on && !tipShown) tipShown = true; else return;           // 알림은 처음 켤 때 한 번만 (게임 중 방해 안 되게)
            tray.ShowBalloonTip(2500, "PinePulse", on ? "클릭 통과 켜짐 — 창 뒤의 프로그램을 그대로 누를 수 있어요.\nCtrl+Alt+Shift+P 또는 트레이 메뉴로 끄기" : "클릭 통과 꺼짐", System.Windows.Forms.ToolTipIcon.None);
        }

        // ───────── 메뉴 ─────────
        TileView TileAt(DependencyObject d) { while (d != null) { TileView t = d as TileView; if (t != null) return t; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d); } return null; }
        public void ShowMenu(TileView on, bool fromTray)
        {
            ContextMenu m = new ContextMenu();
            if (on != null)
            {
                string id = on.Def.Id;
                m.Items.Add(Ui.MI("'" + on.Def.Title + "' 숨기기", 0xE8F6, delegate { St_.Tiles.Remove(id); St_.Save(); BuildTiles(); }));
                int idx = St_.Tiles.IndexOf(id);
                if (idx > 0) m.Items.Add(Ui.MI("앞으로 옮기기", 0xE760, delegate { St_.Tiles.RemoveAt(idx); St_.Tiles.Insert(idx - 1, id); St_.Save(); BuildTiles(); }));
                if (idx >= 0 && idx < St_.Tiles.Count - 1) m.Items.Add(Ui.MI("뒤로 옮기기", 0xE761, delegate { St_.Tiles.RemoveAt(idx); St_.Tiles.Insert(idx + 1, id); St_.Save(); BuildTiles(); }));
                m.Items.Add(new Separator());
            }
            m.Items.Add(Ui.MI("항목 고르기…", 0xE71D, delegate { SettingsWin.Open(this, 0); }));
            MenuItem lay = Ui.MI("배치", 0xF0E2, null); string[] cn = { "자동 (창 폭에 맞춤)", "1열", "2열", "3열", "4열", "한 줄" }; int[] cv = { 0, 1, 2, 3, 4, 9 };
            for (int i = 0; i < cn.Length; i++) { int v = cv[i]; MenuItem x = Ui.MI(cn[i], 0, delegate { St_.Cols = v; St_.W = 0; St_.Save(); Relayout(true); }); x.IsCheckable = true; x.IsChecked = St_.Cols == v; lay.Items.Add(x); }
            m.Items.Add(lay);
            MenuItem den = Ui.MI("크기", 0xE740, null); string[] dn = { "작게 (한 줄 요약)", "보통", "크게" };
            for (int i = 0; i < 3; i++) { int v = i; MenuItem x = Ui.MI(dn[i], 0, delegate { St_.Density = v; St_.W = 0; St_.Save(); BuildTiles(); Relayout(true); }); x.IsCheckable = true; x.IsChecked = St_.Density == v; den.Items.Add(x); }
            m.Items.Add(den);
            MenuItem thm = Ui.MI("테마", 0xE790, null);
            for (int i = 0; i < Theme.Names.Length; i++) { int v = i; MenuItem x = Ui.MI(Theme.Names[i], 0, delegate { St_.Theme = v; St_.Save(); ApplyTheme(); }); x.IsCheckable = true; x.IsChecked = St_.Theme == v; thm.Items.Add(x); }
            m.Items.Add(thm);
            m.Items.Add(new Separator());
            MenuItem top = Ui.MI("항상 위", 0, delegate { St_.Topmost = !St_.Topmost; Topmost = St_.Topmost; PaintHeader(); St_.Save(); }); top.IsCheckable = true; top.IsChecked = St_.Topmost; m.Items.Add(top);
            MenuItem ct = Ui.MI("클릭 통과 (Ctrl+Alt+Shift+P)", 0, delegate { SetClickThrough(!St_.ClickThrough); }); ct.IsCheckable = true; ct.IsChecked = St_.ClickThrough; m.Items.Add(ct);
            MenuItem hd = Ui.MI("제목 막대", 0, delegate { St_.Header = !St_.Header; PaintHeader(); Relayout(false); St_.Save(); }); hd.IsCheckable = true; hd.IsChecked = St_.Header; m.Items.Add(hd);
            m.Items.Add(new Separator());
            m.Items.Add(Ui.MI(IsVisible ? "숨기기 (Ctrl+Alt+P)" : "보이기 (Ctrl+Alt+P)", IsVisible ? 0xED1A : 0xE7B3, delegate { ToggleShow(); }));
            m.Items.Add(Ui.MI("작업 관리자 열기", 0xE9D9, delegate { try { Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "taskmgr.exe"), "/7 /startup"); } catch { try { Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "taskmgr.exe")); } catch { } } }));
            m.Items.Add(Ui.MI("설정…", 0xE713, delegate { SettingsWin.Open(this, 1); }));
            m.Items.Add(Ui.MI("끝내기", 0xE7E8, delegate { Quit(); }));
            if (St_.Doctor) m.Items.Add(Ui.MI(Issues.Count == 0 ? "문제 진단 (문제 없음)" : "문제 진단 (" + Issues.Count + "건)", 0xE9D9, delegate { DoctorWin.Open(this); }));
            if (fromTray) m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;       // 모니터마다 배율이 달라도 마우스 위치에 맞게 뜸
            m.IsOpen = true;
        }
        void MakeTray()
        {
            tray = new System.Windows.Forms.NotifyIcon { Icon = Brand.TrayIcon(), Text = "PinePulse", Visible = true };
            tray.MouseUp += delegate(object s, System.Windows.Forms.MouseEventArgs e) { if (e.Button == System.Windows.Forms.MouseButtons.Right) { Win.SetForegroundWindow(new WindowInteropHelper(this).Handle); ShowMenu(null, true); } else if (e.Button == System.Windows.Forms.MouseButtons.Left) ToggleShow(); };
        }
        public void Quit() { SavePlace(); St_.Save(); Sm.Stop(); if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; } Application.Current.Shutdown(); }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool IsAutoStart() { try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("PinePulse") != null; } catch { return false; } }
        public static void SetAutoStart(bool on) { try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true)) { if (on) k.SetValue("PinePulse", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\""); else k.DeleteValue("PinePulse", false); } } catch { } }

        // ───────── 점검용 ─────────
        public List<TileView> Views { get { return views; } }
        public string DebugSizes() { return "win " + Width + "x" + Height + " actual " + ActualWidth + "x" + ActualHeight + " root " + root.ActualWidth + "x" + root.ActualHeight + " grid " + grid.ActualWidth + "x" + grid.ActualHeight + " desired " + grid.DesiredSize + " header " + header.ActualHeight; }
        public FrameworkElement RootEl { get { return root; } }
    }
}
