using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Core.Game.Data;
using Ocs.Lcd;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static partial class CockpitStreams
{
    private sealed record BoardLink(string Profile,string Player,string Grid,string Screen,string Label,NoteSource Source);
    private sealed class BoardView
    {
        internal string? LastText;
        internal string? Document;
        internal string[] Lines = [];
        internal CockpitStreamText.Viewport Viewport = new();
    }
    private static readonly Dictionary<BoardLink,BoardView> boardViews = new();
    private static NoteBoard[]? noteStatus;
    private static (string World,string Player,string Profile) noteScope;
    private static long nextNote;
    private static WeakReference<object>? lastNoteServer;

    private static string BoardKey(string grid) =>
#if SE2_PLAYTEST
        "notes/pt/"+grid;
#else
        "notes/sp/"+grid;
#endif
    internal static string SurfaceId(CubeBlockComponent block,int index)
    {
        var cell=block.AABB.Min;
        return $"{cell.X},{cell.Y},{cell.Z}/{block.Definition.Guid:N}/{index}";
    }

    private static bool InRoom(NoteSource source)
    {
#if SE2_PLAYTEST
        return !source.Faction || SE2OCS.PlaytestNotes.HostRoom == source.Book;
#else
        return !source.Faction;
#endif
    }

    private static string ApplyNotes(Frame frame,string? profile,string actor,string key,Command command,
        Dictionary<string,Target> surfaces)
    {
        if (frame.SeatOccupied!=true || Sessions.Server==null || frame.WorldId==null || frame.GridId==null ||
            string.IsNullOrWhiteSpace(actor) || !Guid.TryParseExact(profile,"N",out _) || profile!=command.ExpectedProfile ||
            command.Screen is not { } id || !surfaces.TryGetValue(id,out var target) || target.Block!=command.Block ||
            command.Notes is not { } source || !source.Valid(frame.WorldId) || NativeLcdImages.Identifying)
            return "Select a current LCD while seated on its grid.";
        var all=new Dictionary<string,Dictionary<string,Assignment>>(saved!);
        var displays=new Dictionary<string,Assignment>(all.GetValueOrDefault(key) ?? []);
        var old=displays.GetValueOrDefault(id);
        var state=target.Lcd.GetSurfaceState(target.Surface);
        if (command.UnlinkNotes)
        {
            if (old?.Notes is not { } link || link.Profile!=profile || link.Player!=actor || link.Source!=source)
                return "That notebook link changed. Select the LCD again.";
            displays.Remove(id);
        }
        else
        {
            if (!InRoom(source)) return "A confirmed faction notebook on the Play Test host is required.";
            // Check other seats on this grid as well as pilot-specific radar streams.
            if (old!=null || all.Any(pair=>pair.Key!=key && pair.Value.ContainsKey(id) &&
                (pair.Key.Contains("/"+frame.GridId+"/",StringComparison.Ordinal) ||
                 pair.Key.EndsWith("/"+frame.GridId,StringComparison.Ordinal))) || IsRadarMarker(state.Text ?? ""))
                return "An LCD stream already uses that screen. Stop it before linking notes.";
            var link=new BoardLink(profile!,actor,frame.GridId,id,frame.Ship+" · "+target.Name,source);
            displays[id]=new(source.Title,state.Text,state.Content,Notes:link);
        }
        if (displays.Count==0) all.Remove(key);
        else all[key]=displays;
        SaveStreams(all);
        saved=all;
        nextNote=0;
        if (old?.Notes is { } prior)
        {
            boardViews.Remove(prior,out var previous);
            NativeLcdImages.DropNotePage(target.Lcd,target.Surface);
            if (!OwnText(state.Text,state.Content,prior.Source,previous))
                return "Unlinked. Kept the newer LCD edit.";
            SetDisplay(target,old.OriginalText ?? "",old.OriginalContent);
            return "Unlinked and restored the previous display.";
        }
        var marker=CockpitStreamText.Heading(source.Title)+"\nWaiting for OCS";
        SetDisplay(target,marker,LcdPanelContent.TextAndImage);
        return "Linked "+source.Title+" to "+target.Name+".";
    }

    private static bool OwnText(string? text,LcdPanelContent content,NoteSource source,BoardView? view) =>
        content==LcdPanelContent.TextAndImage && text!=null &&
        text.StartsWith(CockpitStreamText.Heading(source.Title),StringComparison.Ordinal) &&
        (view?.LastText==null || text==view.LastText);

    internal static NoteBoard[]? RefreshNotes(Frame frame,string? profile)
    {
        if (Sessions.Server is not { IsUnloading:false } server || frame.WorldId is not { } world ||
            frame.Player?.Identity is not {Length:>0} player || !Guid.TryParseExact(profile,"N",out _))
        {
            noteScope=default;
            NativeLcdImages.ClearNotePages();
            boardViews.Clear();
            return noteStatus=null;
        }
        var scope=(world,player,profile!);
        if (scope!=noteScope || lastNoteServer==null || !lastNoteServer.TryGetTarget(out var previous) ||
            !ReferenceEquals(previous,server))
        {
            // Reloading a save can restore an earlier scroll position, even
            // when the same character and grid IDs survived the restart.
            lastNoteServer=new(server);
            noteScope=scope;
            NativeLcdImages.ClearNotePages();
            boardViews.Clear();
            noteStatus=null;
            nextNote=0;
        }
        long now=Environment.TickCount64;
        if (now<nextNote || NativeLcdImages.Identifying) return noteStatus;
        nextNote=now+1000;
        saved ??= Load();
        string prefix=BoardKey(world+"/");
        var boards=new Dictionary<(string Grid,string Screen),NoteBoard>();
        foreach (var (key,entries) in saved)
        {
            if (!key.StartsWith(prefix,StringComparison.Ordinal)) continue;
            foreach (var (screen,entry) in entries)
            {
                if (entry.Notes is not { } link || link.Player!=player || link.Profile!=profile ||
                    key!=BoardKey(link.Grid) || !link.Source.Valid(world)) continue;
                boards[(link.Grid,screen)]=new(link.Grid,screen,link.Label,link.Source,
                    InRoom(link.Source) ? "Waiting for grid" : "Waiting for faction");
            }
        }
        if (boards.Count==0)
        {
            NativeLcdImages.ClearNotePages();
            return noteStatus=null;
        }
        var packet=NoteChannel.Receive(Environment.ProcessId);
        var pages = new List<NativeLcdImages.LinkedPage>();
        // Use the host's LCD index. No client render radius, position, active
        // camera, selected cockpit or desktop MFD is needed after linking.
        foreach (var entity in server.GetEntitiesOfType<LcdMultiPanelComponent>())
        {
            if (entity.TryGet<CubeBlockComponent>() is not { } block ||
                entity.TryGet<LcdMultiPanelComponent>() is not { } lcd) continue;
            string grid=$"{world}/{GridHelper.GetGridId(block.Grid.Data)}";
            if (!saved.TryGetValue(BoardKey(grid),out var entries)) continue;
            for (int i=0;i<lcd.SurfaceCount;i++)
            {
                var id=SurfaceId(block,i);
                if (!boards.TryGetValue((grid,id),out var board) || entries[id].Notes is not { } link ||
                    !InRoom(link.Source)) continue;
                string status;
                try
                {
#if SE2_PLAYTEST
                    if (!MayPublish(block)) status="Permission lost";
                    else
#endif
                    if (packet?.Read(world,player,profile!,link.Source) is not { } text) status="Waiting for notes";
                    else
                    {
                        status=WriteBoard(link,lcd,i,text,now);
                        if (status=="Live")
                        {
                            var size=lcd.Definition.Surfaces[i].Resolution;
                            bool swap=(int)lcd.GetSurfaceState(i).Orientation is 1 or 3;
                            int width=swap ? size.Y : size.X, height=swap ? size.X : size.Y;
                            board=board with {Width=width,Height=height};
                            if (packet.ReadPage(world,player,profile!,link.Source,NoteSize.Fit(width,height)) is { } page)
                                pages.Add(new(grid,id,lcd,i,boardViews[link].LastText!,page));
                        }
                    }
                }
                catch (Exception) { status="LCD unavailable"; }
                boards[(grid,id)]=board with {Status=status};
            }
        }
        NativeLcdImages.SyncNotePages(world,pages);
        return noteStatus=boards.Values.ToArray();
    }

    private static string WriteBoard(BoardLink link,LcdMultiPanelComponent lcd,int index,string text,long now)
    {
        if (!boardViews.TryGetValue(link,out var view)) boardViews[link]=view=new();
        var state=lcd.GetSurfaceState(index);
        if (!OwnText(state.Text,state.Content,link.Source,view)) return "LCD changed · relink";
        if (view.Document!=text)
        {
            view.Document=text;
            view.Lines=text.Length==0 ? [""] : text.Split('\n');
            view.Viewport=new();
        }
        var size=lcd.Definition.Surfaces[index].Resolution;
        bool rotated=(int)state.Orientation is 1 or 3;
        double padding=Math.Max(0,state.Padding)*2, font=Math.Max(1,state.FontSize);
        int rows=Math.Clamp((int)(((rotated ? size.X : size.Y)-padding)/(font*1.55))-2,1,40);
        int cols=Math.Clamp((int)(((rotated ? size.Y : size.X)-padding)/(font*.9)),4,100);
        var output=view.Viewport.Render(link.Source.Title,view.Lines,rows,cols,now);
        if (state.Text!=output)
        {
            state.Text=output;
            lcd.SetSurfaceState(index,state);
            if (lcd.GetSurfaceState(index).Text!=output) return "Waiting for LCD";
        }
        view.LastText=output;
        return "Live";
    }
}
