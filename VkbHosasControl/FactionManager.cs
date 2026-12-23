using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Ocs.Notes;

namespace VkbHosasControl;

internal sealed partial class MfdCoordinator
{
    private PersonalNotes? factionPage;
    private TabItem? factionTab;
    private long nextNotebookCheck;

    private void SetFactionAvailability(JsonElement? frame)
    {
        // Use the connected plugin's edition, including launches outside OCS.
        // A Play Test player can be between saves or waiting to join a faction.
        bool available = MfdDisplayWindow.Bool(frame, "MultiplayerPlaytest") == true;
        if (factionTab is not { } tab || tab.Tag is bool last && available == last) return;
        tab.Tag = available;
        nextNotebookCheck = 0;
        const string name = "Faction Manager";
        if (available)
        {
            tab.Header = name;
            tab.ClearValue(FrameworkElement.CursorProperty);
            tab.ToolTip = null;
        }
        else
        {
            personalNotes?.UpdateRecipients(null);
            factionPage?.UpdateShared(null);
            if (tab.IsSelected && ItemsControl.ItemsControlFromItemContainer(tab) is TabControl tabs)
                tabs.SelectedIndex = 0;
            var header = new StackPanel();
            header.Children.Add(new TextBlock { Text = name, TextAlignment = TextAlignment.Center, Foreground = Brushes.White });
            header.Children.Add(new TextBlock { Text = "(Coming Soon)", TextAlignment = TextAlignment.Center, Foreground = Brushes.Yellow });
            tab.Header = header;
            tab.Cursor = System.Windows.Input.Cursors.Arrow;
            tab.ToolTip = "Faction Manager is currently available only in Multiplayer Play Test.";
            ToolTipService.SetShowOnDisabled(tab, true);
        }
        System.Windows.Automation.AutomationProperties.SetName(tab, available ? name : name + " (Coming Soon)");
        tab.IsEnabled = available;
    }

    private void RefreshFaction(string world)
    {
        if (factionPage==null || personalNotes==null || Environment.TickCount64<nextNotebookCheck) return;
        nextNotebookCheck=Environment.TickCount64+700;
        var view=CurrentFaction(world);
        personalNotes.UpdateRecipients(view);
        factionPage.UpdateShared(view);
    }

    private FactionView? CurrentFaction(string world)
    {
        FactionView? view=null;
        if (connectedTelemetryProcess is int pid && Guid.TryParse(world,out var save) && save!=Guid.Empty)
        {
            try
            {
                if (File.Exists(ExchangeFiles.View))
                {
                    var state=JsonSerializer.Deserialize<FactionView>(File.ReadAllBytes(ExchangeFiles.View));
                    if (state!=null && state.Pid==pid && Environment.TickCount64-state.Tick is >=0 and <4200 &&
                        state.Room.StartsWith(save.ToString("N")+"-",StringComparison.Ordinal) &&
                        long.TryParse(state.Room.AsSpan(33),out _)) view=state;
                }
            }
            catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return view;
    }
}

internal partial class PersonalNotes
{
    private readonly ComboBox owners=new() { Width=152,DisplayMemberPath="Name",Margin=new Thickness(0,0,5,5) };
    private Button nominate=null!,accept=null!,decline=null!,inbox=null!,reload=null!;
    private readonly TextBlock ownerStatus=new() { TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,5) };
    private bool CanSend => faction is { } state && state.Members.Any(m=>m.Id!=state.Me);
    private static string LocalFolder(FactionView state) => ExchangeFiles.Local(ExchangeFiles.Root,state.Room,state.Me);
    internal void UpdateRecipients(FactionView? view)
    {
        faction=view;
        Share.IsEnabled=editPath!=null && CanSend;
    }

