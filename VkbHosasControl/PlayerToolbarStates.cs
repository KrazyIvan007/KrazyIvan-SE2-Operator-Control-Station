using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ocs.Toolbars;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed record SavedToolbar(string Name, DateTimeOffset Saved, ToolbarLayout Layout, bool Backup = false)
{
    public override string ToString() => Name;
}

internal sealed class ToolbarLibrary(string root)
{
    private const int Limit = 32_000_000;
    private readonly string path = Path.Combine(root, "toolbar-states.json");
    internal const string Previous = "Before last load";

    internal SavedToolbar[] Read()
    {
        if (!File.Exists(path)) return [];
        var items = ToolbarFiles.Read<SavedToolbar[]>(path, Limit);
        if (items.Any(t => t == null || string.IsNullOrWhiteSpace(t.Name) || t.Name.Length > 60 ||
            t.Layout is not { Valid: true } || t.Backup != Same(t.Name, Previous)) ||
            items.DistinctBy(t => t.Name, StringComparer.OrdinalIgnoreCase).Count() != items.Length)
            throw new InvalidDataException("Check toolbar-states.json. The library was left untouched.");
        return items;
    }

    internal static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal void Store(string name, ToolbarLayout layout, bool backup = false)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 60 || name.Any(char.IsControl) || backup != Same(name, Previous) || !layout.Valid)
            throw new InvalidDataException("Use a different state name. “Before last load” is reserved for the backup.");
        var items = Read().Where(t => !Same(t.Name, name)).Prepend(new SavedToolbar(name, DateTimeOffset.Now, layout, backup));
        Directory.CreateDirectory(root);
        ToolbarFiles.Write(path, items.OrderBy(t => t.Backup).ToArray(), Limit);
    }

    internal void Delete(string name) =>
        ToolbarFiles.Write(path, Read().Where(t => !Same(t.Name, name)).ToArray(), Limit);
}

internal sealed class PlayerToolbarStates : StackPanel
{
    private readonly ToolbarLibrary library;
    private readonly string exchange;
    private readonly TextBox name = new() { Width=220, MaxLength=60, Padding=new Thickness(6,4,6,4),
        Foreground=Brushes.Black, Background=Brushes.White, VerticalContentAlignment=VerticalAlignment.Center };
    private readonly ComboBox states = new() { MinWidth=190, MaxWidth=300, HorizontalAlignment=HorizontalAlignment.Left };
    private readonly ComboBox pages = new() { Width=130 };
    private readonly TextBlock source = Label("", Muted, 13);
    private readonly TextBlock status = Label("", Accent, 13);
    private readonly TextBlock details = Label("", Muted, 13);
    private readonly Button save, load, remove;
    private readonly StackPanel preview = new();
    private readonly WrapPanel confirmation = new() { Visibility=Visibility.Collapsed };
    private readonly Button accept;
    private readonly TextBlock question = Label("", Brushes.LightGoldenrodYellow, 13);
    private (int Pid, Guid Session)? target;
    private bool busy, unavailable;
    private static bool exchanging;
    private Func<Task>? confirmed;

    internal PlayerToolbarStates(string root, string exchangeDirectory)
    {
        library = new(root);
        exchange = exchangeDirectory;
        Add(this, "Save all personal toolbar pages together and reuse them across saves on this PC.", Ink);
        Children.Add(source);
        Add(this, "New state name", Accent, 15);
        System.Windows.Automation.AutomationProperties.SetName(name, "New state name");
        System.Windows.Automation.AutomationProperties.SetName(states, "Saved toolbar state");
        System.Windows.Automation.AutomationProperties.SetName(pages, "Preview toolbar page");
        save = Button("Save Toolbar State", "Capture all personal toolbar pages from SE2", (_,_) => Save());
        load = Button("Load Toolbar State", "Back up the current toolbar and apply this state", (_,_) => Load());
        remove = Button("Delete", "Delete this local toolbar state", (_,_) => Delete());
        var capture = new WrapPanel { Margin=new Thickness(0,0,0,15) };
        capture.Children.Add(name);
        capture.Children.Add(save);
        Children.Add(capture);
        Add(this, "Saved states", Accent, 15);
        var row = new WrapPanel { Margin=new Thickness(0,0,0,6) };
        row.Children.Add(states);
        row.Children.Add(load);
        row.Children.Add(remove);
        Children.Add(row);
        Children.Add(question);
        accept = Button("Confirm", "Confirm this change", async (_,_) => { if (confirmed is { } run) await Execute(run); });
        confirmation.Children.Add(accept);
        confirmation.Children.Add(Button("Cancel", "Leave the toolbar unchanged", (_,_) => Cancel()));
        Children.Add(confirmation);
        Children.Add(status);
        Children.Add(details);
        var pageBar = new WrapPanel { Margin=new Thickness(0,6,0,6) };
        pageBar.Children.Add(pages);
        pageBar.Children.Add(new TextBlock { Text="Slot order", Foreground=Muted, Margin=new Thickness(10,0,0,0),
            VerticalAlignment=VerticalAlignment.Center });
        Children.Add(pageBar);
        Children.Add(preview);
        Add(this, "Empty slots clear matching positions. Blueprints, locked blocks and unavailable items are skipped. Cockpit controls stay unchanged.", Muted);
        name.TextChanged += (_,_) => Cancel();
        states.SelectionChanged += (_,_) => { Cancel(); ShowState(); };
        pages.SelectionChanged += (_,_) => ShowPage();
        IsVisibleChanged += (_,_) => { if (!IsVisible) Cancel(); };
        Say("");
        Refresh(null, null, false);
        Reload();
    }

