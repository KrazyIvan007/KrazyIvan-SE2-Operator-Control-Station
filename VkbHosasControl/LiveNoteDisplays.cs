using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Ocs.Lcd;
using Ocs.Notes;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed partial class MfdCoordinator
{
    internal Func<string?>? NotebookFolder;
    private NoteChannel? noteChannel;
    private int notePid;
    private long nextNoteRefresh;
    private readonly Dictionary<NoteSource,(byte[] Rtf,LinkedNotePages Pages)> noteCache = new();

    private static byte[]? ConfirmedSheet(FactionView? view,NoteSource source) =>
        source.Faction && view!=null && view.Host==view.Me && view.Room==source.Book &&
        view.Sheet.Owner!=Guid.Empty && view.Sheet.Body.Length<=FactionExchange.MaxBytes ? view.Sheet.Body : null;

    private void CloseNoteFeed()
    {
        noteChannel?.Dispose();
        noteChannel=null;
        notePid=0;
        noteCache.Clear();
    }

    private void UpdateNoteBoards(JsonElement? frame,bool fresh)
    {
        if (Environment.TickCount64<nextNoteRefresh) return;
        nextNoteRefresh=Environment.TickCount64+600;
        try
        {
            if (!fresh || connectedTelemetryProcess==null) frame=null;
            var list=Member(frame,"NoteBoards");
            var boards=list is {ValueKind:JsonValueKind.Array} ? list.Value.Deserialize<NoteBoard[]>() ?? [] : [];
            var world=String(frame,"WorldId");
            var player=String(Member(frame,"Player"),"Identity");
            if (personalNotes?.IsVisible==true) personalNotes.UpdateNoteLinks(frame,boards,Navigation);
            if (factionPage?.IsVisible==true) factionPage.UpdateNoteLinks(frame,boards,Navigation);
            if (notePid!=connectedTelemetryProcess || boards.Length==0) CloseNoteFeed();
            if (boards.Length==0 || connectedTelemetryProcess is not int pid || player.Length==0) return;
            var notes=new List<NoteText>();
            foreach (var source in boards.Select(b=>b.Source).Distinct())
            {
                if (!source.Valid(world)) continue;
                try
                {
                    byte[]? body;
                    if (source.Faction)
                    {
                        var view=CurrentFaction(world);
                        body=ConfirmedSheet(view,source);
                    }
                    else body=PersonalNotes.SavedNotebook(NotebookFolder?.Invoke(),world,source);
                    if (body==null) continue;
                    if (!noteCache.TryGetValue(source,out var entry) || !entry.Rtf.AsSpan().SequenceEqual(body))
                    noteCache[source]=entry=(body,new LinkedNotePages(body,PersonalNotes.LcdText(body)));
                var sizes=boards.Where(b=>b.Source==source).Select(b=>NoteSize.Fit(b.Width,b.Height));
                notes.Add(entry.Pages.Update(source,sizes,Environment.TickCount64));
                }
                catch (Exception) { /* Keep other notebooks running. An unreadable source stays pending. */ }
            }
            if (notes.Count==0) { CloseNoteFeed(); return; }
            noteChannel ??= new NoteChannel(pid);
            notePid=pid;
            noteChannel.Send(new(world,player,Navigation.RadarProfile,notes.ToArray()));
        }
        catch (Exception)
        {
            CloseNoteFeed();
            personalNotes?.NoteFeedError();
            factionPage?.NoteFeedError();
        }
    }
}

internal partial class PersonalNotes
{
    private sealed record ScreenOption(string Id,string Block,string Label,NoteSource? Linked);
    private MfdNavigation? linkNavigation;
    private string linkContext="",linkWorld="",feedback="",pendingLink="";
    private long linkDeadline;
    private bool linkingAllowed;

    // Resolve the live save by persistent ID, never by displayed name or the
    // notebook currently open in the editor. Do not auto-create a missing file.
    internal static byte[]? SavedNotebook(string? folder,string world,NoteSource source)
    {
        if (folder==null || source.Faction || !source.Valid(world)) return null;
        var library=new NotesLibrary(folder);
        var book=library.Books.SingleOrDefault(b=>b.World==Guid.Parse(world));
        if (book==null || book.Key.ToString("N")!=source.Book) return null;
        var file=new FileInfo(library.FileFor(book));
        return file.Exists && file.Length<=8*1024*1024 ? File.ReadAllBytes(file.FullName) : null;
    }

    internal static string LcdText(byte[] body)
    {
        if (body.Length==0) return "";
        var doc=new FlowDocument();
        var range=new TextRange(doc.ContentStart,doc.ContentEnd);
        using var input=new MemoryStream(body,false);
        range.Load(input,DataFormats.Rtf);
        string text=range.Text.ReplaceLineEndings("\n").Replace("\t","    ").TrimEnd();
        if (text.Length<=NotePacket.Limit) return text;
        const string suffix="\n… [continued in OCS]";
        int end=NotePacket.Limit-suffix.Length;
        if (char.IsHighSurrogate(text[end-1])) end--;
        return text[..end]+suffix;
    }

    private double NotePanelHeight() =>
        (Viewport.ActualWidth<425 ? 635 : Viewport.ActualWidth<620 ? 500 : 380) +
        (LinkOptions.Visibility==Visibility.Visible ? 125 : 0);

    private void ToggleLinks(object sender,RoutedEventArgs e)
    {
        bool open=LinkOptions.Visibility!=Visibility.Visible;
        LinkOptions.Visibility=open ? Visibility.Visible : Visibility.Collapsed;
        NoteLinkToggle.Content=open ? "Hide LCD links" : "Link to LCD…";
        ((DockPanel)Picker.Parent).MinHeight=NotePanelHeight();
        LinkWarning.Text="Anyone who sees this screen can read "+(shared ? "all confirmed faction notes. Drafts stay private." :
            "your current save’s personal notes, including future autosaves.")+" SE2 can save the text. This PC shows your formatting. Other players see the native LCD text.";
        UpdateLinkActions();
    }

