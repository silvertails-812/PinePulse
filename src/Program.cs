using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// 4.8 대상이라고 알려 줘야 WPF 가 모니터별 DPI 변경(PerMonitorV2)을 따른다 (없으면 옛 동작: 다른 배율 모니터에서 흐림)
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

// PinePulse — 시작점 + 검증용 명령 (/test, /shot, /ui, /perf, /probe, /makeico)
namespace PinePulse
{
    static class Program
    {
        static Dictionary<string, string> A = new Dictionary<string, string>();
        static string Arg(string k, string d) { string v; return A.TryGetValue(k, out v) ? v : d; }
        public static int PointsOverride = 0, Exp = 0;

        [STAThread]
        static int Main(string[] args)
        {
            DllGuard.Apply();
            if (IntPtr.Size != 8) { System.Windows.Forms.MessageBox.Show("PinePulse 는 64비트 Windows 에서만 동작해요.", "PinePulse"); return 1; }          // 프로세스 목록·카운터 구조 오프셋이 64비트 기준                                                  // 무엇보다 먼저: DLL 검색을 System32 로 제한
            for (int i = 0; i < args.Length; i++) { if (!args[i].StartsWith("/")) continue; string k = args[i].Substring(1); string v = (i + 1 < args.Length && !args[i + 1].StartsWith("/")) ? args[++i] : "1"; A[k] = v; }
            if (A.ContainsKey("cfg")) Settings.Dir = Path.GetFullPath(A["cfg"]);
            bool tool = A.ContainsKey("test") || A.ContainsKey("shot") || A.ContainsKey("ui") || A.ContainsKey("perf") || A.ContainsKey("probe") || A.ContainsKey("makeico");
            bool created; System.Threading.Mutex mx = new System.Threading.Mutex(true, tool ? "PinePulseTool" + Guid.NewGuid() : "PinePulseSingleton", out created);
            if (!created) return 0;
            Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Ui.InstallStyles(app);
            int code = 0;
            app.Startup += delegate
            {
                try
                {
                    if (A.ContainsKey("makeico")) { MakeIco(A["makeico"]); app.Shutdown(); return; }
                    Sampler sm = new Sampler(); sm.Discover();
                    if (A.ContainsKey("probe")) { Probe(sm, A["probe"]); app.Shutdown(); return; }
                    if (A.ContainsKey("test")) { code = Tests.Run(sm, A["test"]); app.Shutdown(); return; }
                    Settings st = Settings.Load();
                    if (A.ContainsKey("theme")) st.Theme = int.Parse(A["theme"]); if (A.ContainsKey("density")) st.Density = int.Parse(A["density"]); if (A.ContainsKey("cols")) st.Cols = int.Parse(A["cols"]);
                    if (A.ContainsKey("tiles")) { st.TilesSet = true; st.Tiles = new List<string>(A["tiles"].Split(',')); }
                    if (A.ContainsKey("exp")) Exp = int.Parse(A["exp"]); if (A.ContainsKey("smooth")) st.Smooth = int.Parse(A["smooth"]); if (A.ContainsKey("header")) st.Header = A["header"] == "1";
                    if (A.ContainsKey("shot") || A.ContainsKey("ui")) { st.Interval = 100; PointsOverride = 62; }
                    st.Clamp(); sm.IntervalMs = st.Interval; sm.NvmlWakeOk = st.NvmlWake;
                    // 소프트웨어 그리기가 기본: 이 작은 창에선 GPU 방식과 CPU 비용이 같고(측정), 노트북 하이브리드 GPU 에서
                    // GPU 방식이 멈춰 창이 빈 채로 남는 경우가 있었다 (12-13 실기기). /gpu 로 GPU 방식 시험 가능
                    if (!A.ContainsKey("gpu")) System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                    PulseWindow w = new PulseWindow(st, sm, tool);
                    if (A.ContainsKey("w")) { w.Width = double.Parse(A["w"]); }
                    if (A.ContainsKey("shot") || A.ContainsKey("ui")) { w.Left = -20000; w.Top = 100; }
                    w.Show(); sm.Start();
                    if (A.ContainsKey("shot")) Later(int.Parse(Arg("wait", "6800")), delegate { Shot(w.RootEl, A["shot"]); if (A.ContainsKey("dbg")) File.WriteAllText(A["dbg"], w.DebugSizes()); app.Shutdown(); });
                    else if (A.ContainsKey("ui")) Later(2500, delegate { ShotUi(w, A["ui"], Arg("out", "ui.png"), app); });
                    else if (A.ContainsKey("perf")) Later(1500, delegate { Perf(w, sm, A["perf"], double.Parse(Arg("secs", "8"))); });
                }
                catch (Exception ex) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "PinePulse-error.txt"), ex.ToString()); if (tool) { Console.Error.WriteLine(ex); code = 2; app.Shutdown(); } else throw; }
            };
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                try { Directory.CreateDirectory(Settings.Dir); string lg = Path.Combine(Settings.Dir, "error.log"); if (File.Exists(lg) && new FileInfo(lg).Length > 256 * 1024) File.Delete(lg); File.AppendAllText(Path.Combine(Settings.Dir, "error.log"), DateTime.Now + "\r\n" + e.Exception + "\r\n\r\n"); } catch { }
                e.Handled = true; if (tool) { code = 3; app.Shutdown(); }
            };
            app.Run(); GC.KeepAlive(mx); return code;
        }
        public static void Later(int ms, Action a) { DispatcherTimer d = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; d.Tick += delegate { d.Stop(); a(); }; d.Start(); }

        public static void Shot(FrameworkElement el, string path)
        {
            el.UpdateLayout(); int w = (int)Math.Ceiling(el.ActualWidth), h = (int)Math.Ceiling(el.ActualHeight);
            RenderTargetBitmap rtb = new RenderTargetBitmap(w * 2, h * 2, 192, 192, PixelFormats.Pbgra32); rtb.Render(el);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            PngBitmapEncoder enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb)); using (FileStream fs = File.Create(path)) enc.Save(fs);
        }
        static void ShotUi(PulseWindow w, string name, string outPath, Application app)
        {
            if (name.StartsWith("doctor"))
            {   // 가짜 문제를 넣어 진단 창 모양을 확인 (name: doctor = 문제 있음, doctor0 = 문제 없음)
                if (name == "doctor") w.Issues = Tests.FakeIssues();
                DoctorWin.Open(w); Window dw = (Window)typeof(DoctorWin).GetField("win", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(DoctorWin.Current); dw.Left = -20000;
                Later(700, delegate { Shot((FrameworkElement)dw.Content, outPath); app.Shutdown(); }); return;
            }
            int tab = name.StartsWith("settings") ? int.Parse(name.Substring(8)) : 0;
            SettingsWin.Open(w, tab); Window win = SettingsWin.Current.Win; win.Left = -20000;
            Later(tab == 3 ? 2600 : 700, delegate { Shot((FrameworkElement)win.Content, outPath); app.Shutdown(); });
        }

        // 이 PC 에서 무엇을 찾았는지 + 표본 하나
        static void Probe(Sampler sm, string path)
        {
            StringBuilder sb = new StringBuilder(); sb.AppendLine("CPU " + sm.CpuName + " cores " + sm.Cores + " base " + sm.BaseMHz + "MHz  nvml " + Nvml.Ok + " helper " + sm.HelperFound);
            foreach (TileDef t in sm.Catalog) sb.AppendLine(string.Format("{0,-18} {1,-8} {2,-6} {3}{4}", t.Id, t.Group, t.Kind, t.Title, t.DefaultOn ? "  [기본]" : ""));
            sm.Want = new HashSet<string>(); foreach (TileDef t in sm.Catalog) sm.Want.Add(t.Id);
            sm.SampleOnce(); System.Threading.Thread.Sleep(300); Stopwatch w = Stopwatch.StartNew(); Snapshot s = sm.SampleOnce(); double ms = w.Elapsed.TotalMilliseconds;
            w.Restart(); for (int i = 0; i < 10; i++) { System.Threading.Thread.Sleep(30); sm.SampleOnce(); } double avg = w.Elapsed.TotalMilliseconds / 10 - 30;
            foreach (string[] set in new[] { new[] { "cpu" }, new[] { "cpu", "mem", "net", "disk0" }, new[] { "cpu", "gpu0" }, new[] { "cpu", "top.cpu" }, new[] { "cpu", "bat" }, new[] { "cpu", "gpu0.temp" } })
            {
                sm.Want = new HashSet<string>(set); sm.SampleNormal(); double best = 1e9, sum = 0;
                for (int i = 0; i < 8; i++) { System.Threading.Thread.Sleep(260); Stopwatch q = Stopwatch.StartNew(); sm.SampleNormal(); double e = q.Elapsed.TotalMilliseconds; sum += e; best = Math.Min(best, e); }
                sb.AppendLine("cost " + string.Join("+", set) + ": avg " + (sum / 8).ToString("0.0") + "ms min " + best.ToString("0.0") + "ms  " + sm.GpuCost);
            }
            sb.AppendLine("--- sample (all) " + ms.ToString("0.0") + "ms, avg " + avg.ToString("0.0") + "ms");
            List<string> keys = new List<string>(s.V.Keys); keys.Sort(); foreach (string k in keys) sb.AppendLine(k + " = " + s.V[k].ToString("0.##"));
            foreach (KeyValuePair<string, string> kv in s.S) sb.AppendLine(kv.Key + " : " + kv.Value);
            if (s.TopCpu != null) foreach (ProcRow r in s.TopCpu) sb.AppendLine("topcpu " + r.Name + " " + r.CpuPct.ToString("0.0") + "%");
            if (s.TopMem != null) foreach (ProcRow r in s.TopMem) sb.AppendLine("topmem " + r.Name + " " + Fmt.Bytes(r.WorkingSet));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        // 실제 화면에 띄워 프레임 간격·CPU·표본 비용을 잰다
        static void Perf(PulseWindow w, Sampler sm, string path, double secs)
        {
            List<double> gaps = new List<double>(); Stopwatch sw = Stopwatch.StartNew(); double lastT = -1; int f0 = w.FrameCount;
            Process me = Process.GetCurrentProcess(); TimeSpan c0 = me.TotalProcessorTime; int g0 = GC.CollectionCount(0);
            EventHandler h = null; h = delegate { if (w.FrameCount == f0) return; f0 = w.FrameCount; double t = sw.Elapsed.TotalMilliseconds; if (lastT >= 0) gaps.Add(t - lastT); lastT = t; };
            CompositionTarget.Rendering += h;
            Later((int)(secs * 1000), delegate
            {
                CompositionTarget.Rendering -= h; me.Refresh(); double cpu = (me.TotalProcessorTime - c0).TotalSeconds / sw.Elapsed.TotalSeconds * 100;
                gaps.Sort(); double p50 = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0, p95 = gaps.Count > 0 ? gaps[(int)(gaps.Count * 0.95)] : 0; double expect = 1000.0 / w.RefreshHz * w.FrameEvery; int hitch = 0; foreach (double g in gaps) if (g > expect * 1.5 + 2) hitch++;
                double target = w.St.Smooth == 1 ? Math.Round(w.AutoFps) : w.St.Smooth == 2 ? 60 : 0;
                string o = "frames " + gaps.Count + " fps " + (gaps.Count / secs).ToString("0.0") + " (target " + (target > 0 ? target.ToString() : "refresh") + ")\r\n"
                    + "gap p50 " + p50.ToString("0.0") + "ms p95 " + p95.ToString("0.0") + "ms expect " + expect.ToString("0.0") + "ms refresh " + w.RefreshHz.ToString("0") + "Hz hitches >1.5x " + hitch + " (" + (gaps.Count > 0 ? hitch * 100.0 / gaps.Count : 0).ToString("0.0") + "%)\r\n"
                    + "cpu onecore " + cpu.ToString("0.00") + "% total " + (cpu / Environment.ProcessorCount).ToString("0.00") + "%\r\n"
                    + "sampler avg " + sm.AvgCostMs.ToString("0.0") + "ms gen0 " + (GC.CollectionCount(0) - g0) + " tiles " + w.Views.Count + " tier " + (RenderCapability.Tier >> 16) + "\r\n";
                File.WriteAllText(path, o, Encoding.UTF8); Application.Current.Shutdown();
            });
        }

        static void MakeIco(string path)
        {
            int[] sizes = { 256, 48, 32, 16 }; List<byte[]> pngs = new List<byte[]>();
            foreach (int s in sizes)
            {
                BitmapSource b = s == 256 ? Brand.Logo(256) : (BitmapSource)new TransformedBitmap(Brand.Logo(256), new ScaleTransform(s / 256.0, s / 256.0));
                PngBitmapEncoder e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); MemoryStream ms = new MemoryStream(); e.Save(ms); pngs.Add(ms.ToArray());
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length); int off = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++) { w.Write((byte)(sizes[i] % 256)); w.Write((byte)(sizes[i] % 256)); w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32); w.Write(pngs[i].Length); w.Write(off); off += pngs[i].Length; }
                foreach (byte[] p in pngs) w.Write(p);
            }
        }
    }

    static class Tests
    {
        static StringBuilder sb; static int fails;
        static void Check(string name, bool ok, string info) { sb.AppendLine((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(info) ? "" : "  — " + info)); if (!ok) fails++; }
        public static int Run(Sampler sm, string outPath)
        {
            sb = new StringBuilder(); fails = 0;
            try { Body(sm); } catch (Exception ex) { Check("예외 없이 끝남", false, ex.ToString()); }
            sb.AppendLine(fails == 0 ? "ALL PASS" : fails + " FAIL"); File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8); return fails == 0 ? 0 : 1;
        }
        static bool Has(Sampler sm, string id) { foreach (TileDef t in sm.Catalog) if (t.Id == id) return true; return false; }
        public static List<Issue> FakeIssues()
        {
            Issue a = new Issue { Id = "cpu", Level = 2, Title = "CPU 가 오래 바빠요 (97%)", Cause = "지금 가장 많이 쓰는 앱: chrome (70%)", Advice = "앱이 멈춘 채 CPU 를 잡고 있으면 끝내면 바로 풀려요. 일하는 중이면 기다리세요." };
            a.Fixes.Add(new Fix { Label = "'chrome' 끝내기", Glyph = 0xE711, Danger = true, Run = delegate { } }); a.Fixes.Add(new Fix { Label = "작업 관리자 열기", Glyph = 0xE9D9, Run = delegate { } });
            Issue b = new Issue { Id = "C:", Level = 1, Title = "C: 드라이브 공간이 부족해요 (93% 사용)", Cause = "412 GB / 446 GB · 남음 34 GB", Advice = "임시 파일 정리 → 저장소 설정 → 큰 파일 이동 순서로 해 보세요." };
            b.Fixes.Add(new Fix { Label = "내 임시 파일 정리", Glyph = 0xE74D, Run = delegate { } }); b.Fixes.Add(new Fix { Label = "저장소 설정 열기", Glyph = 0xEDA2, Run = delegate { } });
            return new List<Issue> { a, b };
        }
        static void Body(Sampler sm)
        {
            // 카탈로그
            Check("카탈로그 20개 이상", sm.Catalog.Count >= 20, sm.Catalog.Count + "개");
            Check("기본 항목 (cpu·cores·mem·net)", Has(sm, "cpu") && Has(sm, "cores") && Has(sm, "mem") && Has(sm, "net"), null);
            HashSet<string> ids = new HashSet<string>(); bool dup = false; foreach (TileDef t in sm.Catalog) { if (!ids.Add(t.Id)) dup = true; } Check("항목 id 중복 없음", !dup, null);
            int defaults = 0; foreach (TileDef t in sm.Catalog) if (t.DefaultOn) defaults++; Check("처음 켜지는 항목 4~12개", defaults >= 4 && defaults <= 12, defaults + "개");
            // 표본
            sm.Want = new HashSet<string>(ids); sm.SampleOnce(); System.Threading.Thread.Sleep(300); Stopwatch w = Stopwatch.StartNew(); Snapshot s = sm.SampleOnce(); double ms = w.Elapsed.TotalMilliseconds;
            Check("CPU 0~100", s.Get("cpu") >= 0 && s.Get("cpu") <= 100, s.Get("cpu").ToString("0.0"));
            Check("메모리 1~100", s.Get("mem") > 1 && s.Get("mem") <= 100, s.Get("mem").ToString("0.0"));
            int cores = 0; for (int i = 0; i < 256; i++) if (!double.IsNaN(s.Get("core" + i))) cores++; Check("코어 수 = 논리 프로세서", cores == sm.Cores && cores == Environment.ProcessorCount, cores + " / " + Environment.ProcessorCount);
            Check("네트워크 값 0 이상", s.Get("net.r") >= 0 && s.Get("net.s") >= 0, null);
            Check("CPU 클럭 100MHz 이상", s.Get("cpu.mhz") > 100, s.Get("cpu.mhz").ToString("0"));
            Check("프로세스 수 > 20", s.Get("sys.procs") > 20, null);
            Check("모든 항목을 재도 표본 하나 120ms 이하", ms < 120, ms.ToString("0.0") + "ms");
            System.Threading.Thread.Sleep(2100); s = sm.SampleOnce();
            Check("CPU 많이 쓰는 앱 목록", s.TopCpu != null && s.TopCpu.Count > 0, s.TopCpu == null ? "" : s.TopCpu.Count + "개, 1위 " + (s.TopCpu.Count > 0 ? s.TopCpu[0].Name : ""));
            foreach (TileDef t in sm.Catalog) if (t.Unit == Unit.Temp && !t.NeedsHelper) { double v = s.Get(t.KeyA); Check("온도 범위 " + t.Id, double.IsNaN(v) || (v > 0 && v < 125), double.IsNaN(v) ? "읽지 않음(절전 등)" : v.ToString("0") + "°C"); }
            // 글자
            Check("형식 %", Fmt.Value(42.4, Unit.Pct) == "42%" && Fmt.Value(3.25, Unit.Pct) == "3.3%", Fmt.Value(3.25, Unit.Pct));
            Check("형식 GHz", Fmt.Value(3420, Unit.MHz) == "3.42 GHz", Fmt.Value(3420, Unit.MHz));
            Check("형식 Mbps", Fmt.Value(125000, Unit.Bits) == "1.0 Mbps", Fmt.Value(125000, Unit.Bits));
            Check("형식 GB", Fmt.Bytes(8.5 * (1L << 30)) == "8.5 GB", Fmt.Bytes(8.5 * (1L << 30)));
            Check("값 없음은 —", Fmt.Value(double.NaN, Unit.Temp) == "—", null);
            Check("눈금 최댓값", Draw.Nice(73) == 100 && Draw.Nice(1.7) == 2 && Draw.Nice(3.1) == 5, null);
            // 링
            Ring r = new Ring(4); for (int i = 1; i <= 10; i++) r.Add(i); Check("링 버퍼", r.Count == 4 && r.Last(0) == 10 && r[0] == 7, null);
            // 설정 저장
            Settings st = new Settings(); st.Tiles = new List<string> { "cpu", "mem" }; st.TilesSet = true; st.Theme = 4; st.Density = 2; st.X = 123.5; st.Save();
            Settings st2 = Settings.Load(); Check("설정 저장·읽기", st2.Theme == 4 && st2.Density == 2 && st2.Tiles.Count == 2 && st2.Tiles[1] == "mem" && Math.Abs(st2.X - 123.5) < 0.01, null);
            // 테마
            bool hues = true; for (int i = 0; i < Theme.Names.Length; i++) if (Theme.Get(i).Hues.Length < 8) hues = false; Check("테마 8종 색 8개씩", hues && Theme.Names.Length == 8, null);
            int res = Theme.Resolve(0); Check("PineDock 테마 따라가기", res >= 1 && res <= 7, Theme.Get(res).Name);
            // 배치
            Settings ls = new Settings(); ls.TilesSet = true; ls.Tiles = new List<string> { "cpu", "mem", "net", "cores", "disk0", "top.cpu" }; ls.Cols = 0; ls.Density = 1;
            PulseWindow pw = new PulseWindow(ls, sm, true); pw.Left = -20000; pw.Show();
            pw.Width = 2 * 206 + 6 + 28; pw.Relayout(false); int c2 = pw.ColsNow; double h2 = pw.Height;
            pw.Width = 3 * 206 + 12 + 28; pw.Relayout(false); int c3 = pw.ColsNow; double h3 = pw.Height;
            Check("자동 배치: 폭에 맞춰 열 수", c2 == 2 && c3 == 3, c2 + "열 → " + c3 + "열");
            Check("자동 배치: 열이 늘면 높이가 줄어듦", h3 < h2 && pw.MaxHeight == pw.Height, h2.ToString("0") + " → " + h3.ToString("0"));
            ls.Cols = 9; pw.Relayout(true); Check("한 줄 배치", pw.ColsNow == pw.Views.Count, pw.ColsNow + "열");
            ls.Cols = 1; ls.Density = 0; pw.BuildTiles(); pw.Relayout(true); Check("1열 작게: 타일 높이 44", pw.Views.Count > 0 && Math.Abs(pw.Views[0].PrefHeight - 44) < 0.1 && pw.ColsNow == 1, null);
            ls.Tiles.Clear(); pw.BuildTiles(); Check("항목 0개여도 창이 남음", pw.Height >= 60, null);
            // ── 숨겨 둔 사이 표본이 와도 안 터지고, 다시 보이면 그려짐 ──
            ls.Tiles = new List<string> { "cpu", "mem" }; pw.BuildTiles(); pw.Hide(); Snapshot hs = sm.SampleOnce(); bool hideOk = true;
            try { pw.OnSample(hs); pw.OnSample(hs); pw.Show(); pw.OnSample(hs); } catch (Exception ex) { hideOk = false; Console.Error.WriteLine(ex); }
            Check("숨겼다 다시 보여도 안 터짐", hideOk && pw.IsVisible, null);
            // ── 진단: 가짜 기록을 넣어 규칙이 맞게 반응하는지 ──
            Check("진단: 시스템 프로세스는 끝내기 금지", !Doctor.CanKill("explorer") && !Doctor.CanKill("svchost") && !Doctor.CanKill("MsMpEng") && !Doctor.CanKill("PinePulse") && Doctor.CanKill("chrome"), null);
            Snapshot fs = new Snapshot(); fs.TopCpu = new List<ProcRow> { new ProcRow { Name = "chrome", CpuPct = 70 } }; fs.TopMem = new List<ProcRow> { new ProcRow { Name = "svchost", WorkingSet = 3L << 30 } };
            Check("진단: 임시 폴더 안전 검사", Doctor.SafeTempRoot(Path.GetTempPath()) && !Doctor.SafeTempRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) && !Doctor.SafeTempRoot("C:\\Windows\\Temp") && !Doctor.SafeTempRoot("C:\\"), Path.GetTempPath());
            Check("진단: 주 GPU 기준으로 키를 정함", Array.IndexOf(Doctor.NeededKeys(sm, true), sm.MainGpu() + ".mem") >= 0 && Array.IndexOf(Doctor.NeededKeys(sm, false), "mem") >= 0, sm.MainGpu());
            { string mg = sm.MainGpu(); HashSet<string> w0 = sm.Want, l0 = sm.WantLow; sm.Want = new HashSet<string> { "cpu" }; sm.WantLow = new HashSet<string> { "top.cpu", mg, mg + ".mem" };
              sm.SampleNormal(); Snapshot lo = sm.SampleNormal(); sm.Want = w0; sm.WantLow = l0;
              Check("진단: 타일이 꺼져 있어도 느린 주기로 GPU·프로세스 값을 얻음", lo.V.ContainsKey(mg) && lo.TopCpu != null && lo.TopCpu.Count > 0, lo.V.ContainsKey(mg) ? "top " + (lo.TopCpu == null ? 0 : lo.TopCpu.Count) : "gpu 없음"); }
            Check("진단: 평온하면 문제 없음", Doctor.Evaluate(pw, fs).Count == 0, null);
            pw.Feed("cpu", 97, 200); pw.Feed("mem", 93, 200);
            List<Issue> iss = Doctor.Evaluate(pw, fs); Issue ic = iss.Find(delegate(Issue x) { return x.Id == "cpu"; }), im = iss.Find(delegate(Issue x) { return x.Id == "mem"; });
            Check("진단: CPU 오래 높으면 위험 + 원인 앱 + 끝내기", ic != null && ic.Level == 2 && ic.Cause.Contains("chrome") && ic.Fixes.Exists(delegate(Fix f) { return f.Danger; }), ic == null ? "없음" : ic.Title);
            Check("진단: 시스템 프로세스가 원인이면 끝내기 버튼 없음", im != null && !im.Fixes.Exists(delegate(Fix f) { return f.Danger; }) && im.Cause.Contains("svchost"), null);
            pw.Close();
        }
    }
}
