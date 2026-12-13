using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Giro
{
    public partial class App : Application
    {
        Mutex _mutex;
        EventWaitHandle _wake;
        Forms.NotifyIcon _tray;
        DragWatcher _watcher;
        RingWindow _ring;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            _mutex = new Mutex(true, @"Local\Giro.SingleInstance", out bool first);
            _wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Giro.Wake");
            if (!first)
            {
                _wake.Set(); // já está aberto: avisa o outro para abrir o "Converter um arquivo"
                Shutdown();
                return;
            }
            DispatcherUnhandledException += (s, ex) => { ex.Handled = true; };

            _ring = new RingWindow();
            _watcher = new DragWatcher(Dispatcher);
            _watcher.DragStarted += (files, p, visible) => { MatchTheme(); _ring.ShowForDrag(files, p, visible); };
            _watcher.DragEnded += () => _ring.OnDragEnded();
            _watcher.OverDesktop += (over, p) => _ring.SetDragVisible(over, p);
            _watcher.MouseDown += p => _ring.OnGlobalMouseDown(p);
            _watcher.Wheel += (p, d) => _ring.OnGlobalWheel(p, d);
            _watcher.Start();

            var t = new Thread(() => { while (_wake.WaitOne()) Dispatcher.BeginInvoke(PickFiles); }) { IsBackground = true };
            t.Start();

            SetupTray();
            bool startup = e.Args.Contains("--startup");
            bool firstRun = !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Giro", "settings.json"));
            if (firstRun) { Settings.Current.Save(); try { Giro.Startup.Set(true); } catch { } }
            SetupUpdates(firstRun);
            if (!startup && !_justUpdated)
                _tray.ShowBalloonTip(4000, "Giro está ativo", "Arraste um arquivo na área de trabalho e o círculo aparece. Para converter sem arrastar, clique no ícone aqui na bandeja.", Forms.ToolTipIcon.None);
        }

        bool _justUpdated, _updateBalloon;
        Forms.ToolStripMenuItem _updateItem;
        System.Windows.Threading.DispatcherTimer _updateTimer;

        void SetupUpdates(bool firstRun)
        {
            var cur = Updater.CurrentText;
            var last = Settings.Current.LastRunVersion;
            if (last != cur)
            {
                if (!firstRun && last != null)
                {
                    _justUpdated = true;
                    ShowBalloon($"Giro atualizado para a versão {cur}", "Veja o que mudou em Outros > engrenagem > Notas de atualização.", false);
                }
                Settings.Current.LastRunVersion = cur;
                Settings.Current.Save();
            }
            Updater.UpdateReady += info => Dispatcher.BeginInvoke(() =>
            {
                _updateItem.Text = $"Atualizar para a versão {info.Version}";
                _updateItem.Visible = true;
                ShowBalloon($"Giro {info.Version} está pronto", "Clique aqui para atualizar. Leva poucos segundos e o Giro abre de novo sozinho.", true);
            });
            _tray.BalloonTipClicked += (s, e) => { if (_updateBalloon) Updater.Install(); };
            _tray.BalloonTipClosed += (s, e) => _updateBalloon = false;
            // primeira verificação alguns segundos depois de abrir, depois a cada 6 horas
            _updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            _updateTimer.Tick += async (s, e) =>
            {
                _updateTimer.Interval = TimeSpan.FromHours(6);
                if (Settings.Current.AutoUpdate && Updater.Ready == null) await Updater.BackgroundCheckAsync();
            };
            _updateTimer.Start();
        }

        void ShowBalloon(string title, string text, bool update)
        {
            _updateBalloon = update;
            _tray.ShowBalloonTip(8000, title, text, Forms.ToolTipIcon.None);
        }

        void SetupTray()
        {
            Icon icon;
            try
            {
                var s = GetResourceStream(new Uri("pack://application:,,,/Assets/giro.ico")).Stream;
                icon = new Icon(s, Forms.SystemInformation.SmallIconSize);
            }
            catch { icon = SystemIcons.Application; }
            _tray = new Forms.NotifyIcon { Icon = icon, Text = "Giro - conversor de arquivos", Visible = true };
            var menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
            menu.Renderer = new DarkRenderer();
            menu.Font = new Font("Segoe UI", 9.5f);

            var convert = new Forms.ToolStripMenuItem("Converter um arquivo...");
            convert.Click += (s, e) => PickFiles();
            var folders = new Forms.ToolStripMenuItem("Abrir também em pastas e outras janelas") { CheckOnClick = true, Checked = !Settings.Current.OnlyDesktop };
            folders.Click += (s, e) => { Settings.Current.OnlyDesktop = !folders.Checked; Settings.Current.Save(); };
            var pause = new Forms.ToolStripMenuItem("Pausar o círculo") { CheckOnClick = true, Checked = !Settings.Current.Enabled };
            pause.Click += (s, e) => { Settings.Current.Enabled = !pause.Checked; Settings.Current.Save(); };
            var start = new Forms.ToolStripMenuItem("Iniciar com o Windows") { CheckOnClick = true };
            start.Click += (s, e) => { try { Giro.Startup.Set(start.Checked); } catch { } };
            _updateItem = new Forms.ToolStripMenuItem("Atualizar") { Visible = false, Font = new Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Bold) };
            _updateItem.Click += (s, e) => Updater.Install();
            var check = new Forms.ToolStripMenuItem("Procurar atualizações");
            check.Click += async (s, e) =>
            {
                if (Updater.Ready != null) { Updater.Install(); return; }
                var (r, info) = await Updater.CheckAsync();
                if (r == Updater.Result.Found)
                {
                    ShowBalloon($"Baixando o Giro {info.Version}", "Aviso aqui quando estiver pronto.", false);
                    if (!await Updater.DownloadAsync(info)) ShowBalloon("Não consegui baixar", "Tente de novo mais tarde.", false);
                }
                else ShowBalloon("Giro " + Updater.CurrentText, r switch
                {
                    Updater.Result.UpToDate => "Você já tem a versão mais nova.",
                    Updater.Result.NoReleases => "Ainda não tem nenhuma versão publicada.",
                    _ => "Sem conexão com a internet. Tente de novo mais tarde.",
                }, false);
            };
            var exit = new Forms.ToolStripMenuItem("Sair do Giro");
            exit.Click += (s, e) => Quit();
            menu.Opening += (s, e) => { menu.BackColor = Theme.Gdi(0x2B2B2B, 0xF9F9F9); menu.ForeColor = Theme.Gdi(0xF2F2F2, 0x2E2E2E); menu.Renderer = new DarkRenderer(); folders.Checked = !Settings.Current.OnlyDesktop; pause.Checked = !Settings.Current.Enabled; try { start.Checked = Giro.Startup.IsOn(); } catch { } };
            menu.Items.AddRange(new Forms.ToolStripItem[] { _updateItem, convert, new Forms.ToolStripSeparator(), folders, pause, start, new Forms.ToolStripSeparator(), check, exit });
            _tray.ContextMenuStrip = menu;
            _tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) PickFiles(); };
        }

        void PickFiles()
        {
            if (_ring.IsBusy) return;
            MatchTheme();
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Escolha o arquivo para converter", Multiselect = true,
                Filter = Formats.FileFilter
            };
            if (dlg.ShowDialog() != true) return;
            var files = dlg.FileNames.Where(f => Formats.CategoryOf(f) != Category.None).ToList();
            if (files.Count == 0) return;
            _ring.ShowWithFiles(files);
        }

        /// <summary>Se o tema mudou (no Windows ou nas configurações), monta o círculo de novo com as cores certas.</summary>
        void MatchTheme()
        {
            if (!_ring.IsIdle || _ring.BuiltLight == Theme.Light) return;
            var old = _ring;
            _ring = new RingWindow();
            try { old.Close(); } catch { }
        }

        void Quit()
        {
            _tray.Visible = false;
            _watcher?.Dispose();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_tray != null) _tray.Visible = false;
            base.OnExit(e);
        }

        sealed class DarkRenderer : Forms.ToolStripProfessionalRenderer
        {
            public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }
            protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e) { e.TextColor = Theme.Gdi(0xF2F2F2, 0x2E2E2E); base.OnRenderItemText(e); }
            protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
            {
                var r = e.ImageRectangle;
                using var pen = new Pen(Theme.Gdi(0x4CC2FF, 0x005FB8), 2f);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawLines(pen, new[] { new PointF(r.Left + 3, r.Top + r.Height / 2f), new PointF(r.Left + r.Width / 2.5f, r.Bottom - 4), new PointF(r.Right - 3, r.Top + 4) });
            }
        }
        sealed class DarkColors : Forms.ProfessionalColorTable
        {
            readonly Color Bg = Theme.Gdi(0x2B2B2B, 0xF9F9F9), Hi = Theme.Gdi(0x3A3A3A, 0xEAEAEA), Line = Theme.Gdi(0x454545, 0xDCDCDC);
            public override Color ToolStripDropDownBackground => Bg;
            public override Color ImageMarginGradientBegin => Bg;
            public override Color ImageMarginGradientMiddle => Bg;
            public override Color ImageMarginGradientEnd => Bg;
            public override Color MenuBorder => Line;
            public override Color MenuItemBorder => Hi;
            public override Color MenuItemSelected => Hi;
            public override Color MenuItemSelectedGradientBegin => Hi;
            public override Color MenuItemSelectedGradientEnd => Hi;
            public override Color SeparatorDark => Line;
            public override Color SeparatorLight => Bg;
            public override Color CheckBackground => Bg;
            public override Color CheckSelectedBackground => Hi;
            public override Color CheckPressedBackground => Hi;
        }
    }
}
