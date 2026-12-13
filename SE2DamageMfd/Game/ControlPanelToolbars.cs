using System.Globalization;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.Game2.Simulation.GameSystems.Toolbars.Actions;
using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Toolbar;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;


namespace SE2DamageMfd.Game;

internal sealed record ControlPanelToolbarSlot(int Toolbar, int Page, int Slot, string Label);
internal sealed record ControlPanelToolbarAction(string Id, string Label, string Capability);

internal static class ControlPanelToolbars
{
    private static readonly (ControlPanelToolbarAction Info, Func<IToolbarAction?> Create)[] Actions =
    [
        Button<DoorBlockDetailModel>("door-open", "Open door", "door", nameof(DoorBlockDetailModel.Open)),
        Button<DoorBlockDetailModel>("door-close", "Close door", "door", nameof(DoorBlockDetailModel.Close)),
        Button<ConnectorBlockDetailModel>("connect", "Connect", "connector", nameof(ConnectorBlockDetailModel.Connect)),
        Button<ConnectorBlockDetailModel>("disconnect", "Disconnect", "connector", nameof(ConnectorBlockDetailModel.Disconnect)),
        Button<MagneticBlockDetailModel>("lock", "Lock landing gear", "gear-lock", nameof(MagneticBlockDetailModel.Lock)),
        Button<MagneticBlockDetailModel>("unlock", "Unlock landing gear", "gear-lock", nameof(MagneticBlockDetailModel.Unlock)),
        Button<TimerBlockDetailModel>("timer-start", "Start timer", "timer", nameof(TimerBlockDetailModel.Start)),
        Button<TimerBlockDetailModel>("timer-trigger", "Trigger timer", "timer", nameof(TimerBlockDetailModel.Trigger)),
        Toggle<PowerableBlockDetailModel>("power-toggle", "Toggle power", "power", nameof(PowerableBlockDetailModel.Enabled)),
        Set<PowerableBlockDetailModel>("power-on", "Power on", "power", nameof(PowerableBlockDetailModel.Enabled), true),
        Set<PowerableBlockDetailModel>("power-off", "Power off", "power", nameof(PowerableBlockDetailModel.Enabled), false)
    ];

    internal static ControlPanelToolbarAction[] AvailableActions { get; } =
        Actions.Where(entry => entry.Create() is { Valid: true }).Select(entry => entry.Info).ToArray();

    internal static ControlPanelToolbarSlot[] Capture(FunctionalBlockComponent owner)
    {
        var slots = new List<ControlPanelToolbarSlot>();
        for (int index = 0; index < 32; index++)
        {
            if (BlockToolbarServerComponent.TryGetAt(owner.Entity, index) is not { } toolbar) continue;
            for (int page = 0; page < toolbar.Definition.ToolbarsCount; page++)
            for (int slot = 0; slot < toolbar.Definition.TilesCount; slot++)
            {
                var tile = toolbar.TryGetTile(new ToolbarSelection(page, slot));
                slots.Add(new(index, page, slot, tile?.GetLabel() ?? "Empty"));
            }
        }
        return slots.ToArray();
    }

    internal static string? Apply(FunctionalBlockComponent owner, string? slotKey, string? expected,
        string? actionId, FunctionalBlockComponent? target, GridGroup? group, CubeGridComponent grid)
    {
        var parts = slotKey?.Split('/');
        if (parts is not { Length: 3 } ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= 32 ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int page) ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int slot) ||
            BlockToolbarServerComponent.TryGetAt(owner.Entity, index) is not { } toolbar ||
            page >= toolbar.Definition.ToolbarsCount || slot >= toolbar.Definition.TilesCount)
            return "That toolbar slot is no longer available.";

        var selection = new ToolbarSelection(page, slot);
        string current = toolbar.TryGetTile(selection)?.GetLabel() ?? "Empty";
        if (current != expected)
            return "The toolbar slot changed in SE2. Reopen the editor to see the current assignment.";
        if (actionId == "clear")
        {
            toolbar.ClearTile(selection);
            return null;
        }

        var entry = Actions.FirstOrDefault(entry => entry.Info.Id == actionId);
        if (entry.Create?.Invoke() is not { Valid: true } action)
            return "That action is unavailable for this toolbar.";
        if (target != null)
            toolbar.TrySetTile(selection, target.Entity, action);
        else if (group != null)
            toolbar.TrySetTile(selection, group, grid.Entity, action);
        else
            return "Choose a block or group for the toolbar action.";
        return toolbar.TryGetTile(selection) is ToolbarActionTile stored && stored.Action.Equals(action)
            ? null : "SE2 rejected this toolbar assignment.";
    }

    private static (ControlPanelToolbarAction, Func<IToolbarAction?>) Button<T>(
        string id, string label, string capability, string name) =>
        (new(id, label, capability), () => BlockToolbarServerComponent.TryGetDetailModelButton(typeof(T), name) is { } method
            ? new DetailModelButtonToolbarAction(method) : null);

    private static (ControlPanelToolbarAction, Func<IToolbarAction?>) Toggle<T>(
        string id, string label, string capability, string name) =>
        (new(id, label, capability), () => BlockToolbarServerComponent.TryGetDetailModelProperty(typeof(T), name) is { } property
            ? new DetailModelToggleToolbarAction(property) : null);

    private static (ControlPanelToolbarAction, Func<IToolbarAction?>) Set<T>(
        string id, string label, string capability, string name, bool value) =>
        (new(id, label, capability), () => BlockToolbarServerComponent.TryGetDetailModelProperty(typeof(T), name) is { } property
            ? new DetailModelSetToolbarAction(property, value) : null);
}

