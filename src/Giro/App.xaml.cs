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
        string _updateVersion;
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
                _updateVersion = info.Version.ToString();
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
            var menu = new TrayMenu(new List<TrayMenu.Item>
            {
                new() { Text = "Atualizar", TextFn = () => $"Atualizar para a versão {_updateVersion}", Glyph = "\uE896", Bold = true, Visible = () => _updateVersion != null, Click = () => Updater.Install() },
                new() { Text = "Converter um arquivo...", Glyph = "\uE8AB", Click = PickFiles },
                TrayMenu.Item.Separator,
                new() { Text = "Abrir também em pastas e outras janelas", Glyph = "\uE8B7", Checked = () => !Settings.Current.OnlyDesktop,
                        Click = () => { Settings.Current.OnlyDesktop = !Settings.Current.OnlyDesktop; Settings.Current.Save(); } },
                new() { Text = "Pausar o círculo", Glyph = "\uE769", Checked = () => !Settings.Current.Enabled,
                        Click = () => { Settings.Current.Enabled = !Settings.Current.Enabled; Settings.Current.Save(); } },
                new() { Text = "Iniciar com o Windows", Glyph = "\uE7E8", Checked = () => { try { return Giro.Startup.IsOn(); } catch { return false; } },
                        Click = () => { try { Giro.Startup.Set(!Giro.Startup.IsOn()); } catch { } } },
                TrayMenu.Item.Separator,
                new() { Text = "Configurações", Glyph = "\uE713", Click = OthersWindow.OpenSettings },
                new() { Text = "Procurar atualizações", Glyph = "\uE72C", Click = CheckUpdatesNow },
                new() { Text = "Sair do Giro", Glyph = "\uE711", Click = Quit },
            });
            _tray.MouseClick += (s, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) PickFiles();
                else if (e.Button == Forms.MouseButtons.Right) menu.Show();
            };
        }

        async void CheckUpdatesNow()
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
    }
}
