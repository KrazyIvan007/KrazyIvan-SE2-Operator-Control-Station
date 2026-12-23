using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.ComponentModel;

namespace VkbHosasControl;

public partial class AppSettingsWindow : Window
{
    private static readonly string[] GameLogFolders = ["VkbHosas", "DamageMfd", "SE2OCS"];
    private readonly Action<int> preview;
    internal sealed record TextOption(int Value,string Label);

    internal bool KeepGameAudio => BackgroundAudio.IsChecked == true;
    internal int? PendingStreamRate { get; private set; }

    internal void PreviewHardwareRates()
    {
        OptimizeRates.BringIntoView();
        OptimizeRates.Focus();
        OptimizeRates.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private void ExplainRatesClick(object sender, RoutedEventArgs e)
    {
        bool show = RateGuide.Visibility != Visibility.Visible;
        RateGuide.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ExplainRates.Content = show ? "Hide rate details" : "How rates are calculated";
        if (show) RateGuide.BringIntoView();
    }

    private async void OptimizeRatesClick(object sender, RoutedEventArgs e)
    {
        ClearRatesClick(sender, e);
        OptimizeRates.IsEnabled = SaveSettings.IsEnabled = false;
        RateHardware.Text = "Checking this PC…";
        try
        {
            var estimate = await Task.Run(StreamRateEstimate.Detect);
            if (!IsVisible) return;
            ShowEstimate(estimate);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or
            System.Security.SecurityException or Win32Exception)
        {
            RateHardware.Text = "Could not read this PC’s hardware. Current rates are unchanged.";
        }
        finally { OptimizeRates.IsEnabled = SaveSettings.IsEnabled = true; }
    }

    private void ShowEstimate(StreamRateEstimate estimate)
    {
        RateHardware.Text = estimate.Hardware;
        RateResult.Text = estimate.Summary;
        ComponentShares.Text = estimate.Breakdown;
        RateComparison.Text = estimate.Comparison;
        RateBreakdown.Visibility = Visibility.Visible;
        PendingStreamRate = estimate.Hertz;
        RatePreview.Visibility = Visibility.Visible;
        if (RateGuide.Visibility == Visibility.Visible) RateBreakdown.BringIntoView();
        else RatePreview.BringIntoView();
    }

    private void ClearRatesClick(object sender, RoutedEventArgs e)
    {
        PendingStreamRate = null;
        RateHardware.Text = "";
        RatePreview.Visibility = RateBreakdown.Visibility = Visibility.Collapsed;
    }

    internal AppSettingsWindow(int current, Action<int> preview, bool keepGameAudio = false)
    {
        this.preview = preview;
        InitializeComponent();
        MinimumRate.Text = StreamRateEstimate.MinimumReference;
        RecommendedRate.Text = StreamRateEstimate.RecommendedReference;
        RateRule.Text = "OCS estimates a percentage for your CPU, installed RAM and graphics card family. " +
            $"The lowest percentage sets the target on a scale from 0% ({MfdStreamRate.MinimumHz} Hz) to 100% ({MfdStreamRate.MaximumHz} Hz), rounded to the nearest Hz.";
        RateFallback.Text = $"OCS uses {MfdStreamRate.MinimumHz} Hz if a component falls below the minimum estimate or can’t be identified.";
        BackgroundAudio.IsChecked = keepGameAudio;
        MaxHeight = SystemParameters.WorkArea.Height - 32;
        SizeChoice.ItemsSource = AppTextSize.Choices.Select(value => new TextOption(value,AppTextSize.Label(value)));
        SizeChoice.SelectedValue = current;
        try
        {
            var accounts = SteamShortcuts.Accounts();
            SteamAccount.ItemsSource = accounts;
            if (accounts.Length == 1) SteamAccount.SelectedIndex = 0;
            SteamAccount.SelectionChanged += (_,_) => UpdateSteamButtons();
            SteamStatus.Text = accounts.Length switch
            {
                0 => "No local Steam account was found. Sign into Steam on this PC first.",
                > 1 => "Choose the account whose library you want to change.",
                _ => ""
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SteamStatus.Text = "Could not read the local Steam accounts. " + error.Message;
        }
        UpdateSteamButtons();
        UpdateDesktopShortcut();
    }

    private void SizeChoiceChanged(object sender,SelectionChangedEventArgs e)
    {
        if (SizeChoice?.SelectedValue is not int value) return;
        preview(value);
        AppTextSize.Scale(Body);
        AppTextSize.Grow(this,560 + 240*(AppTextSize.Factor - 1),double.NaN);
    }

    private void UpdateSteamButtons() => AddSteam.IsEnabled = RemoveSteam.IsEnabled = SteamAccount.SelectedItem is SteamShortcuts.Account;

    private void AddSteamClick(object sender,RoutedEventArgs e) => ChangeSteamShortcut(true);
    private void RemoveSteamClick(object sender,RoutedEventArgs e) => ChangeSteamShortcut(false);

    private void ChangeSteamShortcut(bool add)
    {
        if (SteamAccount.SelectedItem is not SteamShortcuts.Account account) return;
        try { SteamStatus.Text = SteamShortcuts.Change(account,add); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SteamStatus.Text = error.Message;
        }
    }

    private void DesktopShortcutClick(object sender,RoutedEventArgs e) => UpdateDesktopShortcut(change:true);

    private void UpdateDesktopShortcut(bool change=false)
    {
        try
        {
            var shortcut = DesktopShortcut.ForCurrentUser();
            var state = shortcut.Status();
            if (change && state == DesktopShortcut.State.Registered) shortcut.Remove();
            if (change && state == DesktopShortcut.State.Missing) shortcut.Add();
            if (change) state = shortcut.Status();
            DesktopShortcutButton.Content = state == DesktopShortcut.State.Registered
                ? "Remove Desktop Shortcut" : "Add Desktop Shortcut";
            DesktopShortcutButton.IsEnabled = state != DesktopShortcut.State.NameInUse;
            DesktopShortcutStatus.Text = state switch
            {
                DesktopShortcut.State.Registered => "The shortcut is on your desktop.",
                DesktopShortcut.State.NameInUse => "A different shortcut already uses this name on your desktop.",
                _ => ""
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            DesktopShortcutStatus.Text = error.Message;
        }
    }

    private void OpenLogFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var root = Path.GetDirectoryName(Profile.Root)!;
            var latest = GameLogFolders
                .Select(component => new DirectoryInfo(Path.Combine(root, component)))
                .Where(folder => folder.Exists)
                .SelectMany(folder => folder.EnumerateFiles(folder.Name + "_*.log"))
                .MaxBy(log => log.LastWriteTimeUtc);
            var folderPath = latest?.DirectoryName ?? Profile.Root;
            Directory.CreateDirectory(folderPath);
            Process.Start(new ProcessStartInfo(folderPath) { UseShellExecute = true });
            LogFolderStatus.Text = latest == null
                ? "No game logs were found. Run Space Engineers 2 with OCS to generate them."
                : $"Opened the folder containing {latest.Name}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            LogFolderStatus.Text = "Could not open the log folder. " + error.Message;
        }
    }

    private void OpenLogFoldersClick(object sender, RoutedEventArgs e)
    {
        var root = Path.GetDirectoryName(Profile.Root)!;
        var folders = GameLogFolders.Select(name => (Name: name, Path: Path.Combine(root, name))).Append(
            ("Desktop crash logs", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SE2 Controls", "Crash Logs")))
            .Append(("Hardware feedback tests", HardwareFeedbackTest.LogFolder));
        var menu = new ContextMenu { PlacementTarget = (Button)sender };
        foreach (var (name, path) in folders)
        {
            if (!Directory.Exists(path)) continue;
            var item = new MenuItem { Header = name };
            item.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
                {
                    LogFolderStatus.Text = "Could not open the log folder. " + error.Message;
                }
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) LogFolderStatus.Text = "No OCS log folders were found.";
        else menu.IsOpen = true;
    }

    private void SaveClick(object sender,RoutedEventArgs e) => DialogResult = true;
}
