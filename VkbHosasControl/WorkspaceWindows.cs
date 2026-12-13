using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;

namespace VkbHosasControl;

public partial class MainWindow
{
    private sealed record WorkspacePlacement(double Left, double Top, double Width, double Height, bool Maximized, bool Open);
    private const string MainPlacement = "Main";
    internal const string GridPlacement = "GridManagement";
    private const string MfdSetupPlacement = "MfdSetup";
    private const string BindingsPlacement = "NativeBindings";
    private const string NotesPlacement = "PatchNotes";
    private readonly Dictionary<string, Window> workspaceWindows = new(StringComparer.Ordinal);
    private Dictionary<string, WorkspacePlacement> workspacePlacements = new(StringComparer.Ordinal);
    private bool workspaceClosing;
    private bool restoreWorkspace;

    private void InitializeWorkspaceWindows()
    {
        if (Environment.GetCommandLineArgs().Contains("--check")) return;
        restoreWorkspace = true;
        try { workspacePlacements = preferences["WorkspaceWindows"]?.Deserialize<Dictionary<string, WorkspacePlacement>>() ?? new(StringComparer.Ordinal); }
        catch (JsonException) { }
        ApplyWorkspacePlacement(MainPlacement, this);
        ContentRendered += RestoreWorkspaceWindows;
    }

    private void RestoreWorkspaceWindows(object? sender, EventArgs args)
    {
        ContentRendered -= RestoreWorkspaceWindows;
        if (WasOpen(MfdSetupPlacement)) MfdClick(this, new RoutedEventArgs());
        if (WasOpen(GridPlacement)) mfd?.OpenControlPanel(this);
        if (WasOpen(BindingsPlacement)) Se2BindingsClick(this, new RoutedEventArgs());
        if (WasOpen(NotesPlacement)) PatchNotesClick(this, new RoutedEventArgs());
    }

    private bool WasOpen(string id) => workspacePlacements.GetValueOrDefault(id)?.Open == true;

    internal void TrackWorkspaceWindow(string id, Window window)
    {
        if (!restoreWorkspace) return;
        ApplyWorkspacePlacement(id, window);
        workspaceWindows[id] = window;
        window.Closing += (_, _) =>
        {
            if (workspaceClosing) return;
            RememberPlacement(id, window, open: false);
            SaveWorkspacePlacements();
        };
        window.Closed += (_, _) => workspaceWindows.Remove(id);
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
                window.WindowState == WindowState.Maximized, open);
        else if (workspacePlacements.TryGetValue(id, out var previous)) workspacePlacements[id] = previous with { Open = open };
    }

    private void ApplyWorkspacePlacement(string id, Window window)
    {
        if (workspacePlacements.GetValueOrDefault(id) is not { } saved ||
            !IsValidWindowBounds(saved.Left, saved.Top, saved.Width, saved.Height)) return;
        var desktop = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var area = new Rect(saved.Left, saved.Top, saved.Width, saved.Height);
        area.Intersect(desktop);
        var fallback = area.IsEmpty || area.Width < 64 || area.Height < 48;
        if (fallback) desktop = SystemParameters.WorkArea;
        if (window.SizeToContent == SizeToContent.Manual)
        {
            window.Width = Math.Clamp(saved.Width, window.MinWidth, Math.Max(window.MinWidth, Math.Min(window.MaxWidth, desktop.Width)));
            window.Height = Math.Clamp(saved.Height, window.MinHeight, Math.Max(window.MinHeight, Math.Min(window.MaxHeight, desktop.Height)));
        }
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = fallback ? desktop.Left + 24 : Math.Clamp(saved.Left, desktop.Left, desktop.Right - 64);
        window.Top = fallback ? desktop.Top + 24 : Math.Clamp(saved.Top, desktop.Top, desktop.Bottom - 48);
        if (saved.Maximized && window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)
            window.WindowState = WindowState.Maximized;
    }

    private static bool IsValidWindowBounds(double left, double top, double width, double height) =>
        double.IsFinite(left) && double.IsFinite(top) && double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0;
}
