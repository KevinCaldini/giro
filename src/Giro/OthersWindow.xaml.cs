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

        static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x4C, 0xC2, 0xFF));
        static readonly Brush Hover = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        static readonly Brush Selected = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));

        readonly Group? _group;

        public OthersWindow(List<string> files, List<Option> options, List<string> ring, Group? group = null)
        {
            InitializeComponent();
            _files = files; _options = options; _ring = ring; _group = group;
            _cat = files.Select(Formats.CategoryOf).Distinct().Count() == 1 ? Formats.CategoryOf(files[0]) : Category.Pdf;
            var what = files.Count == 1 ? System.IO.Path.GetFileName(files[0]) : $"{files.Count} arquivos";
            TitleText.Text = group switch { Group.Converter => "Converter " + what, Group.Recursos => "Recursos para " + what, _ => what };
            Thumb.Source = files.Count > 0 ? Thumbs.Load(files[0], 96) : null;
            Build("");
            Closing += (s, e) => _closing = true;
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
                List.Children.Add(new TextBlock { Text = "Nenhum formato encontrado", Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xA8)), Margin = new Thickness(22, 12, 0, 0), FontSize = 13 });
            _sel = _rows.FindIndex(r => r.opt.Compatible);
            Paint();
        }

        static TextBlock Section(string t) => new TextBlock { Text = t, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xA8)), Margin = new Thickness(22, 10, 0, 6) };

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
                Background = o.Compatible ? (Brush)new BrushConverter().ConvertFromString(o.Target.Color) : new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)),
                Child = new TextBlock { Text = o.Target.Badge, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            g.Children.Add(badge);

            var names = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock { Text = o.Name, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
            names.Children.Add(new TextBlock { Text = o.Note, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0x9C, 0x9C)), Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(names, 1); g.Children.Add(names);

            var status = new TextBlock
            {
                Text = o.Compatible ? "✓ Compatível" : "✕ Indisponível", FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                Foreground = o.Compatible ? new SolidColorBrush(Color.FromRgb(0x6C, 0xCB, 0x5F)) : new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A))
            };
            Grid.SetColumn(status, 2); g.Children.Add(status);

            if (o.Compatible)
            {
                bool pinned = _ring.Contains(o.Target.Id);
                var star = new Button { Style = (Style)FindResource("IconButton"), Width = 30, Height = 30, Margin = new Thickness(6, 0, -4, 0), ToolTip = pinned ? "Tirar do círculo" : "Fixar no círculo" };
                star.Content = new Path
                {
                    Data = Icons.Get("star"), Width = 15, Height = 15, Stretch = Stretch.Uniform, StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round,
                    Stroke = pinned ? new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x4D)) : new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xA8)),
                    Fill = pinned ? new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x4D)) : Brushes.Transparent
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
            GearButton.Foreground = _settings ? Accent : new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0));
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
                var card = new Border { CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromRgb(0x32, 0x32, 0x32)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x38, 0x38)), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 0, 0, 6) };
                var sp = new StackPanel();
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(new TextBlock { Text = "Versão " + n.Version, FontSize = 13, FontWeight = FontWeights.SemiBold });
                if (n.Version == cur)
                    head.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Accent, Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = "ATUAL", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.Black } });
                sp.Children.Add(head);
                foreach (var it in n.Items)
                {
                    var row = new Grid { Margin = new Thickness(0, 5, 0, 0) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.Children.Add(new TextBlock { Text = "•", Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xA8)) });
                    var tb = new TextBlock { Text = it, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xD6, 0xD6, 0xD6)), FontSize = 12 };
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
    }
}
