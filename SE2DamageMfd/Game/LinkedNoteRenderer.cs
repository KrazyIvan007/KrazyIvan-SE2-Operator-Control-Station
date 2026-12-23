using System.Collections.Concurrent;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render.Lcd;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using Ocs.Lcd;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static partial class NativeLcdImages
{
    internal sealed record LinkedPage(string Grid,string Screen,LcdMultiPanelComponent Board,int Index,
        string Text,NotePage Page);
    private sealed record LocalPage(LcdPanelSurfaceRenderComponent Panel,LinkedPage Link,ResourceHandle White);
    private static readonly ConcurrentDictionary<LcdPanelSurfaceContext,LocalPage> notePages = new();

    // The world keeps the ordinary text and the link's restore state. Only the
    // local renderer receives the formatted page, including on the Play Test host.
    internal static void SyncNotePages(string world,List<LinkedPage> pages)
    {
        if (pages.Count==0 || activeRenderer==null || contracts==null ||
            Sessions.Client is not { IsUnloading:false } client || SolidSprite() is not { } white)
        {
            ClearNotePages();
            return;
        }
        var current=new HashSet<LcdPanelSurfaceContext>();
        try
        {
            // A host's replicated LCD and the authoritative board may be different entities.
            var links=pages.ToDictionary(p=>(p.Grid,p.Screen));
            foreach (var entity in client.GetEntitiesOfType<LcdMultiPanelComponent>())
            {
                if (entity.TryGet<CubeBlockComponent>() is not { } block ||
                    entity.TryGet<LcdPanelSurfaceRenderComponent>() is not { } panel ||
                    Identified(panel) || Surfaces(panel) is not { } screens) continue;
                string grid=$"{world}/{GridHelper.GetGridId(block.Grid.Data)}";
                for (int i=0;i<screens.Length;i++)
                {
                    if (!links.TryGetValue((grid,CockpitStreams.SurfaceId(block,i)),out var link) ||
                        screens[i] is not { } s || !CanDrawPage(s,link)) continue;
                    current.Add(s);
                    bool redraw=!notePages.TryGetValue(s,out var old) || old.Panel!=panel ||
                        old.Link.Text!=link.Text || old.Link.Page.Size!=link.Page.Size ||
                        old.Link.Page.Columns!=link.Page.Columns || old.Link.Page.Rows!=link.Page.Rows ||
                        !old.Link.Page.Ink.AsSpan().SequenceEqual(link.Page.Ink);
                    if (!redraw) continue;
                    notePages[s]=new(panel,link,white);
                    // Formatting edits change no native text, so explicitly repaint.
                    try { Rebuild(panel,s); }
                    catch (Exception) { notePages.TryRemove(s,out _); }
                }
            }
        }
        finally
        {
            foreach (var s in notePages.Keys) if (!current.Contains(s)) RemovePage(s);
        }
    }

    private static bool CanDrawPage(LcdPanelSurfaceContext s,LinkedPage link)
    {
        if (s.SurfaceIndex!=link.Index || !s.RenderTarget.HasValue ||
            s.CurrentMaterialState!=LcdPanelRenderState.CustomRender ||
            s.State.Content!=LcdPanelContent.TextAndImage || s.State.Text!=link.Text) return false;
        var size=s.Definition.Resolution;
        return ((int)s.State.Orientation is 1 or 3 ? NoteSize.Fit(size.Y,size.X) :
            NoteSize.Fit(size.X,size.Y))==link.Page.Size;
    }

    internal static void DropNotePage(LcdMultiPanelComponent board,int index)
    {
        foreach (var (surface,entry) in notePages)
            if (ReferenceEquals(board,entry.Link.Board) && index==entry.Link.Index) RemovePage(surface);
    }

    internal static void ClearNotePages()
    {
        if (notePages.IsEmpty) return;
        foreach (var s in notePages.Keys) RemovePage(s);
    }

    private static void RemovePage(LcdPanelSurfaceContext s)
    {
        if (!notePages.TryRemove(s,out var item) || activeRenderer==null || Identified(item.Panel)) return;
        try
        {
            if (Surfaces(item.Panel) is { } list && (uint)s.SurfaceIndex<list.Length &&
                ReferenceEquals(list[s.SurfaceIndex],s) && s.RenderTarget.HasValue &&
                s.CurrentMaterialState==LcdPanelRenderState.CustomRender) Rebuild(item.Panel,s);
        }
        catch (Exception) { /* A streamed-out panel has no layer to restore. */ }
    }

    // Piggyback on SE2's own repaint. The same batch handles the panel's
    // orientation. No arbitrary fonts, clipboard content or files are loaded here.
    private static bool PaintLinkedNote(IDrawBatch batch,LcdPanelSurfaceContext s)
    {
        if (!notePages.TryGetValue(s,out var item) || Identified(item.Panel) || !CanDrawPage(s,item.Link)) return false;
        try
        {
            var size=s.Definition.Resolution;
            bool swap=(int)s.State.Orientation is 1 or 3;
            int w=swap ? size.Y : size.X, h=swap ? size.X : size.Y;
            var page=item.Link.Page;
            var background=new BoundingBox2(new(0,0),new(w,h));
            batch.DrawImage(item.White,background,new ColorSRGB(250,252,254,255),true,null,null);
            float scale=Math.Min((float)w/page.Size.Width,(float)h/page.Size.Height);
            float dx=(w-page.Size.Width*scale)/2, dy=(h-page.Size.Height*scale)/2;
            float sx=scale*page.Size.Width/page.Columns, sy=scale*page.Size.Height/page.Rows;
            var ink=page.Ink;
            for (int i=0;i<ink.Length;i+=NotePage.Stride)
            {
                int x=page.Word(i), y=page.Word(i+2);
                var box=new BoundingBox2(new(dx+x*sx,dy+y*sy),
                    new(dx+(x+page.Word(i+4))*sx,dy+(y+page.Word(i+6))*sy));
                batch.DrawImage(item.White,box,new ColorSRGB(ink[i+8],ink[i+9],ink[i+10],(byte)255),true,null,null);
            }
            return true;
        }
        catch (Exception)
        {
            notePages.TryRemove(s,out _);
            return false;
        }
    }
}
