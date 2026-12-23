#if SE2_PLAYTEST
using Keen.Game2.Game.SessionComponents;
using Keen.Game2.Simulation.RuntimeSystems;
using Keen.Game2.Simulation.RuntimeSystems.CoreScenes;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Utils;

namespace SE2Core;

internal static class Sessions
{
    public static Session? Client { get; private set; }
    public static Session? Server { get; private set; }
    private sealed class World { internal readonly Guid Id=Guid.NewGuid(); }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Session,World> worlds=new();
    internal static Guid WorldKey(Guid world) => world==Guid.Empty && Client is { } client
        ? worlds.GetValue(client,static _=>new()).Id : world;

    public static void Refresh()
    {
        Session? client = null;
        Session? server = null;
        var engine = Singleton<VRageCore>.Instance.Engine;
        if (engine?.Scene?.UserObject is GameCoreScene core)
        {
            Read(engine);
            foreach (var entity in core.Entities)
            {
                if (client != null && server != null) break;
                if (!ReferenceEquals(entity, engine)) Read(entity);
            }
        }

        if (!ReferenceEquals(client, Client))
            Log.Write(client == null ? "Client session gone." : "Client session attached.");
        if (!ReferenceEquals(server, Server))
            Log.Write(server == null ? "No local authoritative server session." : "Server session attached.");
        Client = client;
        Server = server;

        void Read(Entity owner)
        {
            foreach (var component in owner.Components)
            {
                if (client == null && component is IGameClientOwner clientOwner)
                    client = clientOwner.GameClient?.CoreEntity.TryGet<WorldSessionComponent>()?.OwnedSession;
                if (server == null && component is IGameServerOwner serverOwner)
                    server = serverOwner.GameServer?.CoreEntity.TryGet<WorldSessionComponent>()?.OwnedSession;
                if (client != null && server != null) break;
            }
        }
    }
}
#endif
