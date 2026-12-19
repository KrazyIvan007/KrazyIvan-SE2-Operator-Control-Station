using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ocs.Notes;

namespace VkbHosasControl;

internal partial class PersonalNotes : UserControl
{
    private sealed record Choice(NotesLibrary.Book Book, string Label);
    private readonly DispatcherTimer delay = new() { Interval=TimeSpan.FromMilliseconds(750) };
    private NotesLibrary? library;
    private Profile? profile;
    private string profileName = "", world = "", saveName = "";
    private Func<string>? directory;
    private Func<IEnumerable<(string Id,string? Name)>>? history;
    private Choice? selected;
    private Guid? live;
    private bool updating, loading, dirty, styling;
    private string? editPath;
    private FactionView? faction;
    private bool shared;
    private long revision;
    private byte[]? proposed;
    private long sentAt;
    private readonly string saves;

    internal PersonalNotes(string? saveRoot = null)
    {
        saves = saveRoot ?? NotesLibrary.SaveRoot;
        InitializeComponent();
        Viewport.SizeChanged += (_,_) => ((DockPanel)Picker.Parent).MinHeight =
            Viewport.ActualWidth < 425 ? 625 : Viewport.ActualWidth < 620 ? 490 : 375;
        Import.IsEnabled = Export.IsEnabled = Tools.IsEnabled = Editor.IsEnabled = Current.IsEnabled = SaveButton.IsEnabled = false;
        FontsList.ItemsSource = Fonts.SystemFontFamilies.Select(f=>f.Source).Order().ToList();
        Sizes.ItemsSource = new[]{8,9,10,11,12,14,16,18,20,22,24,28,32,36,48,64,72};
        foreach (var (name,brush) in new (string,Brush)[] {
            ("Ink",new SolidColorBrush(Color.FromRgb(23,42,64))),("Black",Brushes.Black),("Gray",Brushes.DimGray),
            ("Red",Brushes.Crimson),("Orange",Brushes.OrangeRed),("Gold",Brushes.DarkGoldenrod),("Green",Brushes.ForestGreen),
            ("Teal",Brushes.Teal),("Blue",Brushes.RoyalBlue),("Navy",Brushes.Navy),("Purple",Brushes.Purple),("Pink",Brushes.DeepPink)})
        {
            var row = new StackPanel { Orientation=Orientation.Horizontal };
            row.Children.Add(new Border { Width=14, Height=14, Background=brush, Margin=new Thickness(0,0,6,0) });
            row.Children.Add(new TextBlock { Text=name });
            ColorsList.Items.Add(new ComboBoxItem { Content=row, Tag=brush });
        }
        FontsList.SelectionChanged += (_,_) => { if (FontsList.SelectedItem is string face) Apply(TextElement.FontFamilyProperty,new FontFamily(face)); };
        Sizes.SelectionChanged += (_,_) => { if (Sizes.SelectedItem is int points) Apply(TextElement.FontSizeProperty,points*96d/72); };
        ColorsList.SelectionChanged += (_,_) => { if (ColorsList.SelectedItem is ComboBoxItem item) Apply(TextElement.ForegroundProperty,item.Tag); };
        void Tool(Button button,RoutedCommand command)
        {
            button.Command = command;
            button.CommandTarget = Editor;
        }
        Tool(Bold,EditingCommands.ToggleBold);
        Tool(Italic,EditingCommands.ToggleItalic);
        Underline.Click += (_,_) => Decorate(TextDecorations.Underline[0]);
        Strike.Click += (_,_) => Decorate(TextDecorations.Strikethrough[0]);
        Tool(Bullets,EditingCommands.ToggleBullets);
        Tool(Numbers,EditingCommands.ToggleNumbering);
        Tool(Indent,EditingCommands.IncreaseIndentation);
        Tool(Outdent,EditingCommands.DecreaseIndentation);
        Tool(LeftAlign,EditingCommands.AlignLeft);
        Tool(RightAlign,EditingCommands.AlignRight);
        Tool(CenterAlign,EditingCommands.AlignCenter);
        Tool(Undo,ApplicationCommands.Undo);
        Tool(Redo,ApplicationCommands.Redo);
        Tool(Copy,ApplicationCommands.Copy);
        Tool(Paste,ApplicationCommands.Paste);
        Editor.SelectionChanged += (_,_) => ReflectStyle();
        Editor.TextChanged += (_,_) =>
        {
            if (!loading && shared && !Editor.IsReadOnly) { dirty=true; Message("Draft · Save Notes to share changes"); }
            if (loading || editPath == null) return;
            dirty=true;
            Message("Unsaved changes");
            delay.Stop();
            delay.Start();
            ReflectStyle();
        };
        Editor.PreviewKeyDown += (_,e) =>
        {
            if (e.Key==Key.S && Keyboard.Modifiers==ModifierKeys.Control) { e.Handled=true; SaveNow(this,e); }
        };
        delay.Tick += (_,_) => Flush();
    }

