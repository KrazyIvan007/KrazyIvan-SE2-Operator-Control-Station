#if SE2_PLAYTEST
using System.Text.Json;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Factions;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.RuntimeSystems.CoreScenes;
using Keen.Game2.Simulation.RuntimeSystems.Saves;
using Keen.VRage.Core;
using Keen.VRage.Core.Services.Data;
using Keen.VRage.Core.Services.GameSessions;
using Keen.VRage.Core.Services.Networking;
using Keen.VRage.Library.Utils;
using SE2Core;
using Ocs.Notes;

namespace SE2OCS;

internal static class PlaytestNotes
{
    private const byte Channel=174;
    private static long next, nextWarning;
    private static Task<Delivery[]>? work;
    private static FactionPeer? peer;
    internal static string? HostRoom => peer is { } current && current.Host == current.Me ? current.Room : null;
    private static IPeerToPeerSession? connection;
    private static int maxBytes;
    private static NoteFrames frames=new();

    internal static void Tick(long now)
    {
        if (now<next || work is { IsCompleted:false }) return;
        next=now+400;
        try { Poll(now); }
        catch (Exception ex)
        {
            Reset();
            next=now+5000;
            if (now>=nextWarning) { nextWarning=now+30000; Log.Write("Faction notebook unavailable. "+ex.Message); }
        }
    }

    private static void Reset() { peer=null; connection=null; work=null; }

    private static void Poll(long now)
    {
        if (Sessions.Client is not { IsUnloading:false } client ||
            client.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not { } players ||
            (long)players.LocalPlayerIdentity==0) { Reset(); return; }
        var session=Sessions.Server ?? client;
        var world=session.SessionComponents.TryGet<GameSaveInfoSessionComponent>()?.PersistentID ??
            client.SessionComponents.TryGet<GameSaveInfoSessionComponent>()?.PersistentID ?? Guid.Empty;
        var faction=session.SessionComponents.TryGet<FactionsSessionComponent>()?.TryGetFactionOf(players.LocalPlayerIdentity);
        var ids=session.SessionComponents.TryGet<IdentitiesSessionComponent>();
        if (world==Guid.Empty || faction==null || ids==null ||
            ids.TryGetUserOf(players.LocalPlayerIdentity) is not { } self || self.Id==Guid.Empty ||
            Singleton<VRageCore>.Instance.Engine?.Scene?.UserObject is not GameCoreScene scene)
        { Reset();return; }
        IGameSession? game=null;
        foreach (var entity in scene.Entities)
        {
            foreach(var component in entity.Components)
            {
                if(component is not IGameSessionProvider provider) continue;
                var ready=provider.GameSession.GetAwaiter();
                if (ready.IsCompleted) { game=ready.GetResult(); break; }
            }
            if (game!=null) break;
        }
        if(game?.Communication is not { } link || game.Server.Id==Guid.Empty ||
            (game.Server.Id==self.Id)!=(Sessions.Server!=null)) { Reset();return; }
        var users=new Dictionary<Guid,string>();
        foreach (var id in faction.Members)
        {
            if (!ids.IsPlayerIdentity(id) || ids.TryGetUserOf(id) is not { } user || user.Id==Guid.Empty) continue;
            if (game is IServerGameSession server && user.Id!=self.Id && !server.IsMember(user)) continue;
            users[user.Id]=ids.GetPlayerName(id) ?? "Engineer";
        }
        if (!users.ContainsKey(self.Id) || !users.ContainsKey(game.Server.Id)) { Reset();return; }
        string key=$"{world:N}-{(long)faction.Identity}";
        if (!ReferenceEquals(connection,link) || peer==null || peer.Room!=key || peer.Me!=self.Id || peer.Host!=game.Server.Id)
        {
            Reset();
            connection=link;
            frames=new();
            peer=new FactionPeer(key,self.Id,game.Server.Id);
            maxBytes=Math.Min(link.MaxMessageSize,65536);
        }
        if (work!=null)
        {
            var batch=work.GetAwaiter().GetResult();
            work=null;
            foreach (var send in batch)
            {
                if (!users.ContainsKey(send.Recipient) || send.Recipient==self.Id) continue;
                byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(send.Message);
                foreach(var part in NoteFrames.Split(bytes,maxBytes))
                    if(link.SendMessage(new GameServiceUser(send.Recipient),part,Channel,MessageReliability.Reliable,out _)!=SendMessageResult.Success)
                        break;
            }
        }
        var packets=new List<(Guid,byte[])>();
        for(int i=0;i<12 && link.TryReadNextMessage(Channel,out var message);i++)
        {
            try
            {
                var from=message.RemotePeer.Id;
                if ((self.Id==game.Server.Id || from==game.Server.Id) && from!=self.Id && users.ContainsKey(from)
                     && message.MessageLength>0 && message.MessageLength<=maxBytes &&
                     frames.Add(from,message.GetContents(),now) is { } assembled)
                    packets.Add((from,assembled));
            }
            finally { message.Dispose(); }
        }
        var service=peer;
        work=Task.Run(()=>service.Update(now,users,packets));
    }
}
#endif
