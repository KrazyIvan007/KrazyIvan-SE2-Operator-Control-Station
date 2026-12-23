using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VkbHosasControl;

public partial class Se2BindingsWindow : Window
{
    internal Func<Profile>? CurrentProfile { get; init; }
    internal Action<Se2Binding[]>? OnControlsChanged { get; init; }
    internal Action<DisplayShortcut?>? OpenProfileControls { get; init; }
    private Se2Binding[] profileRows=[];
    private Se2Bindings? data;
    private readonly string draftPath = Path.Combine(Profile.Root, $"native-keybinds-{Guid.NewGuid():N}.draft");
    private string? original;
    private string? lastQueued;
    private bool unsaved;

    public Se2BindingsWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => ReloadOnEntry();
        ApplyTextSize();
        Closing += (_, args) => args.Cancel = unsaved && MessageBox.Show(this,
            "Close without saving these native keybind changes?", Title, MessageBoxButton.YesNo,
            MessageBoxImage.Question) != MessageBoxResult.Yes;
        Closed += (_, _) =>
        {
            File.Delete(draftPath);
            File.Delete(draftPath + ".ocs-backup");
        };
    }

    private void LoadSavedDraft()
    {
        var saved = Se2Bindings.LoadForEditing();
        original = saved.Original;
        lastQueued = saved.Updated;
        if ((saved.Updated ?? saved.Original) is { } contents)
        {
            Directory.CreateDirectory(Profile.Root);
            File.WriteAllText(draftPath, contents);
        }
        else File.Delete(draftPath);
    }

    internal void ApplyTextSize()
    {
        foreach (var element in new FrameworkElement[]{Toolbar,Footer,Bindings}) AppTextSize.Scale(element);
        var factor = AppTextSize.Factor;
        Heading.FontSize = 25 / factor;
        AppTextSize.Grow(this,1180 + 440 * (factor - 1),650 + 240 * (factor - 1));
    }

    internal void ReloadOnEntry() => RunEdit(() =>
    {
        if (unsaved) return;
        LoadSavedDraft();
        string? current = Se2Bindings.CurrentText();
        if (lastQueued != null && current != original && current != lastQueued &&
            MessageBox.Show(this, "SE2 saved different bindings. Discard the queued OCS changes and reload SE2’s bindings?",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
        {
            Se2Bindings.DiscardPending();
            LoadSavedDraft();
        }
        Reload();
        if (lastQueued != null) ShowSaveStatus("Waiting for SE2", false);
    });

    private void Reload()
    {
        try
        {
            var selection = Sections.SelectedItem as string;
            var selected = Bindings.SelectedItem as Se2Binding;
            data = Se2Bindings.Read(draftPath);
            OnControlsChanged?.Invoke(data.Rows);
            Sections.ItemsSource = new[]{"All sections", Profile.ProfileSection}.Concat(data.Sections);
            Sections.SelectedItem = selection==Profile.ProfileSection || data.Sections.Contains(selection) ? selection : "All sections";
            RefreshProfile(selected);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or FormatException or ArgumentException)
        {
            data = null;
            Sections.ItemsSource = new[]{"All sections",Profile.ProfileSection};
            Sections.SelectedItem = Profile.ProfileSection;
            RefreshProfile();
            Source.Text = "Could not read SE2 controls. " + error.Message;
        }
    }

    // Rebuild only the profile projection. A pending native draft belongs to
    // this window and must survive edits in OCS and MFD setup.
    internal void RefreshProfile(Se2Binding? selected=null)
    {
        selected??=Bindings.SelectedItem as Se2Binding;
        profileRows=CurrentProfile?.Invoke().ProfileRows().ToArray()??[];
        Filter();
        if (selected!=null) Bindings.SelectedItem=Bindings.Items.OfType<Se2Binding>().FirstOrDefault(row=>
            row.Id==selected.Id && row.Assignment==selected.Assignment);
    }

    private void OpenOcsClick(object sender,RoutedEventArgs e)
    {
        if(Bindings.SelectedItem is Se2Binding {InputKind:"OCS"} row)
            OpenProfileControls?.Invoke(DisplayShortcut.Find(row.Assignment));
    }

    private void FilterChanged(object sender,RoutedEventArgs e) => Filter();

    private void Filter()
    {
        if (Search == null || Bindings == null || Source == null) return;
        var section = Sections.SelectedItem as string;
        var query = Search.Text.Trim();
        var rows = NativeBindingSearch.Find((data?.Rows??[]).Concat(profileRows), section, query);
        Bindings.ItemsSource = rows;
        int count=rows.Count(row=>row.InputKind=="OCS");
        Source.Text = $"SE2 {GameActions.Build} · {rows.Length-count} native controls · {count} OCS profile actions";
    }

    private void BindingSelected(object sender,RoutedEventArgs e)
    {
        if (Copy != null) Copy.IsEnabled = Bindings.SelectedItem is Se2Binding;
        bool ocs=Bindings.SelectedItem is Se2Binding { InputKind:"OCS" };
        if (OpenOcs!=null) OpenOcs.Visibility=ocs?Visibility.Visible:Visibility.Collapsed;
        if (ResetAction != null) ResetAction.IsEnabled = !ocs && Bindings.SelectedItem is Se2Binding;
        if (EditPrimary != null) EditPrimary.IsEnabled = CanEdit(0);
        if (EditSecondary != null) EditSecondary.IsEnabled = CanEdit(1);
    }

    private bool CanEdit(int slot) =>
        Bindings.SelectedItem is Se2Binding row && Se2Bindings.CanEditNativeButtonSlot(row, slot);

    private void EditClick(object sender, RoutedEventArgs e) => RunEdit(() =>
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out int slot) ||
            !CanEdit(slot) || Bindings.SelectedItem is not Se2Binding row || data == null) return;
        var prompt = new TextBlock { Text = "Press a key or click here with a mouse button.\nHold Ctrl, Shift, or Alt to add a modifier. Esc cancels.",
            Margin = new Thickness(15), TextWrapping = TextWrapping.Wrap };
        var captureArea = new Border { Child = prompt, Background = System.Windows.Media.Brushes.Transparent };
        var dialog = new Window { Owner = this, Title = row.Action, Width = 410, SizeToContent = SizeToContent.Height,
            Content = captureArea, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        JsonNode? control = null;
        dialog.PreviewKeyDown += (_, key) =>
        {
            key.Handled = true;
            var actual = key.Key == Key.System ? key.SystemKey : key.Key;
            if (actual == Key.Escape) { dialog.DialogResult = false; return; }
            if (key.IsRepeat) return;
            if (!(actual is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F1 and <= Key.F24
                or Key.Space or Key.Tab or Key.Return or Key.Back or Key.Delete or Key.Insert
                or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)) return;
            var input = BoostConflict.Key(KeyInterop.VirtualKeyFromKey(actual));
            if (CurrentProfile?.Invoke() is { } profile && GameActions.FlightActions.Contains(row.Id) &&
                BoostConflict.Reserved(profile, input))
            {
                if (!new BoostConflict(input, row.Action).Retry(dialog)) dialog.DialogResult = false;
                return;
            }
            Capture("Keyboard::" + (actual == Key.Return ? "Return" : actual.ToString()));
        };
        captureArea.PreviewMouseDown += (_, mouse) =>
        {
            if (mouse.ChangedButton is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right)) return;
            mouse.Handled = true;
            Capture("Mouse::" + mouse.ChangedButton);
        };
        void Capture(string inputId)
        {
            var modifiers = new List<string>();
            foreach (var (modifier, name) in new[] { (ModifierKeys.Control, "Control"), (ModifierKeys.Shift, "Shift"), (ModifierKeys.Alt, "Alt") })
                if (Keyboard.Modifiers.HasFlag(modifier)) modifiers.Add(name);
            control = Se2Bindings.NativeButtonControl(row, slot, inputId, modifiers);
            dialog.DialogResult = true;
        }
        if (dialog.ShowDialog() != true || control == null) return;
        var inputs = Se2Bindings.InputSignatures(control).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var conflicts = data.Rows.Select(other => (Other: other, Contexts: other.Controls
                .SelectMany(Se2Bindings.InputSignatures).Where(inputs.Contains)
                .Aggregate(Se2ControlContext.None, (contexts, input) => contexts | Se2Bindings.SharedContexts(other, row, input))))
            .Where(conflict => conflict.Contexts != Se2ControlContext.None)
            .Select(conflict => $"{conflict.Other.Action} ({conflict.Contexts})").ToArray();
        if (conflicts.Length != 0 && MessageBox.Show(this,
            "This keybind is already used by:\n\n" + string.Join("\n", conflicts) + "\n\nAssign it anyway?",
            "Duplicate native keybind", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        Se2Bindings.WriteOverride(row, slot, control, reset: false, draftPath);
        SetUnsaved(true);
        Reload();
    });

    private void ResetClick(object sender, RoutedEventArgs e) => RunEdit(() =>
    {
        if (Bindings.SelectedItem is not Se2Binding row || row.InputKind=="OCS") return;
        Se2Bindings.WriteOverride(row, 0, null, reset: true, draftPath);
        SetUnsaved(File.Exists(draftPath));
        Reload();
    });

    private void ResetAllClick(object sender, RoutedEventArgs e) => RunEdit(() =>
    {
        if (MessageBox.Show(this, "Restore all SE2 native keybinds to the installed defaults? Click Save to SE2 to apply.",
            Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        Se2Bindings.WriteOverride(null, 0, null, reset: true, draftPath);
        SetUnsaved(File.Exists(draftPath));
        Reload();
    });

    private void DuplicatesClick(object sender, RoutedEventArgs e)
    {
        if (data == null) return;
        var duplicates = data.Duplicates();
        var text = new TextBlock { Text = duplicates.Length == 0 ? "No overlapping native keybinds found."
            : "These actions share a keybind in an overlapping SE2 context.\n\n" + string.Join("\n\n",
                duplicates.Select(group => group.Input.Replace("::", " ") + " · " + group.Contexts + "\n" +
                    string.Join("\n", group.Actions.Select(row => $"  {row.Section} · {row.Action}")))),
            Margin = new Thickness(14), TextWrapping = TextWrapping.Wrap };
        new Window { Owner = this, Title = "Duplicate Native Keybinds", Width = 640, Height = 500,
            Content = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
    }

    private void SaveClick(object sender, RoutedEventArgs e) => RunEdit(() =>
    {
        if (lastQueued != null && Se2Bindings.CurrentText() == lastQueued) original = lastQueued;
        string updated = File.ReadAllText(draftPath);
        bool applied = Se2Bindings.Save(original, updated);
        if (applied) original = updated;
        lastQueued = applied ? null : updated;
        SetUnsaved(false);
        ShowSaveStatus(applied ? "Change Saved to SE2" : "Waiting for SE2", applied);
        Source.Text = applied ? "Saved. SE2 will load these bindings on startup."
            : "Waiting for the game plugin to apply and verify the change. If live application is unavailable, OCS will apply it after SE2 closes.";
    });

    private void SetUnsaved(bool value)
    {
        unsaved = value;
        SaveNative.IsEnabled = value;
        if (value) ShowSaveStatus("Changes not saved", false);
    }

    internal void ConfirmQueuedSave()
    {
        if (lastQueued == null) return;
        original = Se2Bindings.CurrentText();
        lastQueued = null;
        if (!unsaved) ShowSaveStatus("Change Saved to SE2", true);
    }

    private void ShowSaveStatus(string message, bool verified)
    {
        SaveStatus.Text = message;
        SaveStatus.Foreground = verified ? Brushes.LightGreen : Brushes.Gold;
    }

    private void RunEdit(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Source.Text = error.Message;
        }
    }

    private void CopyClick(object sender,RoutedEventArgs e)
    {
        if (Bindings.SelectedItem is not Se2Binding row) return;
        try { Clipboard.SetText(row.Assignment); }
        catch (System.Runtime.InteropServices.ExternalException) { Source.Text = "The clipboard is busy. Try copying again."; }
    }
}
