using System.IO;
using System.Text.Json;
using Ocs.Notes;
using Ocs.Toolbars;
using Ocs.Lcd;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VkbHosasControl;

internal sealed partial class MfdCoordinator
{
    internal static void CheckNotes(string screenshot)
    {
        using var tool = new MfdCoordinator();
        var root = Directory.CreateTempSubdirectory("OCS-Check-Notes-");
        CheckToolbarStates(root.FullName);
        var tabs = tool.BuildPlayerPages(root.FullName);
        var w = new Window { Width=940,Height=640,Title="SE2OCS Player Management",Content=tabs,
            Left=-3200,Top=20,ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual };
        try
        {
            w.Show();
            tool.RenderJournal(null,"","");
            var single = JsonSerializer.SerializeToElement(new { MultiplayerPlaytest = false });
            var playtest = JsonSerializer.SerializeToElement(new { MultiplayerPlaytest = true });
            var faction = tool.factionTab!;
            var notesTab = tabs.Items.OfType<TabItem>().Single(t=>Equals(t.Header,"Personal Notes"));
            if (MfdDisplayWindow.Pages.Contains("GPS") || tool.gpsTab == null)
                throw new InvalidDataException("GPS must be accessible from Player Management.");
            tool.gpsTab.IsSelected=true;
            w.UpdateLayout();
            tool.playerGps!.Refresh(JsonSerializer.SerializeToElement(new { Gps=new {
                WorldId="12345678901234567890123456789012", CanEdit=true,
                Points=new[]{new { Id="10", Name="Land Build", Sector="Kemik", Visible=true, Editable=true, X=1,Y=2,Z=3 }}
            }}),true);
            Render("player-gps");
            tabs.Items.OfType<TabItem>().Single(t=>Equals(t.Header,"Toolbar States")).IsSelected=true;
            var page = tool.toolbarStates!;
            page.Refresh(42, Guid.NewGuid().ToString(), false);
            page.PreviewCurrent(ToolbarDraft.Blank(null));
            var actions = page.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>());
            var apply = actions.Single(b => Equals(b.Content, "Load Toolbar State"));
            if (!apply.IsEnabled) throw new InvalidDataException("The toolbar state was not available.");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render("toolbar-states");
            ToolbarCustomizer.Check(root.FullName,screenshot,w);
            page.Refresh(null, null, false);
            if (apply.IsEnabled || actions.Any(b => b.IsVisible && Equals(b.Content, "Back Up and Load")))
                throw new InvalidDataException("A disconnected session retained toolbar controls.");
            void CheckSingle()
            {
                if (tabs.Items[tabs.Items.Count - 1] != faction || faction.IsEnabled || faction.IsSelected || !notesTab.IsEnabled ||
                    faction.Header is not StackPanel header || !header.Children.OfType<TextBlock>()
                        .Any(t => t.Text == "(Coming Soon)" && t.Foreground == Brushes.Yellow))
                    throw new InvalidDataException("Single Player faction availability is incorrect.");
            }
            CheckSingle();
            tool.SetFactionAvailability(playtest);
            if (!faction.IsEnabled || !Equals(faction.Header, "Faction Manager"))
                throw new InvalidDataException("Play Test faction tab unavailable.");
            for (int i=0; i<tabs.Items.Count; i++)
            {
                tabs.SelectedIndex=i;
                w.UpdateLayout();
                if (!((FrameworkElement)tabs.SelectedContent).IsVisible) throw new InvalidDataException("Missing Player page.");
            }
            CheckExchange(root.FullName,tool.factionPage!);
            Render("faction");
            tool.SetFactionAvailability(single);
            CheckSingle();
            notesTab.IsSelected=true;
            tool.personalNotes!.CheckBooks(root.FullName);
            Render("notes");
            tool.CheckLiveBoards(root.FullName,()=>Render("live-notes"));
            CheckFormattedLcd(screenshot);
            tool.SetFactionAvailability(playtest);
            if (!faction.IsEnabled || !notesTab.IsSelected) throw new InvalidDataException("Play Test reconnect failed.");
            tool.SetFactionAvailability(null);
            CheckSingle();
            void Render(string label)
            {
                w.UpdateLayout();
                var image=new RenderTargetBitmap(940,640,96,96,PixelFormats.Pbgra32);
                image.Render(w);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var stream=File.Create(screenshot+"."+label+".png");
                encoder.Save(stream);
            }
        }
        finally
        {
            w.Close();
            root.Delete(true);
        }
    }

    private static void CheckToolbarStates(string root)
    {
        ToolbarSlot Block(string label) => new("Kind", [Guid.NewGuid()], Guid.NewGuid(), label);
        var empty = new ToolbarSlot("Empty", [], null, "Empty");
        var light = new ToolbarLayout([
            [Block("Light Armor Block"),Block("Light Armor Slope"),Block("Light Armor Corner"),empty,empty,
                Block("Light Armor Panel"),empty,empty,empty],
            [Block("Heavy Armor Block"),Block("Heavy Armor Slope"),empty,empty,empty,empty,empty,empty,empty],
            [new("Tool",[Guid.NewGuid()],null,"Welder"),empty,empty,empty,empty,empty,empty,empty,empty]]);
        var other = new ToolbarLayout(light.Pages.Reverse().ToArray());
        var lib = new ToolbarLibrary(root);
        lib.Store("Ship maintenance", other);
        lib.Store("Station builder", light);
        lib.Store(ToolbarLibrary.Previous, other, true);
        var stored = new ToolbarLibrary(root).Read();
        if (stored.Length != 3 || !stored[0].Layout.Matches(light) || !stored[2].Backup ||
            !stored[2].Layout.Matches(other) || light.Changes(other).Count() != 8 ||
            light.Pages[0][0].Variant != stored[0].Layout.Pages[0][0].Variant)
            throw new InvalidDataException("Toolbar page order, variants, blanks or recovery copy changed.");
        var session = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var request = new ToolbarRequest(Guid.NewGuid(),session,now,"Apply",other,light);
        var path = ToolbarFiles.Inbox(root,42);
        ToolbarFiles.Write(path,request);
        var read = ToolbarFiles.Read<ToolbarRequest>(path);
        if (!read.Current(session,now) || read.Current(Guid.NewGuid(),now) || read.Current(session,now.AddSeconds(11)) ||
            (read with { Desired=new ToolbarLayout([light.Pages[0]]) }).Current(session,now) ||
            !read.Expected!.Matches(other) || !read.Desired!.Matches(light))
            throw new InvalidDataException("Stale or invalid toolbar request passed validation.");
        lib.Store("Temp",light);
        lib.Store("temp",other);
        if (lib.Read().Length!=4 || !lib.Read()[0].Layout.Matches(other)) throw new InvalidDataException("Toolbar replace failed.");
        lib.Delete("TEMP");
        if (lib.Read().Length!=3) throw new InvalidDataException("Toolbar deletion failed.");

        if (!new[]{0x84,0x21,0xA1,0x200,0x201,0x204,0x20A,0x20E}.All(MfdMouseGuard.IsMouseMessage) ||
            new[]{0x100,0x101,0x215,0x2A3}.Any(MfdMouseGuard.IsMouseMessage) ||
            MfdMouseGuard.BlockedResult(0x21) != 4 || MfdMouseGuard.BlockedResult(0x84) != -1)
            throw new InvalidDataException("Game focus must suppress MFD activation, clicks and scrolling only.");
    }

    private static void CheckFormattedLcd(string screenshot)
    {
        // Build a mixed-style document using the real notebook RTF path.
        var heading=new Paragraph(new Run("SCOUT 01") { FontFamily=new FontFamily("Georgia"), FontSize=30,
            Foreground=Brushes.Teal, FontWeight=FontWeights.Bold }) { TextAlignment=TextAlignment.Center };
        var doc=new FlowDocument(heading) {FontFamily=new FontFamily("Segoe UI"),FontSize=17,
            Foreground=new SolidColorBrush(Color.FromRgb(23,42,64))};
        var message=new Paragraph(new Bold(new Run("Before departure")));
        message.Inlines.Add(new Italic(new Run("   ·   Shift 02")));
        doc.Blocks.Add(message);
        var list=new System.Windows.Documents.List {MarkerStyle=TextMarkerStyle.Decimal};
        list.ListItems.Add(new ListItem(new Paragraph(new Underline(new Run("Verify oxygen levels.")))));
        list.ListItems.Add(new ListItem(new Paragraph(new Run("Inspect the docking connector.") { Foreground=Brushes.DarkRed })));
        doc.Blocks.Add(list);
        var source=new NoteSource(false,Guid.NewGuid().ToString("N"));
        using var buffer=new MemoryStream();
        new TextRange(doc.ContentStart,doc.ContentEnd).Save(buffer,DataFormats.Rtf);
        var body=buffer.ToArray();
        var size=NoteSize.Fit(512,256);
        var sheet=new LinkedNotePages(body,PersonalNotes.LcdText(body));
        var page=sheet.Update(source,[size,size],0).Pages?.Single();
        if (page==null || !page.Valid() || page.Ink.Length==0)
            throw new InvalidDataException("Missing formatted note page.");
        var map=new int[page.Columns*page.Rows];
        Array.Fill(map,NotePage.Paper);
        for (int i=0;i<page.Ink.Length;i+=NotePage.Stride)
        {
            int rgb=(page.Ink[i+8]<<16)|(page.Ink[i+9]<<8)|page.Ink[i+10];
            for (int y=page.Word(i+2);y<page.Word(i+2)+page.Word(i+6);y++)
                Array.Fill(map,rgb,y*page.Columns+page.Word(i),page.Word(i+4));
        }
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(page.Columns,page.Rows,96,96,
            PixelFormats.Bgr32,null,map,page.Columns*4)));
        using var file=File.Create(screenshot+".linked-page.png");
        png.Save(file);
        if (!map.Contains(0x008080) || !map.Contains(0x8b0000) ||
            (page with {Ink=[255,0,0]}).Valid()) throw new InvalidDataException("Note colors or run bounds lost.");
    }

    private void CheckLiveBoards(string root,Action render)
    {
        var page=personalNotes!;
        var (world,source)=page.TestLink(root,render);
        var board=new NoteBoard(world+"/4","screen","Bridge",source,"Waiting for notes",512,256);
        var profile=Navigation.RadarProfile;
        var pid=Environment.ProcessId;
        connectedTelemetryProcess=pid;
        NotebookFolder=()=>root;
        var away=JsonSerializer.SerializeToElement(new {WorldId=world,SeatOccupied=false,Player=new { Identity="pilot" },
            NoteBoards=new[]{board}});
        void Push()
        {
            nextNoteRefresh=0;
            UpdateNoteBoards(away,true);
        }
        Push();
        var received=NoteChannel.Receive(pid);
        if (received?.Read(world,"pilot",profile,source)?.Contains("landing")!=true ||
            received.Read(world,"other",profile,source)!=null || received.Read(world,"pilot","other",source)!=null ||
            received.Read(world,"pilot",profile,new(true,world+"-4"))!=null)
            throw new InvalidDataException("Off-grid note feed lost its notebook or crossed scopes.");
        var size=NoteSize.Fit(512,256);
        var first=received.ReadPage(world,"pilot",profile,source,size);
        if (first==null || first.Ink.Length==0 || received.ReadPage(world,"other",profile,source,size)!=null ||
            received.ReadPage(world,"pilot",profile,source,new(300,300))!=null)
            throw new InvalidDataException("LCD page missing or outside its linked scope.");
        page.TestAwayStyle();
        Push();
        var styled=NoteChannel.Receive(pid);
        if (styled?.Read(world,"pilot",profile,source)!=received.Read(world,"pilot",profile,source) ||
            styled?.ReadPage(world,"pilot",profile,source,size) is not { } formatted ||
            first.Ink.AsSpan().SequenceEqual(formatted.Ink))
            throw new InvalidDataException("Formatting-only edits did not update linked LCD.");
        page.TestAwayEdit();
        var editor=personalNotes;
        personalNotes=null;
        try { Push(); }
        finally { personalNotes=editor; }
        if (NoteChannel.Receive(pid)?.Read(world,"pilot",profile,source)?.Contains("Refuel")!=true)
            throw new InvalidDataException("Latest notes missing while away.");
        CloseNoteFeed();
        if (NoteChannel.Receive(pid)!=null) throw new InvalidDataException("Note feed remained after disconnect.");
        connectedTelemetryProcess=null;
    }

    private static void CheckExchange(string root,PersonalNotes page)
    {
        var host=Guid.NewGuid();var owner=Guid.NewGuid();var third=Guid.NewGuid();
        var frames=new NoteFrames();
        var doc=new byte[47000];
        new Random(23).NextBytes(doc);
        var chunks=NoteFrames.Split(doc,1024).ToArray();
        Require(frames.Add(host,chunks[1],10)==null && frames.Add(host,new byte[22],10)==null,"Unexpected packet accepted.");
        byte[]? restored=null;
        foreach (var part in chunks) restored=frames.Add(host,part,10);
        Require(restored!=null && restored.SequenceEqual(doc),"Large note framing.");
        string room=Guid.NewGuid().ToString("N")+"-71";
        var users=new Dictionary<Guid,string> { [host]="Host",[owner]="Pilot",[third]="Engineer" };
        string Folder(Guid id)=>Path.Combine(root,id.ToString("N"));
        var peers=users.Keys.ToDictionary(id=>id,id=>new FactionPeer(room,id,host,Folder(id)));
        var queue=new List<(Guid From,Delivery Delivery)>();
        long now=10000;
        void Run(int count=8)
        {
            for(int i=0;i<count;i++)
            {
                now+=400;
                var last=queue;
                queue=[];
                foreach(var id in users.Keys)
                {
                    var input=last.Where(d=>d.Delivery.Recipient==id)
                        .Select(d=>(d.From,JsonSerializer.SerializeToUtf8Bytes(d.Delivery.Message))).ToList();
                    foreach(var message in peers[id].Update(now,users,input)) queue.Add((id,message));
                }
            }
        }
        FactionView View(Guid id)=>JsonSerializer.Deserialize<FactionView>(File.ReadAllBytes(Path.Combine(Folder(id),"current.json")))!;
        void Act(Guid id,string mode,Guid recipient=default,byte[]? body=null,long? rev=null)
        {
            ExchangeFiles.Save(Path.Combine(Folder(id),"command.json"),new Packet(mode,room,recipient,rev??View(id).Sheet.Revision,body,id));
            Run();
        }
        void Require(bool ok,string reason) { if (!ok) throw new InvalidDataException("Faction test failed. "+reason); }
        Run();
        Act(third,"Nominate",third);
        Require(View(host).Pending==Guid.Empty,"Only host should nominate.");
        Act(host,"Nominate",owner);
        Require(View(owner).Pending==owner && View(host).Sheet.Owner==Guid.Empty,"Transfer before acceptance.");
        Act(owner,"Accept");
        Require(View(host).Sheet.Owner==owner && View(third).Writable,"Initial appointment.");
        var body="{\\rtf1\\ansi \\b Station handover\\b0\\par Inspect the docking connectors.\\par Refill the ice bin before departure.}"u8.ToArray();
        Act(third,"Edit",body:body);
        Require(View(host).Sheet.Body.SequenceEqual(body) && View(owner).Sheet.Revision==2,"Edit missing.");
        Act(host,"Edit",body:"{\\rtf1 stale}"u8.ToArray(),rev:1);
        Require(View(owner).Sheet.Revision==2,"Stale edit overwrote notes.");
        Act(host,"Send",third,body);
        Require(View(third).Mail.Length==1 && View(owner).Mail.Length==0,"Inbox delivery.");
        users.Remove(owner);
        Run(14);
        page.UpdateShared(View(third));
        Require(!View(third).Writable && View(third).Sheet.Body.SequenceEqual(body),"Offline read-only cache.");
        Act(third,"Edit",body:"{\\rtf1 rejected}"u8.ToArray());
        users[owner]="Pilot";
        Run();
        Require(View(host).Sheet.Revision==2 && View(third).Writable,"Reconnection.");
        Act(host,"Nominate",third);
        Require(View(third).Pending==Guid.Empty,"Host overrode owner.");
        Act(owner,"Nominate",third);
        Act(third,"Accept");
        Require(View(host).Sheet.Owner==third && View(third).Sheet.Body.SequenceEqual(body),"Transfer lost data.");
        var shared=new NoteSource(true,View(host).Room);
        Require(ConfirmedSheet(View(host),shared)?.SequenceEqual(body)==true &&
            ConfirmedSheet(View(third),shared)==null && ConfirmedSheet(View(host),shared with {Book="other"})==null &&
            PersonalNotes.LcdText(body).Contains("Station handover"),"Wrong shared notes for native LCD.");
        page.UpdateShared(View(third));
    }
}

