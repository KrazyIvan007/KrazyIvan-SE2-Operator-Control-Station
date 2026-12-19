using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;

namespace VkbHosasControl;

public partial class MainWindow
{
    private sealed record WorkspacePlacement(double Left, double Top, double Width, double Height, bool Maximized,
        bool Open, WindowDisplayLocation? Monitor = null);
    private const string MainPlacement = "Main";
    internal const string GridPlacement = "GridManagement";
    private const string MfdSetupPlacement = "MfdSetup";
    private const string BindingsPlacement = "NativeBindings";
    private const string NotesPlacement = "PatchNotes";
    private readonly Dictionary<string, Window> workspaceWindows = new(StringComparer.Ordinal);
    private Dictionary<string, WorkspacePlacement> workspacePlacements = new(StringComparer.Ordinal);
    private bool workspaceClosing;
    private bool restoreWorkspace;
    private readonly HashSet<Window> trackedWindows = [];

    private void InitializeWorkspaceWindows()
    {
        if (Environment.GetCommandLineArgs().Contains("--check")) return;
        restoreWorkspace = true;
        try { workspacePlacements = preferences["WorkspaceWindows"]?.Deserialize<Dictionary<string, WorkspacePlacement>>() ?? new(StringComparer.Ordinal); }
        catch (JsonException) { }
        ApplyWorkspacePlacement(MainPlacement, this);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(TrackDialogPlacement));
        ContentRendered += RestoreWorkspaceWindows;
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
        if (!restoreWorkspace || !trackedWindows.Add(window)) return;
        ApplyWorkspacePlacement(id, window);
        workspaceWindows[id] = window;
        window.Closing += (_, _) =>
        {
            if (workspaceClosing) return;
            RememberPlacement(id, window, open: false);
            SaveWorkspacePlacements();
        };
        window.Closed += (_, _) =>
        {
            trackedWindows.Remove(window);
            if (workspaceWindows.GetValueOrDefault(id) == window) workspaceWindows.Remove(id);
        };
    }

    private void TrackDialogPlacement(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource) || sender is not Window window ||
            ReferenceEquals(window, this) || window is MfdDisplayWindow || trackedWindows.Contains(window)) return;
        var owner = window.Owner;
        while (owner?.Owner != null) owner = owner.Owner;
        if (!ReferenceEquals(owner, this)) return;
        string kind = window.GetType() == typeof(Window) ? window.Title.Split(" · ", 2)[0] : window.GetType().Name;
        if (!string.IsNullOrWhiteSpace(kind)) TrackWorkspaceWindow("Dialog/" + kind, window);
    }

    private void SaveWorkspaceOnExit()
    {
        if (!restoreWorkspace) return;
        workspaceClosing = true;
        RememberPlacement(MainPlacement, this, open: true);
        foreach (var (id, window) in workspaceWindows)
            RememberPlacement(id, window, open: window.IsLoaded);
        SaveWorkspacePlacements();
    }

    private void SaveWorkspacePlacements()
    {
        preferences["WorkspaceWindows"] = JsonSerializer.SerializeToNode(workspacePlacements);
        try { SavePreferences(); }
        catch (IOException e) { SetStatus($"Could not save window positions. {e.Message}"); }
        catch (UnauthorizedAccessException e) { SetStatus($"Could not save window positions. {e.Message}"); }
    }

    private void RememberPlacement(string id, Window window, bool open)
    {
        var bounds = window.RestoreBounds;
        if (bounds.IsEmpty) bounds = new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
        if (IsValidWindowBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height))
            workspacePlacements[id] = new(bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                window.WindowState == WindowState.Maximized, open, WindowMonitors.Locate(bounds));
        else if (workspacePlacements.TryGetValue(id, out var previous)) workspacePlacements[id] = previous with { Open = open };
    }

    private void ApplyWorkspacePlacement(string id, Window window)
    {
        if (workspacePlacements.GetValueOrDefault(id) is not { } saved ||
            !IsValidWindowBounds(saved.Left, saved.Top, saved.Width, saved.Height)) return;
        double width = Math.Clamp(saved.Width, window.MinWidth, window.MaxWidth);
        double height = Math.Clamp(saved.Height, window.MinHeight, window.MaxHeight);
        if (WindowMonitors.Restore(new Rect(saved.Left, saved.Top, width, height), saved.Monitor) is not { } bounds)
        {
            var work = SystemParameters.WorkArea;
            if (window.SizeToContent == SizeToContent.Manual)
            {
                if (double.IsFinite(window.Width)) window.Width = Math.Max(window.MinWidth, Math.Min(window.Width, work.Width));
                if (double.IsFinite(window.Height)) window.Height = Math.Max(window.MinHeight, Math.Min(window.Height, work.Height));
            }
            if (window.IsLoaded)
            {
                window.Left = work.Left + Math.Max(0, (work.Width - window.ActualWidth) / 2);
                window.Top = work.Top + Math.Max(0, (work.Height - window.ActualHeight) / 2);
            }
            return;
        }
        if (window.SizeToContent == SizeToContent.Manual)
        {
            window.Width = bounds.Width;
            window.Height = bounds.Height;
        }
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = bounds.Left;
        window.Top = bounds.Top;
        if (saved.Maximized && window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)
            window.WindowState = WindowState.Maximized;
    }

    private static bool IsValidWindowBounds(double left, double top, double width, double height) =>
        double.IsFinite(left) && double.IsFinite(top) && double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0;
}