    internal void NoteFeedError()
    {
        linkingAllowed=false;
        ChangeLink.IsEnabled=false;
        LinkSummary.Text="LCD updates paused. Waiting for a fresh connection.";
    }

    internal void UpdateNoteLinks(JsonElement? frame,NoteBoard[] boards,MfdNavigation navigation)
    {
        linkNavigation=navigation;
        var report=Member(frame,"CockpitStreams");
        var grid=String(frame,"GridId");
        var current=String(report,"Context");
        var world=String(frame,"WorldId");
        if (linkWorld!=world || linkContext!=current)
        {
            pendingLink=feedback="";
            NoteScreens.SelectedIndex=-1;
            linkWorld=world;
            linkContext=current;
        }
        if (pendingLink.Length>0 && String(report,"CommandId")==pendingLink)
        {
            feedback=String(report,"Message");
            pendingLink="";
        }
        else if (pendingLink.Length>0 && Environment.TickCount64>=linkDeadline)
        {
            feedback="No confirmation from SE2. Check the LCD list before trying again.";
            pendingLink="";
        }
        var own=boards.Where(b=>b.Source.Faction==shared).ToArray();
        bool seated=Bool(frame,"SeatOccupied")==true && current.Length>0 && String(report,"RadarProfile")==navigation.RadarProfile;
        bool client=Bool(frame,"MultiplayerPlaytest")==true && faction is { } session && session.Me!=session.Host;
        linkingAllowed=seated && !client && Bool(report,"Identifying")!=true;
        var choices=new List<ScreenOption>();
        if (seated)
        {
            foreach (var screen in Items(Member(report,"Screens")))
            {
                var id=String(screen,"Id");
                var link=own.FirstOrDefault(b=>b.Grid==grid && b.Screen==id);
                if (String(screen,"Page").Length!=0 && link==null) continue;
                choices.Add(new(id,String(screen,"Block"),String(screen,"Name")+(link==null ? "" : " · Linked"),link?.Source));
            }
        }
        if (NoteScreens.ItemsSource is not List<ScreenOption> existing || !existing.SequenceEqual(choices))
        {
            var old=NoteScreens.SelectedItem as ScreenOption;
            NoteScreens.ItemsSource=choices;
            NoteScreens.SelectedItem=choices.FirstOrDefault(c=>c.Id==old?.Id && c.Block==old.Block);
        }
        var status=own.Length>0 ? string.Join("   ·   ",own.Select(b=>b.Label+" · "+b.Status)) :
            client ? "The Play Test host can link notes to an owned LCD." :
            !seated ? "Sit on the grid to link a screen. Updates continue after you leave." :
            choices.Count==0 ? "No free LCDs on this grid. In Play Test the host must own the grid." :
            "Choose a screen once. OCS keeps it updated while you’re away.";
        LinkSummary.Text=status;
        LinkSummary.ToolTip=status;
        NoteScreens.IsEnabled=linkingAllowed && pendingLink.Length==0 && choices.Count!=0;
        UpdateLinkActions();
    }

    private NoteSource? CurrentSource()
    {
        if (shared)
            return faction is { } room && room.Host==room.Me && room.Sheet.Owner!=Guid.Empty &&
                Environment.TickCount64-room.Tick is >=0 and <4200 ? new(true,room.Room) : null;
        return selected?.Book is { } book && book.Key==live && book.World?.ToString("N")==linkWorld &&
            editPath!=null ? new(false,book.Key.ToString("N")) : null;
    }

    private void SelectedNoteScreen(object sender,SelectionChangedEventArgs e)
    {
        feedback="";
        UpdateLinkActions();
    }

    private void UpdateLinkActions()
    {
        if (ChangeLink==null || LinkFeedback==null) return;
        var option=NoteScreens.SelectedItem as ScreenOption;
        var source=option?.Linked ?? CurrentSource();
        ChangeLink.Content=option?.Linked!=null ? "Unlink LCD" : "Link LCD";
        ChangeLink.IsEnabled=linkingAllowed && pendingLink.Length==0 && option!=null && source?.Valid(linkWorld)==true;
        LinkFeedback.Text=pendingLink.Length>0 ? "Waiting for SE2…" : feedback.Length>0 ? feedback :
            !linkingAllowed ? "Sit at a control seat on the grid to add or remove a link." :
            source==null ? shared ? "The host needs a confirmed faction notebook." : "Choose Current Save to link your notebook." :
            option?.Linked!=null ? "Unlink to restore the previous LCD text." :
            option==null ? "Select an LCD to link." : "Live notes replace this screen’s text until you unlink it.";
    }

    private void ChangeNoteLink(object sender,RoutedEventArgs e)
    {
        if (!ChangeLink.IsEnabled || linkNavigation==null || NoteScreens.SelectedItem is not ScreenOption option) return;
        var source=option.Linked ?? CurrentSource();
        if (source?.Valid(linkWorld)!=true) return;
        try
        {
            if (option.Linked==null && !shared)
            {
                if (!Flush() || editPath==null) return;
                if (!File.Exists(editPath)) NotesLibrary.Write(editPath,Encode());
            }
            pendingLink=linkNavigation.SendCockpitStream(linkContext,option.Id,null,0,block:option.Block,
                expectedProfile:linkNavigation.RadarProfile,notes:source,unlinkNotes:option.Linked!=null);
            linkDeadline=Environment.TickCount64+6000;
        }
        catch (Exception ex) { feedback="Unable to update this link. "+ex.Message; }
        UpdateLinkActions();
    }
}
