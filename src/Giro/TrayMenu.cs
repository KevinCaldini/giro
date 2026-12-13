using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace Giro
{
    /// <summary>
    /// Menu do botão direito no ícone da bandeja, no mesmo padrão dos outros apps (Utilo, Lumo):
    /// estilo Windows 11, cantos arredondados, ícone em cada opção e tema claro/escuro.
    /// </summary>
    public sealed class TrayMenu
    {
        public sealed class Item
        {
            public string Text, Glyph;
            public Action Click;
            public Func<string> TextFn;  // texto que muda (ex.: versão nova)
            public Func<bool> Checked;   // null = não é de ligar/desligar
            public Func<bool> Visible;   // null = sempre aparece
            public bool Bold;
            public static Item Separator => new Item();
            public bool IsSeparator => Text == null;
        }

        const string Xmlns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
        const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

        static readonly ControlTemplate MenuTemplate = Parse<ControlTemplate>($@"
<ControlTemplate {Xmlns} TargetType=""ContextMenu"">
  <Border Margin=""14"" Background=""{{DynamicResource TmBg}}"" BorderBrush=""{{DynamicResource TmEdge}}"" BorderThickness=""1"" CornerRadius=""8"" Padding=""0,4"">
    <Border.Effect><DropShadowEffect BlurRadius=""18"" ShadowDepth=""5"" Direction=""270"" Opacity=""{{DynamicResource TmShadow}}"" Color=""Black""/></Border.Effect>
    <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
  </Border>
</ControlTemplate>");

        static readonly ControlTemplate ItemTemplate = Parse<ControlTemplate>($@"
<ControlTemplate {Xmlns} TargetType=""MenuItem"">
  <Border x:Name=""Bd"" Margin=""4,1"" CornerRadius=""4"" Background=""Transparent"" Padding=""10,0,12,0"" Height=""32"" MinWidth=""220"">
    <Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width=""28""/><ColumnDefinition Width=""*""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
      <ContentPresenter ContentSource=""Icon"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
      <ContentPresenter Grid.Column=""1"" ContentSource=""Header"" RecognizesAccessKey=""False"" VerticalAlignment=""Center""/>
      <TextBlock x:Name=""Chk"" Grid.Column=""2"" Text=""&#xE73E;"" FontFamily=""{IconFont}"" FontSize=""12"" Margin=""18,0,0,0""
                 VerticalAlignment=""Center"" Visibility=""Collapsed"" Foreground=""{{DynamicResource TmAccent}}""/>
    </Grid>
  </Border>
  <ControlTemplate.Triggers>
    <Trigger Property=""IsHighlighted"" Value=""True""><Setter TargetName=""Bd"" Property=""Background"" Value=""{{DynamicResource TmHover}}""/></Trigger>
    <Trigger Property=""IsChecked"" Value=""True""><Setter TargetName=""Chk"" Property=""Visibility"" Value=""Visible""/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>");

        static readonly ControlTemplate SepTemplate = Parse<ControlTemplate>($@"
<ControlTemplate {Xmlns} TargetType=""Separator"">
  <Border Height=""1"" Margin=""0,4"" Background=""{{DynamicResource TmEdge}}""/>
</ControlTemplate>");

        static T Parse<T>(string xaml) => (T)XamlReader.Parse(xaml);

        readonly List<Item> _items;
        Window _host;
        Action _pending;

        public TrayMenu(List<Item> items) { _items = items; }

        public void Show()
        {
            Theme.Refresh();
            var cm = new ContextMenu
            {
                Template = MenuTemplate, Placement = PlacementMode.MousePoint, HasDropShadow = false,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 13,
                Foreground = Theme.Text,
            };
            cm.Resources["TmBg"] = Theme.B(0x2C2C2C, 0xF9F9F9);
            cm.Resources["TmEdge"] = Theme.B(0x3F3F3F, 0xE0E0E0);
            cm.Resources["TmHover"] = Theme.B(0x14FFFFFF, 0x0A000000);
            cm.Resources["TmAccent"] = Theme.Accent;
            cm.Resources["TmShadow"] = Theme.Light ? 0.16 : 0.45;
            TextOptions.SetTextFormattingMode(cm, TextFormattingMode.Ideal);

            foreach (var it in _items)
            {
                if (it.Visible != null && !it.Visible()) continue;
                if (it.IsSeparator) { cm.Items.Add(new Separator { Template = SepTemplate }); continue; }
                var mi = new MenuItem
                {
                    Template = ItemTemplate,
                    Header = new TextBlock { Text = it.TextFn?.Invoke() ?? it.Text, FontWeight = it.Bold ? FontWeights.SemiBold : FontWeights.Normal },
                    Icon = new TextBlock { Text = it.Glyph, FontFamily = new FontFamily(IconFont), FontSize = 15, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center },
                    IsChecked = it.Checked?.Invoke() == true,
                };
                var click = it.Click;
                mi.Click += (s, e) => _pending = click; // roda depois que o menu fechar
                cm.Items.Add(mi);
            }

            // o menu precisa de uma janela nossa em primeiro plano para fechar ao clicar fora
            if (_host == null)
            {
                _host = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
                    Width = 1, Height = 1, Left = -10000, Top = -10000, Topmost = true, Title = "Giro menu",
                };
            }
            _host.Show();
            _host.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(_host).Handle);
            _pending = null;
            cm.Closed += (s, e) =>
            {
                _host.Hide();
                var a = _pending; _pending = null;
                if (a != null) _host.Dispatcher.BeginInvoke(a, System.Windows.Threading.DispatcherPriority.Background);
            };
            cm.IsOpen = true;
        }
    }
}
