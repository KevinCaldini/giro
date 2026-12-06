using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Giro
{
    public static class Native
    {
        public const int WH_MOUSE_LL = 14;
        public const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202;
        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr mon, int type, out uint dx, out uint dy);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int idx, int v);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        public const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        public static string ClassOf(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }

        public static string ProcessNameOf(IntPtr h)
        {
            try { GetWindowThreadProcessId(h, out uint pid); using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
            catch { return ""; }
        }

        /// <summary>A janela de "imagem arrastada" que o Windows cria quando um arquivo está sendo arrastado.</summary>
        public static bool DragImageVisible() => AnyDragImageVisible();

        [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);

        public enum Under { Desktop, Giro, Other }

        static readonly string[] WallpaperApps = { "wallpaper32", "wallpaper64", "wallpaperengine", "livelywpf", "lively", "Lively.UI.WinUI", "rainmeter", "deskscapes" };

        /// <summary>
        /// O que está embaixo do cursor: a área de trabalho, o próprio Giro ou outra janela.
        /// Usa a mesma regra que o Windows usa para decidir onde o arquivo vai cair (WindowFromPoint).
        /// </summary>
        public static Under WhatIsUnder(POINT p, out string debug)
        {
            debug = "";
            try
            {
                var h = WindowFromPoint(p);
                if (h == IntPtr.Zero) return Under.Desktop;
                var root = GetAncestor(h, 2 /*GA_ROOT*/);
                if (root == IntPtr.Zero) root = h;
                var cls = ClassOf(root);
                GetWindowThreadProcessId(root, out uint pid);
                string proc = "";
                try { using var pr = Process.GetProcessById((int)pid); proc = pr.ProcessName; } catch { }
                debug = $"{cls} / {proc}";
                if (pid == (uint)Environment.ProcessId) return Under.Giro;
                if (cls == "Progman" || cls == "WorkerW" || cls == "SHELLDLL_DefView" || cls == "SysListView32") return Under.Desktop;
                foreach (var w in WallpaperApps) if (proc.Equals(w, StringComparison.OrdinalIgnoreCase)) return Under.Desktop; // papel de parede animado
                if (cls == "SysDragImage") return Under.Desktop;
                return Under.Other;
            }
            catch { return Under.Desktop; }
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc fn, IntPtr l);

        /// <summary>Janelas de primeiro nível visíveis agora, com a posição de cada uma.</summary>
        public static Dictionary<IntPtr, RECT> VisibleTopWindows()
        {
            var map = new Dictionary<IntPtr, RECT>();
            EnumWindows((h, l) => { if (IsWindowVisible(h) && GetWindowRect(h, out var r)) map[h] = r; return true; }, IntPtr.Zero);
            return map;
        }

        /// <summary>Alguma janela "SysDragImage" visível (pode haver várias, uma por programa).</summary>
        public static bool AnyDragImageVisible()
        {
            bool found = false;
            EnumWindows((h, l) => { if (IsWindowVisible(h) && ClassOf(h) == "SysDragImage") { found = true; return false; } return true; }, IntPtr.Zero);
            return found;
        }

        /// <summary>
        /// Procura a "imagem de arrasto" que segue o cursor: uma janela em camadas (que não recebe clique)
        /// que apareceu ou que se moveu desde que o botão foi apertado e está perto do cursor.
        /// A tela Início/Recentes do Explorador não usa a SysDragImage.
        /// </summary>
        public static IntPtr FindDragVisual(Dictionary<IntPtr, RECT> before, POINT cursor, out string info)
        {
            info = null;
            IntPtr found = IntPtr.Zero; string fi = null;
            uint me = (uint)Environment.ProcessId;
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h) || !GetWindowRect(h, out var r)) return true;
                GetWindowThreadProcessId(h, out uint pid);
                if (pid == me) return true;
                int ex = GetWindowLong(h, GWL_EXSTYLE);
                bool layered = (ex & 0x80000) != 0;
                if (!layered) return true;
                int w = r.Right - r.Left, hh = r.Bottom - r.Top;
                if (w <= 0 || hh <= 0 || w > 900 || hh > 900) return true; // imagem de arrasto é pequena
                bool moved = !before.TryGetValue(h, out var old) || old.Left != r.Left || old.Top != r.Top;
                if (!moved) return true;
                bool near = cursor.X >= r.Left - 200 && cursor.X <= r.Right + 200 && cursor.Y >= r.Top - 200 && cursor.Y <= r.Bottom + 200;
                if (!near) return true;
                found = h; fi = $"{ClassOf(h)}/{ProcessNameOf(h)}/ex={ex:X}/{w}x{hh}";
                return false;
            }, IntPtr.Zero);
            info = fi;
            return found;
        }

        /// <summary>Para o registro: janelas em camadas perto do cursor.</summary>
        public static string DescribeLayeredNear(POINT cursor, Dictionary<IntPtr, RECT> before)
        {
            var sb = new StringBuilder();
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h) || !GetWindowRect(h, out var r)) return true;
                int ex = GetWindowLong(h, GWL_EXSTYLE);
                bool near = cursor.X >= r.Left - 200 && cursor.X <= r.Right + 200 && cursor.Y >= r.Top - 200 && cursor.Y <= r.Bottom + 200;
                bool isNew = !before.ContainsKey(h);
                bool moved = before.TryGetValue(h, out var old) && (old.Left != r.Left || old.Top != r.Top);
                if (near && (isNew || moved || (ex & 0x80000) != 0) && (r.Right - r.Left) < 1200)
                    sb.Append($"[{ClassOf(h)}/{ProcessNameOf(h)}/ex={ex:X}/{r.Right - r.Left}x{r.Bottom - r.Top}{(isNew ? "/nova" : "")}{(moved ? "/moveu" : "")}] ");
                return true;
            }, IntPtr.Zero);
            return sb.ToString();
        }

        public static (RECT work, double scale) MonitorAt(POINT p)
        {
            var mon = MonitorFromPoint(p, 2);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(mon, ref mi);
            double scale = 1;
            try { if (GetDpiForMonitor(mon, 0, out uint dx, out _) == 0) scale = dx / 96.0; } catch { }
            return (mi.rcWork, scale);
        }
    }

    /// <summary>Lê os arquivos selecionados na área de trabalho ou numa janela do Explorador.</summary>
    internal static class ShellSelection
    {
        static readonly HashSet<string> SystemExts = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".dll", ".msi", ".bat", ".cmd", ".sys", ".com", ".scr", ".ps1", ".vbs", ".reg", ".url", ".appref-ms" };

        /// <summary>Programas, pastas e coisas do sistema (o círculo não aparece para eles).</summary>
        public static bool IsSystemItem(string p)
        {
            try { if (Directory.Exists(p)) return true; } catch { }
            return SystemExts.Contains(Path.GetExtension(p));
        }

        /// <summary>Atalho (.lnk, como os dos Recentes) vira o arquivo de verdade.</summary>
        public static string ResolveShortcut(string p)
        {
            if (!p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return p;
            try
            {
                dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                string t = sh.CreateShortcut(p).TargetPath;
                Marshal.FinalReleaseComObject(sh);
                if (!string.IsNullOrEmpty(t) && File.Exists(t)) return t;
            }
            catch { }
            return p;
        }

        public static List<string> Get(IntPtr rootWindow)
        {
            var result = new List<string>();
            dynamic shell = null, windows = null;
            try
            {
                var cls = Native.ClassOf(rootWindow);
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                windows = shell.Windows();
                dynamic doc = null;
                if (cls == "Progman" || cls == "WorkerW")
                {
                    int hwnd = 0;
                    dynamic desk = windows.FindWindowSW(0, null, 8 /*SWC_DESKTOP*/, ref hwnd, 1 /*SWFO_NEEDDISPATCH*/);
                    doc = desk?.Document;
                }
                else
                {
                    foreach (dynamic w in windows)
                    {
                        try { if (new IntPtr((long)w.HWND) == rootWindow) { doc = w.Document; break; } } catch { }
                    }
                }
                if (doc != null)
                    foreach (dynamic item in doc.SelectedItems())
                    {
                        try { string p = item.Path; if (!string.IsNullOrEmpty(p)) result.Add(p); } catch { }
                    }
            }
            catch { }
            finally
            {
                try { if (windows != null) Marshal.FinalReleaseComObject(windows); } catch { }
                try { if (shell != null) Marshal.FinalReleaseComObject(shell); } catch { }
            }
            return result;
        }
    }

    internal static class Thumbs
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm); }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; public SIZE(int x, int y) { cx = x; cy = y; } }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItemImageFactory ppv);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
        [StructLayout(LayoutKind.Sequential)] struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public uint f0, f1, f2; public IntPtr dshSection; public int dsOffset; }
        [DllImport("gdi32.dll", EntryPoint = "GetObject")] static extern int GetDib(IntPtr h, int c, ref DIBSECTION ds);
        [DllImport("gdi32.dll", EntryPoint = "GetObject")] static extern int GetBmp(IntPtr h, int c, ref BITMAP b);

        /// <summary>Miniatura do arquivo (prévia real para imagens e PDFs, senão o ícone).</summary>
        public static ImageSource Load(string path, int px, bool iconOnly = false)
        {
            try
            {
                SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var f);
                try
                {
                    int flags = 0x1 | (iconOnly ? 0x4 : 0); // BIGGERSIZEOK (+ ICONONLY)
                    if (f.GetImage(new SIZE(px, px), flags, out IntPtr hbm) == 0 && hbm != IntPtr.Zero)
                    {
                        try { return FromHBitmap(hbm); } finally { DeleteObject(hbm); }
                    }
                }
                finally { Marshal.ReleaseComObject(f); }
            }
            catch { }
            return null;
        }

        static ImageSource FromHBitmap(IntPtr hbm)
        {
            var ds = new DIBSECTION();
            bool isDib = GetDib(hbm, Marshal.SizeOf<DIBSECTION>(), ref ds) == Marshal.SizeOf<DIBSECTION>();
            var bmp = ds.dsBm;
            if (!isDib) { bmp = new BITMAP(); GetBmp(hbm, Marshal.SizeOf<BITMAP>(), ref bmp); }
            bool topDown = isDib && ds.dsBmih.biHeight < 0;
            if (bmp.bmBitsPixel == 32 && bmp.bmBits != IntPtr.Zero)
            {
                int w = bmp.bmWidth, h = Math.Abs(bmp.bmHeight), stride = bmp.bmWidthBytes;
                var buf = new byte[stride * h];
                Marshal.Copy(bmp.bmBits, buf, 0, buf.Length);
                var flipped = buf;
                if (!topDown)
                {
                    flipped = new byte[buf.Length];
                    for (int y = 0; y < h; y++) Buffer.BlockCopy(buf, y * stride, flipped, (h - 1 - y) * stride, stride);
                }
                bool anyAlpha = false;
                for (int i = 3; i < flipped.Length; i += 4) if (flipped[i] != 0) { anyAlpha = true; break; }
                if (!anyAlpha) for (int i = 3; i < flipped.Length; i += 4) flipped[i] = 255;
                bool straight = false;
                for (int i = 0; i < flipped.Length; i += 4)
                {
                    byte al = flipped[i + 3];
                    if (flipped[i] > al || flipped[i + 1] > al || flipped[i + 2] > al) { straight = true; break; }
                }
                var src = BitmapSource.Create(w, h, 96, 96, straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32, null, flipped, stride);
                src.Freeze();
                return src;
            }
            var s = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            s.Freeze();
            return s;
        }
    }
}
