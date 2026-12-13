using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace Giro
{
    /// <summary>O círculo: arquivo no meio, 4 formatos favoritos em volta e "Outros" embaixo.</summary>
    public sealed class RingWindow : Window
    {
        // geometria (em DIPs)
        internal const double W = 440, H = 474, CX = 220, CY = 214;
        internal const double R = 190, Rin = 128, Gap = 10, CR = 114, Lift = 6;
        static readonly double[] Centers = { 162, 234, 306, 18, 90 }; // favorito, pasta Converter, pasta Recursos, favorito, Outros (embaixo)
        const int SlotConvert = 1, SlotTools = 2;
        static int FavIndex(int slot) => slot == 0 ? 0 : slot == 3 ? 1 : -1;

        // cores no estilo Mica escuro (iguais ao meio)
        // mesmas cores do painel "Outros" (Windows 11 escuro)
        // cores do tema (escuro ou claro), iguais às do painel "Outros"
        static Brush Surface => Theme.Surface;
        static Brush SurfaceHover => Theme.SurfaceHover;
        static Brush SurfaceOff => Theme.SurfaceOff;
        static Brush Edge => Theme.Edge;
        static Brush EdgeHover => Theme.EdgeHover;
        static Brush TextMain => Theme.Text;
        static Brush TextSub => Theme.TextSub;
        static Brush Accent => Theme.Accent;
        /// <summary>O círculo foi montado com o tema claro.</summary>
        public readonly bool BuiltLight = Theme.Light;
        public bool IsIdle => _state == State.Hidden;
        static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

        enum State { Hidden, Waiting, Loaded, Converting, Done, Error }
        State _state = State.Hidden;

        readonly Canvas _root = new Canvas { Width = W, Height = H };
        readonly Canvas[] _groups = new Canvas[5];
        readonly TranslateTransform[] _lift = new TranslateTransform[5];
        readonly Path[] _segEdge = new Path[5], _segFill = new Path[5], _hotBar = new Path[5];
        readonly SegmentLabel[] _labels = new SegmentLabel[5];
        readonly Grid _center = new Grid { Width = CR * 2 - 20, Height = CR * 2 - 20 };
        readonly TextBlock _hintLeft = new TextBlock(), _hintRight = new TextBlock();
        readonly Border _hint;
        readonly ScaleTransform _scale = new ScaleTransform(1, 1, CX, CY);
        TextBlock _pillText;

        List<string> _files = new();
        List<Option> _options = new();
        List<Option> _favs = new();
        int _hot = -1;
        bool _dropped, _dragActive, _dragHidden, _shownThisDrag;
        List<string> _outputs = new();
        DispatcherTimer _autoClose;
        OthersWindow _others;
        IntPtr _hwnd;
        bool _escRegistered;
        ImageSource _thumb;
        string _meta = "";
        int _filesVersion;

        // pasta aberta dentro do círculo
        Group? _folder;
        int _page;
        List<Option> _folderItems = new();
        static readonly int[] FolderOrder = { 1, 2, 0, 3 }; // cima-esq, cima-dir, baixo-esq, baixo-dir
        const int HitPrev = 20, HitNext = 21;
        const double ArrowR = 17;
        static readonly Point PrevAt = new(CX - R + ArrowR, CY - R + ArrowR), NextAt = new(CX + R - ArrowR, CY - R + ArrowR);
        Border _prev, _next;
        readonly TextBlock _tipText = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Theme.B(0xC8C8C8, 0x505050) };
        Border _tip;
        DispatcherTimer _spring;
        int _springHit = -1;

        public bool IsBusy => _state == State.Converting;

        public RingWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; ShowActivated = false;
            Width = W; Height = H; Title = "Giro";
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            Content = _root;
            _root.RenderTransform = _scale;
            _root.AllowDrop = true;

            for (int i = 0; i < 5; i++)
            {
                var g = SegmentGeometry(Centers[i]);
                var grp = new Canvas { Width = W, Height = H };
                _lift[i] = new TranslateTransform();
                grp.RenderTransform = _lift[i];
                // sombra separada (o texto fica nítido)
                grp.Children.Add(new Path { Data = g, Fill = Brushes.Black, Stroke = Brushes.Black, StrokeThickness = 8, StrokeLineJoin = PenLineJoin.Round, Opacity = Theme.Light ? 0.13 : 0.5, IsHitTestVisible = false,
                    Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 6, Direction = 270, Opacity = Theme.Shadow(0.55), Color = Colors.Black } });
                _segEdge[i] = new Path { Data = g, Fill = Edge, Stroke = Edge, StrokeThickness = 8, StrokeLineJoin = PenLineJoin.Round };
                _segFill[i] = new Path { Data = g, Fill = Surface, Stroke = Surface, StrokeThickness = 6, StrokeLineJoin = PenLineJoin.Round };
                _labels[i] = new SegmentLabel(Centers[i]) { Width = W, Height = H, IsHitTestVisible = false };
                // indicador azul de seleção (igual ao da lista)
                double rb = Rin + 6.5, c = Centers[i];
                var fig = new PathFigure { StartPoint = P(rb, c - 9) };
                fig.Segments.Add(new ArcSegment(P(rb, c + 9), new Size(rb, rb), 0, false, SweepDirection.Clockwise, true));
                _hotBar[i] = new Path { Data = new PathGeometry(new[] { fig }), Stroke = Accent, StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = 0, IsHitTestVisible = false };
                grp.Children.Add(_segEdge[i]); grp.Children.Add(_segFill[i]); grp.Children.Add(_hotBar[i]); grp.Children.Add(_labels[i]);
                _groups[i] = grp;
                _root.Children.Add(grp);
            }

            // meio
            var discShadow = new Ellipse { Width = CR * 2, Height = CR * 2, Fill = Brushes.Black, Opacity = Theme.Light ? 0.12 : 0.55, IsHitTestVisible = false, Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = Theme.Shadow(0.6) } };
            Canvas.SetLeft(discShadow, CX - CR); Canvas.SetTop(discShadow, CY - CR);
            _root.Children.Add(discShadow);
            var disc = new Ellipse { Width = CR * 2, Height = CR * 2, Fill = Surface, Stroke = Edge, StrokeThickness = 1 };
            Canvas.SetLeft(disc, CX - CR); Canvas.SetTop(disc, CY - CR);
            _root.Children.Add(disc);
            Canvas.SetLeft(_center, CX - CR + 10); Canvas.SetTop(_center, CY - CR + 10);
            _root.Children.Add(_center);

            // setas da pasta, nos cantos de cima de um quadrado invisível em volta do círculo
            _prev = MakeArrow(PrevAt, false);
            _next = MakeArrow(NextAt, true);
            _root.Children.Add(_prev); _root.Children.Add(_next);

            // caixinha embaixo que explica a opção do mouse
            _tip = new Border
            {
                Background = Surface, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(12, 6, 12, 7), Child = _tipText, MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Center,
                Opacity = 0, IsHitTestVisible = false,
                Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Direction = 270, Opacity = Theme.Shadow(0.45), Color = Colors.Black },
            };
            var tipHost = new Grid { Width = W, IsHitTestVisible = false };
            tipHost.Children.Add(_tip);
            Canvas.SetLeft(tipHost, 0); Canvas.SetTop(tipHost, CY + R + 12);
            _root.Children.Add(tipHost);

            // dica embaixo
            _hintLeft.FontSize = 11.5; _hintLeft.Foreground = Theme.B(0xD0D0D0, 0x3A3A3A);
            _hintRight.FontSize = 11.5; _hintRight.Foreground = Theme.TextFaint; _hintRight.Text = "Esc cancela";
            var hg = new Grid { Width = 286 };
            hg.Children.Add(_hintLeft); _hintRight.HorizontalAlignment = HorizontalAlignment.Right; hg.Children.Add(_hintRight);
            _hint = new Border
            {
                Background = Surface, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(14, 7, 14, 8), Child = hg,
            };
            Canvas.SetLeft(_hint, CX - 158); Canvas.SetTop(_hint, CY + R + 16);

            _root.MouseMove += (s, e) => { if (_state == State.Loaded) SetHot(HitTest(e.GetPosition(_root))); };
            _root.MouseLeave += (s, e) => { if (_state == State.Loaded) SetHot(-1); };
            _root.MouseLeftButtonUp += OnClick;
            _root.DragEnter += OnDragOver;
            _root.DragOver += OnDragOver;
            _root.DragLeave += (s, e) => { _dragActive = false; _spring?.Stop(); _springHit = -1; if (_state == State.Waiting || _state == State.Loaded) SetHot(-1); };
            _root.Drop += OnDrop;

            SourceInitialized += (s, e) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
                Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
                HwndSource.FromHwnd(_hwnd).AddHook(WndProc);
            };
        }

        Border MakeArrow(Point at, bool right)
        {
            var b = new Border
            {
                Width = ArrowR * 2, Height = ArrowR * 2, CornerRadius = new CornerRadius(ArrowR),
                Background = Surface, BorderBrush = Edge, BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Direction = 270, Opacity = Theme.Shadow(0.5), Color = Colors.Black },
                Child = new Path
                {
                    Data = Geometry.Parse(right ? "M0,0 L5,5 L0,10" : "M5,0 L0,5 L5,10"), Stroke = TextMain,
                    StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                    Width = 6, Height = 11, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(right ? 2 : 0, 0, right ? 0 : 2, 0),
                },
            };
            Canvas.SetLeft(b, at.X - ArrowR); Canvas.SetTop(b, at.Y - ArrowR);
            return b;
        }

        int Pages => Math.Max(1, (_folderItems.Count + 3) / 4);

        void EnterFolder(Group g)
        {
            _folder = g; _page = 0;
            _folderItems = _options.Where(o => o.Compatible && o.Group == g)
                .OrderBy(o => _favs.Any(f => f.Target.Id == o.Target.Id) ? 0 : 1).ToList();
            RefreshSlots();
        }

        void ExitFolder()
        {
            if (_folder == null) return;
            _folder = null; _page = 0; _folderItems.Clear();
            RefreshSlots();
        }

        void Page(int d)
        {
            int np = Math.Clamp(_page + d, 0, Pages - 1);
            if (np == _page) return;
            _page = np;
            RefreshSlots();
        }

        /// <summary>Atualiza nomes, ícones e setas das 5 posições.</summary>
        void RefreshSlots()
        {
            if (_folder == null)
            {
                foreach (int i in new[] { 0, 3 })
                {
                    var o = FavAt(i);
                    _labels[i].Set(o?.Target.Badge, o?.Target.Icon, o?.Target.Color);
                }
                _labels[SlotConvert].Set("CONVERTER", "folder", null);
                _labels[SlotTools].Set("RECURSOS", "tools", null);
                _labels[4].Set("OUTROS", "more", null);
            }
            else
            {
                for (int k = 0; k < 4; k++) { var o = SlotOption(k); _labels[k].Set(o?.Target.Badge, o?.Target.Icon, o?.Target.Color); }
                _labels[4].Set("VOLTAR", "back", null);
            }
            bool many = _folder != null && Pages > 1;
            _prev.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
            _next.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
            _prev.Opacity = _page > 0 ? 1 : 0.35;
            _next.Opacity = _page < Pages - 1 ? 1 : 0.35;
            _hot = -2;
            SetHot(-1);
        }

        string Describe(int hit)
        {
            if (hit == HitPrev) return "Opções anteriores";
            if (hit == HitNext) return "Mais opções desta pasta";
            if (SlotOption(hit) is Option o) return Formats.Describe(o);
            if (_folder != null) return hit == 4 ? "Volta para o início" : null;
            return hit switch
            {
                SlotConvert => "Transforma o arquivo em outro formato",
                SlotTools => "Comprimir, limpar dados, legendar e mais",
                4 => "Todas as opções, com pesquisa",
                _ => null,
            };
        }

        void ShowTip(string text)
        {
            if (_tip == null) return;
            if (!string.IsNullOrEmpty(text)) _tipText.Text = text;
            _tip.BeginAnimation(OpacityProperty, new DoubleAnimation(string.IsNullOrEmpty(text) ? 0 : 1, TimeSpan.FromMilliseconds(120)));
        }

        /// <summary>O que está em cada posição: favorito, ou item da pasta aberta.</summary>
        Option SlotOption(int k)
        {
            if (_folder == null) return FavAt(k);
            if (k < 0 || k > 3) return null;
            int i = _page * 4 + Array.IndexOf(FolderOrder, k);
            return i < _folderItems.Count ? _folderItems[i] : null;
        }

        // ---------- geometria ----------
        static Point P(double r, double deg) { double a = deg * Math.PI / 180; return new Point(CX + r * Math.Cos(a), CY + r * Math.Sin(a)); }

        static Geometry SegmentGeometry(double c)
        {
            double a0 = c - 36, a1 = c + 36;
            double g = Gap + 8; // + a borda arredondada (traço de 8)
            double ro = R - 4, ri = Rin + 4;
            double oo = Math.Asin(g / 2 / ro) * 180 / Math.PI, io = Math.Asin(g / 2 / ri) * 180 / Math.PI;
            var fig = new PathFigure { StartPoint = P(ro, a0 + oo), IsClosed = true, IsFilled = true };
            fig.Segments.Add(new ArcSegment(P(ro, a1 - oo), new Size(ro, ro), 0, false, SweepDirection.Clockwise, true));
            fig.Segments.Add(new LineSegment(P(ri, a1 - io), true));
            fig.Segments.Add(new ArcSegment(P(ri, a0 + io), new Size(ri, ri), 0, false, SweepDirection.Counterclockwise, true));
            var geo = new PathGeometry(new[] { fig });
            geo.Freeze();
            return geo;
        }

        int HitTest(Point p)
        {
            if (_folder != null && Pages > 1)
            {
                if ((p - PrevAt).Length <= ArrowR + 3) return _page > 0 ? HitPrev : -3;
                if ((p - NextAt).Length <= ArrowR + 3) return _page < Pages - 1 ? HitNext : -3;
            }
            double dx = p.X - CX, dy = p.Y - CY, d = Math.Sqrt(dx * dx + dy * dy);
            if (d < Rin - 2) return d <= CR ? 10 : -1; // 10 = meio
            if (d > R + Lift + 2) return -1;
            double a = Math.Atan2(dy, dx) * 180 / Math.PI; if (a < 0) a += 360;
            for (int i = 0; i < 5; i++)
            {
                double diff = Math.Abs(((a - Centers[i]) % 360 + 540) % 360 - 180);
                if (diff <= 36) return i;
            }
            return -1;
        }

        // ---------- abrir / fechar ----------
        public void ShowForDrag(List<string> files, Native.POINT cursor, bool visible)
        {
            _dropped = false;
            _dragActive = true;
            _dragHidden = false;
            _shownThisDrag = visible;
            if (_state == State.Converting) return;
            SetFiles(files);
            SetState(State.Waiting);
            PlaceNear(cursor);
            Appear();
            if (!visible)
            {
                // arrasto começou numa pasta: fica escondido até o arquivo chegar na área de trabalho
                _dragHidden = true;
                BeginAnimation(OpacityProperty, null);
                Opacity = 0;
                SetClickThrough(true);
            }
        }

        public void ShowWithFiles(List<string> files)
        {
            Native.GetCursorPos(out var p);
            _dragHidden = false;
            SetFiles(files);
            SetState(State.Loaded);
            PlaceNear(p, center: true);
            Appear();
        }

        /// <summary>
        /// Durante o arrasto: some quando o cursor sai da área de trabalho (ex.: em cima do navegador).
        /// Na primeira vez que aparece, vai para um lugar livre da área de trabalho (não fica em cima da pasta aberta).
        /// Depois que apareceu, continua visível enquanto o cursor estiver perto dele, para dar tempo de soltar.
        /// </summary>
        public void SetDragVisible(bool over, Native.POINT p)
        {
            if (_state != State.Waiting || _dropped) return;
            bool want = over || (_shownThisDrag && NearRing(p));
            if (!want && !_dragHidden)
            {
                _dragHidden = true;
                BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(110)));
                SetClickThrough(true);
            }
            else if (want && _dragHidden)
            {
                if (!_shownThisDrag) PlaceForDrag(p);
                _shownThisDrag = true;
                _dragHidden = false;
                SetClickThrough(false);
                BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(140)));
            }
        }

        /// <summary>O cursor está em cima do círculo ou bem perto dele.</summary>
        bool NearRing(Native.POINT p)
        {
            if (_hwnd == IntPtr.Zero || !Native.GetWindowRect(_hwnd, out var r)) return false;
            double scale = (r.Right - r.Left) / (double)W;
            if (scale <= 0) return false;
            double cx = r.Left + CX * scale, cy = r.Top + CY * scale;
            double dx = p.X - cx, dy = p.Y - cy, lim = (R + 90) * scale;
            return dx * dx + dy * dy < lim * lim;
        }

        /// <summary>
        /// Escolhe onde mostrar o círculo: um lugar em que ele inteiro fique sobre a área de trabalho
        /// (e não em cima de uma janela aberta), fora de baixo do cursor e o mais perto dele possível.
        /// </summary>
        void PlaceForDrag(Native.POINT cursor)
        {
            if (_hwnd == IntPtr.Zero) return;
            var (work, scale) = Native.MonitorAt(cursor);
            int width = work.Right - work.Left, height = work.Bottom - work.Top;
            int ringR = (int)((R + 30) * scale);
            int baseX = (work.Left + work.Right) / 2, baseY = (work.Top + work.Bottom) / 2 - (int)(16 * scale);
            double[] fx = { 0, -0.25, 0.25, -0.33, 0.33, -0.12, 0.12 };
            double[] fy = { 0, -0.2, 0.2 };
            int halfW = (int)(CX * scale), halfH = (int)(CY * scale);
            (int x, int y) best = (int.MinValue, 0);
            int bestScore = -1; double bestDist = double.MaxValue;
            foreach (var oy in fy)
            foreach (var ox in fx)
            {
                int cx = Math.Clamp(baseX + (int)(ox * width), work.Left + halfW, Math.Max(work.Left + halfW, work.Right - halfW));
                int cy = Math.Clamp(baseY + (int)(oy * height), work.Top + halfH, Math.Max(work.Top + halfH, work.Bottom - (int)((H - CY) * scale)));
                double dx = cursor.X - cx, dy = cursor.Y - cy, dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist < ringR) continue; // não aparece embaixo do cursor
                int score = 0;
                var pts = new List<Native.POINT> { new Native.POINT { X = cx, Y = cy } };
                for (int k = 0; k < 8; k++)
                {
                    double a = k * Math.PI / 4;
                    pts.Add(new Native.POINT { X = cx + (int)(Math.Cos(a) * R * scale), Y = cy + (int)(Math.Sin(a) * R * scale) });
                }
                foreach (var q in pts) if (Native.WhatIsUnder(q, out _) != Native.Under.Other) score++;
                if (score > bestScore || (score == bestScore && dist < bestDist)) { bestScore = score; bestDist = dist; best = (cx, cy); }
            }
            if (best.x == int.MinValue) return; // fica onde está
            Log.Write($"círculo reposicionado ({bestScore}/9 sobre a área de trabalho)");
            int w = (int)(W * scale), h2 = (int)(H * scale);
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, best.x - halfW, best.y - halfH, w, h2, 0x0010);
        }

        void SetClickThrough(bool on)
        {
            if (_hwnd == IntPtr.Zero) return;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, on ? ex | 0x20 : ex & ~0x20);
        }

        void Appear()
        {
            SetClickThrough(false);
            Opacity = 0;
            if (!IsVisible) Show();
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            RegisterEsc(true);
        }

        public void Dismiss()
        {
            if (_state == State.Hidden || _state == State.Converting) return;
            _others?.Close(); _others = null;
            _autoClose?.Stop();
            _state = State.Hidden;
            RegisterEsc(false);
            var a = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(110));
            a.Completed += (s, e) => { if (_state == State.Hidden) Hide(); };
            BeginAnimation(OpacityProperty, a);
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.94, TimeSpan.FromMilliseconds(110)));
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 0.94, TimeSpan.FromMilliseconds(110)));
        }

        /// <summary>Coloca o círculo no meio do monitor, sem ficar embaixo do cursor no começo do arrasto.</summary>
        void PlaceNear(Native.POINT cursor, bool center = false)
        {
            if (_hwnd == IntPtr.Zero) { var h = new WindowInteropHelper(this); h.EnsureHandle(); _hwnd = h.Handle; }
            var (work, scale) = Native.MonitorAt(cursor);
            int w = (int)(W * scale), h2 = (int)(H * scale);
            int ringR = (int)((R + 30) * scale);
            int cx = (work.Left + work.Right) / 2, cy = (work.Top + work.Bottom) / 2 - (int)(16 * scale);
            if (!center)
            {
                int dx = cursor.X - cx, dy = cursor.Y - cy;
                if (dx * dx + dy * dy < ringR * ringR)
                {
                    int shift = (work.Right - work.Left) / 4;
                    cx += cursor.X < cx ? shift : -shift;
                }
            }
            int x = cx - (int)(CX * scale), y = cy - (int)(CY * scale);
            x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - w));
            y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h2));
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h2, 0x0010);
        }

        // ---------- conteúdo ----------
        void SetFiles(List<string> files)
        {
            _files = files ?? new List<string>();
            int version = ++_filesVersion;
            _thumb = _files.Count > 0 ? Thumbs.Load(_files[0], 128) : null;
            _meta = FileSize();
            if (_files.Count == 1 && Formats.CategoryOf(_files[0]) == Category.Pdf)
            {
                var f = _files[0];
                Task.Run(() => Converter.PdfPageCount(f)).ContinueWith(t =>
                {
                    if (version != _filesVersion || t.Result <= 0) return;
                    _meta = $"{_meta} · {t.Result} {(t.Result == 1 ? "página" : "páginas")}";
                    if (_state == State.Loaded || _state == State.Waiting) BuildCenter();
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            _options = Formats.OptionsFor(_files);
            _favs = Formats.Favorites(_files, _options);
            _folder = null; _page = 0; _folderItems.Clear();
            RefreshSlots();
        }

        public void RefreshFavorites() { if (_files.Count > 0) { SetFiles(_files); BuildCenter(); } }

        Option FavAt(int slot) { int f = FavIndex(slot); return f >= 0 && f < _favs.Count ? _favs[f] : null; }
        bool HasGroup(Group g) => _options != null && _options.Any(o => o.Compatible && o.Group == g);
        bool SlotOff(int k) => _folder != null ? (k < 4 && SlotOption(k) == null) : k switch
        {
            0 or 3 => FavAt(k) == null,
            SlotConvert => !HasGroup(Group.Converter),
            SlotTools => !HasGroup(Group.Recursos),
            _ => false,
        };

        void SetHot(int i)
        {
            if (i == 10) i = -1;
            if (i == -3) i = -1;
            if (i >= 0 && i < 5 && SlotOff(i)) i = -1;
            if (_files.Count == 0 && i >= 0) i = -1;
            if (_hot == i) return;
            _hot = i;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            for (int k = 0; k < 5; k++)
            {
                bool on = k == _hot;
                bool off = SlotOff(k);
                _segEdge[k].Fill = _segEdge[k].Stroke = on ? EdgeHover : Edge;
                _segFill[k].Fill = _segFill[k].Stroke = on ? SurfaceHover : (off ? SurfaceOff : Surface);
                _labels[k].Dim = off;
                _hotBar[k].BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(120)));
                double rad = Centers[k] * Math.PI / 180, d = on ? Lift : 0;
                _lift[k].BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(d * Math.Cos(rad), TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
                _lift[k].BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(d * Math.Sin(rad), TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
            }
            ShowTip(Describe(_hot));
            if (_prev != null)
            {
                _prev.Background = _hot == HitPrev ? SurfaceHover : Surface;
                _next.Background = _hot == HitNext ? SurfaceHover : Surface;
            }
            UpdatePill();
        }

        string SourceExt()
        {
            var exts = _files.Select(f => System.IO.Path.GetExtension(f).TrimStart('.').ToUpperInvariant()).Distinct().ToList();
            return exts.Count == 0 ? "" : exts.Count == 1 ? exts[0] : string.Join(" + ", exts.Take(3));
        }

        string TargetBadge(int i) => _folder != null ? (i == 4 ? "VOLTAR" : SlotOption(i)?.Target.Badge)
            : i switch { 4 => "OUTROS", SlotConvert => "CONVERTER", SlotTools => "RECURSOS", _ => FavAt(i)?.Target.Badge };

        void UpdatePill()
        {
            if (_flow == null) return;
            var src = SourceExt();
            var srcT = Formats.All.Values.FirstOrDefault(x => x.Badge == src || x.Ext.ToUpperInvariant() == src);
            _flow.SetSource(src, srcT?.Color ?? "#4A5568");
            if (SlotOption(_hot) is Option fo) _flow.SetTarget(fo.Target.Badge, fo.Target.Color);
            else if (_folder != null) _flow.SetTarget(_hot == 4 ? "VOLTAR" : null, "#4A4A4A");
            else if (_hot == SlotConvert) _flow.SetTarget("CONVERTER", "#4A4A4A");
            else if (_hot == SlotTools) _flow.SetTarget("RECURSOS", "#4A4A4A");
            else if (_hot == 4) _flow.SetTarget("OUTROS", "#4A4A4A");
            else _flow.SetTarget(null, null);
        }

        void SetState(State s) { _state = s; BuildCenter(); }

        void BuildCenter(string line1 = null, string line2 = null)
        {
            _center.Children.Clear();
            _pillText = null;
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            _center.Children.Add(sp);
            switch (_state)
            {
                case State.Waiting when _files.Count == 0:
                    sp.Children.Add(IconBox("drop", 34, TextMain));
                    sp.Children.Add(Text("Solte o arquivo aqui", 13, TextMain, FontWeights.SemiBold, 8));
                    sp.Children.Add(Text("ou direto num formato", 11, TextSub, FontWeights.Normal, 2));
                    _hintLeft.Text = "Arraste até o círculo";
                    break;
                case State.Waiting:
                case State.Loaded:
                    sp.Children.Add(FileVisual());
                    sp.Children.Add(Text(FileTitle(), 13, TextMain, FontWeights.SemiBold, 8, 180));
                    sp.Children.Add(Text(_meta, 11, TextSub, FontWeights.Normal, 2));
                    sp.Children.Add(Pill());
                    UpdatePill();
                    _hintLeft.Text = _state == State.Waiting ? "Solte num formato para converter" : "Clique num formato para converter";
                    break;
                case State.Converting:
                    sp.Children.Add(FileVisual());
                    sp.Children.Add(Text(line1 ?? "Convertendo...", 13, TextMain, FontWeights.SemiBold, 8, 180));
                    sp.Children.Add(Text(line2 ?? "", 11, TextSub, FontWeights.Normal, 2, 180));
                    sp.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 3, Width = 120, Margin = new Thickness(0, 10, 0, 0), Foreground = Accent, Background = Theme.B(0x3A3A3A, 0xE0E0E0), BorderThickness = new Thickness(0) });
                    _hintLeft.Text = "Convertendo, só um instante";
                    break;
                case State.Done:
                    sp.Children.Add(IconCircle("check", Theme.Ok));
                    sp.Children.Add(Text("Pronto!", 14, TextMain, FontWeights.SemiBold, 8));
                    sp.Children.Add(Text(line1 ?? "", 11, TextSub, FontWeights.Normal, 2, 180));
                    var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
                    row.Children.Add(Btn("Abrir", true, OpenOutput));
                    row.Children.Add(Btn("Mostrar na pasta", false, ShowInFolder));
                    sp.Children.Add(row);
                    _hintLeft.Text = "Salvo na mesma pasta do original";
                    break;
                case State.Error:
                    sp.Children.Add(IconCircle("warn", Theme.Warn));
                    sp.Children.Add(Text("Não deu certo", 14, TextMain, FontWeights.SemiBold, 8));
                    sp.Children.Add(Text(line1 ?? "", 11, TextSub, FontWeights.Normal, 3, 180, 3));
                    var r2 = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
                    r2.Children.Add(Btn("Fechar", false, Dismiss));
                    sp.Children.Add(r2);
                    _hintLeft.Text = "Nada foi alterado no arquivo original";
                    break;
            }
        }

        string FileTitle() => _files.Count == 1 ? System.IO.Path.GetFileName(_files[0]) : $"{_files.Count} arquivos";

        string FileSize()
        {
            try
            {
                long total = _files.Sum(f => new FileInfo(f).Length);
                string size = total < 1024 * 1024 ? $"{Math.Max(1, total / 1024)} KB" : (total / 1024.0 / 1024.0).ToString("0.0", new CultureInfo("pt-BR")) + " MB";
                return _files.Count > 1 ? $"{size} no total" : size;
            }
            catch { return ""; }
        }

        UIElement FileVisual()
        {
            var g = new Grid { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center };
            if (_thumb != null) g.Children.Add(new Image { Source = _thumb, Stretch = Stretch.Uniform, Width = 60, Height = 60, Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Direction = 270, Opacity = 0.4 } });
            else g.Children.Add(IconBox("pdf", 48, TextMain));
            if (_files.Count > 1)
            {
                var badge = new Border { Background = Accent, CornerRadius = new CornerRadius(9), MinWidth = 20, Height = 18, Padding = new Thickness(5, 0, 5, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -6, -4) };
                badge.Child = new TextBlock { Text = "+" + (_files.Count - 1), Foreground = Theme.OnAccent, FontSize = 10.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                g.Children.Add(badge);
            }
            return g;
        }

        BadgeFlow _flow;
        UIElement Pill()
        {
            _pillText = new TextBlock();
            _flow = new BadgeFlow { Margin = new Thickness(0, 9, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            return _flow;
        }

        static TextBlock Text(string s, double size, Brush b, FontWeight w, double top, double maxW = 190, int lines = 1)
            => new TextBlock
            {
                Text = s, FontSize = size, Foreground = b, FontWeight = w, Margin = new Thickness(0, top, 0, 0), MaxWidth = maxW,
                TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                MaxHeight = lines * size * 1.45
            };

        static UIElement IconBox(string key, double size, Brush stroke)
            => new Path { Data = Icons.Get(key), Stroke = stroke, StrokeThickness = 1.3, Width = size, Height = size, Stretch = Stretch.Uniform, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center };

        static UIElement IconCircle(string key, Brush color)
        {
            var g = new Grid { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Center };
            g.Children.Add(new Ellipse { Stroke = color, StrokeThickness = 1.5 });
            g.Children.Add(new Path { Data = Icons.Get(key), Stroke = color, StrokeThickness = 1.8, Width = 20, Height = 20, Stretch = Stretch.Uniform, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            return g;
        }

        Button Btn(string text, bool primary, Action click)
        {
            var b = new Button { Content = text, Margin = new Thickness(3, 0, 3, 0), Cursor = Cursors.Hand, Focusable = false };
            b.Template = ButtonTemplate(primary);
            b.Click += (s, e) => click();
            return b;
        }

        static ControlTemplate ButtonTemplate(bool primary)
        {
            var bd = new FrameworkElementFactory(typeof(Border), "Bd");
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            bd.SetValue(Border.PaddingProperty, new Thickness(10, 4, 10, 5));
            bd.SetValue(Border.BackgroundProperty, primary ? Accent : Theme.B(0x2D2D2D, 0xFDFDFD));
            bd.SetValue(Border.BorderBrushProperty, primary ? Theme.AccentEdge : Theme.B(0x3D3D3D, 0xD5D5D5));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(TextElement.ForegroundProperty, primary ? Theme.OnAccent : TextMain);
            cp.SetValue(TextElement.FontSizeProperty, 11.5);
            bd.AppendChild(cp);
            var t = new ControlTemplate(typeof(Button)) { VisualTree = bd };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88, "Bd"));
            t.Triggers.Add(hover);
            return t;
        }

        // ---------- interação ----------
        void OnDragOver(object sender, DragEventArgs e)
        {
            _dragActive = true;
            var files = (e.Data.GetData(DataFormats.FileDrop) as string[])?.Select(ShellSelection.ResolveShortcut).ToList();
            if (files == null) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
            if (_state == State.Waiting || _state == State.Loaded || _state == State.Done || _state == State.Error)
            {
                bool rebuild = false;
                if (_state != State.Waiting) { _state = State.Waiting; rebuild = true; }
                var supported = files.Where(f => Formats.CategoryOf(f) != Category.None).ToList();
                if (!supported.SequenceEqual(_files)) { SetFiles(supported); rebuild = true; }
                if (rebuild) BuildCenter();
                int hit = HitTest(e.GetPosition(_root));
                SetHot(hit);
                Spring(hit);
                e.Effects = supported.Count > 0 && hit >= 0 ? DragDropEffects.Copy : DragDropEffects.None;
            }
            else e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.Copy; // nunca "mover": o original fica onde está
            e.Handled = true;
            _dropped = true;
            _dragActive = false;
            if (_files.Count == 0) { Dismiss(); return; }
            int hit = HitTest(e.GetPosition(_root));
            Dispatcher.BeginInvoke(() => Activate(hit), DispatcherPriority.Background);
        }

        void OnClick(object sender, MouseButtonEventArgs e)
        {
            if (_state != State.Loaded) return;
            Activate(HitTest(e.GetPosition(_root)));
        }

        void Activate(int hit)
        {
            if (SlotOption(hit) is Option fo) { _ = Convert(fo.Target); return; }
            if (_state != State.Loaded) SetState(State.Loaded);
            if (Navigate(hit)) return;
            if (hit == 4) OpenOthers(null);
            else SetHot(-1);
        }

        /// <summary>Abrir pasta, voltar e passar página. Devolve true se fez alguma coisa.</summary>
        bool Navigate(int hit)
        {
            if (_folder != null)
            {
                if (hit == 4) { ExitFolder(); return true; }
                if (hit == HitPrev) { Page(-1); SetHot(HitTest(Mouse.GetPosition(_root))); return true; }
                if (hit == HitNext) { Page(1); SetHot(HitTest(Mouse.GetPosition(_root))); return true; }
                return false;
            }
            if (hit == SlotConvert && !SlotOff(hit)) { EnterFolder(Group.Converter); return true; }
            if (hit == SlotTools && !SlotOff(hit)) { EnterFolder(Group.Recursos); return true; }
            return false;
        }

        /// <summary>Arrastando: parar em cima de uma pasta, do Voltar ou de uma seta abre/passa sozinho.</summary>
        void Spring(int hit)
        {
            bool nav = _folder != null ? hit is 4 or HitPrev or HitNext : hit is SlotConvert or SlotTools;
            if (!nav) { _springHit = -1; _spring?.Stop(); return; }
            if (hit == _springHit && _spring != null && _spring.IsEnabled) return;
            _springHit = hit;
            _spring?.Stop();
            _spring = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(hit is HitPrev or HitNext ? 450 : 600) };
            _spring.Tick += (s, e) =>
            {
                _spring.Stop();
                if (!_dragActive || _springHit != hit) return;
                _springHit = -1;
                Navigate(hit);
            };
            _spring.Start();
        }

        public void OnDragEnded()
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            t.Tick += (s, e) => { t.Stop(); if (!_dropped && _state == State.Waiting) Dismiss(); };
            t.Start();
        }

        public void OnGlobalMouseDown(Native.POINT p)
        {
            if (_state is State.Hidden or State.Converting or State.Waiting) return;
            if (_others != null && _others.IsVisible && _others.ContainsScreenPoint(p)) return;
            if (_hwnd == IntPtr.Zero || PresentationSource.FromVisual(this) == null) return;
            var local = _root.PointFromScreen(new Point(p.X, p.Y));
            if (HitTest(local) == -1 && !_hint.IsMouseOver) Dismiss();
        }

        public void OnGlobalWheel(Native.POINT p, int delta) => _others?.ForwardWheel(p, delta);

        void OpenOthers(Group? group)
        {
            _others?.Close();
            _others = new OthersWindow(_files, _options, _favs.Select(f => f.Target.Id).ToList(), group);
            _others.Picked += t => { _others = null; _ = Convert(t); };
            _others.PinsChanged += RefreshFavorites;
            var topLeft = _root.PointToScreen(new Point(CX - 216, Math.Max(0, CY - 250)));
            _others.ShowAt(topLeft);
        }

        async Task Convert(Target t)
        {
            _others?.Close(); _others = null;
            SetHot(-1);
            var files = _files.ToList();
            _state = State.Converting;
            BuildCenter($"Convertendo para {t.Badge}...", FileTitle());
            try
            {
                var progress = new Progress<string>(msg => { if (_state == State.Converting) BuildCenter($"Convertendo para {t.Badge}...", msg); });
                _outputs = await Converter.Run(files, t, progress);
                _state = State.Done;
                BuildCenter(_outputs.Count == 1 ? System.IO.Path.GetFileName(_outputs[0]) : $"{_outputs.Count} arquivos criados");
                StartAutoClose();
            }
            catch (Exception ex)
            {
                _state = State.Error;
                BuildCenter(Converter.FriendlyError(ex));
            }
        }

        void StartAutoClose()
        {
            _autoClose?.Stop();
            _autoClose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            _autoClose.Tick += (s, e) =>
            {
                if (IsMouseOver) return;
                _autoClose.Stop();
                if (_state == State.Done) Dismiss();
            };
            _autoClose.Start();
        }

        void OpenOutput()
        {
            if (_outputs.Count == 0) return;
            var target = _outputs.Count == 1 ? _outputs[0] : System.IO.Path.GetDirectoryName(_outputs[0]);
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
            Dismiss();
        }

        void ShowInFolder()
        {
            if (_outputs.Count == 0) return;
            try { Process.Start("explorer.exe", $"/select,\"{_outputs[0]}\""); } catch { }
            Dismiss();
        }

        // ---------- Esc ----------
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        void RegisterEsc(bool on)
        {
            if (_hwnd == IntPtr.Zero) return;
            if (on && !_escRegistered) _escRegistered = RegisterHotKey(_hwnd, 0x6A1, 0x4000, 0x1B);
            else if (!on && _escRegistered) { UnregisterHotKey(_hwnd, 0x6A1); _escRegistered = false; }
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0312 && w.ToInt32() == 0x6A1) { handled = true; if (_state != State.Converting && !_dragActive) Dismiss(); }
            if (msg == 0x0021) { handled = true; return new IntPtr(3); } // MA_NOACTIVATE
            return IntPtr.Zero;
        }
    }

    /// <summary>
    /// "PDF" no meio; ao escolher um formato, o PDF desliza para a esquerda, a seta cresce
    /// e o novo formato sai do meio para a direita. Ao tirar o mouse, volta ao normal.
    /// </summary>
    internal sealed class BadgeFlow : Canvas
    {
        const double BoxW = 200, BoxH = 20, Gap = 7, ArrowW = 11;
        static readonly Duration Dur = TimeSpan.FromMilliseconds(150);
        static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        readonly Border _src, _tgt;
        readonly TextBlock _srcText, _tgtText;
        readonly Path _arrow;
        readonly TranslateTransform _srcT = new(), _tgtT = new(), _arrowT = new();
        readonly ScaleTransform _arrowS = new(0, 1, ArrowW / 2, 4);
        string _target;

        public BadgeFlow()
        {
            Width = BoxW; Height = BoxH; ClipToBounds = false;
            (_src, _srcText) = MakeBadge(); (_tgt, _tgtText) = MakeBadge();
            _src.RenderTransform = _srcT; _tgt.RenderTransform = _tgtT; _tgt.Opacity = 0;
            _arrow = new Path
            {
                Data = Geometry.Parse("M0,4 H10 M7,1 L10,4 L7,7"), Stroke = Theme.TextSub, StrokeThickness = 1.3,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Width = ArrowW, Height = 8, Opacity = 0, RenderTransform = new TransformGroup { Children = { _arrowS, _arrowT } }
            };
            SetTop(_arrow, (BoxH - 8) / 2);
            Children.Add(_tgt); Children.Add(_arrow); Children.Add(_src);
        }

        static (Border, TextBlock) MakeBadge()
        {
            var t = new TextBlock { FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var b = new Border { Height = BoxH, MinWidth = 38, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 0, 6, 0), Child = t };
            return (b, t);
        }

        static double WidthOf(Border b) { b.Measure(new Size(double.PositiveInfinity, BoxH)); return b.DesiredSize.Width; }

        static void To(TranslateTransform t, double x, bool animate)
        {
            if (animate) t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, Dur) { EasingFunction = Ease });
            else { t.BeginAnimation(TranslateTransform.XProperty, null); t.X = x; }
        }

        static void Fade(UIElement e, double o, bool animate)
        {
            if (animate) e.BeginAnimation(OpacityProperty, new DoubleAnimation(o, Dur) { EasingFunction = Ease });
            else { e.BeginAnimation(OpacityProperty, null); e.Opacity = o; }
        }

        bool _init;
        public void SetSource(string text, string color)
        {
            if (_srcText.Text == text) return;
            _srcText.Text = text;
            _src.Background = (Brush)new BrushConverter().ConvertFromString(color);
            Layout(false);
        }

        public void SetTarget(string text, string color)
        {
            if (_target == text && _init) return;
            bool wasShown = _target != null;
            _target = text;
            if (text != null)
            {
                _tgtText.Text = text;
                _tgt.Background = (Brush)new BrushConverter().ConvertFromString(color);
                if (!wasShown) To(_tgtT, (BoxW - WidthOf(_tgt)) / 2, false); // nasce no meio
            }
            Layout(_init);
            _init = true;
        }

        void Layout(bool animate)
        {
            double sw = WidthOf(_src);
            if (_target == null)
            {
                double cx = (BoxW - sw) / 2;
                To(_srcT, cx, animate);
                To(_arrowT, (BoxW - ArrowW) / 2, animate);
                _arrowS.BeginAnimation(ScaleTransform.ScaleXProperty, animate ? new DoubleAnimation(0, Dur) { EasingFunction = Ease } : null);
                if (!animate) _arrowS.ScaleX = 0;
                Fade(_arrow, 0, animate);
                To(_tgtT, (BoxW - WidthOf(_tgt)) / 2, animate);
                Fade(_tgt, 0, animate);
            }
            else
            {
                double tw = WidthOf(_tgt), total = sw + Gap + ArrowW + Gap + tw, x0 = (BoxW - total) / 2;
                To(_srcT, x0, animate);
                To(_arrowT, x0 + sw + Gap, animate);
                _arrowS.BeginAnimation(ScaleTransform.ScaleXProperty, animate ? new DoubleAnimation(1, Dur) { EasingFunction = Ease } : null);
                if (!animate) _arrowS.ScaleX = 1;
                Fade(_arrow, 1, animate);
                To(_tgtT, x0 + sw + Gap + ArrowW + Gap, animate);
                Fade(_tgt, 1, animate);
            }
        }
    }

    /// <summary>Ícone + extensão seguindo a curva de uma das opções, centralizados na faixa.</summary>
    internal sealed class SegmentLabel : FrameworkElement
    {
        const double FontSize = 12.5, Tracking = 0.7, IconSize = 16, IconGap = 5;
        readonly double _c;
        string _text, _icon;
        Brush _iconBrush;
        bool _dim;
        static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        readonly Brush Main = Theme.Text;
        readonly Brush Faint = Theme.B(0x5A5A5A, 0xB5B5B5);
        static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

        public SegmentLabel(double centerDeg) { _c = centerDeg; }
        public void Set(string text, string icon, string color)
        {
            _text = text; _icon = icon;
            _iconBrush = Main;
            if (color != null)
            {
                // cor do formato, clareada para aparecer bem no fundo escuro
                var c = (Color)ColorConverter.ConvertFromString(color);
                // no tema claro usa a cor do formato um pouco mais escura
                byte L(byte v) => Theme.Light ? (byte)(v * 0.9) : (byte)(v + (255 - v) * 0.38);
                _iconBrush = Freeze(new SolidColorBrush(Color.FromRgb(L(c.R), L(c.G), L(c.B))));
            }
            InvalidateVisual();
        }
        public bool Dim { get => _dim; set { if (_dim != value) { _dim = value; InvalidateVisual(); } } }

        protected override void OnRender(DrawingContext dc)
        {
            if (string.IsNullOrEmpty(_text) || _dim) return;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            const double CX = RingWindow.CX, CY = RingWindow.CY;
            double mid = (RingWindow.R + RingWindow.Rin) / 2;
            bool lower = Math.Sin(_c * Math.PI / 180) > 0.05;
            double capH = Face.TryGetGlyphTypeface(out var gt) ? gt.CapsHeight * FontSize : FontSize * 0.7;

            // bloco = ícone (lado de fora) + texto (lado de dentro), centralizado na faixa
            double block = IconSize + IconGap + capH;
            double iconOff = block / 2 - IconSize / 2;     // distância do centro da faixa até o centro do ícone
            double textOff = block / 2 - capH / 2;         // até o centro das letras
            // mesmo padrão em todas as opções: ícone do lado de fora, nome do lado de dentro
            double up = 1;
            double rIcon = mid + up * iconOff, rText = mid - up * textOff;
            double rot = lower ? _c - 90 : _c + 90;
            double dir = lower ? -1 : 1;

            var glyphs = _text.Select(ch => new FormattedText(ch.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, FontSize, Main, dpi)).ToList();
            double total = glyphs.Sum(g => g.WidthIncludingTrailingWhitespace) + Tracking * (glyphs.Count - 1);
            double totalDeg = total / rText * 180 / Math.PI;
            double a = _c - dir * totalDeg / 2;
            foreach (var g in glyphs)
            {
                double wDeg = g.WidthIncludingTrailingWhitespace / rText * 180 / Math.PI;
                double m = a + dir * wDeg / 2, rad = m * Math.PI / 180;
                var p = new Point(CX + rText * Math.Cos(rad), CY + rText * Math.Sin(rad));
                dc.PushTransform(new TranslateTransform(p.X, p.Y));
                dc.PushTransform(new RotateTransform(lower ? m - 90 : m + 90));
                dc.DrawText(g, new Point(-g.WidthIncludingTrailingWhitespace / 2, -(g.Baseline - capH / 2)));
                dc.Pop(); dc.Pop();
                a += dir * (wDeg + Tracking / rText * 180 / Math.PI);
            }

            if (_icon != null)
            {
                double rad = _c * Math.PI / 180;
                var p = new Point(CX + rIcon * Math.Cos(rad), CY + rIcon * Math.Sin(rad));
                var pen = new Pen(_iconBrush ?? Main, 1.4 * 20 / IconSize) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.PushTransform(new TranslateTransform(p.X, p.Y));
                dc.PushTransform(new RotateTransform(rot));
                dc.PushTransform(new ScaleTransform(IconSize / 20, IconSize / 20));
                dc.PushTransform(new TranslateTransform(-10, -10));
                dc.DrawGeometry(null, pen, Icons.Get(_icon));
                dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
            }
        }
    }
}
