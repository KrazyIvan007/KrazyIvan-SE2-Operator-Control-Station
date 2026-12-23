using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;

namespace VkbHosasControl;

public partial class MainWindow
{
    private sealed record WorkspacePlacement(double Left, double Top, double Width, double Height, bool Maximized,
        bool Open, WindowDisplayLocation? Monitor = null, bool ManualSize = false);
    private const string MainPlacement = "Main";
    internal const string GridPlacement = "GridManagement";
    private const string MfdSetupPlacement = "MfdSetup";
    private const string BindingsPlacement = "NativeBindings";
    private static string NotesKey(string? profilePath) => "PatchNotes/" +
        (string.IsNullOrEmpty(profilePath) || SamePath(profilePath, Profile.Active) ? "Default" : profilePath.ToUpperInvariant());
    private string NotesPlacement => NotesKey(selectedProfilePath);
    private Dictionary<string, WorkspacePlacement> workspacePlacements = new(StringComparer.Ordinal);
    private bool workspaceClosing;
    private bool restoreWorkspace;
    private readonly Dictionary<Window, Action> trackedWindows = [];

    private void InitializeWorkspaceWindows()
    {
        if (Environment.GetCommandLineArgs().Contains("--check")) return;
        restoreWorkspace = true;
        LoadWorkspacePlacements();
        TrackWorkspaceWindow(MainPlacement, this);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(TrackDialogPlacement), handledEventsToo: true);
        ContentRendered += RestoreWorkspaceWindows;
    }

    private void LoadWorkspacePlacements()
    {
        try { workspacePlacements = preferences["WorkspaceWindows"]?.Deserialize<Dictionary<string, WorkspacePlacement>>() ?? new(StringComparer.Ordinal); }
        catch (JsonException) { }
        // Migrate the former shared position once, for the profile that started OCS.
        if (workspacePlacements.Remove("PatchNotes", out var shared))
        {
            workspacePlacements.TryAdd(NotesPlacement, shared);
            SaveWorkspacePlacements();
        }
    }

    private void SelectWorkspaceProfile(string? path, bool copyPlacement = false)
    {
        var previous = NotesPlacement;
        if (!restoreWorkspace || previous == NotesKey(path))
        {
            selectedProfilePath = path;
            return;
        }

        // Flush the outgoing profile before a pending resize timer can save into the next one.
        var notes = trackedWindows.Keys.OfType<PatchNotesWindow>().FirstOrDefault();
        if (notes != null) trackedWindows[notes]();
        selectedProfilePath = path;
        if (workspacePlacements.TryGetValue(previous, out var saved))
        {
            workspacePlacements[previous] = saved with { Open = false };
            if (copyPlacement) workspacePlacements.TryAdd(NotesPlacement, saved);
        }
        if (notes != null)
        {
            bool minimized = notes.WindowState == WindowState.Minimized;
            notes.WindowState = WindowState.Normal;
            if (!workspacePlacements.ContainsKey(NotesPlacement))
            {
                var size = notes.DefaultSize;
                workspacePlacements[NotesPlacement] = new(Left + (ActualWidth - size.Width) / 2,
                    Top + (ActualHeight - size.Height) / 2, size.Width, size.Height, false, true);
            }
            ApplyWorkspacePlacement(NotesPlacement, notes);
            if (minimized) notes.WindowState = WindowState.Minimized;
        }
        SaveWorkspacePlacements();
    }

    private void RenameWorkspaceProfile(string? source, string? destination)
    {
        if (SamePath(source, selectedProfilePath)) selectedProfilePath = destination;
        if (restoreWorkspace && NotesKey(source) != NotesKey(destination) &&
            workspacePlacements.Remove(NotesKey(source), out var saved))
        {
            workspacePlacements[NotesKey(destination)] = saved;
            SaveWorkspacePlacements();
        }
    }

    private void RestoreWorkspaceWindows(object? sender, EventArgs args)
    {
        ContentRendered -= RestoreWorkspaceWindows;
        if (WasOpen(MfdSetupPlacement)) MfdClick(this, new RoutedEventArgs());
        if (WasOpen(GridPlacement)) mfd?.OpenControlPanel(this);
        if (WasOpen(BindingsPlacement)) Se2BindingsClick(this, new RoutedEventArgs());
        if (WasOpen(NotesPlacement)) PatchNotesClick(this, new RoutedEventArgs());
        if (WasOpen(PluginManagerPlacement)) PluginManagerClick(this, new RoutedEventArgs());
        mfd?.RestoreFpsMfd(this, WasOpen("FpsMfd"));
    }

    private bool WasOpen(string id) => workspacePlacements.GetValueOrDefault(id)?.Open == true;

    internal void TrackWorkspaceWindow(string id, Window window)
    {
        if (!restoreWorkspace || trackedWindows.ContainsKey(window)) return;
        string CurrentId() => window is PatchNotesWindow ? NotesPlacement : id;
        ApplyWorkspacePlacement(CurrentId(), window);

        // Don't write preferences for each pixel as a user drags a window.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        bool maximized = window.WindowState == WindowState.Maximized;
        trackedWindows.Add(window, () =>
        {
            timer.Stop();
            RememberPlacement(CurrentId(), window, maximized, open: window.IsLoaded);
        });
        void QueueSave(object? sender, EventArgs args)
        {
            if (window.WindowState != WindowState.Minimized)
                maximized = window.WindowState == WindowState.Maximized;
            if (workspaceClosing || !window.IsLoaded) return;
            timer.Stop();
            timer.Start();
        }
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!workspaceClosing && window.IsLoaded && RememberPlacement(CurrentId(), window, maximized, open: true))
                SaveWorkspacePlacements();
        };
        window.LocationChanged += QueueSave;
        window.SizeChanged += QueueSave;
        window.StateChanged += QueueSave;
        window.Closing += (_, args) =>
        {
            if (workspaceClosing || args.Cancel) return;
            timer.Stop();
            RememberPlacement(CurrentId(), window, maximized, open: false);
            SaveWorkspacePlacements();
        };
        window.Closed += (_, _) =>
        {
            timer.Stop();
            trackedWindows.Remove(window);
        };
    }

    private void TrackDialogPlacement(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, e.OriginalSource) && sender is Window window)
            TrackWorkspaceDialog(window);
    }

    // Major tools call this before Show to override CenterOwner before the first
    // frame. The Loaded handler also covers nested dialogs and tools opened by MFDs.
    internal void TrackWorkspaceDialog(Window window)
    {
        if (window == this || window is MfdDisplayWindow or GroundRadarView.ScanWindow ||
            trackedWindows.ContainsKey(window)) return;
        string kind = window.GetType() == typeof(Window) ? window.Title.Split(" · ", 2)[0] : window.GetType().Name;
        if (!string.IsNullOrWhiteSpace(kind)) TrackWorkspaceWindow("Dialog/" + kind, window);
    }

    private void SaveWorkspaceOnExit()
    {
        if (!restoreWorkspace) return;
        workspaceClosing = true;
        foreach (var capture in trackedWindows.Values) capture();
        SaveWorkspacePlacements();
    }

    private void SaveWorkspacePlacements()
    {
        preferences["WorkspaceWindows"] = JsonSerializer.SerializeToNode(workspacePlacements);
        try { SavePreferences(); }
        catch (IOException e) { SetStatus($"Could not save window positions. {e.Message}"); }
        catch (UnauthorizedAccessException e) { SetStatus($"Could not save window positions. {e.Message}"); }
    }

    private bool RememberPlacement(string id, Window window, bool maximized, bool open)
    {
        var previous = workspacePlacements.GetValueOrDefault(id);
        // RestoreBounds can lag behind a resize and uses the native frame.
        // When maximized, it holds the window's normal size for Restore Down.
        var bounds = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight)
            : window.RestoreBounds;
        WorkspacePlacement? next = previous == null ? null : previous with { Open = open };
        if (IsValidWindowBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height))
            next = new(bounds.Left, bounds.Top, bounds.Width, bounds.Height, maximized, open,
                WindowMonitors.Locate(bounds), window.SizeToContent == SizeToContent.Manual);
        if (next == null || next == previous) return false;
        workspacePlacements[id] = next;
        return true;
    }

    private void ApplyWorkspacePlacement(string id, Window window)
    {
        if (workspacePlacements.GetValueOrDefault(id) is not { } saved ||
            !IsValidWindowBounds(saved.Left, saved.Top, saved.Width, saved.Height)) return;

        bool resizable = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        // An auto-height dialog switches to manual sizing when resized by the user.
        if (resizable && saved.ManualSize) window.SizeToContent = SizeToContent.Manual;
        bool setWidth = resizable && window.SizeToContent is SizeToContent.Manual or SizeToContent.Height;
        bool setHeight = resizable && window.SizeToContent is SizeToContent.Manual or SizeToContent.Width;
        double width = !setWidth && window.ActualWidth > 0 ? window.ActualWidth : saved.Width;
        double height = !setHeight && window.ActualHeight > 0 ? window.ActualHeight : saved.Height;
        var requested = new Rect(saved.Left, saved.Top, Math.Clamp(width, window.MinWidth, window.MaxWidth),
            Math.Clamp(height, window.MinHeight, window.MaxHeight));
        var bounds = WindowMonitors.RestoreWorkspace(requested, saved.Monitor, new Size(window.MinWidth, window.MinHeight));
        if (setWidth) window.Width = bounds.Width;
        if (setHeight) window.Height = bounds.Height;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = bounds.Left;
        window.Top = bounds.Top;
        if (!saved.Maximized || !resizable) return;
        // Create the handle at the normal bounds first. WPF rejects a maximized
        // start for non-activating tools, and Restore Down needs the original size.
        if (window.IsLoaded) window.WindowState = WindowState.Maximized;
        else window.Loaded += MaximizeOnce;
        void MaximizeOnce(object sender, RoutedEventArgs args)
        {
            window.Loaded -= MaximizeOnce;
            window.WindowState = WindowState.Maximized;
        }
    }

    private static bool IsValidWindowBounds(double left, double top, double width, double height) =>
        double.IsFinite(left) && double.IsFinite(top) && double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0;
}
