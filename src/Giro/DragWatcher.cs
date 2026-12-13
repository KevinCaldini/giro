using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace Giro
{
    /// <summary>
    /// Observa o mouse do sistema. Quando um arquivo começa a ser arrastado na área de trabalho
    /// (ou numa janela do Explorador), avisa com a lista de arquivos selecionados.
    /// </summary>
    internal sealed class DragWatcher : IDisposable
    {
        public event Action<List<string>, Native.POINT, bool> DragStarted;
        public event Action DragEnded;
        public event Action<Native.POINT> MouseDown;
        public event Action<Native.POINT, int> Wheel;
        /// <summary>Durante o arrasto: true quando o cursor está em cima da área de trabalho (ou do Giro).</summary>
        public event Action<bool, Native.POINT> OverDesktop;
        DispatcherTimer _track;
        bool? _lastOver;
        string _lastDbg;

        readonly Dispatcher _ui;
        Thread _thread;
        uint _threadId;
        IntPtr _hook;
        Native.HookProc _proc;
        bool _down, _armed;
        Native.POINT _downPt;
        DispatcherTimer _poll;
        DateTime _pollStart;
        IntPtr _root;
        bool _dragging;

        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint id, uint msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint msg; public IntPtr w, l; public uint time; public Native.POINT pt; }

        SensorWindow _sensor;
        public DragWatcher(Dispatcher ui)
        {
            _ui = ui;
            _sensor = new SensorWindow();
            _sensor.FilesDetected += OnSensorFiles;
        }

        public void Start()
        {
            _thread = new Thread(() =>
            {
                _threadId = GetCurrentThreadId();
                _proc = HookCallback;
                _hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _proc, Native.GetModuleHandle(null), 0);
                while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) { }
                if (_hook != IntPtr.Zero) Native.UnhookWindowsHookEx(_hook);
            }) { IsBackground = true, Name = "Giro mouse" };
            _thread.Start();
        }

        IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                int msg = wParam.ToInt32();
                var info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                if (msg == Native.WM_LBUTTONDOWN)
                {
                    _down = true; _armed = false; _downPt = info.pt;
                    var pt = info.pt;
                    _ui.BeginInvoke(() => OnDown(pt));
                }
                else if (msg == Native.WM_MOUSEMOVE && _down && !_armed)
                {
                    int dx = info.pt.X - _downPt.X, dy = info.pt.Y - _downPt.Y;
                    if (dx * dx + dy * dy > 100) { _armed = true; _ui.BeginInvoke(OnArmed); }
                }
                else if (msg == 0x020A) // WM_MOUSEWHEEL
                {
                    var pt = info.pt; int delta = (short)((info.mouseData >> 16) & 0xFFFF);
                    _ui.BeginInvoke(() => Wheel?.Invoke(pt, delta));
                }
                else if (msg == Native.WM_LBUTTONUP)
                {
                    _down = false;
                    _ui.BeginInvoke(OnUp);
                }
            }
            return Native.CallNextHookEx(_hook, code, wParam, lParam);
        }

        Dictionary<IntPtr, Native.RECT> _before = new();

        void OnDown(Native.POINT pt)
        {
            _root = Native.GetAncestor(Native.WindowFromPoint(pt), 2 /*GA_ROOT*/);
            try { _before = Native.VisibleTopWindows(); } catch { _before = new(); }
            MouseDown?.Invoke(pt);
        }

        bool FromExplorer()
        {
            if (_root == IntPtr.Zero) return false;
            var cls = Native.ClassOf(_root);
            bool desktop = cls == "Progman" || cls == "WorkerW";
            bool isExplorer = Native.ProcessNameOf(_root).Equals("explorer", StringComparison.OrdinalIgnoreCase);
            if (!isExplorer) return false;
            if (desktop || cls == "CabinetWClass") return true;
            // tela Início/Recentes: a lista fica numa janela "ilha XAML" por cima do Explorador
            if (cls.Contains("Xaml", StringComparison.OrdinalIgnoreCase)) return true;
            var owner = Native.GetAncestor(_root, 3 /*GA_ROOTOWNER*/);
            return owner != IntPtr.Zero && Native.ClassOf(owner) == "CabinetWClass";
        }

        void OnArmed()
        {
            Log.Write($"arrasto começou em: {Native.ClassOf(_root)} / {Native.ProcessNameOf(_root)}");
            if (!Settings.Current.Enabled || !FromExplorer()) return;
            _poll?.Stop();
            _pollStart = DateTime.Now;
            _poll = new DispatcherTimer(DispatcherPriority.Normal, _ui) { Interval = TimeSpan.FromMilliseconds(40) };
            bool logged = false;
            _poll.Tick += (s, e) =>
            {
                if (!_down) { _poll.Stop(); _sensor.Park(); return; }
                double ms = (DateTime.Now - _pollStart).TotalMilliseconds;
                if (!logged && ms > 1500)
                {
                    logged = true;
                    try { Native.GetCursorPos(out var lp); Log.Write("ainda sem imagem de arrasto. Perto do cursor: " + Native.DescribeLayeredNear(lp, _before)); } catch { }
                }
                if (!Native.DragImageVisible())
                {
                    // plano B: quando o cursor chega na área de trabalho, o sensor pergunta ao Windows se há um arquivo sendo arrastado
                    Native.GetCursorPos(out var cp);
                    var uu = ms > 150 ? Native.WhatIsUnder(cp, out _) : Native.Under.Other;
                    if (uu == Native.Under.Desktop || uu == Native.Under.Giro) _sensor.FollowCursor(cp);
                    else _sensor.Park();
                    return;
                }
                _poll.Stop();
                _sensor.Park();
                Begin(SelectionFiles());
            };
            _poll.Start();
        }

        void OnSensorFiles(List<string> files)
        {
            if (!_down || _dragging) return;
            _poll?.Stop();
            Log.Write($"arrasto detectado pelo sensor: {string.Join(", ", files)}");
            Begin(files);
        }

        List<string> SelectionFiles()
        {
            var selRoot = _root;
            if (Native.ClassOf(selRoot) is var rc && rc != "Progman" && rc != "WorkerW" && rc != "CabinetWClass")
            {
                var owner = Native.GetAncestor(_root, 3 /*GA_ROOTOWNER*/);
                if (owner != IntPtr.Zero) selRoot = owner;
            }
            var files = ShellSelection.Get(selRoot);
            Log.Write($"arquivo arrastado: {string.Join(", ", files)}");
            return files;
        }

        void Begin(List<string> files)
        {
                files = files.Select(ShellSelection.ResolveShortcut).ToList();
                if (files.Count > 0 && files.All(ShellSelection.IsSystemItem)) return; // .exe, pastas etc.
                files = files.Where(f => Formats.CategoryOf(f) != Category.None).ToList();
                Native.GetCursorPos(out var p);
                _dragging = true;
                var under = Native.WhatIsUnder(p, out _);
                bool over = under != Native.Under.Other || !Settings.Current.OnlyDesktop;
                _lastOver = over;
                DragStarted?.Invoke(files, p, over);
                StartTracking();
        }

        void StartTracking()
        {
            _track?.Stop();
            _track = new DispatcherTimer(DispatcherPriority.Normal, _ui) { Interval = TimeSpan.FromMilliseconds(50) };
            _track.Tick += (s, e) =>
            {
                if (!_dragging) { _track.Stop(); return; }
                Native.GetCursorPos(out var p);
                var u = Native.WhatIsUnder(p, out var dbg);
                if (dbg != _lastDbg) { _lastDbg = dbg; Log.Write($"cursor em cima de: {dbg} -> {u}"); }
                bool over = u != Native.Under.Other || !Settings.Current.OnlyDesktop;
                _lastOver = over;
                OverDesktop?.Invoke(over, p); // a cada passo: o círculo decide se aparece, pela posição do cursor
            };
            _track.Start();
        }

        void OnUp()
        {
            _poll?.Stop();
            _track?.Stop();
            _sensor?.Park();
            if (_dragging) { _dragging = false; DragEnded?.Invoke(); }
        }

        public void Dispose()
        {
            try { if (_threadId != 0) PostThreadMessage(_threadId, 0x12 /*WM_QUIT*/, IntPtr.Zero, IntPtr.Zero); } catch { }
        }
    }
}