    internal void Refresh(int? pid, string? token, bool playtest)
    {
        (int, Guid)? next = pid is > 0 && Guid.TryParse(token, out var session) && session != Guid.Empty ? (pid.Value, session) : null;
        if (target != next) { target = next; Cancel(); }
        source.Text = next == null ? "Open a save in SE2 with OCS connected to capture or load a state."
            : playtest ? "Connected  ·  Multiplayer Play Test  ·  Experimental" : "Connected  ·  Single Player";
        UpdateButtons();
    }

    private void Reload(string? select = null)
    {
        try
        {
            var saved = library.Read();
            states.ItemsSource = saved;
            states.SelectedItem = saved.FirstOrDefault(t => ToolbarLibrary.Same(t.Name, select ?? "")) ?? saved.FirstOrDefault();
            ShowState();
        }
        catch (Exception error) { unavailable = true; Say(error.Message, true); }
        UpdateButtons();
    }

    private void ShowState()
    {
        var item = states.SelectedItem as SavedToolbar;
        pages.ItemsSource = item == null ? null : Enumerable.Range(1, item.Layout.Pages.Length).Select(i => $"Toolbar {i}").ToArray();
        pages.SelectedIndex = item == null ? -1 : 0;
        ((WrapPanel)pages.Parent).Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        details.Text = item == null ? "No saved states yet." :
            $"{item.Layout.Pages.Length} pages  ·  {item.Layout.Pages.Sum(p => p.Length)} slots  ·  Saved {item.Saved.LocalDateTime:g}";
        ShowPage();
    }

    private void ShowPage()
    {
        preview.Children.Clear();
        int page = pages.SelectedIndex;
        if (states.SelectedItem is not SavedToolbar item || page < 0 || page >= item.Layout.Pages.Length) return;
        int index = 0;
        foreach (var slot in item.Layout.Pages[page])
        {
            var row = new DockPanel { Background = index % 2 == 0 ? Surface : Brushes.Transparent };
            row.Children.Add(new TextBlock { Text=(++index).ToString("00"), Width=39, Foreground=Accent, Padding=new Thickness(6,3,4,3) });
            row.Children.Add(new TextBlock { Text=slot.Label, Foreground=slot.Kind is "Empty" or "Keep" ? Muted : Ink,
                TextWrapping=TextWrapping.Wrap, Padding=new Thickness(2,3,5,3) });
            preview.Children.Add(row);
        }
    }

    private void UpdateButtons()
    {
        bool editable = !busy && !unavailable;
        states.IsEnabled = name.IsEnabled = editable;
        save.IsEnabled = editable && target != null && !string.IsNullOrWhiteSpace(name.Text);
        remove.IsEnabled = editable && states.SelectedItem != null;
        load.IsEnabled = remove.IsEnabled && target != null;
    }

    private void Cancel()
    {
        confirmed = null;
        question.Text = "";
        confirmation.Visibility = question.Visibility = Visibility.Collapsed;
        UpdateButtons();
    }

