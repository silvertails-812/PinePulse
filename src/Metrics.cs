using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

// 무엇을 잴 수 있는지(카탈로그)와, 백그라운드에서 재는 쪽(Sampler)
namespace PinePulse
{
    enum Unit { Pct, Bps, Bits, Bytes, Temp, MHz, Watt, Count, PerSec, Ms, Rpm }
    enum Kind { Line, Dual, Cores, ProcCpu, ProcMem, Text }

    class TileDef
    {
        public string Id, Group, Title, Note; public int Glyph, Hue; public Kind Kind = Kind.Line; public Unit Unit = Unit.Pct;
        public string KeyA, KeyB, LabelA, LabelB, DetailKey; public double Max = 100, Floor = 0, Warn = double.NaN, Crit = double.NaN; public bool DefaultOn, NeedsHelper;
        public string[] CoreKeys;
        public TileDef(string id, string group, int hue, int glyph, string title) { Id = id; Group = group; Hue = hue; Glyph = glyph; Title = title; KeyA = id; DetailKey = id + ".d"; }
    }

    // 표본 하나: 키 → 값 (+설명 글자). 만든 뒤에는 바꾸지 않는다 (스레드 사이 안전)
    class Snapshot
    {
        public double T;                                   // Stopwatch 초
        public Dictionary<string, double> V = new Dictionary<string, double>(160);
        public Dictionary<string, string> S = new Dictionary<string, string>(64);
        public List<ProcRow> TopCpu, TopMem;
        public double Get(string k) { double v; return k != null && V.TryGetValue(k, out v) ? v : double.NaN; }
        public string Str(string k) { string v; return k != null && S.TryGetValue(k, out v) ? v : null; }
    }

