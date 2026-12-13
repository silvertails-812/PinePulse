using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace PinePulse
{
    // 문제 진단: 이미 재고 있는 수치를 규칙으로 읽어 "무슨 문제 → 왜 → 어떻게" 를 알려 준다.
    // 안전 원칙: 관리자 권한·레지스트리·서비스는 건드리지 않는다. 고치기는 (1) 내 사용자 앱 끝내기 (2) 내 임시 폴더 정리 (3) 설정 창 열기 뿐이고,
    // 모두 사용자가 버튼을 눌러 확인한 뒤에만 한다. 시스템 핵심 프로세스는 끝내기 버튼 자체가 안 나온다.
    class Fix { public string Label; public int Glyph; public bool Danger; public Action Run; }
    class Issue
    {
        public string Id, Title, Cause, Advice; public int Level;                         // Level 1 주의, 2 위험
        public List<Fix> Fixes = new List<Fix>();
    }

    static class Doctor
    {
        // 끝내면 안 되는 이름 (시스템·보안·셸). 소문자, .exe 없이
        static readonly HashSet<string> Protected = new HashSet<string>(new[] {
            "system", "idle", "registry", "memory compression", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost", "dwm", "explorer",
            "fontdrvhost", "sihost", "taskhostw", "ctfmon", "audiodg", "msmpeng", "nissrv", "securityhealthservice", "searchindexer", "runtimebroker",
            "startmenuexperiencehost", "shellexperiencehost", "textinputhost", "wudfhost", "spoolsv", "lsaiso", "pinepulse", "pinedock", "conhost", "dllhost",
            "applicationframehost", "shellhost", "searchhost", "searchapp", "securityhealthsystray", "wmiprvse", "backgroundtaskhost", "lockapp", "logonui", "dashost",
            "smartscreen", "sgrmbroker", "unsecapp", "wlanext", "taskmgr", "msedgewebview2" });
        // 이름 말고 실제 위치로도 막는다: Windows 폴더 안에서 실행된 파일은 끝내지 않는다
        static bool InWindowsDir(Process p)
        {
            try { string f = p.MainModule.FileName, w = Environment.GetFolderPath(Environment.SpecialFolder.Windows); return f.StartsWith(w + "\\", StringComparison.OrdinalIgnoreCase); }
            catch { return true; }                                                    // 위치를 못 읽는 프로세스(권한 밖)는 건드리지 않는다
        }
        public static bool CanKill(string name) { return !string.IsNullOrEmpty(name) && !Protected.Contains(name.ToLowerInvariant()); }

        // 최근 seconds 초 평균 (키가 없거나 값이 모자라면 NaN)
        static double Avg(PulseWindow h, string key, double seconds)
        {
            Ring r = h.Hist(key); int n = (int)Math.Ceiling(seconds / Math.Max(0.05, h.IntervalSec)); if (r.Count < Math.Min(n, 6)) return double.NaN;
            double s = 0; int c = 0; for (int i = 0; i < n && i < r.Count; i++) { double v = r.Last(i); if (!double.IsNaN(v)) { s += v; c++; } }
            return c == 0 ? double.NaN : s / c;
        }
        static bool Has(double v, double th) { return !double.IsNaN(v) && v >= th; }

        // 진단에 필요한 값. 싼 것(normal)은 평소 주기로, 비싼 것(low: GPU 사용률·메모리, 프로세스 순위)은 4초 주기로만 잰다
        public static string[] NeededKeys(Sampler sm, bool low)
        {
            string mg = sm.MainGpu(); List<string> k = new List<string>();
            if (low) { k.Add("top.cpu"); k.Add("top.mem"); k.Add(mg); k.Add(mg + ".mem"); k.Add(mg + ".temp"); return k.ToArray(); }
            k.AddRange(new[] { "cpu", "cpu.mhz", "mem", "disk0", "disk0.temp", "cpu.temp", "bat" });
            foreach (TileDef t in sm.Catalog) if (t.Id.StartsWith("vol")) k.Add(t.Id);
            return k.ToArray();
        }

        static Fix KillFix(string name)
        {
            if (!CanKill(name)) return null;
            return new Fix { Label = "'" + name + "' 끝내기", Glyph = 0xE711, Danger = true, Run = delegate { KillApp(name); } };
        }
        // 확인 창이 떠 있는 동안 대상이 끝나고 번호(PID)가 다른 프로그램에 재사용될 수 있으므로,
        // 목록을 만들 때 (번호, 시작 시각)을 기억해 두고 '예' 를 누른 뒤 둘 다 같은 프로세스만 끝낸다.
        class Target { public int Pid; public DateTime Start; }
        static void KillApp(string name)
        {
            List<Target> list = new List<Target>(); int mySession, myPid; using (Process me = Process.GetCurrentProcess()) { mySession = me.SessionId; myPid = me.Id; }
            Process[] ps = Process.GetProcessesByName(name);
            foreach (Process p in ps) { try { if (p.SessionId == mySession && p.Id != myPid && p.SessionId != 0 && !InWindowsDir(p)) list.Add(new Target { Pid = p.Id, Start = p.StartTime }); } catch { } finally { p.Dispose(); } }
            if (list.Count == 0) { MessageBox.Show("이미 꺼져 있거나 끝낼 수 없는 앱이에요.", "PinePulse", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (MessageBox.Show("'" + name + "' (" + list.Count + "개 프로세스)을(를) 끝낼까요?\n\n저장하지 않은 작업은 사라질 수 있어요.", "PinePulse — 앱 끝내기", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;   // 기본 선택은 '아니요'
            int fail = 0;
            foreach (Target t in list)
            {
                try
                {
                    using (Process p = Process.GetProcessById(t.Pid))
                    {
                        if (p.StartTime != t.Start || !string.Equals(p.ProcessName, name, StringComparison.OrdinalIgnoreCase) || InWindowsDir(p)) continue;   // 그 사이 다른 프로그램이 된 번호는 건드리지 않음
                        p.Kill();
                    }
                }
                catch (ArgumentException) { }                   // 이미 끝남
                catch { fail++; }
            }
            if (fail > 0) MessageBox.Show(fail + "개는 끝내지 못했어요 (권한이 필요한 앱일 수 있어요). 관리자 권한은 쓰지 않아요.", "PinePulse", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        static Fix OpenFix(string label, int glyph, string uri) { return new Fix { Label = label, Glyph = glyph, Run = delegate { try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { } } }; }
        static Fix TaskMgr() { return new Fix { Label = "작업 관리자 열기", Glyph = 0xE9D9, Run = delegate { try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskmgr.exe")) { UseShellExecute = true }); } catch { } } }; }

        // 내 임시 폴더에서 하루 넘은 파일만 지운다. 안전장치: 폴더가 "내 프로필 아래의 Temp" 일 때만 동작,
        // 바로가기·정션(ReparsePoint)은 따라가지 않음, 읽기 전용·쓰는 중인 파일은 건너뜀, 폴더 자체는 지우지 않음
        public static bool SafeTempRoot(string dir)
        {
            try
            {
                string d = Path.GetFullPath(dir).TrimEnd('\\'), prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
                string want = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");
                if (!string.Equals(d, want, StringComparison.OrdinalIgnoreCase)) return false;                       // 기본 위치(내 프로필\AppData\Local\Temp)만 허용. TEMP 를 OneDrive 등으로 돌려 둔 경우는 거부
                for (DirectoryInfo di = new DirectoryInfo(d); di != null && di.FullName.TrimEnd('\\').Length > prof.Length; di = di.Parent)
                    if (di.Exists && (di.Attributes & FileAttributes.ReparsePoint) != 0) return false;                // Temp 나 그 위 폴더가 정션·링크면 거부 (다른 드라이브로 옮긴 경우)
                return d.StartsWith(prof + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
        static void CleanTempDir(string dir, DateTime lim, ref long freed, ref int n, int depth)
        {
            if (depth > 6) return;
            try { foreach (string f in Directory.GetFiles(dir)) { try { FileInfo fi = new FileInfo(f); if ((fi.Attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint | FileAttributes.System)) != 0) continue; if (fi.LastWriteTime < lim && fi.LastAccessTime < lim) { long len = fi.Length; fi.Delete(); freed += len; n++; } } catch { } } } catch { }
            try { foreach (string d in Directory.GetDirectories(dir)) { try { if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue; CleanTempDir(d, lim, ref freed, ref n, depth + 1); } catch { } } } catch { }
        }
        static void CleanTemp()
        {
            string dir = Path.GetTempPath();
            if (!SafeTempRoot(dir)) { MessageBox.Show("임시 폴더 위치가 평소와 달라서(" + dir + ") 안전을 위해 정리하지 않았어요.", "PinePulse", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (MessageBox.Show("내 임시 폴더(" + dir + ")에서 하루 넘은 파일을 지울까요?\n쓰는 중인 파일과 읽기 전용 파일은 건드리지 않아요.", "PinePulse — 임시 파일 정리", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate                                                       // 오래 걸려도 창이 멈추지 않게 따로 돌린다
            {
                long freed = 0; int n = 0; CleanTempDir(dir, DateTime.Now.AddDays(-1), ref freed, ref n, 0);
                ui.BeginInvoke(new Action(delegate { MessageBox.Show(n + "개 파일, " + Fmt.Bytes(freed) + " 을(를) 정리했어요.", "PinePulse — 임시 파일 정리", MessageBoxButton.OK, MessageBoxImage.Information); }));
            });
        }

        static string Top(List<ProcRow> l, bool mem)
        {
            if (l == null || l.Count == 0) return null; ProcRow r = l[0];
            return mem ? r.Name + " (" + Fmt.Bytes(r.WorkingSet) + ")" : r.Name + " (" + Fmt.Value(r.CpuPct, Unit.Pct) + ")";
        }

        public static List<Issue> Evaluate(PulseWindow h, Snapshot s)
        {
            List<Issue> res = new List<Issue>(); if (s == null) return res; Sampler sm = h.Sm; string mg = sm.MainGpu();
            double cpu = Avg(h, "cpu", 30), mem = Avg(h, "mem", 20), disk = Avg(h, "disk0", 30), gmem = Avg(h, mg + ".mem", 20), gpu = Avg(h, mg, 20), mhz = Avg(h, "cpu.mhz", 20);
            ProcRow tc = s.TopCpu != null && s.TopCpu.Count > 0 ? s.TopCpu[0] : null, tm = s.TopMem != null && s.TopMem.Count > 0 ? s.TopMem[0] : null;

            if (Has(cpu, 85))
            {
                Issue i = new Issue { Id = "cpu", Level = cpu >= 95 ? 2 : 1, Title = "CPU 가 오래 바빠요 (" + Fmt.Value(cpu, Unit.Pct) + ")" };
                i.Cause = tc != null ? "지금 가장 많이 쓰는 앱: " + Top(s.TopCpu, false) : "원인 앱을 아직 못 찾았어요 (잠시 뒤 다시 확인).";
                i.Advice = "앱이 멈춘 채 CPU 를 잡고 있으면 끝내면 바로 풀려요. 백신 검사·업데이트·동영상 변환처럼 일하는 중이면 끝날 때까지 기다리세요.";
                if (tc != null) { Fix k = KillFix(tc.Name); if (k != null) i.Fixes.Add(k); } i.Fixes.Add(TaskMgr()); res.Add(i);
            }
            if (Has(mem, 88))
            {
                Issue i = new Issue { Id = "mem", Level = mem >= 95 ? 2 : 1, Title = "메모리가 부족해요 (" + Fmt.Value(mem, Unit.Pct) + " 사용)" };
                i.Cause = tm != null ? "메모리를 가장 많이 쓰는 앱: " + Top(s.TopMem, true) : "원인 앱을 아직 못 찾았어요.";
                i.Advice = "쓰지 않는 앱·브라우저 탭을 닫으면 가장 빨리 풀려요. 계속 가득 차면 메모리 증설이나 가상 메모리 확인을 권해요.";
                if (tm != null) { Fix k = KillFix(tm.Name); if (k != null) i.Fixes.Add(k); } i.Fixes.Add(TaskMgr()); res.Add(i);
            }
            if (Has(disk, 95))
            {
                Issue i = new Issue { Id = "disk", Level = 1, Title = "디스크가 계속 100% 근처예요 (" + Fmt.Value(disk, Unit.Pct) + ")", Cause = "Windows 업데이트, 검색 색인, 백신 검사, 백업, 큰 파일 복사가 흔한 원인이에요." };
                i.Advice = "대부분 일이 끝나면 저절로 풀려요. 30분 넘게 계속되면 작업 관리자 → 성능 → 디스크에서 어떤 앱인지 확인하세요 (HDD 면 SSD 교체가 가장 큰 개선).";
                i.Fixes.Add(TaskMgr()); res.Add(i);
            }
            foreach (TileDef t in sm.Catalog)
            {
                if (!t.Id.StartsWith("vol")) continue; double v = Avg(h, t.Id, 10); if (!Has(v, 92)) continue;
                string d = s.Str(t.Id + ".d");
                Issue i = new Issue { Id = t.Id, Level = v >= 97 ? 2 : 1, Title = t.Id.Substring(3) + " 드라이브 공간이 부족해요 (" + Fmt.Value(v, Unit.Pct) + " 사용)", Cause = d ?? "" };
                i.Advice = "공간이 거의 없으면 Windows 가 느려지고 업데이트도 실패해요. 임시 파일 정리 → 저장소 설정의 '임시 파일' → 큰 파일 이동 순서로 해 보세요.";
                i.Fixes.Add(new Fix { Label = "내 임시 파일 정리", Glyph = 0xE74D, Run = CleanTemp }); i.Fixes.Add(OpenFix("저장소 설정 열기", 0xEDA2, "ms-settings:storagesense")); res.Add(i);
            }
            // 온도
            string[][] temps = { new[] { mg + ".temp", "그래픽카드" }, new[] { "disk0.temp", "디스크" }, new[] { "cpu.temp", "CPU" } };
            foreach (string[] tp in temps)
            {
                TileDef t = null; foreach (TileDef x in sm.Catalog) if (x.Id == tp[0]) t = x; if (t == null || double.IsNaN(t.Warn)) continue;
                double v = Avg(h, tp[0], 10); if (!Has(v, t.Warn)) continue; bool load = tp[0] == mg + ".temp" ? Has(gpu, 50) : tp[0] == "cpu.temp" ? Has(cpu, 60) : Has(disk, 50);
                Issue i = new Issue { Id = tp[0], Level = !double.IsNaN(t.Crit) && v >= t.Crit ? 2 : 1, Title = tp[1] + " 온도가 높아요 (" + Fmt.Value(v, Unit.Temp) + ")" };
                i.Cause = load ? "일을 많이 하는 중이라 뜨거워요 (정상 범위일 수 있어요)." : "일을 많이 하지 않는데도 뜨거워요 — 통풍·먼지·주변 온도 문제일 가능성이 커요.";
                i.Advice = "노트북은 받침대로 바닥을 띄우고, 통풍구 먼지를 털고, 전원 모드를 '균형'으로 낮춰 보세요. 계속 위험 온도면 작업을 멈추고 식히세요 (자동 보호가 꺼지기 전에).";
                i.Fixes.Add(OpenFix("전원 모드 설정 열기", 0xE945, "ms-settings:powersleep")); res.Add(i);
            }
            if (Has(gmem, 90)) res.Add(new Issue { Id = "gmem", Level = gmem >= 97 ? 2 : 1, Title = "그래픽 메모리가 가득 차요 (" + Fmt.Value(gmem, Unit.Pct) + ")", Cause = "게임·영상 편집·브라우저 하드웨어 가속 등이 쓰고 있어요.", Advice = "그래픽 옵션(텍스처 품질·해상도)을 낮추거나 GPU 를 쓰는 다른 앱을 닫으세요." });
            // 발열·전력 제한 의심: CPU 가 바쁜데 클럭이 기본의 65% 아래
            if (Has(cpu, 70) && !double.IsNaN(mhz) && sm.BaseMHz > 0 && mhz < sm.BaseMHz * 0.65)
            {
                Issue i = new Issue { Id = "throttle", Level = 1, Title = "CPU 속도가 제한되는 것 같아요 (" + Fmt.Value(mhz, Unit.MHz) + ")", Cause = "부하가 높은데 클럭이 기본(" + Fmt.Value(sm.BaseMHz, Unit.MHz) + ")보다 많이 낮아요. 발열·전력 제한이나 절전 모드일 수 있어요." };
                i.Advice = "전원 어댑터를 꽂고, 전원 모드를 '최고 성능'으로 올리고, 통풍을 확인하세요."; i.Fixes.Add(OpenFix("전원 모드 설정 열기", 0xE945, "ms-settings:powersleep")); res.Add(i);
            }
            double bat = Avg(h, "bat", 6);
            if (!double.IsNaN(bat) && bat <= 20 && SystemParameters.PowerLineStatus == PowerLineStatus.Offline)
            {
                Issue i = new Issue { Id = "bat", Level = bat <= 10 ? 2 : 1, Title = "배터리가 얼마 안 남았어요 (" + Fmt.Value(bat, Unit.Pct) + ")", Cause = tc != null ? "전력을 많이 쓰는 앱: " + Top(s.TopCpu, false) : "" };
                i.Advice = "충전기를 연결하세요. 연결이 어렵다면 화면 밝기를 낮추고 절전 모드를 켜세요."; i.Fixes.Add(OpenFix("절전 설정 열기", 0xE83F, "ms-settings:batterysaver"));
                if (tc != null) { Fix k = KillFix(tc.Name); if (k != null) i.Fixes.Add(k); } res.Add(i);
            }
            res.Sort(delegate(Issue a, Issue b) { return b.Level.CompareTo(a.Level); });
            return res;
        }
    }

    // 진단 창: 열려 있는 동안 2초마다 다시 계산해 그린다
    class DoctorWin
    {
        public static DoctorWin Current; Window win; StackPanel list; PulseWindow pw; DispatcherTimer tm;
        public static void Open(PulseWindow p) { if (Current != null) { Current.win.Activate(); return; } Current = new DoctorWin(p); Current.win.Show(); }
        DoctorWin(PulseWindow p)
        {
            pw = p; Grid body; win = Ui.Frame("문제 진단", 540, 560, out body); list = new StackPanel { Margin = new Thickness(18, 8, 18, 16) };
            body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
            win.Closed += delegate { Current = null; tm.Stop(); }; tm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; tm.Tick += delegate { Refresh(); }; tm.Start(); Refresh();
        }
        string sig;
        void Refresh()
        {
            List<Issue> l = pw.Issues; string s = ""; foreach (Issue i in l) s += i.Id + i.Level + i.Title + i.Cause + "|"; if (s == sig) return; sig = s;     // 바뀐 게 없으면 다시 그리지 않음 (버튼 누르는 중 사라짐 방지)
            list.Children.Clear();
            if (!pw.St_.Doctor) { list.Children.Add(Ui.T("진단이 꺼져 있어요. 설정 → 동작에서 켤 수 있어요.", 13, Ui.Sub)); return; }
            if (l.Count == 0)
            {
                StackPanel ok = new StackPanel { Margin = new Thickness(0, 40, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
                TextBlock g = Ui.G(0xE73E, 40, Ui.Accent); g.HorizontalAlignment = HorizontalAlignment.Center; ok.Children.Add(g);
                TextBlock t = Ui.T("지금은 문제가 없어요", 16, Ui.Text, true); t.Margin = new Thickness(0, 14, 0, 6); t.HorizontalAlignment = HorizontalAlignment.Center; ok.Children.Add(t);
                TextBlock d = Ui.T("CPU·메모리·디스크·온도·배터리를 계속 지켜보고 있어요.\n문제가 생기면 원인과 해결 방법을 여기 알려 드려요.", 12.5, Ui.Sub); d.TextAlignment = TextAlignment.Center; ok.Children.Add(d); list.Children.Add(ok); return;
            }
            foreach (Issue i in l)
            {
                Color c = i.Level == 2 ? pw.Th_.Crit : pw.Th_.Warn; StackPanel sp = new StackPanel();
                StackPanel head = new StackPanel { Orientation = Orientation.Horizontal }; TextBlock gl = Ui.G(i.Level == 2 ? 0xEA39 : 0xE7BA, 15, c); gl.Margin = new Thickness(0, 2, 8, 0); head.Children.Add(gl);
                head.Children.Add(Ui.T((i.Level == 2 ? "위험 · " : "주의 · ") + i.Title, 13.5, Ui.Text, true)); sp.Children.Add(head);
                if (i.Cause.Length > 0) { sp.Children.Add(Lab("원인", i.Cause)); }
                sp.Children.Add(Lab("해결", i.Advice));
                if (i.Fixes.Count > 0) { WrapPanel w = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; foreach (Fix f in i.Fixes) { Fix ff = f; Border b = Ui.Btn(f.Label, f.Glyph, f.Danger ? 2 : 0, delegate { ff.Run(); }); b.Margin = new Thickness(0, 0, 8, 6); w.Children.Add(b); } sp.Children.Add(w); }
                Border box = Ui.Box(sp, 14); box.BorderBrush = Ui.B(i.Level == 2 ? c : Ui.Line); box.BorderThickness = new Thickness(i.Level == 2 ? 2 : 1); list.Children.Add(box);
            }
            TextBlock foot = Ui.T("끝내기·정리는 누를 때마다 확인을 받아요. 관리자 권한이나 시스템 설정 변경은 하지 않아요.", 11.5, Ui.Dim); foot.TextWrapping = TextWrapping.Wrap; foot.Margin = new Thickness(2, 0, 0, 0); list.Children.Add(foot);
        }
        static StackPanel Lab(string k, string v)
        {
            StackPanel r = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(23, 6, 0, 0) }; TextBlock a = Ui.T(k, 12, Ui.Dim, true); a.Width = 34; a.VerticalAlignment = VerticalAlignment.Top; r.Children.Add(a);
            TextBlock b = Ui.T(v, 12.5, Ui.Sub); b.TextWrapping = TextWrapping.Wrap; b.MaxWidth = 410; r.Children.Add(b); return r;
        }
    }
}
