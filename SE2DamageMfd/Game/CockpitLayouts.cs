using System.Globalization;
using Keen.VRage.Core.Game.Data;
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
    private sealed record Style(float Size, byte R, byte G, byte B, byte A, HorizontalAlignment? Alignment=null);

    private static Style Remember(LcdPanelSurfaceState s) =>
        new(s.FontSize, s.TextColor.R, s.TextColor.G, s.TextColor.B, s.TextColor.A,s.HorizontalAlignment);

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
        if (frame.Blocks > 0)
        {
            values["Block count"] = new(frame.Blocks.ToString(CultureInfo.InvariantCulture));
            values["Damaged blocks"] = new($"{frame.Damaged} / {frame.Blocks}");
            int types = frame.Damage.Length;
            values["Repair list"] = new(frame.Damaged == 0 ? "No damage" :
                $"{frame.Damaged} damaged" + (types >= 30 ? " · top 30 types" : ""), Details: frame.Damage, Warning: frame.Damaged > 0);
        }
        if (frame.Power is { } power)
        {
            void Store(string name, ResourceStorage storage) => values[name] = LcdLayout.RatioValue(storage.Stored, storage.Capacity);
            Store("Battery", power.Battery);
            Store("Hydrogen", power.Hydrogen);
            Store("Oxygen", power.Oxygen);
            if (power.Electricity is { } e)
            {
                void Power(string name, double value)
                {
                    if (double.IsFinite(value)) values[name] = new($"{value:0.##} {LcdScope.Unit(e.Unit)}".TrimEnd());
                }
                Power("Power margin", e.Spare);
                Power("Power demand", e.Demand);
                Power("Generation", e.Generation);
                Power("Power used", e.Served);
                Power("Total output", e.Generation + e.BatteryDischarge);
                if (values.ContainsKey("Total output") && values.ContainsKey("Power used") && values.ContainsKey("Power margin"))
                    values["Power summary"] = new(values["Power used"].Value + " used",
                        Details: ["Output  " + values["Total output"].Value, "Spare  " + values["Power margin"].Value]);
            }
        }
        foreach (var system in frame.Systems ?? [])
            if (system.Name is "Doors" or "Thrusters" or "Lights" or "Dampeners")
                values[system.Name == "Doors" ? "Open doors" : system.Name] = new(system.Detail);
        if (frame.Details?.Drills is { } drills)
            values["Drills"] = new($"{drills.Count(d => d.Collecting == true)} / {drills.Length} collecting");
        if (frame.Cargo.Ore?.MaxBy(item => item.Amount) is { } ore)
            values["Top ore"] = new($"{ore.Name}  {ore.Amount:0.#} kg");
        if (frame.Connected is { } links)
        {
            values["Docked grids"] = new(links.Grids.Length.ToString(CultureInfo.InvariantCulture));
            values["Docking list"] = new(string.IsNullOrWhiteSpace(links.Status) ? $"{links.Grids.Length} docked" : links.Status,
                Details: links.Grids.SelectMany(grid => grid.Links.Select(link => $"{link.LocalName}  /  {grid.Name}")).ToArray());
        }
        void Measure(string key, double? amount, string unit)
        {
            if (amount is double n && double.IsFinite(n)) values[key] = new($"{n:0.##} {unit}",Amount:n);
        }
        if (frame.Player?.Position is { } pos)
        {
            values["Position"] = new($"{pos.X:0}, {pos.Y:0}, {pos.Z:0} m");
            if (frame.LcdBlocks?.GpsDistance == true && frame.Gps is { } gps)
            {
                var origin = new Vector3D(pos.X, pos.Y, pos.Z);
                values["GPS distance"] = new("", Devices: gps.Points.Where(p => p.Visible)
                    .Select(p => new LcdDevice(new(p.Name.Trim(), ""), [],
                        (new Vector3D(p.X, p.Y, p.Z) - origin).Length(), 0,X:p.X,Y:p.Y,Z:p.Z)).Where(d => double.IsFinite(d.Used)).ToArray());
            }
        }
        Measure("Altitude", frame.Player?.AltitudeAgl ?? frame.Radar?.AltitudeAgl, "m AGL");
        Measure("Speed", frame.LcdSpeed, "m/s");
        Measure("Speed km/h", frame.LcdSpeed * 3.6, "km/h");
        Measure("Speed mph", frame.LcdSpeed * 2.236936292, "mph");
        Measure("Acceleration", frame.LcdAcceleration, "m/s²");
        if (frame.Details?.Flight is { } flight)
        {
            Measure("Ship mass", flight.MassKg, "kg");
            Measure("Gravity strength", flight.GravityG, "g");
            Measure("Stopping distance", flight.StopMeters, "m");
            if (frame.LcdSpeed is double speed && flight.StopMeters is double meters)
                Measure("Stopping time", speed < .05 ? 0 : 2 * meters / speed, "s");
        }
        frame.LcdBlocks?.Attach(values);
        return values;
    }

    private static LcdDevice Panel(Target target)
    {
        var point=target.Lcd.Data.GetWorldTransform().Position;
        return new(new(target.Name,target.Id),[],0,0,X:point.X,Y:point.Y,Z:point.Z);
    }

    private static bool WriteLayout(Target target, LcdLayout layout, Dictionary<string,LcdReading> values)
    {
        var state = target.Lcd.GetSurfaceState(target.Surface);
        var res = target.Lcd.Definition.Surfaces[target.Surface].Resolution;
        int width = (int)state.Orientation is 1 or 3 ? res.Y : res.X;
        int columns = LcdLayout.Columns(width, layout.FontSize);
        var rows = layout.Render(layout.AtPanel(values, Panel(target)), columns);
        var alignment=rows.All(r=>r.Source.Function=="Centered text")?HorizontalAlignment.Center:
            rows.All(r=>r.Source.Function=="Right text")?HorizontalAlignment.Right:HorizontalAlignment.Left;
        string text = LcdLayout.NativeText(rows, alignment==HorizontalAlignment.Left?columns:0);
        uint rgb = rows.Any(r => r.Warning) ? 0xFFBB50u :
            uint.Parse(layout.Ink.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var ink = new ColorSRGB((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, (byte)255);
        if (state.Text == text && state.Content == LcdPanelContent.TextAndImage &&
            state.FontSize == layout.FontSize && state.TextColor.Equals(ink) && state.HorizontalAlignment==alignment) return true;
        state.HorizontalAlignment=alignment;
        state.Text = text;
        state.Content = LcdPanelContent.TextAndImage;
        state.FontSize = layout.FontSize;
        state.TextColor = ink;
        target.Lcd.SetSurfaceState(target.Surface, state);
        var applied = target.Lcd.GetSurfaceState(target.Surface);
        return applied.Content == LcdPanelContent.TextAndImage && applied.Text == text;
    }

#if SE2_PLAYTEST
    // A server-side view of a block is not permission to edit it. Check every refresh.
    internal static bool MayPublish(CubeBlockComponent block)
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