    private void Apply(DependencyProperty property,object value)
    {
        if (styling || loading || !Editor.IsEnabled) return;
        Editor.Focus();
        Editor.Selection.ApplyPropertyValue(property,value);
        ReflectStyle();
    }

    private void Decorate(TextDecoration item)
    {
        var flags = (Editor.Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection)?.Clone()
            ?? new TextDecorationCollection();
        var match = flags.FirstOrDefault(d=>d.Location==item.Location);
        if (match==null) flags.Add(item); else flags.Remove(match);
        Apply(Inline.TextDecorationsProperty,flags);
    }

    private void ReflectStyle()
    {
        if (loading || styling) return;
        styling=true;
        try
        {
            object Get(DependencyProperty key) => Editor.Selection.GetPropertyValue(key);
            FontsList.SelectedItem=(Get(TextElement.FontFamilyProperty) as FontFamily)?.Source;
            Sizes.SelectedItem=Get(TextElement.FontSizeProperty) is double size ? (int)Math.Round(size*72/96) : null;
            var color=(Get(TextElement.ForegroundProperty) as SolidColorBrush)?.Color;
            ColorsList.SelectedItem=ColorsList.Items.Cast<ComboBoxItem>().FirstOrDefault(i=>((SolidColorBrush)i.Tag).Color==color);
            void Mark(Button button,bool on)
            {
                if (on) button.Background = new SolidColorBrush(Color.FromRgb(32,104,137));
                else button.ClearValue(BackgroundProperty);
            }
            Mark(Bold,Equals(Get(TextElement.FontWeightProperty),FontWeights.Bold));
            Mark(Italic,Equals(Get(TextElement.FontStyleProperty),FontStyles.Italic));
            var flags=Get(Inline.TextDecorationsProperty) as TextDecorationCollection;
            Mark(Strike,flags?.Any(d=>d.Location==TextDecorationLocation.Strikethrough)==true);
            Mark(Underline,flags?.Any(d=>d.Location==TextDecorationLocation.Underline)==true);
        }
        finally { styling=false; }
    }

    internal void SetContext(Profile active,string id,string name,string label,Func<string> folder,
        Func<IEnumerable<(string Id,string? Name)>> known)
    {
        if (profile == active && id == world && saveName == name && label == profileName) return;
        bool changedProfile = profile != active || label != profileName;
        bool enterWorld = id.Length > 0 && world != id;
        if (!Flush()) return;
        profile=active;
        profileName=label;
        directory=folder;
        history=known;
        world=id;
        saveName=name;
        if (changedProfile) { library=null; selected=null; LoadBook(null); }
        Rebuild(changedProfile || enterWorld);
    }

    private void Rebuild(bool follow)
    {
        if (directory == null || history == null || !Flush()) return;
        try
        {
            library ??= new NotesLibrary(directory());
            library.Discover(saves);
            foreach (var (id,name) in history().OrderByDescending(h=>!string.IsNullOrEmpty(h.Name)))
                if (!string.IsNullOrWhiteSpace(name)) library.Connect(id,name);
            live=library.Connect(world,saveName)?.Key;
            library.SaveIndex();
            Current.IsEnabled=live.HasValue;
            var books=library.Books.ToArray();
            var choices=books.Select(b=>new Choice(b,b.Name+
                (books.Count(other=>other.Name==b.Name)>1 ? " · "+b.Key.ToString("N")[..6] : "")+
                (b.Key==live ? "  (current)" : ""))).ToArray();
            var next=choices.FirstOrDefault(c=>c.Book.Key==(follow ? live : selected?.Book.Key))
                ?? choices.FirstOrDefault(c=>c.Book.Key==live) ?? choices.FirstOrDefault();
            updating=true;
            Books.ItemsSource=choices;
            Books.SelectedItem=next;
            LoadBook(next);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Message("Could not open notebooks. "+ex.Message,true);
        }
        finally { updating=false; }
    }

    private void ChooseBook(object sender,SelectionChangedEventArgs e)
    {
        if (updating || Books.SelectedItem is not Choice choice) return;
        if (Flush()) LoadBook(choice);
        else
        {
            updating=true;
            Books.SelectedItem=selected;
            updating=false;
        }
    }

    private void GoToCurrent(object sender,RoutedEventArgs e) =>
        Books.SelectedItem=Books.Items.Cast<Choice>().FirstOrDefault(c=>c.Book.Key==live);
    private void RefreshBooks(object sender,RoutedEventArgs e) => Rebuild(false);
    private void SaveNow(object sender,RoutedEventArgs e)
    {
        if (!shared) { Flush(); return; }
        if (faction is not { Writable:true } state || Editor.IsReadOnly) return;
        if (revision!=state.Sheet.Revision) { Message("Another player saved changes. Export your draft before reloading.",true);return; }
        var data=Encode();
        if (Send(state,new("Edit",state.Room,Revision:revision,Body:data,Owner:state.Me)))
        {
            proposed=data;
            sentAt=Environment.TickCount64;
            Message("Waiting for the owner to save…");
        }
    }
    private void Message(string text,bool error=false)
    {
        Status.Text=text;
        Status.Foreground=error ? Brushes.Salmon : (Brush)FindResource("Muted");
    }