    static class Fmt
    {
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        public static bool Fahrenheit;
        static string N(double v, int d) { return v.ToString(d == 0 ? "0" : d == 1 ? "0.0" : "0.00", Inv); }
        public static string Bytes(double b)
        {
            if (double.IsNaN(b)) return "—"; double a = Math.Abs(b);
            if (a >= 1L << 40) return N(b / (1L << 40), 2) + " TB"; if (a >= 1L << 30) return N(b / (1L << 30), a >= 100.0 * (1L << 30) ? 0 : 1) + " GB";
            if (a >= 1 << 20) return N(b / (1 << 20), a >= 100.0 * (1 << 20) ? 0 : 1) + " MB"; if (a >= 1 << 10) return N(b / 1024, 0) + " KB"; return N(b, 0) + " B";
        }
        public static string Value(double v, Unit u)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "—";
            switch (u)
            {
                case Unit.Pct: return N(v, v < 10 && v > 0.05 ? 1 : 0) + "%";
                case Unit.Bps: return Bytes(v) + "/s";
                case Unit.Bits:
                    { double b = v * 8; if (b >= 1e9) return N(b / 1e9, 2) + " Gbps"; if (b >= 1e6) return N(b / 1e6, b >= 1e8 ? 0 : 1) + " Mbps"; if (b >= 1e3) return N(b / 1e3, 0) + " Kbps"; return N(b, 0) + " bps"; }
                case Unit.Bytes: return Bytes(v);
                case Unit.Temp: return Fahrenheit ? N(v * 9 / 5 + 32, 0) + "°F" : N(v, 0) + "°C";
                case Unit.MHz: return v >= 1000 ? N(v / 1000, 2) + " GHz" : N(v, 0) + " MHz";
                case Unit.Watt: return N(v, Math.Abs(v) >= 100 ? 0 : 1) + " W";
                case Unit.Count: return v.ToString("#,0", Inv);
                case Unit.PerSec: return (v >= 1e6 ? N(v / 1e6, 1) + "M" : v >= 1e4 ? N(v / 1e3, 0) + "K" : v >= 1e3 ? N(v / 1e3, 1) + "K" : N(v, 0)) + "/s";
                case Unit.Ms: return N(v, v < 10 ? 1 : 0) + " ms";
                case Unit.Rpm: return N(v, 0) + " RPM";
            }
            return N(v, 1);
        }
        // 작게 모드용 짧은 값: 12.3M / 340K (단위 글자 없이)
        public static string Short(double v, Unit u)
        {
            if (double.IsNaN(v)) return "—"; if (u == Unit.Bits) v *= 8; else if (u != Unit.Bps) return Value(v, u);
            double k = u == Unit.Bits ? 1000 : 1024;
            if (v >= k * k * k) return N(v / (k * k * k), 1) + "G"; if (v >= k * k) return N(v / (k * k), v >= 100 * k * k ? 0 : 1) + "M"; if (v >= k) return N(v / k, 0) + "K"; return N(v, 0);
        }
        public static string Span(double sec)
        {
            long s = (long)sec; long d = s / 86400, h = s % 86400 / 3600, m = s % 3600 / 60;
            return d > 0 ? d + "일 " + h + "시간 " + m + "분" : h > 0 ? h + "시간 " + m + "분" : m + "분 " + s % 60 + "초";
        }
    }

    class Sampler
    {
        public List<TileDef> Catalog = new List<TileDef>();
        public string CpuName = "CPU"; public int Cores = Environment.ProcessorCount; public double BaseMHz;
        public volatile int IntervalMs = 250;
        public volatile bool NvmlWakeOk = false;              // false: 쉬고 있는 외장 GPU 를 깨우지 않는다 (노트북 배터리)
        public volatile HashSet<string> Want = new HashSet<string>();
        public event Action<Snapshot> Sampled;
        public double LastCostMs, AvgCostMs; public string GpuCost = "";                    // 표본 하나 재는 데 걸린 시간 (성능 점검용)

        Pdh q; IntPtr cProcUtil, cProcPerf, cProcFreq, cKernel, cQueue, cCtx, cIntr, cSyscall, cFaults, cPages, cPaged, cNonpaged, cDiskIdle, cDiskR, cDiskW, cDiskLat, cNetR, cNetS, cZone;
        Pdh sq, gq; IntPtr cGpuEng, cGpuDed, cGpuShr;
        List<GpuAdapter> gpus = new List<GpuAdapter>(); int[] gpuNv; double[] gpuBusyUntil;
        List<string> disks = new List<string>(); List<string> nets = new List<string>(); List<string> vols = new List<string>(); bool battery; int zones;
        Thread th; volatile bool run; Stopwatch sw = Stopwatch.StartNew();
        Dictionary<string, double> carry = new Dictionary<string, double>(); Dictionary<string, string> carryS = new Dictionary<string, string>();
        List<ProcRow> lastTopCpu = new List<ProcRow>(), lastTopMem = new List<ProcRow>();
        public bool HelperFound; string helperNs;

        public double Now { get { return sw.Elapsed.TotalSeconds; } }

        // ───────── 처음 한 번: 이 PC 에 무엇이 있는지 찾아 타일 카탈로그를 만든다 ─────────
        public void Discover()
        {
            try { using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) { CpuName = ((string)k.GetValue("ProcessorNameString") ?? "CPU").Trim(); BaseMHz = Convert.ToDouble(k.GetValue("~MHz")); } } catch { }
            CpuName = CpuName.Replace("(R)", "").Replace("(TM)", "").Replace(" CPU", "").Replace("13th Gen ", "").Replace("12th Gen ", "").Replace("14th Gen ", "");
            q = new Pdh();
            cProcUtil = q.Add(@"\Processor Information(*)\% Processor Utility"); if (cProcUtil == IntPtr.Zero) cProcUtil = q.Add(@"\Processor Information(*)\% Processor Time");
            cProcPerf = q.Add(@"\Processor Information(_Total)\% Processor Performance"); cProcFreq = q.Add(@"\Processor Information(_Total)\Processor Frequency");
            cKernel = q.Add(@"\Processor Information(_Total)\% Privileged Time"); cIntr = q.Add(@"\Processor Information(_Total)\Interrupts/sec");
            // System 개체는 모으는 데 12ms 나 걸려서(스레드 전체를 셈) 따로 두고, 그 타일이 켜졌을 때만 모은다
            sq = new Pdh(); cQueue = sq.Add(@"\System\Processor Queue Length"); cCtx = sq.Add(@"\System\Context Switches/sec"); cSyscall = sq.Add(@"\System\System Calls/sec");
            cFaults = q.Add(@"\Memory\Page Faults/sec"); cPages = q.Add(@"\Memory\Page Reads/sec"); cPaged = q.Add(@"\Memory\Pool Paged Bytes"); cNonpaged = q.Add(@"\Memory\Pool Nonpaged Bytes");
            cDiskIdle = q.Add(@"\PhysicalDisk(*)\% Idle Time"); cDiskR = q.Add(@"\PhysicalDisk(*)\Disk Read Bytes/sec"); cDiskW = q.Add(@"\PhysicalDisk(*)\Disk Write Bytes/sec"); cDiskLat = q.Add(@"\PhysicalDisk(*)\Avg. Disk sec/Transfer");
            cNetR = q.Add(@"\Network Interface(*)\Bytes Received/sec"); cNetS = q.Add(@"\Network Interface(*)\Bytes Sent/sec"); cZone = q.Add(@"\Thermal Zone Information(*)\High Precision Temperature");
            IntPtr cBw = q.Add(@"\Network Interface(*)\Current Bandwidth");
            q.Collect(); Thread.Sleep(120); q.Collect();
            Dictionary<string, double> d = new Dictionary<string, double>();
            q.Arr(cProcUtil, false, d); List<string> cores = new List<string>();
            foreach (string k in d.Keys) if (!k.Contains("_Total")) cores.Add(k);
            cores.Sort(delegate(string a, string b) { return CoreIdx(a).CompareTo(CoreIdx(b)); }); Cores = Math.Max(1, cores.Count);
            q.Arr(cDiskIdle, false, d); foreach (string k in d.Keys) if (k != "_Total") disks.Add(k); disks.Sort();
            q.Arr(cBw, false, d); foreach (KeyValuePair<string, double> kv in d) if (kv.Value > 0 && NetOk(kv.Key)) nets.Add(kv.Key);
            q.Arr(cZone, false, d); zones = d.Count;
            try { foreach (DriveInfo di in DriveInfo.GetDrives()) if (di.DriveType == DriveType.Fixed && di.IsReady) vols.Add(di.Name.Substring(0, 1)); } catch { }
            Sys.POWER pw; battery = Sys.GetSystemPowerStatus(out pw) && pw.Flag != 128 && pw.Flag != 255;

            gpus = Dxgi.List(); Nvml.Init(); gpuNv = new int[gpus.Count]; gpuBusyUntil = new double[gpus.Count];
            for (int i = 0; i < gpus.Count; i++) { gpuNv[i] = -1; for (int j = 0; j < Nvml.Names.Count; j++) if (gpus[i].Name.IndexOf(Nvml.Names[j].Replace("NVIDIA ", ""), StringComparison.OrdinalIgnoreCase) >= 0 || Nvml.Names[j].IndexOf(gpus[i].Name.Replace("NVIDIA ", ""), StringComparison.OrdinalIgnoreCase) >= 0) gpuNv[i] = j; }
            gq = new Pdh(); cGpuEng = gq.Add(@"\GPU Engine(*)\Utilization Percentage"); cGpuDed = gq.Add(@"\GPU Adapter Memory(*)\Dedicated Usage"); cGpuShr = gq.Add(@"\GPU Adapter Memory(*)\Shared Usage"); gq.Collect();
            FindHelper();
            BuildCatalog(cores);
        }
        public string MainGpu() { foreach (TileDef t in Catalog) if (t.Group == "GPU" && t.DefaultOn && t.Id.IndexOf('.') < 0) return t.Id; return "gpu0"; }
        static int CoreIdx(string inst) { int p = inst.LastIndexOf(','); int v, g = 0; if (p > 0) int.TryParse(inst.Substring(0, p), out g); return int.TryParse(p >= 0 ? inst.Substring(p + 1) : inst, out v) ? g * 256 + v : 999999; }   // "그룹,번호" — 프로세서가 64개를 넘으면 그룹이 둘 이상
        static bool NetOk(string n) { string l = n.ToLowerInvariant(); return !(l.Contains("isatap") || l.Contains("teredo") || l.Contains("loopback") || l.Contains("pseudo") || l.Contains("6to4") || l.Contains("kernel debug")
            || l.Contains("vethernet") || l.Contains("hyper-v") || l.Contains("virtual") || l.Contains("vmware") || l.Contains("vpn") || l.Contains("wireguard") || l.Contains("tailscale") || l.Contains("tap-windows") || l.Contains("openvpn") || l.Contains("wsl")); }   // 가상·터널 어댑터는 물리 어댑터와 같은 트래픽을 한 번 더 세므로 제외
        static string ShortGpu(string n) { return n.Replace("NVIDIA ", "").Replace("GeForce ", "").Replace("Intel(R) ", "Intel ").Replace("AMD ", "").Replace("Radeon(TM) ", "Radeon ").Replace(" Laptop GPU", "").Replace(" Graphics", ""); }
        static string NetName(string n) { string s = n.Replace("[R]", "").Replace("[TM]", "").Replace("  ", " ").Trim(); if (s.Length > 26) s = s.Substring(0, 25) + "…"; return s; }

        // WMI 질의: 2초 안에 안 끝나면 포기(멈춘 도우미 때문에 샘플러가 얼지 않게), 결과 객체는 바로 해제. each 가 false 를 돌려주면 중단
        static void Wmi(string ns, string query, Func<System.Management.ManagementObject, bool> each)
        {
            System.Management.EnumerationOptions o = new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(2), ReturnImmediately = true, Rewindable = false };
            using (System.Management.ManagementObjectSearcher sr = new System.Management.ManagementObjectSearcher(ns, query, o))
            using (System.Management.ManagementObjectCollection col = sr.Get())
                foreach (System.Management.ManagementObject mo in col) { bool go; using (mo) go = each(mo); if (!go) break; }
        }
        void FindHelper()
        {
            foreach (string ns in new[] { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" })
            {
                try { bool found = false; Wmi(ns, "SELECT Identifier FROM Sensor", delegate(System.Management.ManagementObject o) { found = true; return false; }); if (found) { helperNs = ns; HelperFound = true; return; } } catch { }
            }
            HelperFound = false; helperNs = null;
        }

        void BuildCatalog(List<string> cores)
        {
            List<TileDef> c = Catalog; c.Clear(); TileDef t;
            // CPU
            t = new TileDef("cpu", "CPU", 0, 0xE950, "CPU"); t.Note = CpuName; t.Warn = 85; t.Crit = 95; t.DefaultOn = true; c.Add(t);
            t = new TileDef("cores", "CPU", 0, 0xF158, "코어별 CPU"); t.Kind = Kind.Cores; t.Note = Cores + "개 논리 프로세서"; t.CoreKeys = new string[Cores]; for (int i = 0; i < Cores; i++) t.CoreKeys[i] = "core" + i; t.DefaultOn = true; c.Add(t);
            t = new TileDef("cpu.mhz", "CPU", 0, 0xEC4A, "CPU 클럭"); t.Unit = Unit.MHz; t.Max = 0; t.Floor = Math.Max(1000, BaseMHz); t.Note = "기본 " + Fmt.Value(BaseMHz, Unit.MHz) + " 기준 현재 속도"; c.Add(t);
            t = new TileDef("cpu.temp", "온도", 5, 0xE9CA, "CPU 온도"); t.Unit = Unit.Temp; t.Warn = 90; t.Crit = 98; t.NeedsHelper = true; t.DefaultOn = HelperFound; t.Note = "LibreHardwareMonitor 가 켜져 있을 때 표시 (Windows 기본 기능으로는 못 읽음)"; c.Add(t);
            t = new TileDef("cpu.power", "전력", 6, 0xE945, "CPU 전력"); t.Unit = Unit.Watt; t.Max = 0; t.Floor = 15; t.NeedsHelper = true; t.Note = "LibreHardwareMonitor 필요"; c.Add(t);
            t = new TileDef("cpu.krn", "CPU", 0, 0xE7EF, "커널 시간"); t.Note = "운영체제가 쓰는 CPU 비율"; c.Add(t);
            t = new TileDef("cpu.queue", "시스템", 7, 0xE823, "대기 스레드"); t.Unit = Unit.Count; t.Max = 0; t.Floor = 8; t.Note = "CPU 를 기다리는 스레드 수 (계속 높으면 CPU 부족)"; c.Add(t);
            t = new TileDef("sys.ctx", "시스템", 7, 0xE8AB, "컨텍스트 전환"); t.Unit = Unit.PerSec; t.Max = 0; t.Floor = 5000; c.Add(t);
            t = new TileDef("sys.intr", "시스템", 7, 0xE945, "인터럽트"); t.Unit = Unit.PerSec; t.Max = 0; t.Floor = 2000; c.Add(t);
            t = new TileDef("sys.calls", "시스템", 7, 0xE943, "시스템 호출"); t.Unit = Unit.PerSec; t.Max = 0; t.Floor = 10000; c.Add(t);
            t = new TileDef("sys.procs", "시스템", 7, 0xE71D, "프로세스"); t.Unit = Unit.Count; t.Max = 0; t.Floor = 100; t.Note = "프로세스·스레드·핸들 수"; c.Add(t);
            t = new TileDef("sys.up", "시스템", 7, 0xE823, "가동 시간"); t.Kind = Kind.Text; t.Note = "마지막으로 켠 뒤 지난 시간"; c.Add(t);
            // 메모리
            t = new TileDef("mem", "메모리", 1, 0xEEA0, "메모리"); t.Warn = 85; t.Crit = 95; t.DefaultOn = true; c.Add(t);
            t = new TileDef("mem.commit", "메모리", 1, 0xE9F5, "커밋"); t.Warn = 90; t.Crit = 97; t.Note = "실제+가상 메모리 약속량 (100% 가까우면 앱이 멈춤)"; c.Add(t);
            t = new TileDef("mem.avail", "메모리", 1, 0xE9F9, "사용 가능 메모리"); t.Unit = Unit.Bytes; t.Max = 0; t.Floor = 1L << 30; c.Add(t);
            t = new TileDef("mem.cache", "메모리", 1, 0xE81E, "캐시"); t.Unit = Unit.Bytes; t.Max = 0; t.Floor = 1L << 30; c.Add(t);
            t = new TileDef("mem.paged", "메모리", 1, 0xE8F1, "페이지 풀"); t.Unit = Unit.Bytes; t.Max = 0; t.Floor = 256L << 20; c.Add(t);
            t = new TileDef("mem.nonpaged", "메모리", 1, 0xE8F1, "비페이지 풀"); t.Unit = Unit.Bytes; t.Max = 0; t.Floor = 128L << 20; c.Add(t);
            t = new TileDef("mem.faults", "메모리", 1, 0xE9D9, "페이지 폴트"); t.Unit = Unit.PerSec; t.Max = 0; t.Floor = 1000; c.Add(t);
            t = new TileDef("mem.hard", "메모리", 1, 0xEDA2, "하드 폴트"); t.Unit = Unit.PerSec; t.Max = 0; t.Floor = 100; t.Note = "디스크로 페이징 (계속 높으면 메모리 부족)"; c.Add(t);
            // GPU
            int firstDiscrete = -1; for (int i = 0; i < gpus.Count; i++) if (gpus[i].DedicatedBytes > (512L << 20) && firstDiscrete < 0) firstDiscrete = i; if (firstDiscrete < 0 && gpus.Count > 0) firstDiscrete = 0;
            for (int i = 0; i < gpus.Count; i++)
            {
                string g = "gpu" + i, nm = ShortGpu(gpus[i].Name); bool main = i == firstDiscrete;
                t = new TileDef(g, "GPU", 2, 0xF211, "GPU · " + nm); t.Note = gpus[i].Name; t.DefaultOn = main || gpus.Count == 1; t.Warn = 95; c.Add(t);
                t = new TileDef(g + ".3d", "GPU", 2, 0xF156, "GPU 3D · " + nm); c.Add(t);
                t = new TileDef(g + ".copy", "GPU", 2, 0xE8C8, "GPU 복사 · " + nm); c.Add(t);
                t = new TileDef(g + ".vdec", "GPU", 2, 0xE714, "영상 디코드 · " + nm); c.Add(t);
                t = new TileDef(g + ".venc", "GPU", 2, 0xE7C8, "영상 인코드 · " + nm); c.Add(t);
                t = new TileDef(g + ".compute", "GPU", 2, 0xE9D9, "GPU 계산 · " + nm); t.Note = "CUDA·AI 같은 계산 작업"; c.Add(t);
                if (gpus[i].DedicatedBytes > (64L << 20)) { t = new TileDef(g + ".mem", "GPU", 2, 0xEEA0, "GPU 메모리 · " + nm); t.Note = "전용 " + Fmt.Bytes(gpus[i].DedicatedBytes); t.Warn = 90; t.Crit = 97; c.Add(t); }
                t = new TileDef(g + ".shared", "GPU", 2, 0xE9F5, "GPU 공유 메모리 · " + nm); t.Unit = Unit.Bytes; t.Max = 0; t.Floor = 512L << 20; c.Add(t);
                if (gpuNv[i] >= 0)
                {
                    int j = gpuNv[i];
                    t = new TileDef(g + ".temp", "온도", 5, 0xE9CA, "GPU 온도 · " + nm); t.Unit = Unit.Temp; t.Warn = 83; t.Crit = 90; t.DefaultOn = main; t.Note = "NVIDIA 드라이버에서 읽음"; c.Add(t);
                    // 한도·최대 클럭은 여기서 읽지 않는다 — 켤 때 쉬고 있는 외장 GPU 를 깨우지 않으려고 (GPU 가 일할 때 표본에서 읽음)
                    t = new TileDef(g + ".power", "전력", 6, 0xE945, "GPU 전력 · " + nm); t.Unit = Unit.Watt; t.Max = 0; t.Floor = 20; t.Note = "NVIDIA 드라이버에서 읽음"; c.Add(t);
                    t = new TileDef(g + ".clock", "GPU", 2, 0xEC4A, "GPU 클럭 · " + nm); t.Unit = Unit.MHz; t.Max = 0; t.Floor = 500; c.Add(t);
                    t = new TileDef(g + ".memclock", "GPU", 2, 0xEC4A, "GPU 메모리 클럭 · " + nm); t.Unit = Unit.MHz; t.Max = 0; t.Floor = 500; c.Add(t);
                    t = new TileDef(g + ".fan", "온도", 5, 0xE9CA, "GPU 팬 · " + nm); t.Note = "노트북 GPU 는 대부분 값을 주지 않음"; c.Add(t);
                }
            }
            // 디스크
            for (int i = 0; i < disks.Count; i++)
            {
                string inst = disks[i], id = "disk" + i; string[] parts = inst.Split(new[] { ' ' }, 2); string label = "디스크 " + parts[0] + (parts.Length > 1 ? " (" + parts[1].Trim() + ")" : "");
                t = new TileDef(id, "디스크", 3, 0xEDA2, label); t.Note = "활성 시간 (작업 관리자와 같은 기준)"; t.DefaultOn = i == 0; c.Add(t);
                t = new TileDef(id + ".io", "디스크", 3, 0xE8AB, label + " 읽기/쓰기"); t.Kind = Kind.Dual; t.Unit = Unit.Bps; t.Max = 0; t.Floor = 1 << 20; t.KeyA = id + ".r"; t.KeyB = id + ".w"; t.LabelA = "읽기"; t.LabelB = "쓰기"; c.Add(t);
                t = new TileDef(id + ".lat", "디스크", 3, 0xE916, label + " 응답 시간"); t.Unit = Unit.Ms; t.Max = 0; t.Floor = 5; c.Add(t);
                int num; double w; if (int.TryParse(parts[0], out num) && !double.IsNaN(Sys.DiskTemp(num, out w)))
                { t = new TileDef(id + ".temp", "온도", 5, 0xE9CA, label.Replace(" (", " 온도 (")); t.Unit = Unit.Temp; t.Warn = double.IsNaN(w) ? 70 : w; t.Crit = double.IsNaN(w) ? 80 : w + 5; t.DefaultOn = i == 0; c.Add(t); }
            }
            foreach (string v in vols) { t = new TileDef("vol" + v, "디스크", 3, 0xEDA2, v + ": 사용량"); t.Warn = 90; t.Crit = 97; t.Note = "드라이브 용량"; c.Add(t); }
            // 네트워크
            t = new TileDef("net", "네트워크", 4, 0xE968, "네트워크"); t.Kind = Kind.Dual; t.Unit = Unit.Bits; t.Max = 0; t.Floor = 128 * 1024; t.KeyA = "net.r"; t.KeyB = "net.s"; t.LabelA = "받기"; t.LabelB = "보내기"; t.DefaultOn = true; t.Note = "모든 어댑터 합계"; c.Add(t);
            for (int i = 0; i < nets.Count; i++) { t = new TileDef("net" + i, "네트워크", 4, 0xE839, NetName(nets[i])); t.Kind = Kind.Dual; t.Unit = Unit.Bits; t.Max = 0; t.Floor = 128 * 1024; t.KeyA = "net" + i + ".r"; t.KeyB = "net" + i + ".s"; t.LabelA = "받기"; t.LabelB = "보내기"; c.Add(t); }
            // 전원·온도
            if (battery)
            {
                t = new TileDef("bat", "전력", 6, 0xE83F, "배터리"); t.DefaultOn = true; c.Add(t);
                t = new TileDef("bat.rate", "전력", 6, 0xE945, "배터리 전력"); t.Unit = Unit.Watt; t.Max = 0; t.Floor = 20; t.Note = "충전(+) / 방전(-)"; c.Add(t);
            }
            for (int i = 0; i < zones; i++) { t = new TileDef("zone" + i, "온도", 5, 0xE9CA, "열 영역 " + (i + 1)); t.Unit = Unit.Temp; t.Warn = 85; t.Crit = 95; t.Note = "메인보드 ACPI 센서 (실제 CPU 온도와 다를 수 있음)"; c.Add(t); }
            t = new TileDef("fan", "온도", 5, 0xE9CA, "팬"); t.Unit = Unit.Rpm; t.Max = 0; t.Floor = 3000; t.NeedsHelper = true; t.Note = "LibreHardwareMonitor 필요 (가장 빠른 팬)"; c.Add(t);
            // 프로세스
            t = new TileDef("top.cpu", "프로세스", 0, 0xE9D9, "CPU 많이 쓰는 앱"); t.Kind = Kind.ProcCpu; t.Note = "같은 이름 프로세스는 합쳐서"; c.Add(t);
            t = new TileDef("top.mem", "프로세스", 1, 0xEEA0, "메모리 많이 쓰는 앱"); t.Kind = Kind.ProcMem; c.Add(t);
        }

        // ───────── 재기 ─────────
        public void Start() { run = true; th = new Thread(Loop) { IsBackground = true, Name = "PinePulse sampler", Priority = ThreadPriority.BelowNormal }; th.Start(); }
        public void Stop() { run = false; }
        public Snapshot SampleOnce() { return Sample(true); }
        public Snapshot SampleNormal() { return Sample(false); }

        void Loop()
        {
            double next = Now;
            while (run)
            {
                double iv = IntervalMs / 1000.0; next += iv; double wait = next - Now;
                if (wait < -iv) { next = Now; wait = 0; }                          // 많이 밀렸으면 다시 맞춘다 (절전 복귀 등)
                if (wait > 0) Thread.Sleep((int)(wait * 1000));
                try
                {
                    double t0 = Now; Snapshot s = Sample(false); LastCostMs = (Now - t0) * 1000; AvgCostMs = AvgCostMs * 0.95 + LastCostMs * 0.05;
                    Action<Snapshot> h = Sampled; if (h != null) h(s);
                }
                catch (Exception ex) { LogOnce("sample", ex); }
            }
        }

        double lastSlow = -99, lastVol = -99, lastHelperTry = 0, lastProcT = -1; long tick;
        Dictionary<string, double> tmp = new Dictionary<string, double>(), tmp2 = new Dictionary<string, double>();
        Dictionary<int, long> procCpu = new Dictionary<int, long>();

        // 같은 종류의 오류는 한 번만 error.log 에 남긴다 (조용히 삼키면 원인을 못 찾음)
        static HashSet<string> logged = new HashSet<string>();
        static void LogOnce(string tag, Exception ex) { try { if (!logged.Add(tag)) return; Directory.CreateDirectory(Settings.Dir); File.AppendAllText(Path.Combine(Settings.Dir, "error.log"), DateTime.Now + " [" + tag + "] " + ex + "\r\n\r\n"); } catch { } }
        public volatile HashSet<string> WantLow = new HashSet<string>();     // 진단용: 느린 주기(4초)로만 재는 값 (gpu 사용률·메모리, 프로세스 순위)
        bool W(string id) { return Want.Contains(id); }
        bool WPrefix(string p) { foreach (string s in Want) if (s.StartsWith(p)) return true; return false; }

        Snapshot Sample(bool all)
        {
            tick++; double now = Now; Snapshot s = new Snapshot { T = now };
            Dictionary<string, double> V = s.V;
            q.Collect();
            // CPU
            q.Arr(cProcUtil, false, tmp); double tot = double.NaN;
            int ci = 0; List<double> coreVals = new List<double>(Cores);
            foreach (KeyValuePair<string, double> kv in tmp) { if (kv.Key == "_Total") tot = kv.Value; }
            List<string> keys = new List<string>(tmp.Keys); keys.Sort(delegate(string a, string b) { return CoreIdx(a).CompareTo(CoreIdx(b)); });
            foreach (string k in keys) { if (k.Contains("_Total")) continue; V["core" + ci] = Clamp(tmp[k]); ci++; }
            V["cpu"] = Clamp(tot);
            double perf = q.Get(cProcPerf, true), freq = q.Get(cProcFreq, true); double mhz = perf * (double.IsNaN(freq) || freq <= 0 ? BaseMHz : freq) / 100; V["cpu.mhz"] = mhz;
            V["cpu.krn"] = Clamp(q.Get(cKernel, false)); V["sys.intr"] = q.Get(cIntr, true);
            if (all || W("cpu.queue") || W("sys.ctx") || W("sys.calls")) { sq.Collect(); V["cpu.queue"] = sq.Get(cQueue, true); V["sys.ctx"] = sq.Get(cCtx, true); V["sys.calls"] = sq.Get(cSyscall, true); }
            // 메모리
            Sys.MEMSTAT m = Sys.Mem(); Sys.PERFINFO pi = Sys.Perf(); double page = (double)pi.PageSize.ToUInt64();
            double used = m.TotalPhys - m.AvailPhys; V["mem"] = used * 100.0 / m.TotalPhys; s.S["mem.d"] = Fmt.Bytes(used) + " / " + Fmt.Bytes(m.TotalPhys);
            double cm = pi.CommitTotal.ToUInt64() * page, cl = pi.CommitLimit.ToUInt64() * page; V["mem.commit"] = cm * 100 / cl; s.S["mem.commit.d"] = Fmt.Bytes(cm) + " / " + Fmt.Bytes(cl);
            V["mem.avail"] = m.AvailPhys; V["mem.cache"] = pi.SysCache.ToUInt64() * page; V["mem.paged"] = q.Get(cPaged, true); V["mem.nonpaged"] = q.Get(cNonpaged, true);
            V["mem.faults"] = q.Get(cFaults, true); V["mem.hard"] = q.Get(cPages, true);
            V["sys.procs"] = pi.Processes; s.S["sys.procs.d"] = "스레드 " + Fmt.Value(pi.Threads, Unit.Count) + " · 핸들 " + Fmt.Value(pi.Handles, Unit.Count);
            double up = Sys.GetTickCount64() / 1000.0; V["sys.up"] = up; s.S["sys.up.v"] = Fmt.Span(up); s.S["sys.up.d"] = "켠 시각 " + DateTime.Now.AddSeconds(-up).ToString("M/d HH:mm");
            s.S["cpu.d"] = Fmt.Value(mhz, Unit.MHz) + " · 프로세스 " + pi.Processes;
            s.S["cpu.mhz.d"] = "기본 " + Fmt.Value(BaseMHz, Unit.MHz);
            s.S["mem.avail.d"] = "전체 " + Fmt.Bytes(m.TotalPhys);
            // 디스크
            q.Arr(cDiskIdle, false, tmp); q.Arr(cDiskR, true, tmp2);
            for (int i = 0; i < disks.Count; i++)
            {
                double idle; string id = "disk" + i; V[id] = tmp.TryGetValue(disks[i], out idle) ? Clamp(100 - idle) : double.NaN;
                double r; V[id + ".r"] = tmp2.TryGetValue(disks[i], out r) ? r : double.NaN;
            }
            q.Arr(cDiskW, true, tmp2); for (int i = 0; i < disks.Count; i++) { double w; V["disk" + i + ".w"] = tmp2.TryGetValue(disks[i], out w) ? w : double.NaN; }
            q.Arr(cDiskLat, true, tmp2); for (int i = 0; i < disks.Count; i++) { double w; V["disk" + i + ".lat"] = tmp2.TryGetValue(disks[i], out w) ? w * 1000 : double.NaN; }
            for (int i = 0; i < disks.Count; i++) s.S["disk" + i + ".d"] = "읽기 " + Fmt.Value(V["disk" + i + ".r"], Unit.Bps) + " · 쓰기 " + Fmt.Value(V["disk" + i + ".w"], Unit.Bps);
            // 네트워크
            q.Arr(cNetR, true, tmp); q.Arr(cNetS, true, tmp2); double sr = 0, ss = 0;
            foreach (KeyValuePair<string, double> kv in tmp) if (NetOk(kv.Key)) sr += kv.Value; foreach (KeyValuePair<string, double> kv in tmp2) if (NetOk(kv.Key)) ss += kv.Value;
            V["net.r"] = sr; V["net.s"] = ss;
            for (int i = 0; i < nets.Count; i++) { double a, b; V["net" + i + ".r"] = tmp.TryGetValue(nets[i], out a) ? a : 0; V["net" + i + ".s"] = tmp2.TryGetValue(nets[i], out b) ? b : 0; }
            // GPU (엔진 카운터가 많아서 GPU 타일이 켜져 있을 때만)
            if (all || WPrefix("gpu")) { SampleGpu(s, now); gpuHold = null; }
            else if (WantLow.Count > 0 && HasGpuLow())
            {   // 진단만 필요하면 4초에 한 번만 재고, 그 사이에는 마지막 값을 이어 쓴다
                if (gpuHold == null || now - lastGpuLow >= 4)
                {
                    Snapshot t = new Snapshot(); SampleGpu(t, now); lastGpuLow = now; gpuHold = new Dictionary<string, double>();
                    foreach (KeyValuePair<string, double> kv in t.V) gpuHold[kv.Key] = kv.Value; foreach (KeyValuePair<string, string> kv in t.S) s.S[kv.Key] = kv.Value;
                }
                foreach (KeyValuePair<string, double> kv in gpuHold) s.V[kv.Key] = kv.Value;
            }
            // 느린 것: 2초마다 (온도·전력·배터리·도우미)
            bool slow = all || now - lastSlow >= 1.9;
            if (slow)
            {
                lastSlow = now; carry.Clear(); carryS.Clear();
                for (int i = 0; i < gpus.Count; i++) SampleNvml(i, now);
                for (int i = 0; i < disks.Count; i++)
                {
                    if (!all && !W("disk" + i + ".temp")) continue; int num; double w;
                    if (int.TryParse(disks[i].Split(' ')[0], out num)) carry["disk" + i + ".temp"] = Sys.DiskTemp(num, out w);
                }
                if (battery) SampleBattery();
                if (zones > 0) { q.Arr(cZone, false, tmp); int zi = 0; foreach (double v in tmp.Values) { carry["zone" + zi] = v / 10.0 - 273.15; zi++; } }
                if (helperNs != null && (all || W("cpu.temp") || W("cpu.power") || W("fan"))) SampleHelper();
                else if (helperNs == null && now - lastHelperTry > 30 && (W("cpu.temp") || W("cpu.power") || W("fan"))) { lastHelperTry = now; FindHelper(); }
                if (all || W("top.cpu") || W("top.mem") || ((WantLow.Contains("top.cpu") || WantLow.Contains("top.mem")) && (lastProcT < 0 || now - lastProcT >= 3.9))) SampleProcs(now);
            }
            if (all || now - lastVol >= 10)
            {
                lastVol = now;
                foreach (string v in vols) { try { DriveInfo di = new DriveInfo(v); double u = di.TotalSize - di.TotalFreeSpace; carry["vol" + v] = u * 100.0 / di.TotalSize; carryS["vol" + v + ".d"] = Fmt.Bytes(u) + " / " + Fmt.Bytes(di.TotalSize) + " · 남음 " + Fmt.Bytes(di.TotalFreeSpace); } catch { } }
                foreach (string v in vols) { double x; if (carry.TryGetValue("vol" + v, out x)) volCache["vol" + v] = x; string d; if (carryS.TryGetValue("vol" + v + ".d", out d)) volCacheS["vol" + v + ".d"] = d; }
            }
            foreach (KeyValuePair<string, double> kv in slowCache) V[kv.Key] = kv.Value;
            foreach (KeyValuePair<string, string> kv in slowCacheS) s.S[kv.Key] = kv.Value;
            if (slow) { slowCache.Clear(); slowCacheS.Clear(); foreach (KeyValuePair<string, double> kv in carry) { V[kv.Key] = kv.Value; slowCache[kv.Key] = kv.Value; } foreach (KeyValuePair<string, string> kv in carryS) { s.S[kv.Key] = kv.Value; slowCacheS[kv.Key] = kv.Value; } }
            foreach (KeyValuePair<string, double> kv in volCache) V[kv.Key] = kv.Value; foreach (KeyValuePair<string, string> kv in volCacheS) s.S[kv.Key] = kv.Value;
            s.TopCpu = lastTopCpu; s.TopMem = lastTopMem;
            return s;
        }
        Dictionary<string, double> slowCache = new Dictionary<string, double>(), volCache = new Dictionary<string, double>();
        Dictionary<string, string> slowCacheS = new Dictionary<string, string>(), volCacheS = new Dictionary<string, string>();
        static double Clamp(double v) { return double.IsNaN(v) ? v : Math.Max(0, Math.Min(100, v)); }

        // 엔진 이름 예: pid_1234_luid_0x00000000_0x0000D1B2_phys_0_eng_3_engtype_3D → 어댑터·엔진별로 프로세스 합 → 엔진 최댓값
        // 이름 → 칸 번호를 기억해 두고(처음 볼 때만 문자열 분석), 매번은 사전 찾기 + 더하기만 한다
        Dictionary<string, int> engSlotOf = new Dictionary<string, int>(); Dictionary<string, int> engKeySlot = new Dictionary<string, int>();
        List<int> slotGpu = new List<int>(), slotType = new List<int>(); double[] slotSum = new double[64];   // 형식 0 3D 1 복사 2 디코드 3 인코드 4 계산 5 기타
        Action<string, double> engAdd;
        int EngSlot(string n)
        {
            int l = n.IndexOf("luid_"), e = n.IndexOf("_engtype_"); if (l < 0 || e < 0) return -1;
            string key = n.Substring(l, e - l).ToLowerInvariant(); int slot;
            if (!engKeySlot.TryGetValue(key, out slot))
            {
                int gi = -1; for (int i = 0; i < gpus.Count; i++) if (key.StartsWith(gpus[i].LuidKey)) gi = i;
                if (gi < 0 && gpus.Count > 0 && key.StartsWith("luid_")) gpuRelist = true;
                string ty = n.Substring(e + 9).ToLowerInvariant();
                int t = ty == "3d" || ty.StartsWith("graphics") ? 0 : ty == "copy" ? 1 : ty.Contains("decode") ? 2 : ty.Contains("encode") ? 3 : ty.StartsWith("compute") || ty.Contains("cuda") ? 4 : 5;
                slot = slotGpu.Count; slotGpu.Add(gi); slotType.Add(t); engKeySlot[key] = slot; if (slotSum.Length <= slot) Array.Resize(ref slotSum, slotSum.Length * 2);
            }
            return slot;
        }
        Dictionary<string, double> gpuHold; double lastGpuLow = -99, lastRelist = -99; bool gpuRelist;
        bool HasGpuLow() { foreach (string k in WantLow) if (k.StartsWith("gpu")) return true; return false; }
        // 드라이버 업데이트·GPU 재연결로 어댑터 LUID 가 바뀌면 사용률이 0% 로 굳는다 → 목록을 다시 읽어 키만 갱신
        void RelistGpus(double now)
        {
            gpuRelist = false; if (now - lastRelist < 30) return; lastRelist = now;
            try
            {
                List<GpuAdapter> n = Dxgi.List(); if (n.Count != gpus.Count) return; bool changed = false;
                for (int i = 0; i < n.Count; i++) { if (n[i].Name != gpus[i].Name) return; if (n[i].LuidKey != gpus[i].LuidKey) changed = true; }
                if (!changed) return;
                for (int i = 0; i < n.Count; i++) gpus[i].LuidKey = n[i].LuidKey;
                engKeySlot.Clear(); engSlotOf.Clear(); slotGpu.Clear(); slotType.Clear();
            }
            catch (Exception ex) { LogOnce("relist", ex); }
        }
        void SampleGpu(Snapshot s, double now)
        {
            if (gpuRelist) RelistGpus(now);
            Stopwatch gw = Stopwatch.StartNew(); gq.Collect(); double tc = gw.Elapsed.TotalMilliseconds;
            if (engAdd == null) engAdd = delegate(string n, double v) { int sl; if (!engSlotOf.TryGetValue(n, out sl)) { sl = EngSlot(n); if (engSlotOf.Count > 20000) engSlotOf.Clear(); engSlotOf[n] = sl; } if (sl >= 0) slotSum[sl] += v; };
            Array.Clear(slotSum, 0, slotSum.Length); gq.Each(cGpuEng, true, engAdd); double tp = gw.Elapsed.TotalMilliseconds;
            GpuCost = "collect " + tc.ToString("0.0") + " each " + (tp - tc).ToString("0.0") + " names " + engSlotOf.Count;
            gq.Arr(cGpuDed, true, tmp2); Dictionary<string, double> ded = new Dictionary<string, double>(tmp2); gq.Arr(cGpuShr, true, tmp2);
            for (int i = 0; i < gpus.Count; i++)
            {
                string g = "gpu" + i, lk = gpus[i].LuidKey; double mx = 0, d3 = 0, cp = 0, vd = 0, ve = 0, co = 0;
                for (int sl = 0; sl < slotGpu.Count; sl++)
                {
                    if (slotGpu[sl] != i) continue; double v = Math.Min(100, slotSum[sl]); if (v > mx) mx = v;
                    switch (slotType[sl]) { case 0: d3 = Math.Max(d3, v); break; case 1: cp = Math.Max(cp, v); break; case 2: vd = Math.Max(vd, v); break; case 3: ve = Math.Max(ve, v); break; case 4: co = Math.Max(co, v); break; }
                }
                double dm = Find(ded, lk), sm = Find(tmp2, lk);
                s.V[g] = mx; s.V[g + ".3d"] = d3; s.V[g + ".copy"] = cp; s.V[g + ".vdec"] = vd; s.V[g + ".venc"] = ve; s.V[g + ".compute"] = co; s.V[g + ".shared"] = sm;
                if (gpus[i].DedicatedBytes > 0) s.V[g + ".mem"] = dm * 100.0 / gpus[i].DedicatedBytes;
                s.S[g + ".d"] = "3D " + Fmt.Value(d3, Unit.Pct) + (gpus[i].DedicatedBytes > (64L << 20) ? " · 메모리 " + Fmt.Bytes(dm) + " / " + Fmt.Bytes(gpus[i].DedicatedBytes) : " · 공유 " + Fmt.Bytes(sm));
                s.S[g + ".mem.d"] = Fmt.Bytes(dm) + " / " + Fmt.Bytes(gpus[i].DedicatedBytes); s.S[g + ".shared.d"] = "최대 " + Fmt.Bytes(gpus[i].SharedBytes);
                if (mx > 0.5 || dm > (200L << 20)) gpuBusyUntil[i] = now + 8;               // 일하는 중이면 8초 동안은 깨어 있다고 본다
            }
        }
        static double Find(Dictionary<string, double> d, string luid) { double sum = 0; bool any = false; foreach (KeyValuePair<string, double> kv in d) if (kv.Key.ToLowerInvariant().StartsWith(luid)) { sum += kv.Value; any = true; } return any ? sum : 0; }

        void SampleNvml(int i, double now)
        {
            int j = gpuNv[i]; if (j < 0) return; string g = "gpu" + i;
            bool want = W(g + ".temp") || WantLow.Contains(g + ".temp") || W(g + ".power") || W(g + ".clock") || W(g + ".memclock") || W(g + ".fan"); if (!want) return;
            if (!NvmlWakeOk && now > gpuBusyUntil[i]) { foreach (string k in new[] { ".temp", ".power", ".clock", ".memclock", ".fan" }) { carry[g + k] = double.NaN; carryS[g + k + ".d"] = "절전 중 — 깨우지 않음"; } return; }
            carry[g + ".temp"] = Nvml.Temp(j); carry[g + ".power"] = Nvml.PowerW(j); carry[g + ".clock"] = Nvml.Clock(j, 0); carry[g + ".memclock"] = Nvml.Clock(j, 2); carry[g + ".fan"] = Nvml.Fan(j);
            double lim = Nvml.PowerLimitW(j); if (!double.IsNaN(lim)) carryS[g + ".power.d"] = "한도 " + Fmt.Value(lim, Unit.Watt);
            carryS[g + ".temp.d"] = "핫스팟 기준 아님 · 코어 온도";
        }

        double lastBatWmi = -99; double batRate = double.NaN; string batRateS;
        void SampleBattery()
        {
            Sys.POWER p; if (!Sys.GetSystemPowerStatus(out p)) return;
            carry["bat"] = p.Percent <= 100 ? p.Percent : double.NaN;
            string st = p.AC == 1 ? ((p.Flag & 8) != 0 ? "충전 중" : "전원 연결됨") : (p.LifeTime > 0 ? "남은 시간 " + (p.LifeTime / 3600) + "시간 " + (p.LifeTime % 3600 / 60) + "분" : "배터리 사용 중");
            if (p.Saver == 1) st += " · 절전"; carryS["bat.d"] = st;
            if (W("bat.rate") && Now - lastBatWmi >= 9.5)
            {
                lastBatWmi = Now;
                try
                {
                    Wmi(@"root\WMI", "SELECT ChargeRate,DischargeRate,Charging,Discharging FROM BatteryStatus", delegate(System.Management.ManagementObject o)
                    {
                        double ch = Convert.ToDouble(o["ChargeRate"]), dc = Convert.ToDouble(o["DischargeRate"]); double w = ch > 0 ? ch / 1000.0 : -dc / 1000.0;
                        batRate = w; batRateS = w > 0.05 ? "충전 중" : w < -0.05 ? "방전 중" : "변화 없음";
                        return false;
                    });
                }
                catch { }
            }
            if (W("bat.rate") && !double.IsNaN(batRate)) { carry["bat.rate"] = batRate; carryS["bat.rate.d"] = batRateS; if (Math.Abs(batRate) > 0.05) carryS["bat.d"] = st + " · " + Fmt.Value(Math.Abs(batRate), Unit.Watt); }
        }

        void SampleHelper()
        {
            try
            {
                double cpuT = double.NaN, cpuCoreMax = double.NaN, cpuP = double.NaN, fan = double.NaN; string fanName = null;
                Wmi(helperNs, "SELECT Name,SensorType,Value,Parent FROM Sensor WHERE SensorType='Temperature' OR SensorType='Power' OR SensorType='Fan'", delegate(System.Management.ManagementObject o)
                    {
                        string ty = (string)o["SensorType"], nm = (string)o["Name"] ?? "", par = ((string)o["Parent"] ?? "").ToLowerInvariant(); double v = Convert.ToDouble(o["Value"]);
                        bool cpu = par.Contains("cpu") || par.Contains("intelcpu") || par.Contains("amdcpu");
                        if (ty == "Temperature" && cpu) { if (nm.Contains("Package") || nm.Contains("Tctl") || nm.Contains("Tdie")) cpuT = v; else if (nm.StartsWith("Core") && (double.IsNaN(cpuCoreMax) || v > cpuCoreMax)) cpuCoreMax = v; }
                        else if (ty == "Power" && cpu && nm.Contains("Package")) cpuP = v;
                        else if (ty == "Fan" && v > 0 && (double.IsNaN(fan) || v > fan)) { fan = v; fanName = nm; }
                        return true;
                    });
                if (double.IsNaN(cpuT)) cpuT = cpuCoreMax;
                carry["cpu.temp"] = cpuT; carryS["cpu.temp.d"] = double.IsNaN(cpuCoreMax) ? "패키지" : "가장 뜨거운 코어 " + Fmt.Value(cpuCoreMax, Unit.Temp);
                carry["cpu.power"] = cpuP; carryS["cpu.power.d"] = "패키지 전력"; carry["fan"] = fan; if (fanName != null) carryS["fan.d"] = fanName;
            }
            catch (Exception ex) { LogOnce("helper", ex); helperNs = null; HelperFound = false; }
        }

        void SampleProcs(double now)
        {
            List<ProcRow> l = Procs.Read(); double dt = lastProcT < 0 ? 0 : now - lastProcT; lastProcT = now;
            Dictionary<int, long> nowCpu = new Dictionary<int, long>(l.Count); Dictionary<string, ProcRow> byName = new Dictionary<string, ProcRow>();
            foreach (ProcRow r in l)
            {
                if (r.Pid == 0) continue; nowCpu[r.Pid] = r.Cpu100ns; long prev; double pct = 0;
                if (dt > 0 && procCpu.TryGetValue(r.Pid, out prev)) pct = Math.Max(0, (r.Cpu100ns - prev) / 1e7 / dt / Cores * 100);
                string nm = r.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? r.Name.Substring(0, r.Name.Length - 4) : r.Name;
                ProcRow g; if (!byName.TryGetValue(nm, out g)) { g = new ProcRow { Name = nm }; byName[nm] = g; }
                g.CpuPct += pct; g.WorkingSet += r.WorkingSet; g.Threads++;
            }
            procCpu = nowCpu;
            List<ProcRow> all = new List<ProcRow>(byName.Values);
            all.Sort(delegate(ProcRow a, ProcRow b) { return b.CpuPct.CompareTo(a.CpuPct); }); lastTopCpu = all.GetRange(0, Math.Min(6, all.Count));
            all.Sort(delegate(ProcRow a, ProcRow b) { return b.WorkingSet.CompareTo(a.WorkingSet); }); lastTopMem = all.GetRange(0, Math.Min(6, all.Count));
        }
    }
}
