using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

// Windows 에서 성능 수치를 읽는 저수준 호출 모음 (관리자 권한 필요 없는 것만)
namespace PinePulse
{
    // ───────── PDH 성능 카운터 (영어 이름으로 추가 → 한글 Windows 에서도 동작) ─────────
    class Pdh : IDisposable
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQueryW(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounterW(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr q);
        [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr c, int fmt, IntPtr type, out FmtValue v);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArrayW(IntPtr c, int fmt, ref int size, out int count, IntPtr buf);
        [StructLayout(LayoutKind.Sequential)] struct FmtValue { public int Status; public double Value; }
        const int FMT_DOUBLE = 0x200, NOCAP = 0x8000;

        IntPtr q; IntPtr buf = IntPtr.Zero; int bufSize = 0;
        public Pdh() { PdhOpenQueryW(null, IntPtr.Zero, out q); }
        public IntPtr Add(string path) { IntPtr c; return PdhAddEnglishCounterW(q, path, IntPtr.Zero, out c) == 0 ? c : IntPtr.Zero; }
        public void Collect() { if (q != IntPtr.Zero) PdhCollectQueryData(q); }
        public double Get(IntPtr c, bool nocap)
        {
            if (c == IntPtr.Zero) return double.NaN; FmtValue v;
            int r = PdhGetFormattedCounterValue(c, FMT_DOUBLE | (nocap ? NOCAP : 0), IntPtr.Zero, out v);
            return r == 0 && (v.Status == 0 || v.Status == 1) ? v.Value : double.NaN;
        }
        // 와일드카드(*) 카운터: 인스턴스 이름 → 값. 같은 사전을 다시 써서 쓰레기를 줄인다
        public bool Arr(IntPtr c, bool nocap, Dictionary<string, double> into)
        {
            into.Clear(); if (c == IntPtr.Zero) return false;
            for (int tries = 0; tries < 3; tries++)
            {
                int size = bufSize, count;
                int r = PdhGetFormattedCounterArrayW(c, FMT_DOUBLE | (nocap ? NOCAP : 0), ref size, out count, buf);
                if (r == unchecked((int)0x800007D2)) { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); bufSize = size + 4096; buf = Marshal.AllocHGlobal(bufSize); continue; }
                if (r != 0) return false;
                int stride = IntPtr.Size == 8 ? 24 : 16;
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = buf + i * stride; string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                    int st = Marshal.ReadInt32(item + IntPtr.Size); if (st != 0 && st != 1) continue;
                    double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + IntPtr.Size + 8));
                    if (name == null) continue; double old; into[name] = into.TryGetValue(name, out old) ? old + v : v;   // 같은 이름(프로세스 여러 개)은 더한다
                }
                return true;
            }
            return false;
        }
        // 사전을 만들지 않고 항목마다 바로 넘긴다 (GPU 엔진처럼 1000개 넘는 경우)
        public bool Each(IntPtr c, bool nocap, Action<string, double> f)
        {
            if (c == IntPtr.Zero) return false;
            for (int tries = 0; tries < 3; tries++)
            {
                int size = bufSize, count;
                int r = PdhGetFormattedCounterArrayW(c, FMT_DOUBLE | (nocap ? NOCAP : 0), ref size, out count, buf);
                if (r == unchecked((int)0x800007D2)) { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); bufSize = size + 4096; buf = Marshal.AllocHGlobal(bufSize); continue; }
                if (r != 0) return false;
                int stride = IntPtr.Size == 8 ? 24 : 16;
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = buf + i * stride; int st = Marshal.ReadInt32(item + IntPtr.Size); if (st != 0 && st != 1) continue;
                    string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)); if (name == null) continue;
                    f(name, BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + IntPtr.Size + 8)));
                }
                return true;
            }
            return false;
        }
        public void Dispose() { if (q != IntPtr.Zero) { PdhCloseQuery(q); q = IntPtr.Zero; } if (buf != IntPtr.Zero) { Marshal.FreeHGlobal(buf); buf = IntPtr.Zero; } }
    }

    // ───────── NVIDIA GPU (nvml.dll: 드라이버와 함께 설치됨) ─────────
    // DLL 은 System32 에서만 찾는다 (실행 파일이 있는 폴더·현재 폴더의 가짜 DLL 을 먼저 불러오지 않게)
    static class DllGuard
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetDefaultDllDirectories(uint flags);
        public static void Apply() { try { SetDefaultDllDirectories(0x800); } catch { } }      // LOAD_LIBRARY_SEARCH_SYSTEM32
    }
    static class Nvml
    {
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCount_v2(out uint n);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr d);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetName(IntPtr d, StringBuilder sb, uint len);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr d, int sensor, out uint t);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr d, out uint mw);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr d, out uint mw);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetFanSpeed(IntPtr d, out uint pct);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetClockInfo(IntPtr d, int type, out uint mhz);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMaxClockInfo(IntPtr d, int type, out uint mhz);
        public static bool Ok; public static List<IntPtr> Dev = new List<IntPtr>(); public static List<string> Names = new List<string>();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibraryW(string path);
        public static void Init()
        {
            try
            {
                // 옛 드라이버는 nvml.dll 을 NVSMI 폴더에만 둔다 → 전체 경로로 미리 올려 둔다 (이름만으로 찾으면 exe 폴더의 가짜 DLL 위험)
                try { string nv = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvml.dll"); if (System.IO.File.Exists(nv)) LoadLibraryW(nv); } catch { }
                if (nvmlInit_v2() != 0) return; uint n; if (nvmlDeviceGetCount_v2(out n) != 0) return;
                for (uint i = 0; i < n; i++) { IntPtr d; if (nvmlDeviceGetHandleByIndex_v2(i, out d) != 0) continue; StringBuilder sb = new StringBuilder(96); nvmlDeviceGetName(d, sb, 96); Dev.Add(d); Names.Add(sb.ToString()); }
                Ok = Dev.Count > 0;
            }
            catch { Ok = false; }
        }
        public static double Temp(int i) { uint v; return Ok && nvmlDeviceGetTemperature(Dev[i], 0, out v) == 0 ? v : double.NaN; }
        public static double PowerW(int i) { uint v; return Ok && nvmlDeviceGetPowerUsage(Dev[i], out v) == 0 ? v / 1000.0 : double.NaN; }
        public static double PowerLimitW(int i) { uint v; return Ok && nvmlDeviceGetEnforcedPowerLimit(Dev[i], out v) == 0 ? v / 1000.0 : double.NaN; }
        public static double Fan(int i) { uint v; return Ok && nvmlDeviceGetFanSpeed(Dev[i], out v) == 0 ? v : double.NaN; }
        public static double Clock(int i, int type) { uint v; return Ok && nvmlDeviceGetClockInfo(Dev[i], type, out v) == 0 ? v : double.NaN; }
        public static double MaxClock(int i, int type) { uint v; return Ok && nvmlDeviceGetMaxClockInfo(Dev[i], type, out v) == 0 ? v : double.NaN; }
    }

    // ───────── DXGI: 그래픽 카드 이름·전용 메모리·LUID ─────────
    class GpuAdapter { public string Name; public long Luid; public long DedicatedBytes; public long SharedBytes; public bool Software; public string LuidKey; }
    static class Dxgi
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DESC1 { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description; public uint VendorId, DeviceId, SubSysId, Revision; public UIntPtr Dedicated, DedicatedSys, Shared; public uint LuidLow; public int LuidHigh; public uint Flags; }
        [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIFactory1
        {
            void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
            void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
            [PreserveSig] int EnumAdapters1(uint i, out IDXGIAdapter1 a); [PreserveSig] int IsCurrent();
        }
        [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIAdapter1
        {
            void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
            void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
            [PreserveSig] int GetDesc1(out DESC1 d);
        }
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object f);
        public static List<GpuAdapter> List()
        {
            List<GpuAdapter> l = new List<GpuAdapter>();
            try
            {
                Guid g = typeof(IDXGIFactory1).GUID; object o; if (CreateDXGIFactory1(ref g, out o) != 0) return l; IDXGIFactory1 f = (IDXGIFactory1)o;
                for (uint i = 0; i < 16; i++)
                {
                    IDXGIAdapter1 a; if (f.EnumAdapters1(i, out a) != 0) break; DESC1 d; if (a.GetDesc1(out d) != 0) { try { Marshal.ReleaseComObject(a); } catch { } continue; }
                    GpuAdapter x = new GpuAdapter { Name = d.Description.Trim(), DedicatedBytes = (long)d.Dedicated.ToUInt64(), SharedBytes = (long)d.Shared.ToUInt64(), Software = (d.Flags & 2) != 0 };
                    x.Luid = ((long)d.LuidHigh << 32) | d.LuidLow; x.LuidKey = string.Format("luid_0x{0:X8}_0x{1:X8}", (uint)d.LuidHigh, d.LuidLow).ToLowerInvariant();
                    bool dup = false; foreach (GpuAdapter y in l) if (y.Luid == x.Luid) dup = true;
                    if (!dup && !x.Software) l.Add(x); Marshal.ReleaseComObject(a);
                }
                Marshal.ReleaseComObject(f);
            }
            catch { }
            return l;
        }
    }

    // ───────── 프로세스 목록 (NtQuerySystemInformation 한 번으로 전부) ─────────
    class ProcRow { public int Pid; public string Name; public long Cpu100ns; public long WorkingSet; public double CpuPct; public int Threads, Handles; }
    static class Procs
    {
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
        static IntPtr buf = IntPtr.Zero; static int len = 0;
        // 64비트 SYSTEM_PROCESS_INFORMATION 오프셋
        public static List<ProcRow> Read()
        {
            List<ProcRow> l = new List<ProcRow>(400);
            for (int tries = 0; tries < 4; tries++)
            {
                int ret; if (buf == IntPtr.Zero) { len = 1 << 20; buf = Marshal.AllocHGlobal(len); }
                int st = NtQuerySystemInformation(5, buf, len, out ret);
                if (st == unchecked((int)0xC0000004)) { Marshal.FreeHGlobal(buf); len = Math.Max(len * 2, ret + 65536); buf = Marshal.AllocHGlobal(len); continue; }
                if (st != 0) return l;
                int off = 0;
                while (true)
                {
                    IntPtr p = buf + off; int next = Marshal.ReadInt32(p);
                    ProcRow r = new ProcRow();
                    r.Threads = Marshal.ReadInt32(p, 4);
                    r.Cpu100ns = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48);
                    int nlen = Marshal.ReadInt16(p, 56) & 0xFFFF; IntPtr nb = Marshal.ReadIntPtr(p, 64);
                    r.Name = nb == IntPtr.Zero ? "System Idle" : Marshal.PtrToStringUni(nb, nlen / 2);
                    r.Pid = (int)Marshal.ReadIntPtr(p, 80).ToInt64(); r.Handles = Marshal.ReadInt32(p, 96);
                    r.WorkingSet = Marshal.ReadInt64(p, 8);                    // 전용 작업 집합 (작업 관리자 기준, 공유 메모리 제외)
                    l.Add(r); if (next == 0) break; off += next;
                }
                return l;
            }
            return l;
        }
    }

    static class Sys
    {
        [StructLayout(LayoutKind.Sequential)] public struct MEMSTAT { public uint Len, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);
        [StructLayout(LayoutKind.Sequential)] public struct PERFINFO { public uint cb; public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysTotal, PhysAvail, SysCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize; public uint Handles, Processes, Threads; }
        [DllImport("psapi.dll")] static extern bool GetPerformanceInfo(out PERFINFO p, int size);
        [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();
        [StructLayout(LayoutKind.Sequential)] public struct POWER { public byte AC, Flag, Percent, Saver; public int LifeTime, FullLifeTime; }
        [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out POWER p);
        public static MEMSTAT Mem() { MEMSTAT m = new MEMSTAT(); m.Len = (uint)Marshal.SizeOf(typeof(MEMSTAT)); GlobalMemoryStatusEx(ref m); return m; }
        public static PERFINFO Perf() { PERFINFO p; GetPerformanceInfo(out p, Marshal.SizeOf(typeof(PERFINFO))); return p; }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateFile(string n, int acc, int share, IntPtr sa, int disp, int flags, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(IntPtr h, int code, byte[] inb, int inl, byte[] outb, int outl, out int ret, IntPtr ov);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        // NVMe/SATA 디스크 온도 (StorageDeviceTemperatureProperty=52). 접근 권한 0 으로 열어서 관리자 권한 없이 됨
        public static double DiskTemp(int n, out double warn)
        {
            warn = double.NaN;
            IntPtr h = CreateFile("\\\\.\\PhysicalDrive" + n, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (h == new IntPtr(-1)) return double.NaN;
            try
            {
                byte[] q = new byte[12]; BitConverter.GetBytes(52).CopyTo(q, 0); byte[] o = new byte[256]; int r;
                if (!DeviceIoControl(h, 0x2D1400, q, 12, o, o.Length, out r, IntPtr.Zero) || r < 40) return double.NaN;
                short w = BitConverter.ToInt16(o, 10); if (w > 0 && w < 200) warn = w;
                int cnt = BitConverter.ToUInt16(o, 12); double best = double.NaN;
                for (int i = 0; i < cnt && 24 + i * 16 + 4 <= r; i++) { short t = BitConverter.ToInt16(o, 24 + i * 16 + 2); if (t > -40 && t < 150 && (double.IsNaN(best) || t > best)) best = t; }
                return best;
            }
            finally { CloseHandle(h); }
        }
    }

    static class Win
    {
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct MONINFO { public int Size; public RECT Mon, Work; public int Flags; }
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromRect(ref RECT r, int flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr m, ref MONINFO i);
        public static RECT Work(IntPtr mon) { MONINFO i = new MONINFO(); i.Size = Marshal.SizeOf(typeof(MONINFO)); GetMonitorInfo(mon, ref i); return i.Work; }
        // 창 위치는 실제 화면 픽셀로 다룬다 (모니터마다 배율이 달라도 정확)
        public static void MoveTo(IntPtr h, int x, int y) { SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, 0x1 | 0x4 | 0x10); }
        public const int GWL_EXSTYLE = -20, WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80;
        // Windows 11 둥근 모서리 + 테두리 색 (투명 창 없이 GPU 그대로 쓰기)
        public static void Round(IntPtr h, System.Windows.Media.Color border)
        {
            try { int v = 2; DwmSetWindowAttribute(h, 33, ref v, 4); int c = border.R | (border.G << 8) | (border.B << 16); DwmSetWindowAttribute(h, 34, ref c, 4); int dark = 1; DwmSetWindowAttribute(h, 20, ref dark, 4); } catch { }
        }
        // 창 투명도·클릭 통과: 레이어드 창의 상수 알파 (DWM 이 합성, WPF 는 하드웨어 렌더 유지)
        public static void Layer(IntPtr h, double opacity, bool clickThrough)
        {
            int ex = GetWindowLong(h, GWL_EXSTYLE);
            bool needLayer = opacity < 0.999 || clickThrough;
            ex = needLayer ? ex | WS_EX_LAYERED : ex & ~WS_EX_LAYERED;
            ex = clickThrough ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
            SetWindowLong(h, GWL_EXSTYLE, ex);
            if (needLayer) SetLayeredWindowAttributes(h, 0, (byte)Math.Round(255 * Math.Max(0.3, Math.Min(1, opacity))), 2);
        }
    }
}
