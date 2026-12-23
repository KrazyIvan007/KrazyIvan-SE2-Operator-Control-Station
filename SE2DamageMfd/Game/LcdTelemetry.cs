using System.Diagnostics;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.Game2.Client.WorldObjects.Voxels;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using Keen.VRage.Voxels.Components;
using Ocs.Lcd;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed partial class LcdBlockReadings
{
    private readonly Dictionary<string,LcdReading> extra = new();
    private readonly Dictionary<DEntityContext,(CubeBlockComponent Block, bool Root)> powerOwners = new();
    private readonly Dictionary<string,LcdDevice> types = new();
    private readonly Dictionary<string,ItemDefinition> capacityItems = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> requested;
    private double dryMass;
    private readonly HashSet<string> readings=new(StringComparer.Ordinal);
    private bool Wants(string f) => readings.Contains(f);
    private bool Connected => Wants("Connected mass") || Wants("Connected cargo");

    private void Prepare(HashSet<string> pages)
    {
        foreach(var page in pages)if(page.StartsWith("LCD:",StringComparison.Ordinal))readings.Add(page[4..]);
        if (Wants("Power flow") || Wants("Reactor endurance") || Wants("Power endurance")) Consumers=new();
        var names=pages.Where(p=>p.StartsWith("LCD item/",StringComparison.Ordinal) && p.Length<=137)
            .Select(p=>p[9..]).Take(24).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (names.Count==0) return;
        var ambiguous=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in DefinitionManager.Instance.GetDefinitionsOfType<ItemDefinition>())
        {
            var name=Clean(item.DisplayName.EvaluateText());
            if(names.Contains(name) && !capacityItems.TryAdd(name,item)) ambiguous.Add(name);
        }
        foreach(var name in ambiguous) capacityItems.Remove(name);
    }

    private void Collect(CubeBlockComponent block,bool root)
    {
        if (!Connected && Consumers==null && !Wants("Dry mass") && !Wants("Count by type") && !Wants("Block position")
            && !Wants("Build integrity") && !Wants("Block details")) return;
#if SE2_PLAYTEST
        if (!CockpitStreams.MayPublish(block)) return;
#endif
        if (Consumers!=null) powerOwners[block.Data]=(block,root);
        if (root && Wants("Dry mass")) dryMass+=block.Definition.Mass;
        if (root && Wants("Count by type"))
        {
            var kind=Clean(block.Definition.LocalizableBlockTypeDisplayName.EvaluateText());
            if(string.IsNullOrEmpty(kind)) kind="Other";
            if(!types.TryGetValue(kind,out var group)) group=new(new(kind,"type"),[],0,0,Kind:kind);
            types[kind]=group with { Used=group.Used+1 };
        }
        if (Find("Build integrity",block,root) is { } health)
            sources["Build integrity"][block.Entity]=health with {Used=block.HealthIntegrity, Capacity=block.BuildProgress};
        if (block is not FunctionalBlockComponent functional) return;
        if (Find("Block position",block,root) is { } row)
        {
            var p=block.Data.GetWorldTransform().Position;
            if(double.IsFinite(p.LengthSquared())) sources["Block position"][block.Entity]=row with {X=p.X,Y=p.Y,Z=p.Z};
        }
        if (Find("Block details",block,root) is { } detail)
        {
            var fields=ControlPanelSettings.Capture(functional)
                .Where(s=>s.TextLimit==null && (s.Minimum.HasValue || s.Choices?.Contains(s.Value)==true) &&
                    s.Id.Length<=128 && s.Value.Length<=128 && !s.Id.StartsWith("lcd",StringComparison.OrdinalIgnoreCase))
                .Select(s=>new LcdField(s.Id,Clean(s.Label),Clean(s.ChoiceLabels?.GetValueOrDefault(s.Value)??s.Value),
                    s.Choices is ["On","Off"],s.Minimum.HasValue)).ToArray();
            if(fields.Length>0) sources["Block details"][block.Entity]=detail with { Fields=fields };
        }
    }

    internal void PowerRows(string? unit,ResourceStorage battery,double stored)
    {
        if(Consumers==null) return;
        double energy=0,rate=0;
        bool reactor=false;
        foreach(var (key,power) in Consumers)
        {
            if(!powerOwners.TryGetValue(key,out var owner)) continue;
            var block=owner.Block;
            if (Find("Power flow",block,owner.Root) is { } row)
                sources["Power flow"][block.Entity]=row with {Used=power.Input, Capacity=power.MaxIn, Out=power.Output, MaxOut=power.MaxOut,
                    State=power.Battery?"Battery":"Grid", Kind=Clean(block.Definition.LocalizableBlockTypeDisplayName.EvaluateText()), Unit=unit??""};
            if(!(Wants("Reactor endurance") || Wants("Power endurance")) || block.Entity.TryGet<ItemToResourceConverterComponent>() is not { } converter ||
                converter.Definition.ResourceProduced?.Guid!=Guid.Parse("bcded093-f5c0-4997-af3a-a6fbd853ad66") ||
                converter.Definition.ItemConsumed is not { } fuel || (double)converter.Definition.ResourcesPerItem<=0) continue;
            reactor=true;
            rate+=power.Output;
            foreach(var c in block.Entity.Components)
                if(c is InventoryComponent inv)
                    foreach(var item in inv.Items)
                        if(item.Definition==fuel) energy+=(double)item.Amount*(double)converter.Definition.ResourcesPerItem;
        }
        static LcdReading Duration(double secondsOfOutput,double drain)=>
            drain>0 ? new($"~{secondsOfOutput/drain/60:0.#} min at current load",Amount:secondsOfOutput/drain/60) : new("Steady");
        if (reactor && Wants("Reactor endurance")) extra["Reactor endurance"]=Duration(energy,rate);
        if (Wants("Power endurance") && (reactor || battery.StorageUnit!=null) &&
            (battery.StorageUnit==null || LcdScope.Unit(battery.StorageUnit)=="kWh" && LcdScope.Unit(battery.FlowUnit)=="kW"))
            extra["Power endurance"]=Duration(energy+stored*3600,rate+battery.Outflow-battery.Inflow);
    }

    private static double EstimatedMax(InventoryComponent inv,ItemDefinition item,double count)
    {
        double kg=(double)item.MassPerUnit;
        if(kg<=0 || !double.IsFinite(kg)) return 0;
        double extra=Math.Max(0,(double)inv.Mass.Max-(double)inv.Mass.Current)/kg;
        if(!item.IsDivisible) extra=Math.Floor(extra);
        if(inv.Definition.MaxStacks is int slots)
        {
            int free=Math.Max(0,slots-inv.Items.Length);
            if(!item.IsStackable) extra=Math.Min(extra,free);
            else if(count==0 && free==0) extra=0;
        }
        return double.IsFinite(extra)?count+extra:0;
    }

    private LcdStock[]? Estimates(InventoryComponent inv)
    {
        if(capacityItems.Count==0) return null;
        List<LcdStock> result=[];
        foreach(var (name,item) in capacityItems)
        {
            double mass=(double)item.MassPerUnit;
            if(mass<=0 || (inv.StaticWhitelistedItems.Count>0 ? !inv.StaticWhitelistedItems.Contains(item) :
                inv.StaticWhitelistedTypes!=0 && (inv.StaticWhitelistedTypes & item.Type)==0)) continue;
            double count=0;
            foreach(var stack in inv.Items) if(stack.Definition==item) count+=(double)stack.Amount;
            result.Add(new(name,count,Goal:EstimatedMax(inv,item,count)));
        }
        return result.ToArray();
    }

    internal void Finish(CubeGridComponent root,long started)
    {
        if(Wants("Dry mass") && double.IsFinite(dryMass)) extra["Dry mass"]=new($"~{dryMass:0.#} kg",Amount:dryMass);
        if (Connected) ConnectedTotals(root,started);
        if(Wants("Sea altitude") || Wants("Natural gravity") || Wants("Artificial gravity"))
            EnvironmentAt(root.Data.GetWorldTransform().Position);
    }

    private void ConnectedTotals(CubeGridComponent root,long started)
    {
        double total=0,used=0,max=0;
        bool mass=true,capacity=true;
        var pending=new Queue<CubeGridComponent>();
        var seen=new HashSet<CubeGridComponent>{root};
        pending.Enqueue(root);
        while(pending.TryDequeue(out var grid))
        {
            if(Stopwatch.GetElapsedTime(started).TotalMilliseconds>7) return;
            if(!ReferenceEquals(grid.Entity.Scene,root.Entity.Scene) || grid!=root && !CargoManager.CanEditGrid(grid)) continue;
            if(!grid.Data.TryGet<RigidBodyMassProperties>(out var body) || body.Mass<=0 || !float.IsFinite(body.Mass)) mass=false;
            else total+=body.Mass;
            if(grid.Entity.TryGet<BlockOctreeComponent>() is not { } storage) return;
            foreach(var block in storage.GetAllCubeBlocks())
            {
                if(Stopwatch.GetElapsedTime(started).TotalMilliseconds>7) return;
                if(block==null) continue;
#if SE2_PLAYTEST
                if(!CockpitStreams.MayPublish(block)) continue;
#endif
                var peer=MechanicalGridScope.Neighbor(block);
                if(peer==null && block.Entity.TryGet<ConnectorComponent>() is {IsConnected:true,ConnectedEntity:{ } remote} &&
                    remote.TryGet<ConnectorComponent>() is {IsConnected:true,ConnectedEntity:{ } local} && local==block.Entity)
                    peer=remote.TryGet<CubeBlockComponent>()?.Grid;
                if(peer!=null && seen.Add(peer)) pending.Enqueue(peer);
                if(!Wants("Connected cargo")) continue;
                foreach(var component in block.Entity.Components)
                {
                    if(component is not InventoryComponent inventory) continue;
                    double current=(double)inventory.Mass.Current,limit=(double)inventory.Mass.Max;
                    if(limit<=0 || !double.IsFinite(current+limit)) { if(current!=0) capacity=false; continue; }
                    used+=current; max+=limit;
                }
            }
        }
        if(mass && Wants("Connected mass")) extra["Connected mass"]=new($"{total:0.#} kg",Amount:total);
        if(capacity && max>0) extra["Connected cargo"]=LcdLayout.RatioValue(used,max) with {Value=$"{used:0.#} / {max:0.#} kg"};
    }

    private void EnvironmentAt(Vector3D p)
    {
        long start=Stopwatch.GetTimestamp();
        if(Wants("Sea altitude") && Sessions.Client is { } client)
        {
            double best=double.PositiveInfinity;
            foreach(var entity in client.GetEntitiesOfType<VoxelPlanetComponent>())
            {
                if(entity.TryGet<VoxelPlanetComponent>() is not { } planet) continue;
                double distance=(planet.Data.GetWorldTransform().Position-p).Length();
                if(distance>planet.MaxAltimeterRadius || Math.Abs(distance-planet.Radius)>=best) continue;
                best=Math.Abs(distance-planet.Radius);
                extra["Sea altitude"]=new($"{distance-planet.Radius:0.#} m ASL");
            }
        }
        if(!(Wants("Natural gravity") || Wants("Artificial gravity")) || Sessions.Server is not { } server) return;
        var natural=Vector3D.Zero; var artificial=Vector3D.Zero;
        foreach(var entity in server.GetEntitiesOfType<GravityGeneratorComponent>())
        foreach(var component in entity.Components)
        {
            if(Stopwatch.GetElapsedTime(start).TotalMilliseconds>2) return;
            if(component is not GravityGeneratorComponent source ||
                (source.Data.GetWorldTransform().Position-p).Length()>source.AffectDistance) continue;
            var g=new Vector3D(source.GetGravityAtPoint(p).GravitySum);
            if(!double.IsFinite(g.LengthSquared())) return;
            if(entity.TryGet<CubeBlockComponent>()!=null) artificial+=g;
            else natural+=g;
        }
        extra["Natural gravity"]=new($"{natural.Length()/9.81:0.###} g");
        extra["Artificial gravity"]=new($"{artificial.Length()/9.81:0.###} g");
    }
}
