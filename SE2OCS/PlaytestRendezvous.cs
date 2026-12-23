#if SE2_PLAYTEST
using System.Runtime.CompilerServices;
using Keen.Game2.Client.GameSystems.GPS;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Factions;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Characters.Damage;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;

namespace SE2Core;

internal sealed record FlightMember(Guid Key,string Name,double Metres);

internal static class PlaytestRendezvous
{
    private sealed class Ticket { internal readonly Guid Id=Guid.NewGuid(); }
    private static readonly ConditionalWeakTable<object,Ticket> tickets=new();
    private static Guid Key(object live) => tickets.GetValue(live,static _=>new()).Id;

    internal static bool Seated(CubeBlockComponent seat)
    {
        if (Sessions.Client is not { IsUnloading:false } client || seat.Entity.Scene!=client.Scene ||
            client.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not { LocalPlayerController: { } controller } players ||
            !players.LocalPlayerIdentity.IsValid()) return false;
        foreach (var item in controller.IterateControllables())
            if (item.Entity.TryGet<SeatableComponent>()?.CurrentSeat is { } occupied &&
                (occupied.Entity==seat.Entity || occupied.Parent==seat.Entity) &&
                item.Entity.TryGet<CharacterLifeComponent>()?.IsAlive==true) return true;
        return false;
    }

    // Do not export world coordinates or persistent user identifiers. A key lasts
    // only for this SE2 marker/character. Name matches never authorize a flight.
    internal static FlightMember[] List(CubeBlockComponent seat)
    {
        try
        {
            if (!Seated(seat)) return [];
            var origin=seat.Entity.Data.GetWorldTransform().Position;
            return Visible().Select(m=>new FlightMember(m.Key,m.Name,(m.Point-origin).Length()))
                .Where(m=>double.IsFinite(m.Metres)).OrderBy(m=>m.Name,StringComparer.OrdinalIgnoreCase)
                .ThenBy(m=>m.Key).ToArray();
        }
        catch (Exception) { return []; }
    }

    internal static bool Locate(Guid key,out string name,out Vector3D position)
    {
        name="";
        position=default;
        if (key==Guid.Empty) return false;
        try
        {
            foreach (var target in Visible())
                if (target.Key==key) { name=target.Name; position=target.Point; return true; }
        }
        catch (Exception) { }
        return false;
    }

    private static IEnumerable<(Guid Key,string Name,Vector3D Point)> Visible()
    {
        if (Sessions.Client is not { IsUnloading:false } client ||
            client.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not { } players ||
            client.SessionComponents.TryGet<FactionsSessionComponent>() is not { } factions) yield break;
        var me=players.LocalPlayerIdentity;
        if (!me.IsValid() || factions.TryGetFactionOf(me) is not { } faction || !faction.HasMember(me)) yield break;
        var markers=client.SessionComponents.TryGet<PlayerMarkersClientSessionComponent>();
        var bodies=new Dictionary<IdentityId,Entity>();
        foreach (var entity in client.GetEntitiesOfType<CharacterComponent>())
        {
            if (entity.AsInterface<IOwnerProvider>()?.Owner is not { } owner ||
                me.Equals(owner) || !faction.HasMember(owner)) continue;
            if (!bodies.TryGetValue(owner,out var prior) || prior.TryGet<CharacterLifeComponent>()?.IsAlive!=true)
                bodies[owner]=entity;
        }
        foreach (var id in faction.Members)
        {
            if (!id.IsValid() || me.Equals(id) || !players.IsPlayerIdentity(id) || players.IsNPC(id) ||
                !faction.HasMember(id) || !factions.InSameFaction(me,id)) continue;
            // Distant contacts must already be tracked by the game. Never turn on tracking.
            var marker=markers?.FindTrackedMarker(id);
            bodies.TryGetValue(id,out var body);
            if (body!=null && (body.TryGet<CharacterLifeComponent>()?.IsAlive!=true ||
                body.TryGet<ConnectedStatusComponent>() is { Connected:false })) continue;
            if (marker==null && body==null) continue;
            var position=body!=null ? body.Data.GetWorldTransform().Position : marker!.Position;
            if (!double.IsFinite(position.LengthSquared())) continue;
            var name=players.GetPlayerName(id)?.Trim();
            if (string.IsNullOrWhiteSpace(name)) continue;
            yield return (Key((object?)marker ?? body!),name,position);
        }
    }
}
#endif
