using System.Runtime.CompilerServices;
using System.Text.Json;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.VRage.Core;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Extensions;
using Keen.VRage.Library.Localization;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed record ControlPanelItem(string Id, string Name, string Type, string? IconPath,
    bool? Enabled, string? Mode, int X, int Z, BlockSetting[] Settings, ControlPanelToolbarSlot[] Toolbars);
internal sealed record ControlPanelGroup(string Id, string Name, string[] ItemIds, string? ParentId);
internal sealed record ControlPanelFootprint(int MinX, int MinZ, int MaxX, int MaxZ);
internal sealed record ControlPanelReport(string GridId, string SeatId, ControlPanelItem[] Items,
    ControlPanelGroup[] Groups, string? LastCommandId, string? LastCommandError, ControlPanelFootprint[] Footprint, ControlPanelToolbarAction[] ToolbarActions);

internal static class ControlPanelTelemetry
{
    private sealed record Command(string? CommandId, string? GridId, string? SeatId,
        string? Action, string? ItemId, string? GroupId, string? Name, string[]? ItemIds, string? Value, string[]? GroupIds, string? Expected, string? TargetId);
    private sealed record BlockId(string Value);
    private sealed record Icon(string? Path);
    private sealed record CommandReceipt(string GridId, string SeatId, string Id, string? Error);

    private static readonly ConditionalWeakTable<Entity, BlockId> ItemIds = new();
    private static readonly ConditionalWeakTable<CubeBlockDefinition, Icon> Icons = new();
    private static CubeGridComponent? _capturedGrid;
    private static ControlPanelReport? _report;
    private static long _nextCapture;
    private static string? _captureError;
    private static readonly HashSet<Guid> ClaimedCommands = [];
    private static CommandReceipt? _lastReceipt;

    internal static ControlPanelReport? Capture(CubeGridComponent? serverGrid, string? gridId, string? seatId,
        string telemetryPath)
    {
        if (Sessions.Server is not { } server || serverGrid == null || gridId == null || seatId == null ||
            !ReferenceEquals(serverGrid.Entity.Scene, server.Scene) ||
            !gridId.EndsWith($"/{GridHelper.GetGridId(serverGrid.Data)}", StringComparison.Ordinal))
        {
            _capturedGrid = null;
            _report = null;
            return null;
        }

        if (ReferenceEquals(_capturedGrid, serverGrid) && _report?.SeatId == seatId &&
            Environment.TickCount64 < _nextCapture)
            return _report;

        if (!ReferenceEquals(_capturedGrid, serverGrid) || _report?.SeatId != seatId)
            _report = null;
        _capturedGrid = serverGrid;
        _nextCapture = Environment.TickCount64 + 500;

        try
        {
            var storage = serverGrid.Entity.TryGet<BlockOctreeComponent>();
            var groups = serverGrid.Entity.TryGet<CubeGridGroupsComponent>();
            if (storage == null || groups == null) return null;

            var equipment = new Dictionary<string, FunctionalBlockComponent>(StringComparer.Ordinal);
            var footprint = new HashSet<ControlPanelFootprint>();
            foreach (var block in storage.GetAllCubeBlocks())
            {
                if (block == null) continue;
                var box = block.AABB;
                footprint.Add(new(box.Min.X, box.Min.Z, box.Max.X, box.Max.Z));
                if (block.Entity.TryGet<FunctionalBlockComponent>() is not { } functional)
                    continue;
                var composition = functional.Entity.GetComposition();
                if (!composition.TagIndex.TryGetValue(DefaultTag<FunctionalBlockComponent>.Get(default), out int index) ||
                    composition.Tags[index].Any(tag => tag.String.StartsWith("NO_TERMINAL", StringComparison.Ordinal)))
                    continue;
                equipment[GetItemId(functional.Entity)] = functional;
            }

            var path = telemetryPath + ".control-panel-command.json";
            if (ReadCommand(path, out var writtenAt) is { CommandId: { } id } command &&
                Guid.TryParseExact(id, "N", out var key) && ClaimCommand(key))
            {
                string? commandError;
                var age = DateTime.UtcNow - writtenAt;
                if (command.GridId != gridId || command.SeatId != seatId ||
                    age < TimeSpan.Zero || age > TimeSpan.FromSeconds(15))
                    commandError = "The request expired or the occupied control seat changed.";
                else
                {
                    try { commandError = Apply(command, equipment, groups, serverGrid); }
                    catch (Exception ex)
                    {
                        Log.Write($"Control Panel request failed: {ex.Message}");
                        commandError = "Space Engineers 2 could not complete the request.";
                    }
                }
                _lastReceipt = new(gridId, seatId, id, commandError);
            }

            var items = new List<ControlPanelItem>(equipment.Count);
            foreach (var (itemId, block) in equipment)
            {
                var definition = block.Definition;
                string type = definition.LocalizableBlockTypeDisplayName.EvaluateText();
                string name = string.IsNullOrWhiteSpace(block.DisplayName.RawText) ? type : block.DisplayName.EvaluateText();
                var position = block.Entity.Get<CubeBlockComponent>().GetFirstOccupiedCell();
                items.Add(new(itemId, name, type, Icons.GetValue(definition, ReadIcon).Path,
                    block.Entity.TryGet<PowerableBlockComponent>()?.Enabled,
                    block.Entity.TryGet<ResourceContainerComponent>()?.Mode.ToString(), position.X, position.Z, ControlPanelSettings.Capture(block), ControlPanelToolbars.Capture(block)));
            }

            var groupRows = new List<ControlPanelGroup>();
            foreach (var group in groups.RootGroups)
                AddGroup(group, null, equipment, groupRows);

            _captureError = null;
            var receipt = _lastReceipt is { } handled && handled.GridId == gridId && handled.SeatId == seatId ? handled : null;
            return _report = new(gridId, seatId, items.ToArray(), groupRows.ToArray(), receipt?.Id, receipt?.Error,
                footprint.ToArray(), ControlPanelToolbars.AvailableActions);
        }
        catch (Exception ex)
        {
            if (_captureError != ex.Message)
            {
                _captureError = ex.Message;
                Log.Write($"Control Panel telemetry unavailable: {_captureError}");
            }
            return _report;
        }
    }

