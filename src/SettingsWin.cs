using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

// 설정 창 (PineDock 설정 창과 같은 틀: 왼쪽 탭 + 오른쪽 카드). 바꾸면 모니터 창에 바로 반영
namespace PinePulse
{
    class SettingsWin
    {
        public static SettingsWin Current; public Window Win; PulseWindow pw; int tab; string filter = "";
        ScrollViewer content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(24, 4, 20, 20) }; List<Border> navs = new List<Border>();
        static readonly string[] TabNames = { "항목", "배치 · 모양", "동작", "정보" }; static readonly int[] TabGlyph = { 0xE71D, 0xF0E2, 0xE945, 0xE946 };

        public static void Open(PulseWindow p, int tab) { if (Current != null) { Current.Show(tab); Current.Win.Activate(); return; } Current = new SettingsWin(p, tab); Current.Win.Show(); }
        public SettingsWin(PulseWindow p, int t)
        {
            pw = p; tab = t; Grid body; Win = Ui.Frame("PinePulse 설정", 780, 600, out body); Win.Closed += delegate { Current = null; if (infoTimer != null) infoTimer.Stop(); };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) }); body.ColumnDefinitions.Add(new ColumnDefinition());
            StackPanel nav = new StackPanel { Margin = new Thickness(12, 4, 0, 16) };
            for (int i = 0; i < TabNames.Length; i++)
            {
                int k = i; StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal }; TextBlock g = Ui.G(TabGlyph[i], 15, Ui.Sub); g.Margin = new Thickness(0, 0, 12, 0); sp.Children.Add(g); sp.Children.Add(Ui.T(TabNames[i], 13.5));
                Border b = new Border { Child = sp, Padding = new Thickness(14, 10, 14, 10), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 3), Cursor = Cursors.Hand, Background = Brushes.Transparent };
                b.MouseLeftButtonUp += delegate { Show(k); }; b.MouseEnter += delegate { if (tab != k) b.Background = Ui.B(Ui.Panel); }; b.MouseLeave += delegate { if (tab != k) b.Background = Brushes.Transparent; };
                navs.Add(b); nav.Children.Add(b);
            }
            body.Children.Add(nav); Grid.SetColumn(content, 1); body.Children.Add(content); Show(t);
        }
        public void Show(int t)
        {
            tab = t; for (int i = 0; i < navs.Count; i++) { navs[i].Background = i == t ? Ui.B(Ui.Card) : Brushes.Transparent; ((TextBlock)((StackPanel)navs[i].Child).Children[0]).Foreground = Ui.B(i == t ? Ui.Accent : Ui.Sub); }
            Refresh();
        }
        public void Refresh()
        {
            if (infoTimer != null) { infoTimer.Stop(); infoTimer = null; }
            double off = content.VerticalOffset; StackPanel p = new StackPanel();
            TextBlock h = Ui.T(TabNames[tab], 22, Ui.Text, true); h.Margin = new Thickness(0, 0, 0, 14); p.Children.Add(h);
            if (tab == 0) ItemsTab(p); else if (tab == 1) LayoutTab(p); else if (tab == 2) BehaviorTab(p); else InfoTab(p);
            content.Content = p; content.UpdateLayout(); content.ScrollToVerticalOffset(off);
        }
        Settings st { get { return pw.St_; } }
        void Changed(bool tiles, bool width) { st.Clamp(); st.Save(); if (tiles) pw.BuildTiles(); if (width) pw.Relayout(true); }

        // ───────── 항목: 보이는 순서 + 추가할 수 있는 것 (묶음별) ─────────
        void ItemsTab(StackPanel p)
        {
            TextBlock d = Ui.T("보고 싶은 수치만 고르세요. 창 크기와 배치는 고른 개수에 맞춰 알아서 바뀝니다.", 12.5, Ui.Sub); d.Margin = new Thickness(0, -6, 0, 14); p.Children.Add(d);
            // 미리 묶음
            WrapPanel pre = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            string mg = MainGpu(); bool hf = pw.Sm.HelperFound;
            AddPreset(pre, "기본", 0xE80F, delegate(TileDef t) { return t.DefaultOn; });
            AddPreset(pre, "최소", 0xE73F, delegate(TileDef t) { return t.Id == "cpu" || t.Id == "mem" || t.Id == "net"; });
            AddPreset(pre, "게임", 0xE7FC, delegate(TileDef t) { return t.Id == "cpu" || (t.Id == "cpu.temp" && hf) || t.Id == mg || t.Id == mg + ".mem" || t.Id == mg + ".temp" || t.Id == mg + ".power" || t.Id == "mem" || t.Id == "net" || t.Id == "top.cpu"; });
            AddPreset(pre, "온도·전력", 0xE9CA, delegate(TileDef t) { return (t.Unit == Unit.Temp || t.Unit == Unit.Watt || t.Unit == Unit.Rpm || t.Id == "bat") && (!t.NeedsHelper || hf); });
            AddPreset(pre, "디스크·네트워크", 0xEDA2, delegate(TileDef t) { return (t.Group == "디스크" || t.Group == "네트워크") && !t.Id.EndsWith(".lat"); });
            AddPreset(pre, "전부 끄기", 0xE711, delegate(TileDef t) { return false; });
            p.Children.Add(pre);

            p.Children.Add(Ui.Head("보이는 항목 — 위에서부터 순서대로 (" + st.Tiles.Count + "개)"));
            StackPanel on = new StackPanel();
            Dictionary<string, TileDef> map = new Dictionary<string, TileDef>(); foreach (TileDef t in pw.Sm.Catalog) map[t.Id] = t;
            for (int i = 0; i < st.Tiles.Count; i++)
            {
                TileDef t; if (!map.TryGetValue(st.Tiles[i], out t)) continue; int k = i; string id = t.Id;
                StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal };
                Border up = Ui.Btn("", 0xE70E, 3, delegate { if (k > 0) { st.Tiles.RemoveAt(k); st.Tiles.Insert(k - 1, id); Changed(true, false); Refresh(); } }); up.ToolTip = "위로"; up.Opacity = k > 0 ? 1 : 0.3;
                Border dn = Ui.Btn("", 0xE70D, 3, delegate { if (k < st.Tiles.Count - 1) { st.Tiles.RemoveAt(k); st.Tiles.Insert(k + 1, id); Changed(true, false); Refresh(); } }); dn.ToolTip = "아래로"; dn.Opacity = k < st.Tiles.Count - 1 ? 1 : 0.3;
                Border rm = Ui.Btn("", 0xE711, 3, delegate { st.Tiles.Remove(id); Changed(true, false); Refresh(); }); rm.ToolTip = "빼기";
                btns.Children.Add(up); btns.Children.Add(dn); btns.Children.Add(rm);
                on.Children.Add(ItemRow(t, btns, true));
            }
            if (st.Tiles.Count == 0) { TextBlock e = Ui.T("아직 없어요. 아래에서 + 를 눌러 추가하세요.", 12.5, Ui.Dim); e.Margin = new Thickness(4, 0, 0, 8); on.Children.Add(e); }
            p.Children.Add(Ui.Box(on, 8));

            TextBox sb = Ui.Input(filter); Grid search = Ui.Search(sb, "찾기 (예: 온도, GPU, 디스크)"); search.Margin = new Thickness(0, 6, 0, 10);
            StackPanel avail = new StackPanel(); p.Children.Add(Ui.Head("추가할 수 있는 항목")); p.Children.Add(search); p.Children.Add(avail);
            Action fill = delegate
            {
                avail.Children.Clear(); string f = sb.Text.Trim().ToLowerInvariant(); string grp = null; StackPanel box = null;
                foreach (TileDef t in pw.Sm.Catalog)
                {
                    if (st.Tiles.Contains(t.Id)) continue;
                    if (f.Length > 0 && (t.Title + " " + t.Group + " " + t.Note).ToLowerInvariant().IndexOf(f) < 0) continue;
                    if (t.Group != grp) { grp = t.Group; box = new StackPanel(); TextBlock gh = Ui.T(grp, 12, Ui.Sub, true); gh.Margin = new Thickness(4, 2, 0, 6); avail.Children.Add(gh); avail.Children.Add(Ui.Box(box, 8)); }
                    string id = t.Id; Border add = Ui.Btn("추가", 0xE710, 0, delegate { st.Tiles.Add(id); filter = sb.Text; Changed(true, false); Refresh(); });
                    box.Children.Add(ItemRow(t, add, false));
                }
                if (avail.Children.Count == 0) { TextBlock e = Ui.T(f.Length > 0 ? "찾는 항목이 없어요." : "모두 켜져 있어요.", 12.5, Ui.Dim); e.Margin = new Thickness(4, 0, 0, 8); avail.Children.Add(e); }
            };
            sb.TextChanged += delegate { filter = sb.Text; fill(); }; fill();
        }
        Grid ItemRow(TileDef t, UIElement right, bool on)
        {
            Grid g = new Grid { Margin = new Thickness(6, 3, 4, 3), MinHeight = 40 }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Color hue = pw.Th.Light ? Theme.Get(2).Hues[t.Hue] : pw.Th.Hues[Math.Min(t.Hue, pw.Th.Hues.Length - 1)];
            TextBlock gl = Ui.G(t.Glyph, 14, hue); g.Children.Add(gl);
            StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; TextBlock ti = Ui.T(t.Title, 13); ti.TextWrapping = TextWrapping.NoWrap; ti.TextTrimming = TextTrimming.CharacterEllipsis; s.Children.Add(ti);
            string note = t.Note; if (t.NeedsHelper && !pw.Sm.HelperFound) note = (string.IsNullOrEmpty(note) ? "" : note + " · ") + "지금은 값 없음";
            if (!string.IsNullOrEmpty(note)) { TextBlock n = Ui.T(note, 11.5, t.NeedsHelper && !pw.Sm.HelperFound ? Ui.C("#E0B25B") : Ui.Dim); n.Margin = new Thickness(0, 1, 0, 0); s.Children.Add(n); }
            Grid.SetColumn(s, 1); g.Children.Add(s); FrameworkElement r = (FrameworkElement)right; r.VerticalAlignment = VerticalAlignment.Center; r.Margin = new Thickness(10, 0, 0, 0); Grid.SetColumn(r, 2); g.Children.Add(r);
            return g;
        }
        string MainGpu() { foreach (TileDef t in pw.Sm.Catalog) if (t.Group == "GPU" && t.DefaultOn && t.Id.IndexOf('.') < 0) return t.Id; return "gpu0"; }
        void AddPreset(WrapPanel wp, string name, int glyph, Func<TileDef, bool> pick)
        {
            Border b = Ui.Btn(name, glyph, 0, delegate
            {
                List<string> l = new List<string>(); foreach (TileDef t in pw.Sm.Catalog) if (pick(t)) l.Add(t.Id);
                st.Tiles = l; st.W = 0; Changed(true, true); Refresh();
            });
            b.Margin = new Thickness(0, 0, 8, 8); wp.Children.Add(b);
        }

        // ───────── 배치 · 모양 ─────────
        void LayoutTab(StackPanel p)
        {
            StackPanel a = new StackPanel();
            a.Children.Add(Ui.Block("열", Ui.Seg(new[] { "자동", "1열", "2열", "3열", "4열", "한 줄" }, Array.IndexOf(new[] { 0, 1, 2, 3, 4, 9 }, st.Cols), delegate(int i) { st.Cols = new[] { 0, 1, 2, 3, 4, 9 }[i]; st.W = 0; Changed(false, true); })));
            TextBlock hint = Ui.T("자동: 창의 왼쪽·오른쪽 가장자리를 끌어 폭을 바꾸면 열 수가 알아서 바뀌고, 높이는 항목 수에 맞춰집니다.", 12, Ui.Sub); hint.Margin = new Thickness(0, -8, 0, 14); a.Children.Add(hint);
            a.Children.Add(Ui.Block("크기", Ui.Seg(new[] { "작게 — 한 줄 요약", "보통", "크게 — 큰 숫자" }, st.Density, delegate(int i) { st.Density = i; st.W = 0; Changed(true, true); })));
            a.Children.Add(Ui.Block("차트에 보이는 시간", Ui.Seg(new[] { "30초", "1분", "2분", "5분" }, Array.IndexOf(new[] { 30, 60, 120, 300 }, st.Span), delegate(int i) { st.Span = new[] { 30, 60, 120, 300 }[i]; pw.ResizeHistory(); Changed(true, false); })));
            a.Children.Add(Ui.Block("차트 모양", Ui.Seg(new[] { "면 + 선", "선만" }, st.ChartStyle, delegate(int i) { st.ChartStyle = i; Changed(true, false); })));
            a.Children.Add(Ui.Row("눈금선", "차트 뒤 옅은 가로선 3개", Ui.Switch(st.Grid, delegate(bool v) { st.Grid = v; Changed(true, false); })));
            a.Children.Add(Ui.Row("제목 막대", "끄면 더 작아져요. 끈 뒤에는 아무 데나 끌어서 옮기고 우클릭으로 메뉴", Ui.Switch(st.Header, delegate(bool v) { st.Header = v; Changed(false, false); pw.ApplyTheme(); pw.Relayout(false); })));
            p.Children.Add(Ui.Box(a));

            p.Children.Add(Ui.Head("테마 — PineDock 과 같은 이름"));
            WrapPanel tw = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            for (int i = 0; i < Theme.Names.Length; i++)
            {
                int k = i; Theme th = Theme.Get(i == 0 ? Theme.Resolve(0) : i);
                Grid mini = new Grid { Width = 118, Height = 58 };
                Border bg = new Border { CornerRadius = new CornerRadius(8), Background = Ui.B(th.Bg), BorderBrush = Ui.B(th.Line), BorderThickness = new Thickness(1) }; mini.Children.Add(bg);
                StackPanel bars = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                for (int j = 0; j < 3; j++) { Border c = new Border { Width = 28, Height = 30, CornerRadius = new CornerRadius(5), Background = Ui.B(th.Card), BorderBrush = Ui.B(th.Line), BorderThickness = new Thickness(1), Margin = new Thickness(3, 0, 3, 0) }; c.Child = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.B(th.Hues[j * 2]), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 4, 6) }; bars.Children.Add(c); }
                mini.Children.Add(bars);
                StackPanel cell = new StackPanel { Margin = new Thickness(0, 0, 10, 10), Cursor = Cursors.Hand };
                Border frame = new Border { Child = mini, Padding = new Thickness(3), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2), BorderBrush = Ui.B(st.Theme == i ? Ui.Accent : Colors.Transparent) };
                cell.Children.Add(frame); TextBlock nm = Ui.T(Theme.Names[i] + (i == 0 ? " (" + th.Name + ")" : ""), 12, st.Theme == i ? Ui.Text : Ui.Sub); nm.HorizontalAlignment = HorizontalAlignment.Center; nm.Margin = new Thickness(0, 5, 0, 0); cell.Children.Add(nm);
                cell.MouseLeftButtonUp += delegate { st.Theme = k; st.Save(); pw.ApplyTheme(); Refresh(); };
                tw.Children.Add(cell);
            }
            p.Children.Add(tw);
            StackPanel b2 = new StackPanel();
            b2.Children.Add(Ui.Block("창 불투명도", Ui.Seg(new[] { "100%", "90%", "80%", "70%", "60%" }, Math.Max(0, Array.IndexOf(new[] { 100, 90, 80, 70, 60 }, st.Opacity)), delegate(int i) { st.Opacity = new[] { 100, 90, 80, 70, 60 }[i]; st.Save(); pw.ApplyLayer(); })));
            b2.Children.Add(Ui.Row("온도를 화씨(°F)로", null, Ui.Switch(st.Fahrenheit, delegate(bool v) { st.Fahrenheit = v; Fmt.Fahrenheit = v; Changed(true, false); })));
            b2.Children.Add(Ui.Row("네트워크를 바이트(MB/s)로", "끄면 작업 관리자처럼 비트(Mbps)", Ui.Switch(st.NetBytes, delegate(bool v) { st.NetBytes = v; Changed(true, false); })));
            p.Children.Add(Ui.Box(b2));
        }

        // ───────── 동작 ─────────
        void BehaviorTab(StackPanel p)
        {
            StackPanel a = new StackPanel();
            a.Children.Add(Ui.Block("재는 간격", Ui.Seg(new[] { "0.1초", "0.25초 (추천)", "0.5초", "1초 (작업 관리자와 같음)" }, Array.IndexOf(new[] { 100, 250, 500, 1000 }, st.Interval), delegate(int i) { st.Interval = new[] { 100, 250, 500, 1000 }[i]; Changed(false, false); pw.ApplyInterval(); })));
            a.Children.Add(Ui.Block("부드러운 움직임", Ui.Seg(new[] { "끔 (뚝뚝)", "자동 (추천)", "60fps", "모니터 주사율" }, st.Smooth, delegate(int i) { st.Smooth = i; Changed(false, false); })));
            TextBlock h = Ui.T("자동: 차트가 움직이는 속도에 맞춰 눈에 보이는 만큼만 그려요 (보통 20fps, CPU 가장 적게). 창을 숨기거나 최소화하면 그리기를 멈춰요.", 12, Ui.Sub); h.Margin = new Thickness(0, -8, 0, 14); a.Children.Add(h);
            p.Children.Add(Ui.Box(a));
            StackPanel b = new StackPanel();
            b.Children.Add(Ui.Row("항상 위", "다른 창보다 위에 띄우기", Ui.Switch(st.Topmost, delegate(bool v) { st.Topmost = v; pw.Topmost = v; Changed(false, false); pw.ApplyTheme(); })));
            b.Children.Add(Ui.Row("클릭 통과", "게임 위 오버레이용. 끄기: Ctrl+Alt+Shift+P · 트레이", Ui.Switch(st.ClickThrough, delegate(bool v) { pw.SetClickThrough(v); })));
            b.Children.Add(Ui.Row("문제 진단", "CPU·메모리·디스크·온도 문제의 원인과 해결 방법을 알려줘요 (제목 막대의 진단 버튼·트레이 메뉴). 항목을 꺼 두어도 필요한 값만 가볍게 지켜봐요", Ui.Switch(st.Doctor, delegate(bool v) { st.Doctor = v; Changed(true, false); })));
            b.Children.Add(Ui.Row("경고 표시", "온도·사용률이 높으면 타일 테두리와 ⚠ 로 알림", Ui.Switch(st.Alerts, delegate(bool v) { st.Alerts = v; Changed(true, false); })));
            b.Children.Add(Ui.Row("단축키", "Ctrl+Alt+P 보이기/숨기기 · Ctrl+Alt+Shift+P 클릭 통과" + (pw.HotkeyFailed ? "  — " + pw.HotkeyFailText + " 은(는) 다른 프로그램이 쓰는 중" : ""), Ui.Switch(st.Hotkey, delegate(bool v) { st.Hotkey = v; Changed(false, false); pw.ReRegisterKeys(); })));
            b.Children.Add(Ui.Row("배터리일 때 아끼기", "전원을 뽑으면 0.5초 간격 · 15fps 로 낮춰요 (꽂으면 원래대로)", Ui.Switch(st.BatterySaver, delegate(bool v) { st.BatterySaver = v; Changed(false, false); pw.ApplyInterval(); })));
            b.Children.Add(Ui.Row("쉬고 있는 외장 GPU 도 읽기", "끄면(추천) 노트북 외장 GPU 가 절전 중일 때 온도를 읽으러 깨우지 않아요 — 배터리 절약", Ui.Switch(st.NvmlWake, delegate(bool v) { st.NvmlWake = v; pw.Sm.NvmlWakeOk = v; Changed(false, false); })));
            b.Children.Add(Ui.Row("Windows 시작 시 실행", "켜면 로그인할 때 PinePulse 가 같이 켜집니다", Ui.Switch(PulseWindow.IsAutoStart(), delegate(bool v) { PulseWindow.SetAutoStart(v); })));
            p.Children.Add(Ui.Box(b));
        }

        // ───────── 정보: 감지된 장치·센서 상태·PinePulse 자체 부담 ─────────
        System.Windows.Threading.DispatcherTimer infoTimer;
        void InfoTab(StackPanel p)
        {
            StackPanel a = new StackPanel(); Sampler sm = pw.Sm;
            a.Children.Add(Ui.Row("CPU", sm.CpuName + " · 논리 프로세서 " + sm.Cores + "개", new Border()));
            int g = 0; foreach (TileDef t in sm.Catalog) if (t.Group == "GPU" && t.Id.IndexOf('.') < 0) { g++; a.Children.Add(Ui.Row("그래픽 " + g + (t.DefaultOn ? " (주)" : ""), t.Note, new Border())); }
            a.Children.Add(Ui.Row("NVIDIA 센서", Nvml.Ok ? "연결됨 — GPU 온도·전력·클럭" : "없음 (NVIDIA 그래픽 카드가 아니거나 드라이버 없음)", new Border()));
            TextBlock helper = Ui.T(sm.HelperFound ? "연결됨 — CPU 온도·전력·팬을 읽고 있어요" : "꺼져 있음 — CPU 온도·팬은 Windows 기본 기능으로는 읽을 수 없어요. LibreHardwareMonitor(무료)를 실행해 두면 자동으로 연결됩니다.", 12, sm.HelperFound ? Ui.Accent : Ui.Sub);
            Grid hr = Ui.Row("CPU 온도 도우미", null, new Border()); StackPanel hs = (StackPanel)hr.Children[0]; hs.Children.Add(helper); a.Children.Add(hr);
            if (!sm.HelperFound) { Border open = Ui.Btn("LibreHardwareMonitor 페이지 열기", 0xE774, 0, delegate { try { Process.Start("https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases"); } catch { } }); open.HorizontalAlignment = HorizontalAlignment.Left; open.Margin = new Thickness(0, -4, 0, 12); a.Children.Add(open); }
            p.Children.Add(Ui.Box(a));
            p.Children.Add(Ui.Head("PinePulse 자체 부담 (렉 걱정 확인용)"));
            TextBlock self = Ui.T("재는 중…", 12.5, Ui.Text); self.TextWrapping = TextWrapping.Wrap; p.Children.Add(Ui.Box(self));
            Process me = Process.GetCurrentProcess(); TimeSpan c0 = me.TotalProcessorTime; DateTime t0 = DateTime.Now; int f0 = pw.FrameCount;
            infoTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            infoTimer.Tick += delegate
            {
                me.Refresh(); TimeSpan c1 = me.TotalProcessorTime; DateTime t1 = DateTime.Now; double sec = (t1 - t0).TotalSeconds; double cpu = (c1 - c0).TotalSeconds / sec * 100;
                int fr = pw.FrameCount - f0;
                self.Text = "CPU " + (cpu / Environment.ProcessorCount).ToString("0.00") + "% (전체 기준) · 코어 하나 기준 " + cpu.ToString("0.0") + "%\n"
                    + "화면 갱신 " + (fr / sec).ToString("0") + "fps · 표본 하나 재는 데 " + sm.AvgCostMs.ToString("0.0") + "ms · 메모리 " + Fmt.Bytes(me.PrivateMemorySize64);
                c0 = c1; t0 = t1; f0 = pw.FrameCount;
            };
            infoTimer.Start();
            TextBlock ver = Ui.T("PinePulse 1.0 · 설정 폴더 " + Settings.Dir, 11.5, Ui.Dim); ver.Margin = new Thickness(4, 4, 0, 0); p.Children.Add(ver);
        }
    }
}