    private void Confirm(string prompt, string caption, Func<Task> run)
    {
        confirmed = run;
        question.Text = prompt;
        accept.Content = caption;
        confirmation.Visibility = question.Visibility = Visibility.Visible;
        Say("");
    }

    private void Say(string message, bool warning = false)
    {
        status.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        status.Foreground = warning ? Brushes.LightGoldenrodYellow : Accent;
        status.Text = message;
    }

    private async void Save()
    {
        if (target is not { } game) return;
        string title = name.Text.Trim();
        async Task Capture()
        {
            Say("Reading all toolbar pages from SE2…");
            var response = await Send(game, "Read");
            library.Store(title, response.Snapshot!);
            Reload(title);
            name.Clear();
            Say($"Saved “{title}” on this PC.");
        }
        if (states.Items.Cast<SavedToolbar>().Any(t => ToolbarLibrary.Same(t.Name, title)))
            Confirm($"Replace the saved state “{title}” with your current SE2 toolbars?", "Replace State", Capture);
        else await Execute(Capture);
    }

    private void Delete()
    {
        if (states.SelectedItem is not SavedToolbar item) return;
        Confirm($"Delete “{item.Name}” from this PC? Your in-game toolbar stays unchanged.", "Delete State", () =>
        {
            library.Delete(item.Name);
            Reload();
            Say("State deleted.");
            return Task.CompletedTask;
        });
    }

    private void Load()
    {
        if (target is not { } game || states.SelectedItem is not SavedToolbar item) return;
        Confirm($"Replace your current toolbar pages with “{item.Name}”? OCS will save the current set as “Before last load”.",
            "Back Up and Load", async () =>
        {
            Say("Reading your current toolbar for backup…");
            var original = (await Send(game, "Read")).Snapshot!;
            if (!original.SameSize(item.Layout)) throw new InvalidDataException("The number of pages or slots differs. Nothing changed.");
            bool repair = original.Matches(item.Layout);
            if (repair && !original.Changes(item.Layout).Any()) { Say("This state is already active."); return; }
            if (!IsLoaded || target != game) throw new InvalidOperationException("Session changed before loading.");
            if (!repair)
            {
                library.Store(ToolbarLibrary.Previous, original, true);
                Reload(item.Name);
            }
            Say(repair ? "Restoring missing icons. Leave the toolbar unchanged." :
                "Backup saved. Waiting for SE2 to verify changes. Leave the toolbar unchanged.");
            try
            {
                var response = await Send(game, "Apply", original, item.Layout);
                Say($"SE2 confirmed {response.Verified} changed slots. {response.Skipped} skipped.", response.Skipped != 0);
            }
            catch (Exception error)
            {
                Say(repair ? $"{error.Message} Load the same state to retry the icons." : $"{error.Message} The toolbar may be partially updated. Load “Before last load” to recover.", true);
            }
        });
    }

    private async Task Execute(Func<Task> run)
    {
        if (exchanging) { Say("Another toolbar operation is running.", true); return; }
        busy = exchanging = true;
        Cancel();
        try { await run(); }
        catch (Exception ex) { Say(ex.Message, true); }
        finally { busy = exchanging = false; UpdateButtons(); }
    }

    private async Task<ToolbarReply> Send((int Pid, Guid Session) game, string action,
        ToolbarLayout? expected = null, ToolbarLayout? desired = null)
    {
        if (target != game) throw new InvalidOperationException("Reconnect to the same player before trying again.");
        var request = new ToolbarRequest(Guid.NewGuid(), game.Session, DateTimeOffset.UtcNow, action, expected, desired);
        string path = ToolbarFiles.Reply(exchange, request.Id);
        ToolbarFiles.Write(ToolbarFiles.Inbox(exchange, game.Pid), request);
        long until = Environment.TickCount64 + (action == "Read" ? 11500 : 57000);
        while (Environment.TickCount64 < until)
        {
            await Task.Delay(125);
            if (!File.Exists(path)) continue;
            var reply = ToolbarFiles.Read<ToolbarReply>(path);
            File.Delete(path);
            if (reply.Id != request.Id || reply.Session != game.Session ||
                (action == "Read" && reply.Error == null && reply.Snapshot is not { Valid: true }))
                throw new InvalidDataException("Unexpected toolbar reply from SE2.");
            if (reply.Error != null) throw new InvalidOperationException(reply.Error);
            return reply;
        }
        throw new TimeoutException("SE2 did not respond. Check that the game is running and unpaused.");
    }
}