    // Retain identities for the game process, even if the displayed grid or its snapshot changes.
    internal static bool ClaimCommand(Guid id) => ClaimedCommands.Add(id);

    private static string GetItemId(Entity entity) =>
        ItemIds.GetValue(entity, static _ => new(Guid.NewGuid().ToString("N"))).Value;

    private static Icon ReadIcon(CubeBlockDefinition definition)
    {
        // This is the same GUI resource selected by the game's native terminal model.
        try
        {
            if (definition.UIData.Icon.TryGetFileHandle(out var file) &&
                file.GetExtension().ToLowerInvariant() is ".png" or ".jpg" or ".jpeg")
            {
                var absolute = file.GetAbsolutePath();
                if (File.Exists(absolute)) return new(absolute);
            }
        }
        catch (Exception) { } // Missing or non-filesystem assets leave the equipment label available.
        return new((string?)null);
    }

    private static void AddGroup(GridGroup group, string? parentId,
        Dictionary<string, FunctionalBlockComponent> equipment, List<ControlPanelGroup> rows)
    {
        string id = group.Id.ToString("N");
        rows.Add(new(id, group.DisplayName, group.Blocks.Select(GetItemId).Where(equipment.ContainsKey).ToArray(), parentId));
        foreach (var nested in group.SubGroups)
            AddGroup(nested, id, equipment, rows);
    }

