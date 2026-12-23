#if SE2_PLAYTEST
using System.Diagnostics;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.StreamedUI.Terminal;
using Keen.Game2.Simulation.StreamedUI.Terminal.Inventories;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Localization;
using SE2Core;
using PendingList = Keen.VRage.Library.Threading.TaskAwaiter<Keen.Game2.Simulation.StreamedUI.Terminal.Inventories.InventoryListModel>;

namespace SE2DamageMfd.Game;

// A guest has no authoritative block inventories. Use only the list the terminal
// streams for this seated character. Never register it with sorting or transfer code.
internal static class GuestCargo
{
    private static Session? session;
    private static Entity? seat, pilot;
    private static PendingList? opening;
    private static InventoryListModel? active;
    private static long started, retry;
    private static bool discard;
    private static CargoReport Message(string text) => new(text,0,0,[]);

    private static void Close()
    {
        discard=true;
        var old=active;
        active=null;
        seat=pilot=null;
        try { old?.Dispose(); }
        catch (Exception ex) { Log.Write("Cargo stream closed: "+ex.Message); }
    }

    internal static CargoReport? Poll(CubeBlockComponent? cockpit)
    {
        var client=Sessions.Client;
        var now=Environment.TickCount64;
        try
        {
            if (session!=client)
            {
                Close();
                session=client;
                opening=null;
                retry=0;
            }
            Entity? character=null;
            if (cockpit!=null && client is { IsUnloading:false } && Sessions.Server==null &&
                client.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerController is { } controller)
                foreach (var item in controller.IterateControllables())
                {
                    if (item.Entity.TryGet<SeatableComponent>()?.CurrentSeat is { } current &&
                        (current.Entity==cockpit.Entity || current.Parent==cockpit.Entity))
                    { character=item.Entity; break; }
                }
            if (character!=pilot || cockpit?.Entity!=seat || character==null) Close();
            if (opening is { } pending && pending.IsCompleted)
            {
                opening=null;
                var result=pending.GetResult();
                if (discard) result?.Dispose();
                else active=result ?? throw new InvalidOperationException("Terminal did not return a list.");
            }
            if (client==null || character==null || cockpit==null) return null;
            if (now<retry) return Message("SE2 inventory unavailable · Check terminal access");
            if (active==null && opening==null)
            {
                if (client.SessionComponents.TryGet<StreamedInventorySessionComponent>() is not { } service)
                    return Message("Waiting for SE2’s inventory service");
                seat=cockpit.Entity;
                pilot=character;
                discard=false;
                started=now;
                var context=new InteractionInfo { InteractorEntity=character, InteractedEntity=seat };
                opening=InventoryListModel.CreateAsync(service,seat,seat,context).GetAwaiter();
            }
            if (active==null || active.IsLoading && active.StreamedModel.InventoryContainers.Count==0)
                return Message(now-started>12000 ? "No inventory response · Check SE2 terminal access" : "Reading multiplayer inventories…");
            return Snapshot(active);
        }
        catch (Exception ex)
        {
            Close();
            retry=now+10000;
            Log.Write("Guest cargo: "+ex.Message);
            return Message("Could not read inventories · Check SE2 terminal access");
        }
    }

    private static CargoReport Snapshot(InventoryListModel list)
    {
        var start=Stopwatch.GetTimestamp();
        var containers=new List<ContainerReport>();
        var ores=new Dictionary<string,double>();
        double used=0,limit=0;
        foreach (var container in list.StreamedModel.InventoryContainers)
        {
            int index=0;
            foreach (var inventory in container.Inventories)
            {
                if (Stopwatch.GetElapsedTime(start).TotalMilliseconds>12)
                    return Message("Cargo scan exceeds time budget");
                var name=container.DisplayName.EvaluateText();
                if (string.IsNullOrWhiteSpace(name)) name=inventory.EntityName;
                if (string.IsNullOrWhiteSpace(name)) name=inventory.DisplayName;
                string kind=Kind(inventory.Definition?.DebugNameShort+" "+container.DebugName+" "+name);
                bool bulk=Hooks.CountsTowardCargo(kind);
                double current=(double)inventory.Mass, capacity=(double)inventory.MaxMass;
                if (!double.IsFinite(current+capacity) || current<0) continue;
                var items=new List<CargoItem>();
                foreach (var item in inventory.Items)
                {
                    if ((items.Count&31)==0 && Stopwatch.GetElapsedTime(start).TotalMilliseconds>12)
                        return Message("Cargo scan exceeds time budget");
                    if (item?.Definition is not { } definition) continue;
                    var title=definition.DisplayName.EvaluateText();
                    double amount=(double)item.Amount;
                    if (amount<=0 || !double.IsFinite(amount)) continue;
                    items.Add(new(title,amount));
                    if (definition.Type==ItemTypes.Ore)
                        ores[title]=ores.GetValueOrDefault(title)+amount*(double)definition.MassPerUnit;
                }
                if (bulk && capacity>0) { used+=current; limit+=capacity; }
                containers.Add(new(string.IsNullOrWhiteSpace(name) ? "Inventory" : name,
                    $"{container.EntityId.EntityGuid:N}/{++index}",current,capacity,items.ToArray(),kind,bulk));
            }
        }
        return containers.Count==0 ? Message("No accessible inventories in SE2’s terminal") :
            new("",used,limit,containers.ToArray(),Ore:ores.OrderBy(p=>p.Key).Select(p=>new CargoItem(p.Key,p.Value)).ToArray())
            { Shared=true, Loading=list.IsLoading };
    }

    internal static string Kind(string source)
    {
        string key=source.ToLowerInvariant();
        if (key.Contains("drill")) return "Drills";
        if (key.Contains("connector")) return "Connectors";
        if (key.Contains("ejector")) return "Ejectors";
        if (key.Contains("weapon") || key.Contains("cannon") || key.Contains("turret")) return "Weapons";
        if (key.Contains("cargo")) return "Cargo";
        if (key.Contains("seat") || key.Contains("cockpit") || key.Contains("locker")) return "Personal";
        return "Other";
    }
}
#endif
