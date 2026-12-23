using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace VkbHosasControl;

public partial class MainWindow
{
    private const string PluginManagerPlacement = "PluginManager";
    private Window? pluginManager;
    private sealed record LocalPlugin(string Path, bool SinglePlayer = false, bool Playtest = false)
    {
        internal bool Enabled(bool playtest) => playtest ? Playtest : SinglePlayer;
    }

    private LocalPlugin[] ReadPlugins()
    {
        try { return preferences["StandalonePlugins"]?.Deserialize<LocalPlugin[]>() ?? []; }
        catch (JsonException) { return []; }
    }

    private void PluginManagerClick(object sender, RoutedEventArgs e) => OpenPluginManager(this);

    private void OpenPluginManager(Window owner) => Try(() =>
    {
        if (pluginManager != null) { pluginManager.Activate(); return; }
        var panel = new DockPanel { Margin = new Thickness(18) };
        var dialog = new Window
        {
            Owner = owner, Title = "Plugin Manager", Content = panel, Width = 680, Height = 470,
            MinWidth = 420, MinHeight = 330, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Background = Background, Foreground = Foreground
        };
        pluginManager = dialog;
        dialog.Closed += (_, _) => pluginManager = null;
        var plugins = ReadPlugins().ToList();
        bool playtest = false;
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        var tabs = new WrapPanel();
        var single = new Button { Content = "Single Player", Margin = new Thickness(0, 0, 8, 0) };
        var multiplayer = new Button { Content = "Multiplayer Play Test" };
        tabs.Children.Add(single);
        tabs.Children.Add(multiplayer);
        header.Children.Add(tabs);
        header.Children.Add(new TextBlock
        {
            Text = "Applies to direct launches from OCS. SE2PL uses its own plugin selections.",
            Foreground = MfdDisplayWindow.Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
        });
        var warning = new TextBlock
        {
            Text = "Verification of Multiplayer Play Test compatibility with these plugins before launching is suggested.",
            Foreground = Brushes.Yellow, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
        };
        header.Children.Add(warning);
        var browse = new Button { Content = "Browse for Plugins", HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 8) };
        header.Children.Add(browse);
        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var status = new TextBlock { Foreground = MfdDisplayWindow.Amber, TextWrapping = TextWrapping.Wrap };
        footer.Children.Add(status);
        footer.Children.Add(new TextBlock { Text = "Restart Space Engineers 2 to load new Plugin selections",
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        var rows = new StackPanel();
        panel.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        void Store()
        {
            preferences["StandalonePlugins"] = JsonSerializer.SerializeToNode(plugins);
            try { SavePreferences(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                status.Text = "Could not save plugin selections. " + error.Message;
            }
        }
        void Refresh()
        {
            warning.Visibility = playtest ? Visibility.Visible : Visibility.Collapsed;
            single.IsEnabled = playtest;
            multiplayer.IsEnabled = !playtest;
            rows.Children.Clear();
            var builtIn = new WrapPanel { Margin = new Thickness(0, 5, 0, 10) };
            builtIn.Children.Add(new CheckBox { IsChecked = true, IsEnabled = false, Margin = new Thickness(0, 2, 5, 0),
                ToolTip = "SE2OCS is always loaded on direct launch." });
            builtIn.Children.Add(new TextBlock { Text = "SE2OCS  (Enabled by Default)", Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold });
            rows.Children.Add(builtIn);
            for (int i = 0; i < plugins.Count; i++)
            {
                int index = i;
                var plugin = plugins[index];
                bool exists = File.Exists(plugin.Path);
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var remove = new Button { Content = "Remove from List", Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = "Remove this entry from both editions. The DLL stays on disk." };
                remove.Click += (_, _) => { plugins.RemoveAt(index); Store(); Refresh(); };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var check = new CheckBox
                {
                    Content = System.IO.Path.GetFileNameWithoutExtension(plugin.Path), IsChecked = plugin.Enabled(playtest),
                    Foreground = Brushes.White, ToolTip = plugin.Path
                };
                check.Click += (_, _) =>
                {
                    bool enabled = check.IsChecked == true;
                    plugins[index] = playtest ? plugin with { Playtest = enabled } : plugin with { SinglePlayer = enabled };
                    Store();
                };
                var details = new StackPanel();
                details.Children.Add(check);
                details.Children.Add(new TextBlock { Text = exists ? plugin.Path : $"Missing file · {plugin.Path}",
                    Foreground = exists ? MfdDisplayWindow.Muted : MfdDisplayWindow.Red, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(18, 2, 0, 0) });
                row.Children.Add(details);
                rows.Children.Add(row);
            }
        }
        single.Click += (_, _) => { playtest = false; Refresh(); };
        multiplayer.Click += (_, _) => { playtest = true; Refresh(); };
        browse.Click += (_, _) =>
        {
            var picker = new OpenFileDialog { Filter = "Space Engineers 2 plugin DLL (*.dll)|*.dll", Multiselect = true };
            if (picker.ShowDialog(dialog) != true) return;
            status.Text = "";
            foreach (string file in picker.FileNames)
            {
                if (file.Contains(';'))
                {
                    status.Text = "SE2 uses semicolons to separate plugin paths. Choose a path without a semicolon.";
                    continue;
                }
                if (plugins.Any(plugin => string.Equals(plugin.Path, file, StringComparison.OrdinalIgnoreCase))) continue;
                if (System.IO.Path.GetFileName(file).ToUpperInvariant() is "SE2OCS.DLL" or "SE2VKBHOSAS.DLL" or "SE2DAMAGEMFD.DLL")
                {
                    status.Text = "SE2OCS is already included for both editions.";
                    continue;
                }
                plugins.Add(new(file));
            }
            Store();
            Refresh();
        };
        Refresh();
        TrackWorkspaceWindow(PluginManagerPlacement, dialog);
        if (owner == this) dialog.Show();
        else dialog.ShowDialog();
    });
}