    private static Command? ReadCommand(string path, out DateTime writtenAt)
    {
        writtenAt = default;
        var claimed = path + $".processing-{Environment.ProcessId}";
        try
        {
            if (!File.Exists(path)) return null;
            File.Move(path, claimed, overwrite: true);
            try
            {
                writtenAt = File.GetLastWriteTimeUtc(claimed);
                using var stream = File.OpenRead(claimed);
                return stream.Length <= 1024 * 1024 ? JsonSerializer.Deserialize<Command>(stream) : null;
            }
            finally { File.Delete(claimed); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string? Apply(Command command, Dictionary<string, FunctionalBlockComponent> equipment,
        CubeGridGroupsComponent groups, CubeGridComponent grid)
    {
        var name = command.Name?.Trim();
        if (command.Action is "RenameItem" or "RenameItems" or "CreateGroup" or "RenameGroup" &&
            (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl)))
            return "Enter a name between 1 and 128 characters.";

        if (command.Action == "RenameItem")
        {
            if (command.ItemId == null || !equipment.TryGetValue(command.ItemId, out var block))
                return "The equipment is no longer on the occupied grid.";
            block.DisplayName = new LocalizableText(name!);
            return null;
        }

        if (command.Action == "SetToolbar")
        {
            if (command.ItemId == null || !equipment.TryGetValue(command.ItemId, out var owner))
                return "The toolbar block is no longer on the occupied grid.";
            var item = command.TargetId == null ? null : equipment.GetValueOrDefault(command.TargetId);
            var group = Guid.TryParseExact(command.GroupId, "N", out var targetGroupId)
                ? groups.TryGetGroupById(targetGroupId) : null;
            if (command.Value != "clear" && item == null && group == null)
                return "The toolbar target is no longer on the occupied grid.";
            return ControlPanelToolbars.Apply(owner, command.Name, command.Expected, command.Value, item, group, grid);
        }

        if (command.Action is "SetEnabled" or "SetMode" or "SetSetting" or "RenameItems")
        {
            if (command.ItemIds is not { Length: > 0 } idsToSet)
                return "Select equipment to change.";
            var targets = idsToSet.Distinct().Select(id => id == null ? null : equipment.GetValueOrDefault(id)).ToArray();
            if (targets.Any(block => block == null))
                return "Some selected equipment is no longer on the occupied grid.";
            var blocks = targets.OfType<FunctionalBlockComponent>().ToArray();
            if (command.Action == "RenameItems")
            {
                var blockName = new LocalizableText(name!);
                foreach (var block in blocks) block.DisplayName = blockName;
                return null;
            }
            if (command.Action == "SetSetting")
                return ControlPanelSettings.Apply(blocks, command.Name, command.Value, command.Expected);

            if (command.Action == "SetEnabled" && bool.TryParse(command.Value, out bool enabled))
            {
                var powerables = blocks.Select(block => block.Entity.TryGet<PowerableBlockComponent>()).ToArray();
                if (powerables.Any(component => component == null))
                    return "Some selected equipment does not have a power switch.";
                foreach (var component in powerables) component!.Enabled = enabled;
                return null;
            }

            if (command.Action == "SetMode" &&
                command.Value is nameof(ContainerMode.Auto) or nameof(ContainerMode.Charge) or nameof(ContainerMode.Discharge))
            {
                var containers = blocks.Select(block => block.Entity.TryGet<ResourceContainerComponent>()).ToArray();
                if (containers.Any(component => component == null))
                    return "Some selected equipment does not have a charge mode.";
                var mode = Enum.Parse<ContainerMode>(command.Value);
                foreach (var component in containers) component!.Mode = mode;
                return null;
            }

            return "Invalid equipment setting.";
        }

        if (command.Action == "Ungroup")
        {
            string[] groupIds = command.GroupIds is { Length: > 0 } selectedGroups
                ? selectedGroups : command.GroupId is { } groupId ? [groupId] : [];
            if (groupIds.Length == 0) return "Select one or more groups.";
            var targets = new List<GridGroup>();
            foreach (string id in groupIds.Distinct(StringComparer.Ordinal))
            {
                if (!Guid.TryParseExact(id, "N", out var parsed) || groups.TryGetGroupById(parsed) is not { } group)
                    return "A selected group is no longer on the occupied grid.";
                targets.Add(group);
            }
            static int Depth(GridGroup group)
            {
                int depth = 0;
                for (var parent = group.ParentGroup; parent != null; parent = parent.ParentGroup) depth++;
                return depth;
            }
            foreach (var group in targets.OrderByDescending(Depth))
            {
                if (groups.TryGetGroupById(group.Id) == null) continue;
                foreach (var child in group.SubGroups.ToArray())
                    groups.MoveGroupToGroup(child, group.ParentGroup);
                foreach (var member in group.Blocks.ToArray())
                    groups.MoveToParentOrPop(member, group);
                if (groups.TryGetGroupById(group.Id) != null)
                    groups.RemoveGroup(group);
            }
            return null;
        }

        GridGroup? target = null;
        if (command.Action != "CreateGroup")
        {
            if (!Guid.TryParseExact(command.GroupId, "N", out var groupId) ||
                (target = groups.TryGetGroupById(groupId)) == null)
                return "The group is no longer on the occupied grid.";
        }

        if (command.Action == "RenameGroup")
        {
            groups.SetDisplayName(target!, name!);
            return null;
        }
        if (command.Action is not ("CreateGroup" or "AddItems" or "RemoveItems"))
            return "Unknown Control Panel action.";

        if (command.ItemIds is not { Length: > 0 } ids)
            return "Select one or more pieces of equipment.";
        var selected = new List<Entity>(ids.Length);
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            if (id == null || !equipment.TryGetValue(id, out var block))
                return "Some selected equipment is no longer on the occupied grid.";
            selected.Add(block.Entity);
        }

        switch (command.Action)
        {
            case "CreateGroup":
                foreach (var member in selected)
                    groups.PopOutOfGroups(member);
                groups.AddNewGroup(new GridGroup { DisplayName = name!, Blocks = selected });
                break;
            case "AddItems":
                foreach (var member in selected)
                {
                    groups.PopOutOfGroups(member, target);
                    if (groups.TryGetGroupOfBlock(member) == null)
                        groups.AddToGroup(member, target!);
                }
                break;
            case "RemoveItems":
                if (selected.Any(member => !target!.Blocks.Contains(member)))
                    return "Some selected equipment has already moved from this group.";
                foreach (var member in selected)
                    groups.MoveToParentOrPop(member, target!);
                break;
        }
        return null;
    }
}