    private void LoadBook(Choice? next)
    {
        selected=next;
        Context.Text=next==null ? profileName : profileName+"   /   "+next.Label;
        var path=next==null ? null : library!.FileFor(next.Book);
        if (path!=null && path==editPath) return;
        loading=true;
        try
        {
            editPath=null;
            Editor.IsUndoEnabled=false;
            Editor.Document=new FlowDocument(new Paragraph()) { PagePadding=new Thickness(2) };
            if (path==null) { Message("No saves found. Open a save in SE2 or refresh the list."); return; }
            if (File.Exists(path))
            {
                using var input=File.OpenRead(path);
                ReadRtf(Editor.Document,input);
            }
            Editor.CaretPosition=Editor.Document.ContentStart;
            Editor.ScrollToHome();
            editPath=path;
            Message("Notes save automatically on this PC.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { Message("Could not read these notes. "+ex.Message,true); }
        finally
        {
            Editor.IsUndoEnabled=true;
            Share.IsEnabled=editPath!=null && CanSend;
            Import.IsEnabled=Export.IsEnabled=Tools.IsEnabled=Editor.IsEnabled=SaveButton.IsEnabled=editPath!=null;
            loading=false;
            ReflectStyle();
        }
    }

    private TextRange Contents => new(Editor.Document.ContentStart,Editor.Document.ContentEnd);

    internal static void ReadRtf(FlowDocument document, Stream input)
    {
        new TextRange(document.ContentStart,document.ContentEnd).Load(input,DataFormats.Rtf);
        // The WPF RTF reader puts decorations on spans. Move them to the underlying
        // runs so selecting completed text and clicking Strike can undo it later.
        for (TextPointer? p=document.ContentStart;p!=null;p=p.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (p.GetPointerContext(LogicalDirection.Forward)!=TextPointerContext.ElementStart ||
                p.GetAdjacentElement(LogicalDirection.Forward) is not Span span || span.TextDecorations.Count==0) continue;
            foreach (Inline child in span.Inlines)
            {
                var flags=child.TextDecorations.Clone();
                foreach (var item in span.TextDecorations)
                    if (!flags.Any(f=>f.Location==item.Location)) flags.Add(item);
                child.TextDecorations=flags;
            }
            span.TextDecorations=null;
        }
    }

    private const string FileFilter = "Rich Text Format (*.rtf)|*.rtf";
    private void ExportNotes(object sender,RoutedEventArgs e)
    {
        if (!shared && (!Flush() || editPath==null)) return;
        var path=shared ? faction?.Room : editPath;
        var picker=new Microsoft.Win32.SaveFileDialog { Title="Export notes",Filter=FileFilter,
            AddExtension=true,DefaultExt=".rtf",FileName="OCS Notes.rtf",OverwritePrompt=true };
        if (picker.ShowDialog(Window.GetWindow(this)) != true || path!=(shared ? faction?.Room : editPath)) return;
        try
        {
            NotesLibrary.Write(picker.FileName,Encode());
            Message("Exported to "+picker.FileName);
        }
        catch (Exception ex) { Message("Export failed. "+ex.Message,true); }
    }

    private byte[] Encode()
    {
        using var bytes=new MemoryStream();
        Contents.Save(bytes,DataFormats.Rtf);
        return bytes.ToArray();
    }

    private void ImportNotes(object sender,RoutedEventArgs e)
    {
        if (!shared && (!Flush() || editPath==null)) return;
        var path=shared ? faction?.Room : editPath;
        var picker=new Microsoft.Win32.OpenFileDialog { Title="Import notes",Filter=FileFilter,CheckFileExists=true };
        if (picker.ShowDialog(Window.GetWindow(this)) != true || path!=(shared ? faction?.Room : editPath)) return;
        try
        {
            using var input=File.OpenRead(picker.FileName);
            if (input.Length>8*1024*1024) throw new InvalidDataException("Choose a text document under 8 MB.");
            var document=new FlowDocument();
            ReadRtf(document,input);
            if (!string.IsNullOrWhiteSpace(Contents.Text) && MessageBox.Show(Window.GetWindow(this),
                $"Replace the notes in {Context.Text} with this document?", "Import notes",MessageBoxButton.YesNo,
                MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            if (path!=(shared ? faction?.Room : editPath) || Editor.IsReadOnly) return;
            Editor.Document=document;
            dirty=true;
            if (!shared) Flush();
            else Message("Imported draft · Save Notes to share changes");
        }
        catch (Exception ex) { Message("Import failed. "+ex.Message,true); }
    }

    internal bool Flush()
    {
        delay.Stop();
        if (!dirty) return true;
        // Bind the write to the opened document. Telemetry can point at a different world.
        if (editPath == null) return false;
        try
        {
            NotesLibrary.Write(editPath,Encode());
            dirty=false;
            Message("Saved on this PC at "+DateTime.Now.ToShortTimeString());
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { Message("Changes not saved. "+ex.Message,true); return false; }
    }
}
