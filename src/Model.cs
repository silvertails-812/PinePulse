using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Media;

// 설정 저장 + 테마 (PineDock 테마 7종과 이름·순서를 맞춤)
namespace PinePulse
{
    class Settings
    {
        public int Theme = 0, Cols = 0, Density = 1, Span = 60, Interval = 250, Smooth = 1, Opacity = 100, ChartStyle = 0;
        public bool Topmost = true, ClickThrough = false, Header = true, Hotkey = true, Grid = true, Alerts = true, NvmlWake = false, Fahrenheit = false, NetBytes = false, BatterySaver = true, Doctor = true;
        public double X = double.NaN, Y = double.NaN, W = 0;          // X·Y: 창 왼쪽 위, 실제 화면 픽셀 (예전 x/y DIP 값은 무시)
        public List<string> Tiles = new List<string>(); public bool TilesSet;
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PinePulse");
        static string File_ { get { return Path.Combine(Dir, "settings.cfg"); } }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(File_)) return s;
                foreach (string ln in File.ReadAllLines(File_, Encoding.UTF8))
                {
                    int p = ln.IndexOf('='); if (p <= 0) continue; string k = ln.Substring(0, p).Trim(), v = ln.Substring(p + 1).Trim(); int i; double d;
                    bool b = v == "1"; int.TryParse(v, out i); if (!double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) d = double.NaN;
                    switch (k)
                    {
                        case "theme": s.Theme = i; break; case "cols": s.Cols = i; break; case "density": s.Density = i; break; case "span": s.Span = i; break;
                        case "interval": s.Interval = i; break; case "smooth": s.Smooth = i; break; case "opacity": s.Opacity = i; break; case "chart": s.ChartStyle = i; break;
                        case "topmost": s.Topmost = b; break; case "click": s.ClickThrough = b; break; case "header": s.Header = b; break; case "hotkey": s.Hotkey = b; break;
                        case "grid": s.Grid = b; break; case "alerts": s.Alerts = b; break; case "nvmlwake": s.NvmlWake = b; break; case "fahrenheit": s.Fahrenheit = b; break; case "netbytes": s.NetBytes = b; break; case "batsave": s.BatterySaver = b; break; case "doctor": s.Doctor = b; break;
                        case "px": s.X = d; break; case "py": s.Y = d; break; case "w": s.W = double.IsNaN(d) ? 0 : d; break;
                        case "tiles": s.TilesSet = true; s.Tiles = new List<string>(v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)); break;
                    }
                }
            }
            catch { }
            s.Clamp(); return s;
        }
        public void Clamp()
        {
            Theme = Math.Max(0, Math.Min(Theme, 7)); Cols = Math.Max(0, Math.Min(Cols, 9)); if (Cols > 4 && Cols != 9) Cols = 4; Density = Math.Max(0, Math.Min(Density, 2));
            if (Array.IndexOf(new[] { 30, 60, 120, 300 }, Span) < 0) Span = 60; if (Array.IndexOf(new[] { 100, 250, 500, 1000 }, Interval) < 0) Interval = 250;
            Smooth = Math.Max(0, Math.Min(Smooth, 3)); Opacity = Math.Max(40, Math.Min(Opacity, 100)); ChartStyle = Math.Max(0, Math.Min(ChartStyle, 1));
        }
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir); System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
                List<string> l = new List<string> {
                    "theme=" + Theme, "cols=" + Cols, "density=" + Density, "span=" + Span, "interval=" + Interval, "smooth=" + Smooth, "opacity=" + Opacity, "chart=" + ChartStyle,
                    "topmost=" + B(Topmost), "click=" + B(ClickThrough), "header=" + B(Header), "hotkey=" + B(Hotkey), "grid=" + B(Grid), "alerts=" + B(Alerts), "nvmlwake=" + B(NvmlWake), "fahrenheit=" + B(Fahrenheit), "netbytes=" + B(NetBytes), "batsave=" + B(BatterySaver), "doctor=" + B(Doctor),
                    "px=" + (double.IsNaN(X) ? "" : X.ToString(inv)), "py=" + (double.IsNaN(Y) ? "" : Y.ToString(inv)), "w=" + W.ToString(inv), "tiles=" + string.Join(",", Tiles) };
                string tmp = File_ + ".tmp"; File.WriteAllLines(tmp, l, Encoding.UTF8); if (File.Exists(File_)) File.Replace(tmp, File_, null); else File.Move(tmp, File_);
            }
            catch { }
        }
        static string B(bool b) { return b ? "1" : "0"; }
    }

    class Theme
    {
        public string Name; public Color Bg, Card, Line, Text, Sub, Dim, Head; public Color[] Hues; public bool Light, Gloss; public double Opacity = 1;
        public Color Warn = Color.FromRgb(0xFF, 0xB0, 0x20), Crit = Color.FromRgb(0xFF, 0x5D, 0x6C);
        static Color C(string s) { return (Color)ColorConverter.ConvertFromString(s); }
        static Color[] H(string s) { string[] p = s.Split(','); Color[] c = new Color[p.Length]; for (int i = 0; i < p.Length; i++) c[i] = C(p[i]); return c; }
        // 묶음 색: CPU 솔잎 · 메모리 파랑 · GPU 보라 · 디스크 모래 · 네트워크 하늘 · 온도 장미(경고 노랑·위험 빨강과 안 겹치게) · 전력 연두 · 시스템 회청
        const string DarkHues = "#4FD1A1,#6FA8FF,#A78BFA,#E6C07B,#4CC9F0,#EE9AC8,#B5D66B,#93A4C3";
        public static readonly string[] Names = { "PineDock 따라가기", "유리", "다크", "라이트", "네온", "솔잎", "글로시", "모노" };
        public static Theme Get(int i)
        {
            switch (i)
            {
                case 1: return new Theme { Name = "유리", Bg = C("#1A2130"), Card = C("#232C3D"), Line = C("#3A4760"), Text = C("#EEF3FA"), Sub = C("#9AA8BF"), Dim = C("#66738A"), Head = C("#1E2636"), Hues = H(DarkHues), Opacity = 0.9 };
                case 3: return new Theme { Name = "라이트", Light = true, Bg = C("#EEF0F5"), Card = C("#FFFFFF"), Line = C("#DADFE8"), Text = C("#1B2130"), Sub = C("#5F687B"), Dim = C("#98A0B0"), Head = C("#E6E9F0"), Hues = H("#0F9F74,#2F6FDB,#7350DB,#A87A1E,#1590B8,#B0447C,#5E8F12,#5D6B82"), Warn = C("#C77700"), Crit = C("#D92B3A") };
                case 4: return new Theme { Name = "네온", Bg = C("#06060C"), Card = C("#0D0B18"), Line = C("#1F5F73"), Text = C("#F3EEFF"), Sub = C("#A99DD0"), Dim = C("#6C5F96"), Head = C("#0C0719"), Hues = H("#3DFFB5,#4D9DFF,#C77DFF,#FFD166,#39E6FF,#FF8AD8,#B8FF5C,#9BB0FF") };
                case 5: return new Theme { Name = "솔잎", Bg = C("#0B1F17"), Card = C("#12301F"), Line = C("#285A43"), Text = C("#E8F5EE"), Sub = C("#93BBA8"), Dim = C("#5C8473"), Head = C("#0E281D"), Hues = H("#7FE8BF,#7FB5FF,#B79CFF,#EDCB8A,#66D6F5,#F2A9CF,#C4E27F,#A5B9C9") };
                case 6: return new Theme { Name = "글로시", Gloss = true, Bg = C("#0D1018"), Card = C("#1E2330"), Line = C("#4A5368"), Text = C("#F0F3F8"), Sub = C("#A0A9BA"), Dim = C("#687187"), Head = C("#151923"), Hues = H(DarkHues) };
                case 7: return new Theme { Name = "모노", Bg = C("#141414"), Card = C("#1F1F1F"), Line = C("#3C3C3C"), Text = C("#EDEDED"), Sub = C("#9C9C9C"), Dim = C("#6A6A6A"), Head = C("#191919"), Hues = H("#E8E8E8,#D2D2D2,#E8E8E8,#D2D2D2,#E8E8E8,#D2D2D2,#E8E8E8,#BDBDBD") };
                default: return new Theme { Name = "다크", Bg = C("#15171D"), Card = C("#1F222B"), Line = C("#313747"), Text = C("#E9EDF5"), Sub = C("#8D96A8"), Dim = C("#5E6678"), Head = C("#191B22"), Hues = H(DarkHues) };
            }
        }
        // 0 = PineDock 설정을 읽어 같은 테마로 (PineDock 번호 0~6 → 여기 1~7)
        public static int Resolve(int sel)
        {
            if (sel != 0) return sel;
            try
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PineDock", "settings.cfg");
                if (File.Exists(f)) foreach (string ln in File.ReadAllLines(f)) if (ln.Trim().StartsWith("theme=")) { int v; if (int.TryParse(ln.Trim().Substring(6), out v) && v >= 0 && v <= 6) return v + 1; }
            }
            catch { }
            return 2;
        }
        public static DateTime DockStamp()
        {
            try { return File.GetLastWriteTimeUtc(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PineDock", "settings.cfg")); } catch { return DateTime.MinValue; }
        }
    }
}
