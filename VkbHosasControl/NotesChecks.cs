using System.IO;
using System.Text.Json;
using Ocs.Notes;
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
            void CheckSingle()
            {
                if (faction.IsEnabled || faction.IsSelected || !notesTab.IsEnabled ||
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
        page.UpdateShared(View(third));
    }
}

internal partial class PersonalNotes
{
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
