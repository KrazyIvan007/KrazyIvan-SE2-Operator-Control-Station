using System.Runtime.CompilerServices;
using System.Text.Json;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Extensions;
using Keen.VRage.Library.Localization;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed record ControlPanelItem(string Id, string Name, string Type, string? IconPath,
    bool? Enabled, string? Mode, int X, int Z, BlockSetting[] Settings, ControlPanelToolbarSlot[] Toolbars,
    string? AudioKey = null, string? AudioFile = null, string? AudioProfile = null, string? AudioError = null,
        Ocs.Audio.AudioBlockState? AudioState = null, int Y = 0);
internal sealed record ControlPanelGroup(string Id, string Name, string[] ItemIds, string? ParentId);
internal sealed record ControlPanelFootprint(int MinX, int MinZ, int MaxX, int MaxZ, int MinY, int MaxY);
internal sealed record ControlPanelReport(string GridId, string SeatId, ControlPanelItem[] Items,
    ControlPanelGroup[] Groups, string? LastCommandId, string? LastCommandError, ControlPanelFootprint[] Footprint,
    ControlPanelToolbarAction[] ToolbarActions, string? RemoteToken = null, GridMotionReport? Motion = null, Ocs.Production.GasBlock[]? Gas = null);

internal static class ControlPanelTelemetry
{
    private static readonly Guid Generator = new("d4dccb3f-2cce-4ce0-ab8d-381842a0b5c8");
    private static readonly Guid OxygenTank = new("4ecfaced-4ce4-4c37-9f66-f43cd6f04a93");
    private static readonly Guid HydrogenTank = new("fa4b36a2-d96c-44cd-bf75-fdf67289e400");
    private sealed record Command(string? CommandId, string? GridId, string? SeatId,
        string? Action, string? ItemId, string? GroupId, string? Name, string[]? ItemIds, string? Value, string[]? GroupIds,
        string? Expected, string? TargetId, string? RemoteToken = null);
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

