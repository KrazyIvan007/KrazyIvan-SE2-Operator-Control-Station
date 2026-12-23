#if SE2_PLAYTEST
using System.Runtime.CompilerServices;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Factions;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Characters.Damage;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using SE2Core;
using Keen.VRage.Library.Mathematics;

namespace SE2DamageMfd.Game;

internal static partial class Hooks
{
    // Ephemeral character handles keep platform and save identifiers out of the radar file.
    private sealed class FpsTrack
    {
        private static long sequence;
        internal long Number { get; } = Interlocked.Increment(ref sequence);
    }
    private static readonly ConditionalWeakTable<Entity, FpsTrack> fpsTracks = new();
    private sealed record FpsPlayer(long Id, string Name, GroundStaticPoint Position);

    // Read replicated characters and membership together on the game thread. Never use the
    // host's server entity list or fall back to unfiltered contacts while joining/loading.
    private static FpsPlayer[] CaptureFpsPlayers(Vector3D origin, int range, Func<Vector3D, GroundStaticPoint> project)
    {
        try
        {
            var client = Sessions.Client;
            if (client == null || client.IsUnloading) return [];
            var players = client.SessionComponents.TryGet<ClientPlayersSessionComponent>();
            var factions = client.SessionComponents.TryGet<FactionsSessionComponent>();
            if (players == null || factions == null) return [];
            var local = players.LocalPlayerIdentity;
            if (!local.IsValid()) return [];
            var faction = factions.TryGetFactionOf(local);
            if (faction == null || !faction.HasMember(local)) return [];
            Dictionary<IdentityId, FpsPlayer>? contacts = null;
            foreach (var entity in client.GetEntitiesOfType<CharacterComponent>())
            {
                if (entity.AsInterface<IOwnerProvider>()?.Owner is not { } owner ||
                    !owner.IsValid() || local.Equals(owner) || !players.IsPlayerIdentity(owner) ||
                    !faction.HasMember(owner) || !factions.InSameFaction(local, owner) ||
                    entity.TryGet<CharacterLifeComponent>()?.IsAlive != true ||
                    entity.TryGet<ConnectedStatusComponent>() is { Connected: false }) continue;
                var position = entity.Data.GetWorldTransform().Position;
                double distance2 = (position - origin).LengthSquared();
                if (!double.IsFinite(distance2) || distance2 > range * range) continue;
                var track = fpsTracks.GetValue(entity, static _ => new FpsTrack());
                (contacts ??= [])[owner] = new(track.Number, players.GetPlayerName(owner), project(position));
            }
            return contacts?.Values.ToArray() ?? [];
        }
        catch (Exception)
        {
            // An entity or membership may disappear during teardown. Drop this frame's
            // entire contact set without interrupting geometry or reusing stale identities.
            return [];
        }
    }
}
#endif
