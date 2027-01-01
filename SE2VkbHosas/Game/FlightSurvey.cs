using System.Diagnostics;
using System.Reflection;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Sound;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Resources;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Collections;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using SE2Core;
#if SE2_PLAYTEST
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.VRage.Library.Definitions;
#endif

namespace SE2VkbHosas.Game;

internal sealed partial class GpsFlight
{
    private sealed record Speaker(string Id, string Name);
    private sealed record Survey(double X, double Y, double Z, string Route, string Gravity, string Thrust,
        string Fuel, string Power, bool Warning, double? Seconds);
    private Survey? survey;
    private Speaker[] speakers = [];
    private CubeGridComponent? simulationGrid;
    private readonly Dictionary<string, CubeBlockComponent> soundBlocks = new();
    private static readonly FieldInfo? ResourceNodes = typeof(ResourceDistributorComponent)
        .GetField("_parentToResourceNode", BindingFlags.NonPublic | BindingFlags.Instance);

    internal static CubeGridComponent? FindSimulationGrid(CubeGridComponent own)
    {
        if (Sessions.Server is not { } server) return null;
        int id = GridHelper.GetGridId(own.Data);
        if (id < 0) return null;
        var start = Stopwatch.GetTimestamp();
        foreach (var item in server.GetEntitiesOfType<CubeGridComponent>())
        {
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > 8) break;
            if (item.TryGet<CubeGridComponent>() is { } grid && GridHelper.GetGridId(grid.Data) == id)
                return grid;
        }
        return null;
    }

    // ReproximateGravity only sees sources already influencing the probe. Query each
    // loaded generator directly, including planets outside the departure well.
    private sealed record Source(GravityGeneratorComponent Generator, Vector3D Center, double Radius);

    private List<Source> GravitySources()
    {
        var sources = new List<Source>();
        // Match SE2 CanAffect. A gravity generator that acts on an engineer
        // need not accelerate the grid flying through the same volume.
        int? shipTypes = simulationGrid is { } controlled &&
            controlled.Data.TryGet<Keen.VRage.Core.Game.GameSystems.Gravity.CanBeAffectedByGravity>(out var affected)
            ? affected.GravityTypeBitField : null;
        var server=Sessions.Server;
#if SE2_PLAYTEST
        server ??= Sessions.Client;
#endif
        if (server==null || server.IsUnloading) return sources;
        var start = Stopwatch.GetTimestamp();
        foreach (var entity in server.GetEntitiesOfType<GravityGeneratorComponent>())
        {
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > 12) return [];
            foreach (var component in entity.Components)
            {
                if (component is not GravityGeneratorComponent source) continue;
                if (!FlightPlan.AffectsShip(shipTypes,source.Definition.GravityTypesBitField)) continue;
                double radius = source.AffectDistance;
                var position = source.Data.GetWorldTransform().Position;
                if (!double.IsFinite(radius + position.LengthSquared())) return [];
                if (radius > 0) sources.Add(new(source, position, radius));
            }
        }
        return sources;
    }

    private static Vector3D? GravityAt(List<Source> sources, Vector3D point)
    {
        var sum = Vector3D.Zero;
        foreach (var source in sources)
        {
            double distance = (point - source.Center).Length();
            if (distance > source.Radius) continue;
            if (distance < .01) return null;
            sum += new Vector3D(source.Generator.GetGravityAtPoint(point).GravitySum);
        }
        return double.IsFinite(sum.LengthSquared()) ? sum : null;
    }

    private sealed class Resource
    {
        internal double Stored, Output, Load, Production;
        internal readonly List<(Vector3D Axis, double Rate)> Banks = [];
        internal FlightPlan.Budget Forecast(List<(FlightPlan Plan, Vector3D Heading, bool InWell)> plans,
            Vector3D lift, Vector3D endLift, Vector3D peakLift)
        {
            double need = 0, peak = 0;
            foreach (var (plan, heading, inWell) in plans)
            {
                double up = 0, forward = 0, reverse = 0;
                foreach (var (axis,rate) in Banks)
                {
                    double projection = Vector3D.Dot(axis, heading);
                    if (inWell && Math.Max(Vector3D.Dot(axis, peakLift), Math.Max(Vector3D.Dot(axis, lift),
                        Vector3D.Dot(axis, endLift))) > .01) up += rate;
                    else if (projection > .001) forward += rate;
                    else if (projection < -.001) reverse += rate;
                }
                var leg = plan.Usage(Stored, Output, Load, Production, forward, reverse, up);
                need += leg.Required;
                peak = Math.Max(peak, leg.Peak);
            }
            return new(need, Stored, peak, Output);
        }
    }

    private static bool MayUse(CubeBlockComponent block)
    {
#if SE2_PLAYTEST
        return Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>() is { } players &&
            players.LocalPlayerController != null && (long)players.LocalPlayerIdentity != 0 &&
            Sessions.Server?.SessionComponents.TryGet<PermissionsSessionComponent>() is { } permissions &&
            DefinitionManager.Instance.TryGetConfiguration<PermissionsConfiguration>(out var config) &&
            block.Entity.TryGet<BlockPermissionsComponent>() != null &&
            permissions.IsOwner(block.Grid.Entity, players.LocalPlayerIdentity) &&
            permissions.CanUseBlockAction(block.Entity, block.Grid.Entity, players.LocalPlayerIdentity, config.UnrestrictedUse);
#else
        return true;
#endif
    }

    private void CheckRoute(CubeBlockComponent seat, Vector3D point, Vector3D center, Vector3D gravity,
        Vector3D? arrival, double accel, double speed, double cruise, bool gps, DockRun? entry,DockRun? departurePort=null)
    {
        speakers = [];
        soundBlocks.Clear();
        double g = peakGravity.Length();
        bool capable = routeKnown && FlightPlan.CanSustain(accel, g);
        var plans = new List<(FlightPlan Plan, Vector3D Heading, bool InWell)>();
        var inverse = Quaternion.Inverse(seat.Grid.Data.GetWorldTransform().Orientation);
        var from = center;
        void EstimateLeg(Vector3D end, double limit)
        {
            double metres = (end - from).Length();
            var direction=metres>.01 ? Vector3D.Transform((end-from)/metres,inverse) : Vector3D.Zero;
            // Keep the upper bound for lift and a fresh acceleration/braking
            // budget within each well. No lift is required on a vacuum leg.
            foreach (var (distance,inWell) in FlightPath.ResourceLegs(from,end,surveyedFields))
                plans.Add((FlightPlan.Estimate(distance,limit,plans.Count==0 ? speed : 0,
                    (accel-(inWell ? g : 0))*.5),direction,inWell));
            from = end;
        }
        if (gps && capable)
        {
            if (entry is { Resume:true })
            {
                from = entry.Ship.Port.WorldSpacePivotTransform.Position;
                EstimateLeg(entry.Position,4);
            }
            else
            {
                if ((departurePort??entry)?.LiftPoint is { } liftPoint) EstimateLeg(liftPoint,4);
                foreach (var end in legs.Append(point)) EstimateLeg(end,cruise);
            }
        }
        survey = gps ? new(point.X, point.Y, point.Z,
            $"{DescribeRoute()} · {(routeKnown ? $"peak {g / 9.81:F2} g" : "gravity incomplete")}",
            arrival is { } a ? $"Destination {a.Length() / 9.81:F2} g · {a.Length():F2} m/s²" : "Destination gravity unknown",
            !routeKnown || arrival == null ? "Arrival thrust unverified" :
            $"Weakest axis {accel:F2} m/s² · {(capable ? "adequate" : "insufficient")} for gravity",
            "Hydrogen estimate unavailable", "Power estimate unavailable", true, capable ? plans.Sum(p => p.Plan.Seconds) : null) : null;
        if (Sessions.Server==null || simulationGrid is not { } grid || grid.Entity.TryGet<BlockOctreeComponent>() is not { } storage) return;
        var start = Stopwatch.GetTimestamp();
        var power = new Resource();
        var fuel = new Resource();
        var tanks = new HashSet<DEntity>();
        var engines = new Dictionary<DEntity, double>();
        var list = new List<Speaker>();
        var lift = Vector3D.Transform(-gravity, inverse);
        var endLift = Vector3D.Transform(-(arrival ?? gravity), inverse);
        var electricity = StringId.Get("ResourceElectricity");
        var hydrogen = StringId.Get("ResourceHydrogen");
        bool ratesKnown = true;
        int i = 0;
        foreach (var block in storage.GetAllCubeBlocks())
        {
            if ((++i & 63) == 0 && Stopwatch.GetElapsedTime(start).TotalMilliseconds > 12) return;
            if (block == null) continue;
            if (block.Entity.TryGet<SoundBlockServerComponent>() is { } speaker && MayUse(block))
            {
                var cell = block.AABB.Min;
                string id = $"{cell.X},{cell.Y},{cell.Z}";
                string? name = (block as FunctionalBlockComponent)?.DisplayName.EvaluateText();
                bool ready = !speaker.Looping && block is FunctionalBlockComponent { Working: true };
                bool hasDefault = speaker.Sounds.Count > 0 || LocalSpeaker?.Invoke(block,false) == true;
                string hint = !ready ? " · check power or loop" : hasDefault ? "" :
                    LocalCue != null ? " · choose a sound" : " · no sound";
                list.Add(new(id, $"{name ?? "Sound block"} ({id}){hint}"));
                soundBlocks[id] = block;
            }
            if (!gps || block is PowerableBlockComponent { Enabled: false } or FunctionalBlockComponent { Functional: false }) continue;
            foreach (var component in block.Entity.Components)
            {
                if (component is ResourceContainerComponent store)
                {
                    var type = store.ResourceType.Guid;
                    Resource? resource = type == BatteryType ? power : type == HydrogenType ? fuel : null;
                    if (resource == null) continue;
                    tanks.Add(store.ResourceEntity.Entity);
                    if (store.Mode != ContainerMode.Charge) resource.Stored += (double)store.CurrentChargeValue;
                }
                if (component is not ThrusterComponent engine || block is not PowerableBlockComponent { Working: true } device) continue;
                if (engine.Definition.ResourcesRequiredToThrust is not { } max ||
                    device.Definition.ConsumedResource is not { } supply)
                {
                    ratesKnown = false;
                    continue;
                }
                Resource? bank = supply.Type.Guid == BatteryType ? power : supply.Type.Guid == HydrogenType ? fuel : null;
                if (bank == null) { ratesKnown = false; continue; }
                double rate = (double)max;
                engines[block.Entity.DEntity] = (double)supply.Amount;
                var axis = new Vector3D(Base6Directions.Directions[(int)device.BlockOrientation.TransformDirection(engine.Definition.ThrustDirection)]);
                bank.Banks.Add((axis, rate));
            }
        }
        speakers = list.OrderBy(item => item.Name).ToArray();
        if (survey == null || !capable || !ratesKnown || engines.Count == 0 ||
            grid.Entity.TryGet<ResourceDistributorComponent>() is not { } distributor ||
            ResourceNodes?.GetValue(distributor) is not HashSetDictionary<DEntity, DEntity> index) return;
        var seen = new HashSet<DEntity>();
        foreach (var (parent, entities) in index)
        foreach (var entity in entities)
        {
            if ((++i & 63) == 0 && Stopwatch.GetElapsedTime(start).TotalMilliseconds > 16) return;
            if (!seen.Add(entity)) continue;
            var node = new DEntityContext(grid.Entity.Scene, entity);
            if (!node.TryGet<ResourceNode>(out var info)) return;
            var resource = info.ResourceType == electricity ? power : info.ResourceType == hydrogen ? fuel : null;
            if (resource == null) continue;
            resource.Output += (double)info.MaxResourcesOut;
            if (tanks.Contains(entity)) continue;
            double flow = node.TryGet<ResourceFlow>(out var current) ? (double)current.CurrentFlow : 0;
            if (flow < 0) resource.Production -= flow;
            else resource.Load += engines.TryGetValue(parent, out double idle) ? idle : flow;
        }
        if (seen.Count == 0) return;
        var peakLift = Vector3D.Transform(-peakGravity, inverse);
        var h = fuel.Forecast(plans, lift, endLift, peakLift);
        var e = power.Forecast(plans, lift, endLift, peakLift);
        survey = survey with
        {
            Fuel = $"H₂ {h.Required:N1} L needed · {h.Stored:N1} L stored · {h.Verdict}",
            Power = $"Power {e.Required / 3600:N3} / {e.Stored / 3600:N3} kWh · {e.Verdict} ({e.Peak:N0} / {e.Output:N0} kW)",
            Warning = !capable || !h.Enough || !e.Enough
        };
    }

    private static readonly Guid BatteryType = new("bcded093-f5c0-4997-af3a-a6fbd853ad66");
    private static readonly Guid HydrogenType = new("a0e12811-7f81-4735-aef4-b74ef0c2d395");
}