    internal static ControlPanelReport? Capture(CubeGridComponent[] assembly, string? gridId, string? seatId,
        string telemetryPath, RemoteAccess? access = null, string? remoteToken = null, Func<bool>? recheck = null)
    {
        if (Sessions.Server is not { } server || assembly.FirstOrDefault() is not { } serverGrid || gridId == null || seatId == null ||
            !ReferenceEquals(serverGrid.Entity.Scene, server.Scene) ||
            !gridId.EndsWith($"/{GridHelper.GetGridId(serverGrid.Data)}", StringComparison.Ordinal))
        {
            _capturedGrid = null;
            _report = null;
            return null;
        }

        if (access == null && ReferenceEquals(_capturedGrid, serverGrid) && _report?.SeatId == seatId &&
            Environment.TickCount64 < _nextCapture)
            return _report;

        if (access != null || !ReferenceEquals(_capturedGrid, serverGrid) || _report?.SeatId != seatId)
            _report = null;
        _capturedGrid = serverGrid;
        _nextCapture = Environment.TickCount64 + 500;

        try
        {
            var storage = serverGrid.Entity.TryGet<BlockOctreeComponent>();
            if (storage == null || serverGrid.Entity.TryGet<CubeGridGroupsComponent>() == null) return null;
            var groupsByGrid = assembly.Select(grid => (Grid: grid, Groups: grid.Entity.TryGet<CubeGridGroupsComponent>()))
                .Where(entry => entry.Groups != null).ToDictionary(entry => entry.Grid, entry => entry.Groups!);

            var equipment = new Dictionary<string, FunctionalBlockComponent>(StringComparer.Ordinal);
            var footprint = new HashSet<ControlPanelFootprint>();
            bool local = access == null && remoteToken == null && recheck == null &&
                seatId.StartsWith(gridId + "/", StringComparison.Ordinal) && !seatId.Contains('|');
            var seatedTransform = serverGrid.Entity.Data.GetWorldTransform();
            Vector3D Project(CubeGridComponent grid, Vector3D cell)
            {
                if (ReferenceEquals(grid, serverGrid)) return cell;
                var world = WorldTransform.Transform(cell * CubeGridCoords.CELL_SIZE, grid.Entity.Data.GetWorldTransform());
                return Vector3D.Transform(world - seatedTransform.Position, Quaternion.Inverse(seatedTransform.Orientation))
                    / CubeGridCoords.CELL_SIZE;
            }
            foreach (var grid in assembly)
            {
            if (grid.Entity.TryGet<BlockOctreeComponent>() is not { } blocks) continue;
            var origin = Project(grid, Vector3D.Zero);
            var dx = Project(grid, Vector3D.UnitX) - origin;
            var dy = Project(grid, Vector3D.UnitY) - origin;
            var dz = Project(grid, Vector3D.UnitZ) - origin;
            foreach (var block in blocks.GetAllCubeBlocks())
            {
                if (block == null) continue;
                if (access != null && block.Entity.TryGet<FunctionalBlockComponent>() != null &&
                    !access.AllowsBlock(block)) continue;
                var box = block.AABB;
                if (ReferenceEquals(grid, serverGrid))
                    footprint.Add(new(box.Min.X, box.Min.Z, box.Max.X, box.Max.Z, box.Min.Y, box.Max.Y));
                else
                {
                    // Enclose the rotated subgrid block in the seated grid's frame.
                    var min = (Vector3D)box.Min;
                    var max = (Vector3D)box.Max;
                    var center = Project(grid, (min + max) * .5);
                    var half = (max - min) * .5;
                    double Extent(double x, double y, double z) =>
                        Math.Abs(x) * half.X + Math.Abs(y) * half.Y + Math.Abs(z) * half.Z;
                    var span = new Vector3D(Extent(dx.X, dy.X, dz.X), Extent(dx.Y, dy.Y, dz.Y), Extent(dx.Z, dy.Z, dz.Z));
                    var lo = center - span;
                    var hi = center + span;
                    footprint.Add(new((int)Math.Round(lo.X), (int)Math.Round(lo.Z), (int)Math.Round(hi.X),
                        (int)Math.Round(hi.Z), (int)Math.Round(lo.Y), (int)Math.Round(hi.Y)));
                }
                if (block.Entity.TryGet<FunctionalBlockComponent>() is not { } functional)
                    continue;
                var composition = functional.Entity.GetComposition();
                if (!composition.TagIndex.TryGetValue(DefaultTag<FunctionalBlockComponent>.Get(default), out int index) ||
                    composition.Tags[index].Any(tag => tag.String.StartsWith("NO_TERMINAL", StringComparison.Ordinal)))
                    continue;
                equipment[GetItemId(functional.Entity)] = functional;
            }
            }

            // Partial groups must not expose other blocks by name or allow group-wide edits.
            bool AllowedGroup(GridGroup group) => group.Blocks.All(entity => equipment.ContainsKey(GetItemId(entity))) &&
                group.SubGroups.All(AllowedGroup);
            List<ControlPanelGroup> VisibleGroups()
            {
                var rows = new List<ControlPanelGroup>();
                foreach (var groups in groupsByGrid.Values)
                    foreach (var group in groups.RootGroups)
                        if (access == null || AllowedGroup(group)) AddGroup(group, null, equipment, rows);
                return rows;
            }

            var path = telemetryPath + ".control-panel-command.json";
            if (ReadCommand(path, out var writtenAt) is { CommandId: { } id } command &&
                Guid.TryParseExact(id, "N", out var key) && ClaimCommand(key))
            {
                string? commandError;
                var age = DateTime.UtcNow - writtenAt;
                List<ControlPanelGroup>? checkedGroups = null;
                if (command.GridId != gridId || command.SeatId != seatId || command.RemoteToken != remoteToken ||
                    age < TimeSpan.Zero || age > TimeSpan.FromSeconds(access == null ? 15 : 2))
                    commandError = "The request expired or the occupied control seat changed.";
                else if (access != null && (remoteToken == null || recheck?.Invoke() != true ||
                    (command.GroupIds ?? []).Append(command.GroupId).Any(key => !string.IsNullOrEmpty(key) &&
                        !(checkedGroups ??= VisibleGroups()).Any(group => group.Id == key))))
                    commandError = "SE2 could not confirm remote control access.";
                else
                {
                    try
                    {
                        if (command.Action is "SetGridMotion" or "RememberGridMotion")
                        {
                            commandError = local
                                ? GridMotionControl.Apply(serverGrid, seatId,
                                    command.Expected, command.Value, command.TargetId, age, command.Action=="RememberGridMotion")
                                : "Remote grid conversion is unavailable.";
                        }
                        else
                        {
                            var targetGrid = CommandGrid(command, equipment, groupsByGrid, serverGrid);
                            commandError = groupsByGrid.TryGetValue(targetGrid, out var groups)
                                ? Apply(command, equipment, groups, targetGrid)
                                : "Grid groups are unavailable.";
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Write($"Control Panel request failed: {ex.Message}");
                        commandError = "Space Engineers 2 could not complete the request.";
                    }
                }
                _lastReceipt = new(gridId, seatId, id, commandError);
            }

            var gas = new List<Ocs.Production.GasBlock>();
            var items = new List<ControlPanelItem>(equipment.Count);
            foreach (var (itemId, block) in equipment)
            {
                var definition = block.Definition;
                string type = definition.LocalizableBlockTypeDisplayName.EvaluateText();
                string name = string.IsNullOrWhiteSpace(block.DisplayName.RawText) ? type : block.DisplayName.EvaluateText();
                var cubeBlock = block.Entity.Get<CubeBlockComponent>();
                var kind = definition.BlockKind?.Guid;
                if (local && (kind == Generator || kind == OxygenTank || kind == HydrogenTank))
                {
                    int gridNumber = GridHelper.GetGridId(cubeBlock.Grid.Data);
                    if (kind == Generator)
                        gas.Add(new(itemId,"Generator",gridNumber,block.Working));
                    else if (block.Entity.TryGet<ResourceContainerComponent>() is { } tank)
                        gas.Add(new(itemId,kind == OxygenTank ? "O2" : "H2",gridNumber,block.Working,
                            (double)tank.CurrentChargeValue,(double)tank.MaxChargeValue,tank.ResourceType.StorageUnits.ToString()));
                }
                var position = Project(cubeBlock.Grid, (Vector3D)cubeBlock.GetFirstOccupiedCell());
                string? audioKey = access == null ? LocalAudio.Key(cubeBlock) : null;
                items.Add(new(itemId, name, type, Icons.GetValue(definition, ReadIcon).Path,
                    block.Entity.TryGet<PowerableBlockComponent>()?.Enabled,
                    block.Entity.TryGet<ResourceContainerComponent>()?.Mode.ToString(), (int)Math.Round(position.X),
                    (int)Math.Round(position.Z), ControlPanelSettings.Capture(block), ControlPanelToolbars.Capture(block),
                    audioKey, LocalAudio.FileFor(audioKey), audioKey == null ? null : LocalAudio.Profile, LocalAudio.ErrorFor(audioKey),
                    audioKey == null ? null : LocalAudio.State(cubeBlock), (int)Math.Round(position.Y)));
            }

            if (access != null && (items.Count == 0 || recheck?.Invoke() != true)) return null;
            var groupRows = VisibleGroups();

            _captureError = null;
            var receipt = _lastReceipt is { } handled && handled.GridId == gridId && handled.SeatId == seatId ? handled : null;
            return _report = new(gridId, seatId, items.ToArray(), groupRows.ToArray(), receipt?.Id, receipt?.Error,
                footprint.ToArray(), ControlPanelToolbars.AvailableActions, remoteToken,
                local ? GridMotionControl.Read(serverGrid, seatId) : null, local ? gas.ToArray() : null);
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

    internal static string GetItemId(Entity entity) =>
        ItemIds.GetValue(entity, static _ => new(Guid.NewGuid().ToString("N"))).Value;

    private static CubeGridComponent CommandGrid(Command command, Dictionary<string, FunctionalBlockComponent> equipment,
        Dictionary<CubeGridComponent, CubeGridGroupsComponent> groups, CubeGridComponent seated)
    {
        if (command.Action == "SetToolbar" && command.ItemId is { } owner && equipment.TryGetValue(owner, out var toolbar))
            return toolbar.Entity.Get<CubeBlockComponent>().Grid;
        if (Guid.TryParseExact(command.GroupId ?? command.GroupIds?.FirstOrDefault(), "N", out var groupId))
            foreach (var (grid, groupList) in groups)
                if (groupList.TryGetGroupById(groupId) != null) return grid;
        if (command.Action == "CreateGroup" && command.ItemIds?.FirstOrDefault() is { } item &&
            equipment.TryGetValue(item, out var block))
            return block.Entity.Get<CubeBlockComponent>().Grid;
        return seated;
    }

    private static Icon ReadIcon(CubeBlockDefinition definition)
    {
        // This is the same GUI resource selected by the game's native terminal model.
        try
        {
            if (definition.UIData.Icon.TryGetFileHandle(out var file) &&
                file.GetExtension().ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".dds")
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

        if (command.Action is "SetEnabled" or "SetMode" or "SetSetting" or "RenameItems" or "ApplyLocalLcdImage" or "AssignAudio")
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
            if (command.Action == "AssignAudio")
            {
                if (command.RemoteToken != null || blocks.Length != 1 || command.Value == null)
                    return "Choose one local sound block.";
                return LocalAudio.Assign(blocks[0], command.Expected, command.Value);
            }
            if (command.Action == "SetSetting")
            {
                if (command.Name == "sound-playback" && command.Expected?.StartsWith("audio:", StringComparison.Ordinal) == true &&
                    (blocks.Length != 1 || blocks[0].Entity.TryGet<CubeBlockComponent>() is not { } speaker ||
                     LocalAudio.FileFor(LocalAudio.Key(speaker)) is not { } file || command.Expected != "audio:" + file))
                    return "The assigned audio changed. Refresh the Audio Panel and try again.";
                return ControlPanelSettings.Apply(blocks, command.Name, command.Value, command.Expected);
            }
            if (command.Action == "ApplyLocalLcdImage")
                return NativeLcdImages.Apply(blocks, command.Name, command.Value);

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
            if (!ReferenceEquals(block.Entity.Get<CubeBlockComponent>().Grid, grid))
                return "Group membership edits require equipment on the same grid as the group.";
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