    internal void ConfigureShared()
    {
        shared=true;
        Picker.Children.Clear();
        Picker.Children.Add(new TextBlock { Text="Faction Owner",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,5) });
        Picker.Children.Add(owners);
        Button Action(string label,Action handler)
        {
            var button=new Button { Content=label, Style=(Style)FindResource("Tool") };
            button.Click+=(_,_)=>handler();
            Picker.Children.Add(button);
            return button;
        }
        void Decide(string kind)
        {
            if (faction is not { } state) return;
            var id=kind=="Nominate" ? (owners.SelectedItem as Member)?.Id ?? Guid.Empty : state.Me;
            if (id==Guid.Empty) { Message("Select an online member first.");return; }
            if (Send(state,new(kind,state.Room,id,state.Sheet.Revision,Owner:state.Me)))
                Message("Waiting for confirmation…");
        }
        nominate=Action("Nominate",()=>Decide("Nominate"));
        accept=Action("Accept",()=>Decide("Accept"));
        decline=Action("Decline",()=>Decide("Decline"));
        inbox=Action("Inbox",OpenInbox);
        reload=Action("Reload",()=>
        {
            if (faction==null || dirty && MessageBox.Show(Window.GetWindow(this),
                "Discard this draft and reload the shared notes?","Reload",MessageBoxButton.YesNo,MessageBoxImage.Question,
                MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            dirty=false;
            revision=-1;
            UpdateShared(faction);
        });
        DockPanel.SetDock(ownerStatus,Dock.Top);
        ((DockPanel)Picker.Parent).Children.Insert(1,ownerStatus);
        UpdateShared(null);
    }

    internal void UpdateShared(FactionView? view)
    {
        bool changed=faction?.Room!=view?.Room || faction?.Me!=view?.Me;
        if (changed && !SaveDraft()) { LockEditor(); return; }
        if (changed)
        {
            dirty=false; proposed=null; revision=-1;
            loading=true;
            Editor.Document=new FlowDocument(new Paragraph());
            loading=false;
            owners.ItemsSource=null;
        }
        faction=view;
        nominate.IsEnabled=owners.IsEnabled=inbox.IsEnabled=reload.IsEnabled=Export.IsEnabled=false;
        accept.Visibility=decline.Visibility=Visibility.Collapsed;
        if (view==null)
        {
            LockEditor();
            ownerStatus.Text="Join a Multiplayer Play Test save with OCS and a confirmed faction to use this page.";
            Context.Text="Shared Notes";
            Message("Waiting for the faction connection.");
            return;
        }
        var sheet=view.Sheet;
        string Who(Guid id)=>view.Members.FirstOrDefault(m=>m.Id==id)?.Name ?? "Offline";
        if (owners.ItemsSource is not Member[] options || !options.SequenceEqual(view.Members))
        {
            Guid id=(owners.SelectedItem as Member)?.Id ?? Guid.Empty;
            owners.ItemsSource=view.Members;
            owners.SelectedItem=view.Members.FirstOrDefault(m=>m.Id==id);
        }
        bool initial=sheet.Owner==Guid.Empty;
        nominate.IsEnabled=owners.IsEnabled=(initial ? view.Host : sheet.Owner)==view.Me;
        nominate.Content=initial ? "Designate" : "Transfer";
        if (view.Pending==view.Me) accept.Visibility=decline.Visibility=Visibility.Visible;
        inbox.IsEnabled=reload.IsEnabled=true;
        inbox.Content=$"Inbox ({view.Mail.Length})";
        ownerStatus.Text=(initial ? "The session host designates the first notes owner." : "Owner · "+Who(sheet.Owner))+
            (view.Pending==Guid.Empty ? "" : "   ·   Awaiting acceptance from "+Who(view.Pending));
        Context.Text="Shared Notes  /  Revision "+sheet.Revision+(sheet.Editor.Length>0 ? "   ·   "+sheet.Editor : "");
        if (sheet.Revision!=revision)
        {
            bool confirmed=proposed!=null && proposed.SequenceEqual(sheet.Body);
            if (confirmed && Encode().SequenceEqual(proposed!)) dirty=false;
            proposed=null;
            if (dirty)
            {
                LockEditor();
                Message("Another revision arrived. Export your draft, then reload.",true);
                return;
            }
            try
            {
                loading=true;
                Editor.Document=Document(sheet.Body);
                revision=sheet.Revision;
                Message(confirmed ? "Saved by the notes owner." : "Changes are shared only when you click Save Notes.");
            }
            catch(Exception ex) { LockEditor();Message("Unreadable shared notes. "+ex.Message,true);return; }
            finally { loading=false; }
        }
        Export.IsEnabled=Editor.IsEnabled=true;
        Editor.IsReadOnly=!view.Writable;
        Tools.IsEnabled=Import.IsEnabled=SaveButton.IsEnabled=view.Writable;
        if (!view.Writable) Message("Notes are read-only until owner is online");
        else if(proposed!=null && Environment.TickCount64-sentAt>6500) Message("Save not confirmed. Your draft is still here.",true);
        else if (view.Message.Length!=0) Message(view.Message);
        else if (Status.Text=="Notes are read-only until owner is online") Message("The owner is online. Editing is available.");
    }

    private void LockEditor()
    {
        Editor.IsReadOnly=true;
        Tools.IsEnabled=Import.IsEnabled=SaveButton.IsEnabled=false;
        Export.IsEnabled=dirty;
    }

    internal bool SaveDraft()
    {
        if (!dirty || faction==null) return true;
        try
        {
            var folder=LocalFolder(faction);
            Directory.CreateDirectory(folder);
            var path=Path.Combine(folder,$"draft-{DateTime.UtcNow.Ticks}.rtf");
            NotesLibrary.Write(path,Encode());
            Message("Private draft saved to "+path);
            return true;
        }
        catch(Exception ex) { Message("Draft not saved. "+ex.Message,true);return false; }
    }

    private static FlowDocument Document(byte[] body)
    {
        var document=new FlowDocument(new Paragraph());
        if (body.Length==0) return document;
        if (!FactionExchange.Formatted(body)) throw new InvalidDataException("Expected formatted text.");
        using var reader=new MemoryStream(body,false);
        ReadRtf(document,reader);
        return document;
    }

    private bool Send(FactionView view,Packet command)
    {
        if (faction?.Room!=view.Room || faction.Me!=view.Me || Environment.TickCount64-view.Tick>5000)
        { Message("Check the faction connection before sending.",true); return false; }
        if (command.Body is {Length: > FactionExchange.MaxBytes})
        { Message("Multiplayer notes are limited to 32 KB of formatted text.",true);return false; }
        try
        {
            if (File.Exists(ExchangeFiles.Request) && DateTime.UtcNow-File.GetLastWriteTimeUtc(ExchangeFiles.Request)<TimeSpan.FromSeconds(5))
            { Message("Another request is pending. Please try again.",true);return false; }
            ExchangeFiles.Save(ExchangeFiles.Request,command);
            return true;
        }
        catch(Exception ex) { Message(ex.Message,true);return false; }
    }

    private void ShareCopy(object sender,RoutedEventArgs e)
    {
        if (faction is not { } view || !CanSend || !Flush()) return;
        var body=Encode();
        var people=new ComboBox { ItemsSource=view.Members.Where(m=>m.Id!=view.Me).ToArray(),DisplayMemberPath="Name",
            Margin=new Thickness(0,12,0,12) };
        var dialog=new Window { Owner=Window.GetWindow(this),Title="Share Note",Width=420,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(Brush)FindResource("Shell"),Foreground=Brushes.White };
        var box=new StackPanel {Margin=new Thickness(18)};
        dialog.Content=box;
        box.Children.Add(new TextBlock {Text="Send a copy of "+Context.Text+" to an online faction member. The session host relays the copy.",TextWrapping=TextWrapping.Wrap});
        box.Children.Add(people);
        var send=new Button { Content="Send Copy",IsEnabled=false };
        people.SelectionChanged+=(_,_)=>send.IsEnabled=people.SelectedItem!=null;
        send.Click+=(_,_)=>dialog.DialogResult=true;
        box.Children.Add(send);
        if (dialog.ShowDialog()==true && people.SelectedItem is Member recipient && faction is { } current &&
            current.Room==view.Room && current.Me==view.Me && Send(current,new("Send",view.Room,recipient.Id,Body:body,Owner:view.Me)))
            Message("Copy queued. Check the Faction Manager for delivery status.");
    }

    private void OpenInbox()
    {
        if (faction is not { } view) return;
        var dialog=new Window { Owner=Window.GetWindow(this),Title="Notes Inbox",Width=630,Height=490,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(Brush)FindResource("Shell"),Foreground=Brushes.White };
        var layout=new DockPanel { Margin=new Thickness(16) };
        var messages=new ComboBox { Margin=new Thickness(0,0,0,12) };
        var viewer=new RichTextBox { IsReadOnly=true,IsInactiveSelectionHighlightEnabled=true,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Brushes.White,Foreground=Brushes.Black,Padding=new Thickness(12) };
        var buttons=new WrapPanel { Margin=new Thickness(0,10,0,0) };
        foreach (string name in new[]{"Copy Selection","Copy All","Close"})
        {
            var button=new Button {Content=name,Margin=new Thickness(0,0,8,0)};
            button.Click+=(_,_)=>{if(name=="Close"){dialog.Close();return;} if(name=="Copy All")viewer.SelectAll();viewer.Copy();};
            buttons.Children.Add(button);
        }
        DockPanel.SetDock(messages,Dock.Top); DockPanel.SetDock(buttons,Dock.Bottom);
        layout.Children.Add(messages);layout.Children.Add(buttons);layout.Children.Add(viewer);
        foreach (var file in view.Mail)
        {
            if (Path.GetFileName(file)!=file || !file.StartsWith("mail-")) continue;
            try
            {
                var path=Path.Combine(LocalFolder(view),file);
                if (JsonSerializer.Deserialize<Packet>(File.ReadAllBytes(path)) is {Body: { } body} item && item.Room==view.Room)
                    messages.Items.Add(new ComboBoxItem {Content=$"{item.Author}  ·  {File.GetLastWriteTime(path):g}",Tag=body});
            }
            catch(Exception) { continue; }
        }
        messages.SelectionChanged+=(_,_)=>{
            if(messages.SelectedItem is not ComboBoxItem { Tag:byte[] data }) return;
            try { viewer.Document=Document(data); }
            catch(Exception) { viewer.Document=new FlowDocument(new Paragraph(new Run("Cannot open this note."))); }
        };
        if (messages.Items.Count>0) messages.SelectedIndex=0;
        else viewer.AppendText("No notes received.");
        dialog.Content=layout;
        dialog.ShowDialog();
    }
}
