using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Giro
{
    /// <summary>
    /// Quadradinho invisível que fica embaixo do cursor quando ele chega na área de trabalho.
    /// Se um arquivo estiver sendo arrastado, o próprio Windows avisa este quadradinho (DragEnter),
    /// e assim o Giro sabe que é um arraste de arquivo, de qualquer lugar (inclusive Início/Recentes).
    /// Ele recusa o arquivo, então nada cai nele.
    /// </summary>
    internal sealed class SensorWindow : Window
    {
        const int SizePx = 32;
        public event Action<List<string>> FilesDetected;
        IntPtr _hwnd;
        bool _shown;

        public SensorWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; ShowInTaskbar = false; Topmost = true;
            ShowActivated = false; ResizeMode = ResizeMode.NoResize; Width = 8; Height = 8; Title = "Giro sensor";
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // quase invisível, mas "existe" para o Windows
            AllowDrop = true;
            DragEnter += OnDrag;
            DragOver += (s, e) => { e.Effects = DragDropEffects.None; e.Handled = true; };
            SourceInitialized += (s, e) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
                Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
            };
        }

        void OnDrag(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            var files = (e.Data.GetData(DataFormats.FileDrop) as string[])?.ToList();
            Park();
            if (files != null && files.Count > 0) FilesDetected?.Invoke(files);
        }

        public void FollowCursor(Native.POINT p)
        {
            if (_hwnd == IntPtr.Zero) { new WindowInteropHelper(this).EnsureHandle(); }
            if (!_shown) { Show(); _shown = true; }
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, p.X - SizePx / 2, p.Y - SizePx / 2, SizePx, SizePx, 0x0010 | 0x0040);
        }

        /// <summary>Tira da frente (sem fechar).</summary>
        public void Park()
        {
            if (!_shown || _hwnd == IntPtr.Zero) return;
            Native.SetWindowPos(_hwnd, IntPtr.Zero, -32000, -32000, 1, 1, 0x0010 | 0x0004);
        }
    }
}