internal partial class PersonalNotes
{
    internal void TestAwayStyle()
    {
        Editor.SelectAll();
        Apply(TextElement.FontFamilyProperty,new FontFamily("Georgia"));
        Apply(TextElement.FontSizeProperty,26d);
        Apply(TextElement.ForegroundProperty,Brushes.Teal);
        if (!Flush()) throw new InvalidDataException("Could not save style while away.");
    }

    internal void TestAwayEdit()
    {
        Editor.AppendText(" Refuel");
        if (!Flush()) throw new InvalidDataException("Could not save while away.");
    }

    internal (string World,NoteSource Source) TestLink(string root,Action render)
    {
        var id=world;
        var nav=new MfdNavigation(Path.Combine(root,"test"));
        var data=JsonSerializer.SerializeToElement(new {WorldId=id,SeatOccupied=true,GridId=id+"/4",
            CockpitStreams=new { Context="sample", RadarProfile=nav.RadarProfile,
                Screens=new[] {new {Id="screen",Block="bridge",Name="Bridge · Briefing board",Page=""},
                    new {Id="occupied",Block="bridge",Name="Radar",Page="Radar"} }}});
        UpdateNoteLinks(data,[],nav);
        ToggleLinks(this,null!);
        if (ChangeLink.IsEnabled || NoteScreens.Items.Count!=1) throw new InvalidDataException("Unsafe LCD selection.");
        NoteScreens.SelectedIndex=0;
        var source=CurrentSource() ?? throw new InvalidDataException("No active notebook.");
        if (!ChangeLink.IsEnabled || SavedNotebook(root,Guid.NewGuid().ToString("N"),source)!=null)
            throw new InvalidDataException("Unexpected note source.");
        render();
        ChangeNoteLink(this,null!);
        using var sent=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"test.cockpit-command.json")));
        if (sent.RootElement.GetProperty("Notes").Deserialize<NoteSource>()!=source ||
            sent.RootElement.GetProperty("Block").GetString()!="bridge" || sent.RootElement.GetRawText().Contains("landing"))
            throw new InvalidDataException("Wrong link request or plaintext in link command.");
        var live=new NoteBoard(id+"/4","screen","Bridge",source,"Live");
        var linked=JsonSerializer.SerializeToElement(new {WorldId=id,SeatOccupied=true,GridId=id+"/4",
            CockpitStreams=new { Context="sample", RadarProfile=nav.RadarProfile,CommandId=pendingLink,Message="Linked.",
                Screens=new[] {new {Id="screen",Block="bridge",Name="Bridge · Briefing board",Page=source.Title}}}});
        UpdateNoteLinks(linked,[live],nav);
        if (!ChangeLink.IsEnabled || !Equals(ChangeLink.Content,"Unlink LCD")) throw new InvalidDataException("Cannot unlink.");
        UpdateNoteLinks(null,[],nav);
        if (ChangeLink.IsEnabled) throw new InvalidDataException("Link allowed while disconnected.");
        return (id,source);
    }

    internal void CheckBooks(string root)
    {
        var sample=Profile.Blank();
        string a=Guid.NewGuid().ToString("N"), b=Guid.NewGuid().ToString("N");
        void Open(string id) => SetContext(sample,id,id==a ? "Kemik" : id==b ? "Orbital Station" : "",
            "Example profile",()=>root,()=>[(a,"Kemik"),(b,"Orbital Station")]);
        Open(a);
        Contents.Text="Before departure\r\nCheck landing clearance\r\nRestock oxygen bottles\r\nReview the GPS route";
        var first=Editor.Document.Blocks.FirstBlock!;
        Editor.Selection.Select(first.ContentStart,first.ContentEnd);
        Apply(TextElement.FontWeightProperty,FontWeights.Bold);
        Apply(TextElement.ForegroundProperty,Brushes.Teal);
        Apply(TextElement.FontSizeProperty,22d);
        if (first.NextBlock is { } completed)
        {
            Editor.Selection.Select(completed.ContentStart,completed.ContentEnd);
            Decorate(TextDecorations.Strikethrough[0]);
        }
        Editor.CaretPosition=Editor.Document.ContentEnd;
        Flush();
        if (!Editor.IsEnabled || Books.Items.Count!=2) throw new InvalidDataException("No books. "+Status.Text);
        var file=editPath!;
        if (!Flush()) throw new InvalidDataException(Status.Text);
        var before=File.ReadAllBytes(file);
        Open(b);
        if (!string.IsNullOrWhiteSpace(Contents.Text)) throw new InvalidDataException("Wrong notebook after entering save.");
        Open(a);
        Books.SelectedItem=Books.Items.Cast<Choice>().Single(c=>c.Book.World==Guid.Parse(b));
        Open(a);
        if (editPath==file || !string.IsNullOrWhiteSpace(Contents.Text)) throw new InvalidDataException("Manual choice overridden.");
        Contents.Text="Inspect station connectors";
        Editor.SelectAll();
        Apply(TextElement.FontWeightProperty,FontWeights.Bold);
        Apply(TextElement.FontStyleProperty,FontStyles.Italic);
        Apply(TextElement.ForegroundProperty,Brushes.Teal);
        Apply(TextElement.FontSizeProperty,24d);
        Decorate(TextDecorations.Underline[0]);
        Decorate(TextDecorations.Strikethrough[0]);
        EditingCommands.ToggleBullets.Execute(null,Editor);
        GoToCurrent(this,new RoutedEventArgs());
        if (editPath!=file || !File.ReadAllBytes(file).SequenceEqual(before) || !Contents.Text.Contains("landing"))
            throw new InvalidDataException("Saving another notebook changed the active save.");
        Open("");
        Books.SelectedItem=Books.Items.Cast<Choice>().Single(c=>c.Book.World==Guid.Parse(b));
        var start=Editor.Document.ContentStart;
        while (start.GetPointerContext(LogicalDirection.Forward)!=TextPointerContext.Text)
            start=start.GetNextContextPosition(LogicalDirection.Forward)!;
        Editor.Selection.Select(start,start.GetPositionAtOffset(3)!);
        var styles=Editor.Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        if (!Contents.Text.Contains("connectors") || styles?.Count!=2 ||
            !Equals(Editor.Selection.GetPropertyValue(TextElement.FontSizeProperty),24d) ||
            (Editor.Selection.GetPropertyValue(TextElement.ForegroundProperty) as SolidColorBrush)?.Color!=Colors.Teal ||
            !Equals(Editor.Selection.GetPropertyValue(TextElement.FontWeightProperty),FontWeights.Bold) ||
            !Equals(Editor.Selection.GetPropertyValue(TextElement.FontStyleProperty),FontStyles.Italic) ||
            Editor.Document.Blocks.FirstBlock is not System.Windows.Documents.List)
            throw new InvalidDataException($"RTF formatting lost. Decorations {styles?.Count}, text {Contents.Text}, block {Editor.Document.Blocks.FirstBlock}.");
        Decorate(TextDecorations.Strikethrough[0]);
        if (Editor.Selection.GetPropertyValue(Inline.TextDecorationsProperty) is not TextDecorationCollection {Count:1})
            throw new InvalidDataException("Cannot remove a saved strike.");
        Open(a);
        var copy=Encode();
        var target=new FlowDocument(new Paragraph());
        ReadRtf(target,new MemoryStream(copy));
        if (!new TextRange(target.ContentStart,target.ContentEnd).Text.Contains("landing"))
            throw new InvalidDataException("Formatted copy failed.");
    }
}
