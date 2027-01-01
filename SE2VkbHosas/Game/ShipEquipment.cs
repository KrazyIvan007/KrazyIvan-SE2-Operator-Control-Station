using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.VRage.DCS.Accessors;
using SE2Core;

namespace SE2VkbHosas.Game;

// Runs once per button edge on SE2's update queue. No connector, parking
// brake or mechanically connected ship is part of these operations.
internal static class ShipEquipment
{
    internal static void Apply(CubeBlockComponent seat,ShipControls request)
    {
        if (Sessions.Server is not {IsUnloading:false} || Sessions.Client is not {IsUnloading:false} ||
            GpsFlight.FindSimulationGrid(seat.Grid) is not { } grid ||
            grid.Entity.TryGet<BlockOctreeComponent>() is not { } blocks)
        {
            Log.Write("Ship controls need an occupied grid in Single Player or on the Play Test host.");
            return;
        }
        var motors=new List<PowerableBlockComponent>();
        var gears=new List<(MagneticBlockComponent Gear,bool Working)>();
        foreach (var block in blocks.GetAllCubeBlocks())
        {
            if (block==null || block.Grid!=grid) continue;
            var engine=request.Engines && block.Entity.TryGet<ThrusterComponent>()!=null;
            var gear=request.Gear || request.AutoLock ? block.Entity.TryGet<MagneticBlockComponent>() : null;
            if (!engine && gear==null) continue;
            if (!GpsFlight.MayDock(block))
            {
                Log.Write("Ship controls cancelled. Check access to the selected ship's equipment.");
                return;
            }
            var power=block.Entity.TryGet<PowerableBlockComponent>();
            if (engine && power!=null) motors.Add(power);
            if (gear!=null) gears.Add((gear,power?.Working==true));
        }
        if (motors.Count>0 && request.Power(motors.All(BoostThrusters.ManualEnabled)) is bool enabled)
        {
            foreach (var motor in motors) BoostThrusters.SetManualPower(motor,enabled);
            Log.Write($"Ship thrusters enabled = {enabled} ({motors.Count} motors).");
        }
        if (gears.Count==0) return;
        if (request.AutoLock)
        {
            bool auto=!gears.All(g=>g.Gear.AutoLock);
            foreach (var (gear,_) in gears)
                if (gear.AutoLock!=auto) gear.AutoLock=auto;
            Log.Write($"Landing gear AutoLock = {auto} ({gears.Count} plates).");
        }
        if (request.Gear)
        {
            bool locked=gears.Any(g=>g.Gear.IsLocked);
            int changed=0;
            foreach (var (gear,working) in gears)
            {
                if (!working || ShipControls.Lock(locked,gear.IsLocked,gear.ReadyToLockEntity!=null) is not bool engage) continue;
                if (engage) gear.RequestLock();
                else gear.RequestUnlock();
                changed++;
            }
            Log.Write($"Landing gear requested {(locked ? "unlock" : "lock")} on {changed} of {gears.Count} plates.");
        }
    }
}
