using System.Text.Json;
using System.Windows;

namespace VkbHosasControl;

public partial class MainWindow
{
    internal void OpenFlightTool(string tool)
    {
        switch (tool)
        {
            case "Grid Management": ControlPanelClick(this,new()); break;
            case "Docking Manager": mfd?.OpenDockingManager(); break;
            case "Player Management": PlayerManagementClick(this,new()); break;
            case "MFD setup": MfdClick(this,new()); break;
            case "Project Manager": ProjectClick(this,new()); break;
            case "OCS Keybindings": KeybindingsClick(this,new()); break;
        }
    }

    private void FlightPanelClick(object sender, RoutedEventArgs e) => ShowFlightPanel();

    internal void ShowFlightPanel()
    {
        SynchronizeMfdProfile();
        if (mfd == null) return;
        var source = profile;
        try
        {
            mfd.OpenFlightPanel(this, () => new FlightPanelLibrary(Profile.Root).Open(source), (plan,tabOnly) =>
            {
                if (restoringMfds || !ReferenceEquals(source,profile) || !ReferenceEquals(source,mfdProfile))
                    return false;
                source.Data["FlightPanels"] = JsonSerializer.SerializeToNode(FlightPanelPreferences.From(plan));
                mfdLayoutPending = true;
                // Group rapid navigation with the existing layout save, which
                // also flushes before exit or a profile switch. Apply stays synchronous.
                if (tabOnly) { ScheduleMfdLayoutSave(); return true; }
                FlushMfdLayout();
                return !mfdLayoutPending;
            }, "FlightPanel/" + (selectedProfilePath?.ToUpperInvariant() ?? "Default"),
                System.IO.Path.GetFileNameWithoutExtension(selectedProfilePath) ?? "Default profile");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or JsonException or System.IO.InvalidDataException)
        {
            SetStatus("Could not open the Command Panel. Check the profile and flight-panel-layouts.json.");
        }
    }
}

internal sealed partial class MfdCoordinator
{
    private FlightPanelWindow? flightPanelWindow;
    internal int? PanelInputProcess=>IsSelfCheck ? null : connectedTelemetryProcess;
    internal string PanelExchange=>System.IO.Path.GetDirectoryName(telemetryPath)!;
    private string panelConnection="Waiting for SE2";

    internal void OpenDockingManager()
    {
        OpenControlPanel(Application.Current.MainWindow);
        controlPanel?.SelectDockingManager();
    }

    // The active tab borrows the existing readers. It never occupies a saved
    // MFD slot, changes which MFDs are enabled or adds a second polling loop.
    private IEnumerable<MfdDisplayWindow?> Instruments =>
        flightPanelWindow is { Live:true } panel ? windows.Concat(panel.Displays) : windows;

    internal void OpenFlightPanel(MainWindow parent, Func<FlightPanelLayout> read,
        Func<FlightPanelLayout,bool,bool> save, string placement,string profileName)
    {
        if (flightPanelWindow is { } existing)
        {
            if (existing.WindowState==WindowState.Minimized) existing.WindowState=WindowState.Normal;
            existing.Activate();
            return;
        }
        var panel = new FlightPanelWindow(this,read(),plan=>save(plan,false))
            { ProfileName=profileName, RememberTab=plan=>save(plan,true) };
        AttachFlightPanel(panel);
        parent.TrackWorkspaceWindow(placement,panel);
        panel.Receive(homeFrame, panelConnection);
        panel.Show();
    }

    private void AttachFlightPanel(FlightPanelWindow panel)
    {
        flightPanelWindow = panel;
        panel.GamePresence(!IsSelfCheck && Se2Bindings.GameRunning());
        GamePresence+=panel.GamePresence;
        panel.DemandChanged += WriteMotionOptions;
        panel.Closed += (_,_) =>
        {
            panel.DemandChanged -= WriteMotionOptions;
            GamePresence-=panel.GamePresence;
            if (flightPanelWindow == panel) flightPanelWindow = null;
            WriteMotionOptions();
        };
    }

    internal void CloseFlightPanel() => flightPanelWindow?.Close();
}
