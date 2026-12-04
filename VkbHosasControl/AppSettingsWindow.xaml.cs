using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Runtime.InteropServices;

namespace VkbHosasControl;

public partial class AppSettingsWindow : Window
{
    private readonly Action<int> preview;
    internal sealed record TextOption(int Value,string Label);

    internal AppSettingsWindow(int current,Action<int> preview)
    {
        this.preview = preview;
        InitializeComponent();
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

    private void SaveClick(object sender,RoutedEventArgs e) => DialogResult = true;
}
