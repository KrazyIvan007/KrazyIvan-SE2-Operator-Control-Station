using System.Globalization;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Library.Mathematics;
using Ocs.Lcd;
#if SE2_PLAYTEST
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using SE2Core;
#endif

namespace SE2DamageMfd.Game;

internal static partial class CockpitStreams
{
    private sealed record Style(float Size, byte R, byte G, byte B, byte A);

    private static Style Remember(LcdPanelSurfaceState s) =>
        new(s.FontSize, s.TextColor.R, s.TextColor.G, s.TextColor.B, s.TextColor.A);

    private static Dictionary<string, LcdReading> Readings(Frame frame)
    {
        var values = new Dictionary<string, LcdReading>
        {
            ["Grid name"] = new(frame.Ship), ["Seat"] = new(frame.Seat ?? "N/A"),
            ["Sector"] = new(frame.Player?.Sector ?? "N/A"),
            ["Gravity"] = new(frame.Player?.InGravity switch
            {
                true => frame.Player.Planet ?? "In gravity", false => "Zero gravity", _ => "N/A"
            }),
            ["Cargo"] = LcdLayout.RatioValue(frame.Cargo.Used, frame.Cargo.Capacity),
            ["Free cargo"] = LcdLayout.RatioValue(frame.Cargo.Capacity - frame.Cargo.Used, frame.Cargo.Capacity)
        };
        if (frame.Blocks > 0) values["Damaged blocks"] = new($"{frame.Damaged} / {frame.Blocks}");
        if (frame.Power is { } power)
        {
            void Store(string name, ResourceStorage storage) => values[name] = LcdLayout.RatioValue(storage.Stored, storage.Capacity);
            Store("Battery", power.Battery);
            Store("Hydrogen", power.Hydrogen);
            Store("Oxygen", power.Oxygen);
            if (power.Electricity is { } e && double.IsFinite(e.Spare))
                values["Power margin"] = new($"{e.Spare:0.##} {e.Unit}".TrimEnd());
        }
        foreach (var system in frame.Systems ?? [])
            if (system.Name is "Doors" or "Thrusters")
                values[system.Name == "Doors" ? "Open doors" : system.Name] = new(system.Detail);
        if (frame.Details?.Drills is { } drills)
            values["Drills"] = new($"{drills.Count(d => d.Collecting == true)} / {drills.Length} collecting");
        if (frame.Cargo.Ore?.MaxBy(item => item.Amount) is { } ore)
            values["Top ore"] = new($"{ore.Name}  {ore.Amount:0.#} kg");
        if (frame.Connected is { } links) values["Docked grids"] = new(links.Grids.Length.ToString(CultureInfo.InvariantCulture));
        return values;
    }

    private static void WriteLayout(Target target, LcdLayout layout, Dictionary<string,LcdReading> values)
    {
        var state = target.Lcd.GetSurfaceState(target.Surface);
        var res = target.Lcd.Definition.Surfaces[target.Surface].Resolution;
        int width = (int)state.Orientation is 1 or 3 ? res.Y : res.X;
        var rows = layout.Render(values, LcdLayout.Columns(width, layout.FontSize));
        string text = LcdLayout.NativeText(rows);
        uint rgb = rows.Any(r => r.Warning) ? 0xFFBB50u :
            uint.Parse(layout.Ink.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var ink = new ColorSRGB((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, (byte)255);
        if (state.Text == text && state.Content == LcdPanelContent.TextAndImage &&
            state.FontSize == layout.FontSize && state.TextColor.Equals(ink)) return;
        state.Text = text;
        state.Content = LcdPanelContent.TextAndImage;
        state.FontSize = layout.FontSize;
        state.TextColor = ink;
        target.Lcd.SetSurfaceState(target.Surface, state);
    }

#if SE2_PLAYTEST
    // A server-side view of a block is not permission to edit it. Check every refresh.
    private static bool MayPublish(CubeBlockComponent block)
    {
        if (Sessions.Server is not { } server ||
            Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not { } players ||
            players.LocalPlayerController == null || (long)players.LocalPlayerIdentity == 0 ||
            server.SessionComponents.TryGet<PermissionsSessionComponent>() is not { } permissions ||
            !DefinitionManager.Instance.TryGetConfiguration<PermissionsConfiguration>(out var config) ||
            block.Entity.TryGet<BlockPermissionsComponent>() == null ||
            block.Grid.Entity.TryGet<OwnershipComponent>() is not { } ownership ||
            !ownership.Owner.Equals(players.LocalPlayerIdentity)) return false;
        return permissions.IsOwner(block.Grid.Entity, players.LocalPlayerIdentity) &&
            permissions.CanUseBlockAction(block.Entity, block.Grid.Entity, players.LocalPlayerIdentity, config.UnrestrictedUse);
    }
#endif
}
