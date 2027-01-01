using System.Reflection;
using Keen.Game2.Client.GameSystems;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Extensions;
using System.Text.Json;
using Keen.Game2.Client.GameSystems.Interaction;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.GameSystems.BlockPlacement.BlockPlacer;
using Keen.Game2.Client.WorldObjects.Shared;
using Keen.Game2.Client.UI.TerminalScreen;
using Keen.Game2.Simulation.StreamedUI.Terminal;
using Keen.Game2.Simulation.StreamedUI.Terminal.Inventories;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Mathematics;
using Ocs.Building;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static partial class PlayerToolbars
{
    private static FieldInfo? useField;
    private static UseTerminalAction? firstPort;
    private static IEnumerator<int>? transfer;
    private static Guid? toolSession;
    private static Guid revision;
    private static long nextPlan;
    private static string? lastPublished;
    private static string status="Ready";
    private static readonly List<Order> plan=[];
    private sealed class Order(CubeBlockDefinition block,CubeBlockComponent? existing)
    {
        internal readonly CubeBlockDefinition Block=block;
        internal readonly CubeBlockComponent? Existing=existing;
        internal Dictionary<Guid,double> Credit=new();
        internal IEnumerable<ItemAmount> Needs()
        {
            if(Existing==null)return Block.Items;
            var items=new Keen.VRage.Library.Memory.Buffer<ItemAmount>(16,Keen.VRage.Library.Memory.Allocator.Pool,"OCS planner");
            try
            {
                Block.GetItemsForProgress(items,Existing.EffectiveBuildProgress,1f,false,Existing.EphemeralFirstItem);
                var result=new List<ItemAmount>();
                foreach(var item in items) result.Add(item);
                return result;
            }
            finally{items.Dispose();}
        }
    }
    private static UseTerminalAction? Port()
    {
        if(!ReferenceEquals(Sessions.Client,client) || Hooks.ReadOccupiedSeat()!=null ||
            client?.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not {} players ||
            (long)players.LocalPlayerIdentity!=identity || players.LocalPlayerController is not {} controller)return null;
        foreach(var item in controller.IterateControllables())
        {
            var character=item.Entity;
            if(character.TryGet<CharacterComponent>()==null ||
                character.TryGet<InteractorEntityComponent>() is not {UseActionAvailable:true} interactor ||
                useField?.GetValue(interactor) is not UseTerminalAction {CanActivate:true} use ||
                use.Interactor!=character || use.Entity.TryGet<CubeBlockComponent>()==null ||
                use.Definition.PrimaryScreen is not PlayerKeybindsInputHandlerDefinition.GridScreenSelection {Panel:GridScreenMode.Inventory})continue;
            return use;
        }
        return null;
    }
    private static bool SamePort(UseTerminalAction? a,UseTerminalAction? b)=>a!=null && b!=null &&
        a.Entity==b.Entity && a.Interactor==b.Interactor && Equals(a.ModelDummy,b.ModelDummy);
    private static BlockPlacerEntityComponent? Placer()
    {
        if(client?.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerController is {} controller)
            foreach(var item in controller.IterateControllables())
                if(item is BlockPlacerEntityComponent {IsPasteMode:false} p && p.IsActive())return p;
        return null;
    }
    private static DepositKinds Kind(ItemDefinition d)=>d.DisplayName.TextId.ToString() switch
    {
        "AmmoPistolMagazine" or "AmmoRifleMagazine" or "AmmoRocket"=>DepositKinds.FpsAmmo,
        "AmmoGatlingAmmoBox" or "AmmoInteriorAmmoBox"=>DepositKinds.ShipAmmo,
        "WeaponRocketLauncher" or "WeaponRifle" or "WeaponPistol" or "FlashGrenade" or "FragGrenade"=>DepositKinds.Weapons,
        string name when name.StartsWith("Tool",StringComparison.Ordinal)=>DepositKinds.Tools,
        string name when name.Contains("Bottle",StringComparison.OrdinalIgnoreCase)=>DepositKinds.Bottles,
        _=>d.Type switch {ItemTypes.Ore=>DepositKinds.Ores,ItemTypes.Material=>DepositKinds.Materials,
            ItemTypes.Component=>DepositKinds.Parts,_=>DepositKinds.None}
    };

    private static void StartCargoTool(int action,ToolSettings config)
    {
        if(transfer!=null || Port() is not {} port || client?.SessionComponents.TryGet<StreamedInventorySessionComponent>() is not {} service)return;
        if(action!=1 && plan.Count==0)
        {
            if(Placer()?.ActivePrefab?.Definition is not {} held || held.Items.IsDefaultOrEmpty)
            {Publish("Select a block in build mode first.");return;}
            reserved.Clear(); AddOrder(held,null,config.Quantity);
        }
        transfer=Move(port,service,action,config);
    }
    private static readonly Dictionary<Guid,double> reserved=new();
    private static void QueueBlock(ToolSettings config)
    {
        if(transfer!=null || Placer() is not {} placer || Hooks.ReadOccupiedSeat()!=null)return;
        if(plan.Count==0)reserved.Clear();
        if(placer.Alignment is {} a && looks.TryGetValue(a,out var look) && Environment.TickCount64-look.At<=120 &&
            look.Hit?.Block is {BuildProgress:<1} partial)
        {
            if(plan.Any(x=>x.Existing==partial))return;
            if(!CanPlan(partial.Definition)) { Publish("This block is unavailable.");return; }
            var prior=plan.FindIndex(o=>o.Existing==null && o.Block.Guid==partial.Definition.Guid);
            if(prior>=0)plan[prior]=new(partial.Definition,partial);else AddOrder(partial.Definition,partial,1);
        }
        else if(placer.ActivePrefab?.Definition is {} held && !held.Items.IsDefaultOrEmpty) AddOrder(held,null,config.Quantity);
        else return;
        Publish("Block added");
    }

    private static bool CanPlan(CubeBlockDefinition def)
    {
        if(client?.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not {} players ||
            client.SessionComponents.TryGet<Keen.Game2.Simulation.GameSystems.Progression.ProgressionSessionComponent>() is not {} progression ||
            client.SessionComponents.AsInterface<IGameMode>() is not {} mode)return false;
        var id=players.LocalPlayerIdentity;
        bool creative=mode.IsCreative(id);
        foreach(var prefab in Keen.VRage.Library.Definitions.DefinitionManager.Instance.GetDefinitionsOfType<Keen.VRage.DCS.Definitions.EntityCompositeDefinition>())
            if(prefab.TryGetDefinition<CubeBlockComponent,CubeBlockDefinition>()?.Guid==def.Guid &&
                BlockEquipHelper.CanEquip(prefab,progression,players,creative) &&
                (creative || !progression.IsProgressionEnabled(id) || progression.IsBlockUnlocked(prefab,id)))return true;
        return false;
    }

    private static void ObservedPlacement(BlockPlacerEntityComponent __instance, BlockPlacerEntityComponent.PlacedBlocksData __0)
    {
        if(plan.Count==0 || transfer!=null || __0.Count<=0 || __instance.IsPasteMode ||
            __instance.ActivePrefab is not {Definition:{} def} active || !Equals(active.PrefabOrigin,__0.PrefabOrigin) ||
            !ReferenceEquals(__instance,Placer()))return;
        // Placement is not full welding. Record the event without assuming all parts have been consumed.
        status=$"Placed {__0.Count} × {def.UIData?.Name.EvaluateText()}. Aim at the unfinished block and use Add to planner to track welding.";
        nextPlan=0;
        placed=def.Guid;
    }
    private static Guid placed;
    private static void AddOrder(CubeBlockDefinition def,CubeBlockComponent? block,int count)
    {
        for(int i=0;i<count && plan.Count<99;i++)plan.Add(new(def,block));
    }
    private static Dictionary<Guid,(ItemDefinition Item,PullLine Line)> Needs(IEnumerable<Order> orders)
    {
        var result=new Dictionary<Guid,(ItemDefinition Item,PullLine Line)>();
        foreach(var o in orders)
        foreach(var group in o.Needs().GroupBy(x=>x.Item.Guid))
        {
            var item=group.First().Item;
            var required=group.Sum(x=>(double)x.Amount);
            var old=result.GetValueOrDefault(group.Key).Line;
            result[group.Key]=(item,new(item.DisplayName.EvaluateText(),required+(old?.Required??0),
                Math.Min(required,o.Credit.GetValueOrDefault(group.Key))+(old?.Collected??0)));
        }
        return result;
    }
    private static void Credit(List<Order> orders,Guid id,double amount)
    {
        foreach(var o in orders)
        {
            if(amount<=0)break;
            double n=Math.Min(amount,Needs([o]).GetValueOrDefault(id).Line?.Remaining??0);
            o.Credit[id]=o.Credit.GetValueOrDefault(id)+n;
            amount-=n;
        }
        orders.RemoveAll(o=>Needs([o]).Values.All(x=>x.Line.Remaining<=.000001));
    }

    private static IEnumerator<int> Move(UseTerminalAction use,ITerminalInventory service,int action,ToolSettings config)
    {
        var context=new InteractionInfo {InteractorEntity=use.Interactor,InteractedEntity=use.Entity};
        if(ConveyorElementTranslator.TryGetSubgraphNodeIdFromDummy(use.ModelDummy,use.Entity,out var node))
            context.ConveyorSubgraphId=node;
        var until=Environment.TickCount64+10000;
        var token=Token;
        bool Valid()=>token!=null && token==Token && tools==config && Environment.TickCount64<until && Focused() && SamePort(use,Port());
        bool deposit=action==1,bulk=action==3;
        // Snapshot per-item demand once. Bulk pulls do not change or replicate queue entries.
        var wanted=Needs(plan).ToDictionary(p=>p.Key,p=>p.Value.Line);
        if(bulk)
            foreach(var key in wanted.Keys.ToArray())
                wanted[key]=new(wanted[key].Name,10*wanted[key].Remaining,0);
        string? problem="Inventory access interrupted. Keep aiming at the same port.";
        InventoryListModelStreamed? cargo=null,bag=null;
        int moved=0;
        try
        {
            if(!Valid())yield break;
            var open=service.Attach(use.Entity,true,context).GetAwaiter();
            while(!open.IsCompleted)yield return 0;
            cargo=open.GetResult();
            if(cargo==null || !Valid())yield break;
            var other=service.Attach(use.Interactor,true,context).GetAwaiter();
            while(!other.IsCompleted)yield return 0;
            bag=other.GetResult();
            if(bag==null || !Valid())yield break;
            // Only the requested entity in each stream. Never fall through to another connected container.
            static InventoryModel[] Main(InventoryListModelStreamed list)=>list.InventoryContainers
                .Where(x=>list.MainEntity.EntityGuid!=Guid.Empty && x.EntityId.EntityGuid==list.MainEntity.EntityGuid).SelectMany(x=>x.Inventories).ToArray();
            var player=Main(bag);
            var container=Main(cargo);
            while((player.Length==0 || container.Length==0) && Valid())
            {
                yield return 0;
                player=Main(bag);container=Main(cargo);
            }
            if(!Valid())yield break;
            if(player.Length!=1 || container.Length==0){problem="No unambiguous player or cargo inventory.";yield break;}
            problem=null;
            if(!deposit && !bulk)
            {
                foreach(var pair in Needs(plan))
                {
                    var carried=(double)player[0].CountItem(pair.Value.Item);
                    double extra=Math.Max(0,carried-reserved.GetValueOrDefault(pair.Key));
                    if(extra>0)Credit(plan,pair.Key,extra);
                    wanted[pair.Key]=pair.Value.Line.Credit(extra);
                    reserved[pair.Key]=carried;
                }
            }
            foreach(var from in deposit?player:container)
            foreach(var stack in from.Items.ToArray())
            {
                if(!Valid()){problem="Transfer stopped. Check your position and inventory access.";yield break;}
                if(stack.Disabled || stack.Definition is not {} item || !from.Items.Contains(stack))continue;
                if(deposit && (Kind(item)&config.Categories)==0)continue;
                foreach(var to in deposit?container:player)
                {
                    if(!Valid())yield break;
                    if(!to.IsCompatibleWithItem(item) || !to.CanFitItem(item))continue;
                    var line=deposit?new PullLine("",(double)stack.Amount,0):wanted.GetValueOrDefault(item.Guid);
                    if(line==null || line.Remaining<=0)break;
                    double amount=line.Request((double)stack.Amount,(double)to.MaxMass-(double)to.Mass,(double)item.MassPerUnit,item.IsDivisible);
                    if(amount<=0)continue;
                    var pending=service.TransferAsync(stack,to,context,(FixedPoint)amount,null).GetAwaiter();
                    while(!pending.IsCompleted)yield return 0;
                    var result=pending.GetResult();
                    double confirmed=(double)result.Amount;
                    if(result.Reason!=ItemTransferResult.Success || confirmed<=0 || !double.IsFinite(confirmed))continue;
                    moved++;
                    if(token!=Token || revision!=config.Revision)yield break;
                    if(!deposit)
                    {
                        wanted[item.Guid]=line.Credit(Math.Min(confirmed,amount));
                        if(!bulk)Credit(plan,item.Guid,Math.Min(confirmed,amount));
                        reserved[item.Guid]=reserved.GetValueOrDefault(item.Guid)+confirmed;
                    }
                    yield return 0;
                    break;
                }
            }
        }
        finally
        {
            try{if(bag!=null)service.Detach(bag);}
            finally{if(cargo!=null)service.Detach(cargo);}
            if(token==Token && revision==config.Revision)Publish(problem??(deposit?$"Deposited {moved} stacks.":bulk?$"Bulk pull moved {moved} stacks. Plan retained.":
                plan.Count==0?"All requested parts collected.":$"Pulled {moved} stacks. Remaining items are listed below."));
        }
    }

    private static void Publish(string message)
    {
        status=message;
        var file=PullReport.PathFor(Environment.ProcessId);
        var names=string.Join(", ",plan.GroupBy(o=>o.Block.Guid).Select(g=>$"{g.Count()} × {g.First().Block.UIData?.Name.EvaluateText()}"));
        var report=new PullReport(Environment.ProcessId,revision,names,plan.Count,Needs(plan).Values.Select(x=>x.Line).ToArray(),status);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string data=JsonSerializer.Serialize(report);
            if(data==lastPublished && File.Exists(file))return;
            File.WriteAllText(file+".tmp",data);
            File.Move(file+".tmp",file,true);
            lastPublished=data;
        }
        catch(IOException){}
    }

    private static void PollCargoTools()
    {
        if(toolSession!=Token)
        {
            shortcuts.Reset();
            firstPort=null;
            var previous=transfer;
            transfer=null;
            try{previous?.Dispose();}catch(Exception ex){Log.Write("Closed inventory session: "+ex.Message);}
        }
        if(toolSession!=Token || (tools?.Revision??Guid.Empty)!=revision)
        {
            plan.Clear(); reserved.Clear(); placed=default; toolSession=Token; revision=tools?.Revision??Guid.Empty;
            if(Token!=null)Publish("Ready");
        }
        plan.RemoveAll(o=>o.Existing!=null && o.Existing.Entity.Scene!=client?.Scene);
        if(transfer!=null)
        {
            try { if(transfer.MoveNext())return; }
            catch(Exception ex){Log.Write("Building tools: "+ex.Message);Publish("Transfer unavailable. Check inventory access.");}

            transfer.Dispose(); transfer=null;
        }
        if(Token==null || tools==null || Environment.TickCount64<nextPlan)return;
        nextPlan=Environment.TickCount64+500;
        if(placed!=Guid.Empty)
        {
            if(Placer()?.Alignment is {} a && looks.TryGetValue(a,out var look) && Environment.TickCount64-look.At<=120 &&
                look.Hit?.Block is {} block && block.Definition.Guid==placed && !plan.Any(o=>o.Existing==block))
            {
                int index=plan.FindIndex(o=>o.Block.Guid==placed && o.Existing==null);
                if(index>=0 && block.BuildProgress<1)plan[index]=new(block.Definition,block);
            }
            placed=default;
            Publish(status);
        }
        // Manual withdrawals also count. Count only increases since the previous reading.
        if(plan.Count!=0 && Hooks.ReadOccupiedSeat()==null && client?.SessionComponents
            .TryGet<Keen.Game2.Client.WorldObjects.Items.LocalInventorySessionComponent>() is {CurrentInventory:{} bag, InventoryEntity:{} owner}
            && owner.TryGet<CharacterComponent>()!=null && bag.Inventories.Count==1)
        {
            bool changed=false;
            foreach(var pair in Needs(plan))
            {
                double total=(double)bag.Inventories[0].CountItem(pair.Value.Item);
                double before=reserved.GetValueOrDefault(pair.Key);
                if(total>before){ Credit(plan,pair.Key,total-before);changed=true; }
                reserved[pair.Key]=total;
            }
            if(changed)Publish(plan.Count==0?"All requested parts collected.":"Inventory updated");
        }
        if(plan.Any(o=>o.Existing!=null))
        {
            plan.RemoveAll(o=>o.Existing!=null && (o.Existing.Entity.Scene!=client?.Scene || o.Existing.BuildProgress>=1));
            Publish("Tracking construction");
        }
    }
}
