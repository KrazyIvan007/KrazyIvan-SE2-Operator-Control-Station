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
    private readonly Button save, load, remove, customize;
    private readonly TextBlock draftStatus = Label("", Muted, 13);
    private readonly Button viewDraft;
    private long nextRead;
    private Task<ToolbarReply>? reading;
    private (int Pid, Guid Session)? reader;
    private ToolbarLayout? live;
    private ToolbarCustomizer? editor;
    private bool viewingLive;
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
        Add(this, "Personal toolbar templates are shared by all OCS profiles and saves on this PC.", Ink);
        Children.Add(source);
        var tools = new WrapPanel { Margin = new Thickness(0,4,0,4) };
        customize = Button("Customizer", "Create a template or edit a copy of the selected toolbar", (_,_) => Customize());
        customize.Background = ColorBrush("#155775");
        viewDraft = Button("View SE2 copy", "Preview the latest unsaved toolbar without changing SE2", (_,_) => {
            Cancel();
            viewingLive = !viewingLive;
            ShowState();
            UpdateButtons();
        });
        tools.Children.Add(customize);
        tools.Children.Add(viewDraft);
        Children.Add(tools);
        Children.Add(draftStatus);
        Add(this, "Save current SE2 toolbars under a new name", Accent, 15);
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
        states.SelectionChanged += (_,_) => { viewingLive = false; Cancel(); ShowState(); };
        pages.SelectionChanged += (_,_) => ShowPage();
        IsVisibleChanged += (_,_) => { if (!IsVisible) Cancel(); };
        Say("");
        Refresh(null, null, false);
        Reload();
    }

    internal void Refresh(int? pid, string? token, bool playtest)
    {
        (int, Guid)? next = pid is > 0 && Guid.TryParse(token, out var session) && session != Guid.Empty ? (pid.Value, session) : null;
        if (target != next)
        {
            // An expired connection must never authorize a write, even if the
            // same game reconnects. Keep the preview available to copy offline.
            bool reconnecting = next != null;
            target = next;
            nextRead = 0;
            if (reconnecting)
            {
                live = null;
                if (viewingLive) { viewingLive = false; ShowState(); }
            }
            else if (live != null) draftStatus.Text = "Last SE2 copy  ·  Unsaved  ·  Open it in Customizer to save a template.";
            Cancel();
            editor?.LiveChanged(null);
        }
        source.Text = next == null ? "Open a save in SE2 with OCS connected to capture or load a state."
            : playtest ? "Connected  ·  Multiplayer Play Test  ·  Experimental" : "Connected  ·  Single Player";
        UpdateButtons();
        // Read only while this screen needs it. Never let a passive poll replace
        // an edit, a saved template or a pending write in the single SE2 inbox.
        if (!MfdCoordinator.IsSelfCheck && next is { } game && IsVisible && Window.GetWindow(this)?.WindowState != WindowState.Minimized &&
            !exchanging && reading == null && Environment.TickCount64 >= nextRead)
            Watch(game);
    }

    private async void Watch((int Pid, Guid Session) game)
    {
        nextRead = Environment.TickCount64 + 1500;
        try { await ReadCurrent(game); }
        catch (Exception ex)
        {
            if (target != game || busy) return;
            draftStatus.Text = "Waiting for the SE2 toolbar. " + ex.Message;
            nextRead = Environment.TickCount64 + 4000;
        }
    }

    private async Task<ToolbarLayout> ReadCurrent((int Pid, Guid Session) game)
    {
        if (reading != null && reader != game) throw new InvalidOperationException("Waiting for the current save.");
        reader = game;
        var pending = reading ??= Send(game,"Read");
        try
        {
            var latest = (await pending).Snapshot!;
            if (target != game) throw new InvalidOperationException("SE2 changed sessions. Try again.");
            PreviewCurrent(latest);
            return latest;
        }
        finally { if (reading == pending) reading = null; }
    }

    internal void PreviewCurrent(ToolbarLayout latest)
    {
        if (live != null && live.Matches(latest))
        {
            if (draftStatus.Text.StartsWith("Waiting for",StringComparison.Ordinal))
                draftStatus.Text = "SE2 copy  ·  Unsaved  ·  Your saved templates stay unchanged.";
            return;
        }
        live = latest;
        draftStatus.Text = $"SE2 copy  ·  Unsaved  ·  Updated {DateTime.Now:T}. Your saved templates stay unchanged.";
        if (viewingLive) ShowState(pages.SelectedIndex);
        editor?.LiveChanged(live);
        UpdateButtons();
    }

    private void Customize()
    {
        Cancel();
        var saved = viewingLive ? null : states.SelectedItem as SavedToolbar;
        var dialog = new ToolbarCustomizer(library, saved, live, async (layout, expected, report) =>
        {
            if (target is not { } game || !ReferenceEquals(expected, live))
                throw new InvalidOperationException("SE2 changed. Review the latest SE2 copy before applying.");
            if (exchanging) throw new InvalidOperationException("A toolbar operation is already running.");
            busy = exchanging = true;
            try { await Apply(game, layout, expected, report); }
            finally { busy = exchanging = false; nextRead = 0; UpdateButtons(); }
        }) { Owner = Window.GetWindow(this) };
        if (target == null) dialog.LiveChanged(null);
        editor = dialog;
        try { dialog.ShowDialog(); }
        finally
        {
            editor = null;
            Reload(dialog.SavedName ?? saved?.Name);
            if (dialog.SavedName != null) Say($"Saved “{dialog.SavedName}” for all profiles.");
        }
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

    private ToolbarLayout? Displayed => viewingLive ? live : (states.SelectedItem as SavedToolbar)?.Layout;

    private void ShowState(int page = 0)
    {
        var item = states.SelectedItem as SavedToolbar;
        var layout = Displayed;
        viewDraft.Content = viewingLive ? "View saved states" : "View SE2 copy";
        pages.ItemsSource = layout == null ? null : Enumerable.Range(1, layout.Pages.Length).Select(i => $"Toolbar {i}").ToArray();
        pages.SelectedIndex = layout == null ? -1 : Math.Clamp(page,0,layout.Pages.Length-1);
        ((WrapPanel)pages.Parent).Visibility = layout == null ? Visibility.Collapsed : Visibility.Visible;
        details.Text = viewingLive ? "Previewing the SE2 copy  ·  Unsaved" : item == null ? "No saved states yet." :
            $"{item.Layout.Pages.Length} pages  ·  {item.Layout.Pages.Sum(p => p.Length)} slots  ·  Saved {item.Saved.LocalDateTime:g}";
        ShowPage();
    }

    private void ShowPage()
    {
        preview.Children.Clear();
        int page = pages.SelectedIndex;
        if (Displayed is not { } layout || page < 0 || page >= layout.Pages.Length) return;
        int index = 0;
        foreach (var slot in layout.Pages[page])
        {
            var row = new DockPanel { Background = index % 2 == 0 ? Surface : Brushes.Transparent };
            index++;
            row.Children.Add(new TextBlock { Text=(index==10 && layout.Pages[page].Length==10 ? 0 : index).ToString(), Width=39, Foreground=Accent, Padding=new Thickness(6,3,4,3) });
            row.Children.Add(new TextBlock { Text=slot.Label, Foreground=slot.Kind is "Empty" or "Keep" ? Muted : Ink,
                TextWrapping=TextWrapping.Wrap, Padding=new Thickness(2,3,5,3) });
            preview.Children.Add(row);
        }
    }

    private void UpdateButtons()
    {
        bool editable = !busy && !unavailable;
        customize.IsEnabled = name.IsEnabled = editable;
        states.IsEnabled = editable && !viewingLive;
        viewDraft.IsEnabled = editable && live != null;
        if (live == null) draftStatus.Text = target == null ? "Use Customizer to build or edit a template offline." : "Waiting for the SE2 toolbar…";
        save.IsEnabled = editable && target != null && !string.IsNullOrWhiteSpace(name.Text);
        remove.IsEnabled = editable && !viewingLive && states.SelectedItem != null;
        load.IsEnabled = remove.IsEnabled && target != null && live != null;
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
            library.Store(title, await ReadCurrent(game));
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
        if (live == null) return;
        var expected = live;
        Confirm($"Replace your current toolbar pages with “{item.Name}”? OCS will save the current set as “Before last load”.",
            "Back Up and Load", () => Apply(game, item.Layout, expected, Say));
    }

    private async Task Apply((int Pid, Guid Session) game, ToolbarLayout desired, ToolbarLayout expected, Action<string,bool> report)
    {
            report("Reading your current toolbar for backup…",false);
            var original = await ReadCurrent(game);
            if (!original.Matches(expected)) throw new InvalidOperationException("Your SE2 toolbar changed. Review the latest copy and try again. Nothing was applied.");
            if (!original.SameSize(desired)) throw new InvalidDataException("The number of pages or slots differs. Nothing changed.");
            bool repair = original.Matches(desired);
            if (repair && !original.Changes(desired).Any()) { report("This state is already active.",false); return; }
            if (!IsLoaded || target != game) throw new InvalidOperationException("Session changed before loading.");
            if (!repair)
            {
                library.Store(ToolbarLibrary.Previous, original, true);
                Reload((states.SelectedItem as SavedToolbar)?.Name);
            }
            report(repair ? "Restoring missing icons. Leave the toolbar unchanged." :
                "Backup saved. Waiting for SE2 to verify changes. Leave the toolbar unchanged.",false);
            try
            {
                var response = await Send(game, "Apply", original, desired);
                report($"SE2 confirmed {response.Verified} changed slots. {response.Skipped} skipped.", response.Skipped != 0);
            }
            catch (Exception error)
            {
                report(repair ? $"{error.Message} Load the same state to retry the icons." : $"{error.Message} The toolbar may be partially updated. Load “Before last load” to recover.", true);
            }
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
            if (target != game) throw new InvalidOperationException("SE2 changed sessions. Check your current toolbar.");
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
