using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Giro
{
    public partial class OthersWindow : Window
    {
        public event Action<Target> Picked;
        public event Action PinsChanged;

        readonly List<string> _files;
        readonly List<Option> _options;
        List<string> _ring;
        readonly Category _cat;
        readonly List<(Border row, Option opt)> _rows = new();
        int _sel = -1;
        bool _closing;

        static Brush Accent => Theme.Accent;
        static Brush Hover => Theme.B(0x14FFFFFF, 0x0A000000);
        static Brush Selected => Theme.B(0x1FFFFFFF, 0x10000000);
        static Brush Sub => Theme.TextSub;

        readonly Group? _group;

        public OthersWindow(List<string> files, List<Option> options, List<string> ring, Group? group = null)
        {
            InitializeComponent();
            ApplyTheme();
            PreviewMouseWheel += OnSmoothWheel;
            _files = files; _options = options; _ring = ring; _group = group;
            _cat = files.Count > 0 && files.Select(Formats.CategoryOf).Distinct().Count() == 1 ? Formats.CategoryOf(files[0]) : Category.Pdf;
            var what = files.Count == 1 ? System.IO.Path.GetFileName(files[0]) : $"{files.Count} arquivos";
            TitleText.Text = group switch { Group.Converter => "Converter " + what, Group.Recursos => "Recursos para " + what, _ => what };
            Thumb.Source = files.Count > 0 ? Thumbs.Load(files[0], 96) : null;
            Build("");
            Closing += (s, e) => _closing = true;
        }

        /// <summary>Abre só as configurações (pelo menu da bandeja), no meio da tela.</summary>
        static OthersWindow _settingsWin;
        public static void OpenSettings()
        {
            if (_settingsWin != null) { _settingsWin.Activate(); return; }
            var w = _settingsWin = new OthersWindow(new List<string>(), new List<Option>(), new List<string>());
            w.TitleText.Text = "Configurações do Giro";
            w.SubText.Text = "Tema, atualizações e como o círculo funciona";
            w.Thumb.Visibility = Visibility.Collapsed;
            w.FooterBar.Visibility = Visibility.Collapsed;
            w.SettingsHeader.Visibility = Visibility.Collapsed;               // o título já diz "Configurações"
            w.HeaderText.Margin = new Thickness(4, 0, 8, 0);                   // alinhado com os títulos das seções
            w.OnGear(w, null);
            w.GearButton.Visibility = Visibility.Collapsed;
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            w.Closed += (s, e) => _settingsWin = null;
            w.Opacity = 0;
            w.Show();
            Native.SetForegroundWindow(new WindowInteropHelper(w).Handle);
            w.Activate();
            w.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        }

        public void ShowAt(Point screenPx)
        {
            Show();
            var h = new WindowInteropHelper(this).Handle;
            Native.SetWindowPos(h, Native.HWND_TOPMOST, (int)screenPx.X, (int)screenPx.Y, 0, 0, 0x0001 /*NOSIZE*/);
            // o Windows só deixa trazer para frente depois de uma tecla: simula um Alt rápido
            keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero);
            Native.SetForegroundWindow(h);
            Activate();
            Search.Focus();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

        /// <summary>Rodinha do mouse em cima da lista quando a janela ainda não recebeu o foco.</summary>
        public void ForwardWheel(Native.POINT p, int delta)
        {
            if (IsActive || !IsVisible || !ContainsScreenPoint(p)) return;
            var sv = NotesPanel.Visibility == Visibility.Visible ? NotesScroll : SettingsPanel.Visibility == Visibility.Visible ? (ScrollViewer)SettingsPanel : Scroller;
            sv.ScrollToVerticalOffset(sv.VerticalOffset - delta / 120.0 * 48);
        }

        public bool ContainsScreenPoint(Native.POINT p)
        {
            try
            {
                var tl = PointToScreen(new Point(0, 0));
                var br = PointToScreen(new Point(ActualWidth, ActualHeight));
                return p.X >= tl.X && p.X <= br.X && p.Y >= tl.Y && p.Y <= br.Y;
            }
            catch { return false; }
        }

        static string Fold(string s)
        {
            var d = s.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString().ToLowerInvariant();
        }

        void Build(string query)
        {
            List.Children.Clear();
            _rows.Clear();
            var q = Fold(query.Trim());
            bool Match(Option o) => q.Length == 0 || Fold(o.Name + " " + o.Target.Badge + " " + o.Target.Id + " " + o.Target.Label + " " + (o.Note ?? "")).Contains(q);
            var ok = _options.Where(o => o.Compatible && Match(o) && (_group == null || o.Group == _group)).ToList();
            // dentro de uma pasta só aparece o que funciona com esse arquivo
            var no = _group != null ? new List<Option>() : _options.Where(o => !o.Compatible && Match(o) && o.Note != "O arquivo já está nesse formato").ToList();
            // favoritos do círculo primeiro
            ok = ok.OrderBy(o => _ring.Contains(o.Target.Id) ? 0 : 1).ToList();
            if (_group != null) foreach (var o in ok) AddRow(o);
            else
            {
                var conv = ok.Where(o => o.Group == Group.Converter).ToList();
                var tools = ok.Where(o => o.Group == Group.Recursos).ToList();
                if (conv.Count > 0) { List.Children.Add(Section("Converter")); foreach (var o in conv) AddRow(o); }
                if (tools.Count > 0) { List.Children.Add(Section("Recursos")); foreach (var o in tools) AddRow(o); }
            }
            if (no.Count > 0) { List.Children.Add(Section("Não compatíveis")); foreach (var o in no) AddRow(o); }
            if (ok.Count == 0 && no.Count == 0)
                List.Children.Add(new TextBlock { Text = "Nenhum formato encontrado", Foreground = Sub, Margin = new Thickness(22, 12, 0, 0), FontSize = 13 });
            _sel = _rows.FindIndex(r => r.opt.Compatible);
            Paint();
        }

        static TextBlock Section(string t) => new TextBlock { Text = t, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Sub, Margin = new Thickness(22, 10, 0, 6) };

        void AddRow(Option o)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var badge = new Border
            {
                Width = 66, Height = 24, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center,
                Background = o.Compatible ? (Brush)new BrushConverter().ConvertFromString(o.Target.Color) : Theme.B(0x444444, 0xC4C4C4),
                Child = new TextBlock { Text = o.Target.Badge, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            g.Children.Add(badge);

            var names = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock { Text = o.Name, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
            names.Children.Add(new TextBlock { Text = o.Note, FontSize = 12, Foreground = Theme.TextFaint, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(names, 1); g.Children.Add(names);

            var status = new TextBlock
            {
                Text = o.Compatible ? "✓ Compatível" : "✕ Indisponível", FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                Foreground = o.Compatible ? Theme.Ok : Theme.B(0x8A8A8A, 0x8A8A8A)
            };
            Grid.SetColumn(status, 2); g.Children.Add(status);

            if (o.Compatible)
            {
                bool pinned = _ring.Contains(o.Target.Id);
                var star = new Button { Style = (Style)FindResource("IconButton"), Width = 30, Height = 30, Margin = new Thickness(6, 0, -4, 0), ToolTip = pinned ? "Tirar do círculo" : "Fixar no círculo" };
                star.Content = new Path
                {
                    Data = Icons.Get("star"), Width = 15, Height = 15, Stretch = Stretch.Uniform, StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round,
                    Stroke = pinned ? Theme.B(0xFFCC4D, 0xE3A21A) : Sub,
                    Fill = pinned ? Theme.B(0xFFCC4D, 0xE3A21A) : Brushes.Transparent
                };
                star.Click += (s, e) =>
                {
                    Settings.Current.TogglePin(_cat, o.Target.Id, _ring);
                    _ring = Formats.Favorites(_files, _options).Select(x => x.Target.Id).ToList();
                    PinsChanged?.Invoke();
                    Build(Search.Text);
                };
                Grid.SetColumn(star, 3); g.Children.Add(star);
            }

            var row = new Border { Child = g, CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(10, 1, 10, 1), Background = Brushes.Transparent };
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 6, 0, 6), Visibility = Visibility.Collapsed };
            g.Children.Add(bar);
            row.Tag = bar;
            if (!o.Compatible) { names.Opacity = 0.55; badge.Opacity = 0.6; }
            else
            {
                row.Cursor = Cursors.Hand;
                row.MouseEnter += (s, e) => { if (_rows.FindIndex(r => r.row == row) != _sel) row.Background = Hover; };
                row.MouseLeave += (s, e) => Paint();
                row.MouseLeftButtonUp += (s, e) => { if (e.OriginalSource is DependencyObject d && FindButton(d)) return; Pick(o); };
            }
            _rows.Add((row, o));
            List.Children.Add(row);
        }

        static bool FindButton(DependencyObject d)
        {
            while (d != null) { if (d is Button) return true; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d); }
            return false;
        }

        void Paint()
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                var (row, _) = _rows[i];
                bool sel = i == _sel;
                row.Background = sel ? Selected : (row.IsMouseOver && _rows[i].opt.Compatible ? Hover : Brushes.Transparent);
                ((Border)row.Tag).Visibility = sel ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void Pick(Option o)
        {
            if (!o.Compatible) return;
            _closing = true;
            Picked?.Invoke(o.Target);
            Close();
        }

        void OnSearch(object sender, TextChangedEventArgs e)
        {
            Placeholder.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Build(Search.Text);
        }

        void OnSearchKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Enter) { if (_sel >= 0) Pick(_rows[_sel].opt); e.Handled = true; }
            else if (e.Key == Key.Down || e.Key == Key.Up)
            {
                int step = e.Key == Key.Down ? 1 : -1, i = _sel;
                for (int n = 0; n < _rows.Count; n++)
                {
                    i += step;
                    if (i < 0 || i >= _rows.Count) break;
                    if (_rows[i].opt.Compatible) { _sel = i; break; }
                }
                Paint();
                if (_sel >= 0) _rows[_sel].row.BringIntoView();
                e.Handled = true;
            }
        }

        void OnClose(object sender, RoutedEventArgs e) => Close();

        bool _settings;
        void OnGear(object sender, RoutedEventArgs e)
        {
            _settings = !_settings;
            SettingsPanel.Visibility = _settings ? Visibility.Visible : Visibility.Collapsed;
            NotesPanel.Visibility = Visibility.Collapsed;
            AutoUpdate.IsChecked = Settings.Current.AutoUpdate;
            VersionText.Text = "Giro " + Updater.CurrentText;
            if (Updater.Ready != null) ShowReady(Updater.Ready);
            Scroller.Visibility = SearchBox.Visibility = _settings ? Visibility.Collapsed : Visibility.Visible;
            GearButton.Foreground = _settings ? Accent : Theme.Icon;
            OtherScreens.IsChecked = !Settings.Current.OnlyDesktop;
            try { StartWithWindows.IsChecked = Giro.Startup.IsOn(); } catch { }
            if (!_settings) Search.Focus();
        }

        void OnOtherScreens(object sender, RoutedEventArgs e)
        {
            Settings.Current.OnlyDesktop = OtherScreens.IsChecked != true;
            Settings.Current.Save();
        }

        void OnStartWithWindows(object sender, RoutedEventArgs e)
        {
            try { Giro.Startup.Set(StartWithWindows.IsChecked == true); } catch { }
        }

        void OnResetFavorites(object sender, RoutedEventArgs e)
        {
            Settings.Current.Favorites.Clear();
            Settings.Current.Save();
            _ring = Formats.Favorites(_files, _options).Select(x => x.Target.Id).ToList();
            PinsChanged?.Invoke();
            Build(Search.Text);
        }
    
        // ================= atualizações =================
        bool _checking;
        async void OnCheckUpdates(object sender, RoutedEventArgs e)
        {
            if (Updater.Ready != null) { Install(); return; }
            if (_checking) return;
            _checking = true;
            UpdateButton.IsEnabled = false;
            UpdateStatus.Text = "Procurando...";
            try
            {
                var (r, info) = await Updater.CheckAsync();
                switch (r)
                {
                    case Updater.Result.Found:
                        UpdateStatus.Text = $"Versão {info.Version} encontrada. Baixando...";
                        if (await Updater.DownloadAsync(info)) ShowReady(info);
                        else UpdateStatus.Text = "Não consegui baixar a versão nova. Tente de novo mais tarde.";
                        break;
                    case Updater.Result.UpToDate: UpdateStatus.Text = "Você já tem a versão mais nova."; break;
                    case Updater.Result.NoReleases: UpdateStatus.Text = "Ainda não tem nenhuma versão publicada."; break;
                    default: UpdateStatus.Text = "Sem conexão com a internet. Tente de novo mais tarde."; break;
                }
            }
            finally { _checking = false; UpdateButton.IsEnabled = true; }
        }

        void ShowReady(UpdateInfo info)
        {
            UpdateStatus.Text = $"A versão {info.Version} está pronta. O Windows vai pedir permissão e o Giro abre de novo sozinho.";
            UpdateButton.Content = "Atualizar agora";
            UpdateButton.Style = (Style)FindResource("AccentPill");
        }

        void Install()
        {
            if (!Updater.Install()) UpdateStatus.Text = "A atualização foi cancelada. Clique de novo quando quiser.";
        }

        /// <summary>Cores da janela conforme o tema (claro ou escuro).</summary>
        void ApplyTheme()
        {
            void Set(string key, uint dark, uint light) => Resources[key] = Theme.B(dark, light);
            Set("Fg", 0xF2F2F2, 0x2E2E2E);
            Set("Sub", 0xA8A8A8, 0x6B6B6B);
            Set("IconFg", 0xD0D0D0, 0x4A4A4A);
            Set("IconHoverFg", 0xFFFFFF, 0x1A1A1A);
            Set("HoverBg", 0x14FFFFFF, 0x0A000000);
            Set("SwBorder", 0x9A9A9A, 0x8A8A8A);
            Set("SwKnob", 0xCFCFCF, 0x5A5A5A);
            Set("Accent", 0x4CC2FF, 0x005FB8);
            Set("AccentHover", 0x62CBFF, 0x1A70C2);
            Set("OnAccent", 0x000000, 0xFFFFFF);
            Set("Thumb", 0x80FFFFFF, 0x60000000);
            Set("ThumbHover", 0xA0FFFFFF, 0x80000000);
            Set("PillBg", 0x3A3A3A, 0xFDFDFD);
            Set("PillEdge", 0x454545, 0xD5D5D5);
            Set("PillHover", 0x444444, 0xF3F3F3);
            Set("Bg", 0x2B2B2B, 0xF9F9F9);
            Set("Edge", 0x3F3F3F, 0xDCDCDC);
            Set("SearchBg", 0x1FFFFFFF, 0xFFFFFF);
            Set("SearchEdge", 0x14FFFFFF, 0xE0E0E0);
            Set("SearchIcon", 0xC8C8C8, 0x5A5A5A);
            Set("Placeholder", 0x8A8A8A, 0x7A7A7A);
            Set("Card", 0x323232, 0xFFFFFF);
            Set("CardEdge", 0x383838, 0xE5E5E5);
            Set("Footer", 0x202020, 0xF0F0F0);
            ShadowFx.Opacity = Theme.Light ? 0.22 : 0.5;
            ShowThemeChoice();
        }

        void ShowThemeChoice()
        {
            var mode = Settings.Current.Theme;
            foreach (var (b, m) in new[] { (ThemeAuto, AppTheme.Auto), (ThemeLight, AppTheme.Light), (ThemeDark, AppTheme.Dark) })
            {
                bool on = m == mode;
                b.Background = on ? Theme.Accent : Theme.B(0x3A3A3A, 0xFDFDFD);
                b.BorderBrush = on ? Theme.Accent : Theme.B(0x454545, 0xD5D5D5);
                b.Foreground = on ? Theme.OnAccent : Theme.Text;
                b.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        void OnTheme(object sender, RoutedEventArgs e)
        {
            Settings.Current.Theme = sender == ThemeLight ? AppTheme.Light : sender == ThemeDark ? AppTheme.Dark : AppTheme.Auto;
            Settings.Current.Save();
            Theme.Refresh();
            ApplyTheme();
            GearButton.Foreground = Accent;
            Build(Search.Text ?? "");
            if (NotesPanel.Visibility == Visibility.Visible) OnShowNotes(this, null);
        }

        void OnAutoUpdate(object sender, RoutedEventArgs e)
        {
            Settings.Current.AutoUpdate = AutoUpdate.IsChecked == true;
            Settings.Current.Save();
        }

        void OnShowNotes(object sender, RoutedEventArgs e)
        {
            NotesList.Children.Clear();
            var cur = Updater.CurrentText;
            foreach (var n in ReleaseNotes.All())
            {
                var card = new Border { CornerRadius = new CornerRadius(6), Background = Theme.B(0x323232, 0xFFFFFF), BorderBrush = Theme.B(0x383838, 0xE5E5E5), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 0, 0, 6) };
                var sp = new StackPanel();
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(new TextBlock { Text = "Versão " + n.Version, FontSize = 13, FontWeight = FontWeights.SemiBold });
                if (n.Version == cur)
                    head.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Accent, Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = "ATUAL", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.OnAccent } });
                sp.Children.Add(head);
                foreach (var it in n.Items)
                {
                    var row = new Grid { Margin = new Thickness(0, 5, 0, 0) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.Children.Add(new TextBlock { Text = "•", Foreground = Sub });
                    var tb = new TextBlock { Text = it, TextWrapping = TextWrapping.Wrap, Foreground = Theme.B(0xD6D6D6, 0x3A3A3A), FontSize = 12 };
                    Grid.SetColumn(tb, 1);
                    row.Children.Add(tb);
                    sp.Children.Add(row);
                }
                card.Child = sp;
                NotesList.Children.Add(card);
            }
            SettingsPanel.Visibility = Visibility.Collapsed;
            NotesPanel.Visibility = Visibility.Visible;
            NotesScroll.ScrollToTop();
        }

        void OnHideNotes(object sender, RoutedEventArgs e)
        {
            NotesPanel.Visibility = Visibility.Collapsed;
            SettingsPanel.Visibility = Visibility.Visible;
        }

        // ---------------- rolagem suave (igual ao Vitals) ----------------
        // Cada clique da roda aumenta o destino e a lista desliza até lá, freando no fim, como no Windows 11.
        ScrollViewer _wheelSv;
        double _wheelTarget, _wheelPos;
        bool _wheelRunning;
        readonly System.Diagnostics.Stopwatch _wheelClock = new System.Diagnostics.Stopwatch();
        double _wheelLastMs;

        void OnSmoothWheel(object sender, MouseWheelEventArgs e)
        {
            var sv = FindParent<ScrollViewer>(e.OriginalSource as DependencyObject);
            while (sv != null && sv.ScrollableHeight <= 0)
                sv = FindParent<ScrollViewer>(VisualTreeHelper.GetParent(sv));
            if (sv == null) return;
            e.Handled = true;
            if (sv != _wheelSv || !_wheelRunning) { _wheelSv = sv; _wheelTarget = _wheelPos = sv.VerticalOffset; }
            CacheContent(sv);
            double step = e.Delta / 120.0 * 16 * Math.Max(1, SystemParameters.WheelScrollLines);
            _wheelTarget = Math.Round(Math.Max(0, Math.Min(sv.ScrollableHeight, _wheelTarget - step)));
            if (!_wheelRunning)
            {
                _wheelRunning = true;
                _wheelClock.Restart();
                _wheelLastMs = 0;
                CompositionTarget.Rendering += OnWheelFrame;
            }
        }

        void OnWheelFrame(object sender, EventArgs e)
        {
            var sv = _wheelSv;
            if (sv == null) { StopWheel(); return; }
            double now = _wheelClock.Elapsed.TotalMilliseconds;
            double dt = Math.Min(50, Math.Max(1, now - _wheelLastMs));
            _wheelLastMs = now;
            _wheelTarget = Math.Min(_wheelTarget, sv.ScrollableHeight);
            double diff = _wheelTarget - _wheelPos;
            if (Math.Abs(diff) < 0.05) { _wheelPos = _wheelTarget; Place(sv, _wheelPos); StopWheel(); return; }
            _wheelPos += diff * (1 - Math.Exp(-dt / 90.0));
            Place(sv, _wheelPos);
        }

        // a lista anda em pixels inteiros; a fração vai num deslocamento fino, para não andar em degraus
        static void Place(ScrollViewer sv, double pos)
        {
            double whole = Math.Floor(pos);
            sv.ScrollToVerticalOffset(whole);
            if (sv.Content is UIElement el)
            {
                if (el.RenderTransform is not TranslateTransform tt) el.RenderTransform = tt = new TranslateTransform();
                tt.Y = -(pos - whole);
            }
        }

        void CacheContent(ScrollViewer sv)
        {
            if (sv.Content is not UIElement el || el.CacheMode != null) return;
            double scale = 1;
            try { scale = VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { }
            el.CacheMode = new BitmapCache(scale) { SnapsToDevicePixels = true };
        }

        void StopWheel()
        {
            _wheelRunning = false;
            CompositionTarget.Rendering -= OnWheelFrame;
            if (_wheelSv?.Content is UIElement el) el.CacheMode = null; // volta a desenhar nítido (a lista muda com hover e busca)
        }

        static T FindParent<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T t) return t;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }
    }
}
