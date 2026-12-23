using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Ocs.Audio;

namespace VkbHosasControl;

public partial class MainWindow
{
    internal void BindAudio(AudioPanel page)
    {
        if (mfd == null) return;
        var id = mfd.Navigation.RadarProfile;
        page.Bind(id, ProfileDisplayName(selectedProfilePath), () =>
        {
            if (mfd.Navigation.RadarProfile != id) throw new IOException("The selected profile changed.");
            SaveRadarProfile();
        });
    }
}

internal sealed partial class GridControlPanelWindow
{
    private readonly AudioPanel audioPanel = new();
    private string? audioRequest;

    private void AudioReceipt(string id, string? error)
    {
        if (id != audioRequest) return;
        audioRequest = null;
        audioPanel.FinishAssignment(error);
    }

    private void RefreshAudio()
    {
        if (Owner is MainWindow main) main.BindAudio(audioPanel);
        var current = live && !OnRemotePage && report?.RemoteToken == null ? report : null;
        var rows = current?.Items.Where(x => x.AudioKey != null && x.AudioProfile == audioPanel.ProfileId)
            .Select(x => new AudioPanel.Speaker(x.Id, x.AudioKey!, x.Name, x.AudioFile,
                x.Settings?.Any(s => s.Id == "sound-playback" && s.Value == "Playing") == true, x.AudioError, x.AudioState,
                x.AudioState == null && x.Settings?.Any(s => s.Id == "sound-clear" ||
                    s.Id == "sound-repeat" && s.Value == "On") == true))
            .ToArray() ?? [];
        audioPanel.Refresh(rows, current != null, pending != null, (speaker,play) =>
        {
            if (pending != null || !live || report is not { RemoteToken:null } latest ||
                !latest.Items.Any(i=>i.Id == speaker.Id && i.AudioKey == speaker.Key && i.AudioFile == speaker.File &&
                    i.AudioProfile == audioPanel.ProfileId)) return;
            Send("SetSetting", name:"sound-playback", itemIds:[speaker.Id], value:play ? "Play" : "Stop",
                expected:"audio:" + speaker.File);
        }, (speaker,change) =>
        {
            if (pending != null || !live || OnRemotePage || report is not { RemoteToken:null } latest ||
                !latest.Items.Any(i => i.Id == speaker.Id && i.AudioKey == speaker.Key && i.AudioFile == speaker.File &&
                    i.AudioProfile == change.Profile && i.AudioState == speaker.State)) return false;
            Send("AssignAudio",itemIds:[speaker.Id],value:JsonSerializer.Serialize(change),expected:speaker.State!.Playlist);
            audioRequest = pending?.Id;
            return audioRequest != null;
        });
    }
}

internal partial class AudioPanel : UserControl
{
    internal sealed record Speaker(string Id, string Key, string Name, string? File, bool Playing, string? Error,
        AudioBlockState? State = null, bool LegacyPlaylist = false);
    private sealed record Row(string Name, string Detail, string Hint, string Path, AudioClip? Clip = null, Speaker? Block = null, BuiltInAudio? BuiltIn = null);

    internal string? ProfileId { get; private set; }
    private string? root;
    private AudioLibrary library = new();
    private Action? persist;
    private Action<Speaker,bool>? send;
    private Func<Speaker,AudioChange,bool>? submit;
    private string? assigning;
    private readonly MediaPlayer preview = new();
    private Speaker[] speakers = [];
    private bool busy, loading, pending;
    private int generation;
    internal static int LibraryRevision { get; private set; }
    private Row? Selection => Clips.SelectedItem as Row;
    private Speaker? SelectedBlock => (Speakers.SelectedItem as Row)?.Block;
    private string? SourceFolder => Folder.SelectedIndex > 1 ? Folder.SelectedItem as string : null;

    internal AudioPanel()
    {
        InitializeComponent();
        loading = true;
        Voice.ItemsSource = BuiltInAudio.Voices;
        Voice.SelectedIndex = 0;
        loading = false;
        preview.MediaEnded += (_,_) => StopPreview();
        preview.MediaFailed += (_,_) => Message("Windows could not preview this format. Try MP3 or PCM WAV.",true);
        Unloaded += (_,_) => StopPreview();
        Buttons();
    }

    internal void Bind(string id,string name,Action ensure)
    {
        persist = ensure;
        Caption.Text = name + "  ·  Choose a built-in alert or use your own audio.";
        if (ProfileId == id) return;
        generation++;
        assigning = null;
        ProfileId = id;
        StopPreview();
        busy = false;
        root = null;
        library = new();
        try
        {
            string folder = AudioLibrary.DirectoryFor(id);
            library = AudioLibrary.Load(folder);
            root = folder;
            BuiltInAudio.Restore(folder,library.Assignments.Values.Select(c => c.File));
            Message("Select a clip and a block. Crew alerts are configured under Autopilot.");
        }
        catch (Exception ex) { Message(ex.Message,true); }
        Folders();
        RenderSpeakers([]);
    }

    private void Folders(string? selected=null, bool imported=false)
    {
        loading = true;
        Folder.ItemsSource = new[] { "Built-in alerts", "Imported audio" }.Concat(library.Folders).ToArray();
        Folder.SelectedIndex = selected == null ? (imported ? 1 : 0) : library.Folders.IndexOf(selected)+2;
        loading = false;
        ListFiles();
    }

    private void ListFiles()
    {
        StopPreview();
        string? selected = Selection?.Path;
        Row[] rows = [];
        bool builtIn = Folder.SelectedIndex == 0;
        VoicePicker.Visibility = builtIn ? Visibility.Visible : Visibility.Collapsed;
        Forget.Visibility = SourceFolder == null ? Visibility.Collapsed : Visibility.Visible;
        RemoveButton.Visibility = Folder.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        LibraryHint.Text = builtIn ? "Included with OCS  ·  Select a voice above." : "MP3, WAV, OGG or FLAC  ·  up to 32 MB each";
        try
        {
            if (root != null && builtIn)
                rows = BuiltInAudio.All.Where(c => c.Voice == Voice.SelectedItem as string)
                    .Select(c => new Row(c.Clip.Name, c.Voice+"  ·  "+c.Description, c.Clip.Name+"  ·  "+c.Voice,
                        c.Event.ToString(), BuiltIn:c)).ToArray();
            else if (root != null && SourceFolder is { } folder)
                rows = Directory.EnumerateFiles(folder).Where(path => AudioLibrary.Formats.Contains(Path.GetExtension(path).ToLowerInvariant()))
                    .OrderBy(Path.GetFileName,StringComparer.CurrentCultureIgnoreCase)
                    .Select(path => new Row(Path.GetFileName(path), Path.GetExtension(path).TrimStart('.').ToUpperInvariant()+"  ·  "+Path.GetFileName(folder),path,path)).ToArray();
            else if (root != null)
                rows = library.Clips.OrderBy(c => c.Name,StringComparer.CurrentCultureIgnoreCase)
                    .Select(c => new Row(c.Name,"Imported  ·  "+c.File[..8], c.Name,AudioLibrary.ManagedPath(root,c.File)!, c)).ToArray();
        }
        catch (Exception ex) { Message(ex.Message,true); }
        Clips.ItemsSource = rows;
        Clips.SelectedItem = rows.FirstOrDefault(r => r.Path == selected) ?? rows.FirstOrDefault();
        NoClips.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Buttons();
    }
    private void Message(string text,bool error=false)
    {
        Notice.Text = text;
        Notice.Foreground = error ? Brushes.Gold : new SolidColorBrush(Color.FromRgb(170,234,205));
    }

    internal void Refresh(Speaker[] items,bool live,bool waiting,Action<Speaker,bool> request,
        Func<Speaker,AudioChange,bool>? assign = null)
    {
        send = request;
        submit = assign;
        pending = waiting;
        NoBlocks.Text = live ? "No compatible blocks found. Check the grid, OCS profile and Single Player plugin." :
            "Sit at a control seat in Single Player to assign sounds.";
        if (!items.SequenceEqual(speakers)) RenderSpeakers(items);
        Buttons();
    }

    private void RenderSpeakers(Speaker[] items)
    {
        string? key = SelectedBlock?.Key;
        speakers = items;
        var rows = items.Select(s =>
        {
            var clip = library.Assignments.GetValueOrDefault(s.Key);
            string detail = clip == null ? (s.State is { Occupied:false } ? "No sound assigned" :
                s.Playing ? "SE2 playlist  ·  Playing" : "SE2 playlist") :
                (s.File != clip.File ? "Syncing  ·  " : s.Playing ? "Playing  ·  " : "") + clip.Name;
            return new Row(s.Name, detail+"  ·  "+s.Key.Split('/').Last(),s.Name+"  ·  "+detail,s.Key,Block:s);
        }).ToList();
        Speakers.ItemsSource = rows;
        Speakers.SelectedItem = rows.FirstOrDefault(r => r.Path == key);
        NoBlocks.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Buttons();
    }

    private void Buttons()
    {
        if (Clips == null || Speakers == null || AssignButton == null || PlayButton == null || ClearButton == null) return;
        var block = SelectedBlock;
        var clip = block == null ? null : library.Assignments.GetValueOrDefault(block.Key);
        bool ready = root != null && !busy && assigning == null;
        AddSource.IsEnabled = ImportButton.IsEnabled = ready;
        Forget.IsEnabled = ready && SourceFolder != null;
        PreviewButton.IsEnabled = ready && Selection != null;
        RemoveButton.IsEnabled = ready && Selection?.Clip != null;
        AssignButton.IsEnabled = ready && !pending && block != null && Selection != null;
        ClearButton.IsEnabled = ready && !pending && clip != null;
        PlayButton.IsEnabled = ready && !pending && clip != null && clip.File == block?.File;
        PlayButton.Content = block?.Playing == true ? "Stop on Block" : "Play on Block";
        if (block?.Error != null && clip != null) Message(block.Error,true);
    }

    private bool Save(Action change)
    {
        if (root == null || assigning != null) return false;
        try
        {
            persist?.Invoke();
            // An earlier change may have completed after this window was closed.
            if (File.Exists(AudioLibrary.Index(root))) library = AudioLibrary.Load(root);
            change();
            library.Save(root);
            LibraryRevision++;
            Message("Library saved.");
            return true;
        }
        catch (Exception ex)
        {
            Message(ex.Message,true);
            try { library = AudioLibrary.Load(root); }
            catch { root = null; library = new(); }
            Folders();
            RenderSpeakers(speakers);
            return false;
        }
    }
    private void ChooseFolder(object sender,SelectionChangedEventArgs e) { if (!loading) ListFiles(); }
    private void ChooseClip(object sender,SelectionChangedEventArgs e) { StopPreview(); Buttons(); }
    private void ChooseSpeaker(object sender,SelectionChangedEventArgs e) => Buttons();
    private void Reload(object sender,RoutedEventArgs e) => ListFiles();

    private void AddFolder(object sender,RoutedEventArgs e)
    {
        if (busy || root == null) return;
        var pick = new OpenFolderDialog {Title="Choose a folder of audio files"};
        if (pick.ShowDialog(Window.GetWindow(this)) != true) return;
        var folder = library.Folders.FirstOrDefault(x => string.Equals(x,pick.FolderName,StringComparison.OrdinalIgnoreCase));
        if (folder != null || Save(()=>library.Folders.Add(pick.FolderName))) Folders(folder ?? pick.FolderName);
    }
    private void RemoveFolder(object sender,RoutedEventArgs e)
    {
        if (SourceFolder is { } folder && Save(()=>library.Folders.Remove(folder))) Folders();
    }
    private void ForgetClip(object sender,RoutedEventArgs e)
    {
        if (Selection?.Clip is { } clip && Save(()=>library.Clips.Remove(clip))) ListFiles();
    }
    private void PreviewSound(object sender,RoutedEventArgs e)
    {
        if (Selection is not { } row) return;
        try
        {
            preview.Close();
            if (root == null) return;
            var path = row.BuiltIn is { } cue ? AudioLibrary.ManagedPath(root,cue.Prepare(root).File)! : row.Path;
            preview.Open(new Uri(path));
            preview.Volume=.65;
            preview.Play();
        }
        catch (Exception ex) { Message(ex.Message,true); }
    }
    internal void StopPreview() => preview.Close();
    private void Halt(object sender,RoutedEventArgs e) => StopPreview();

    private async void ImportFiles(object sender,RoutedEventArgs e)
    {
        if (busy || root is not { } folder) return;
        var pick = new OpenFileDialog { Filter = "Audio files|*.mp3;*.wav;*.ogg;*.flac",Multiselect=true };
        if (pick.ShowDialog(Window.GetWindow(this)) != true) return;
        var files = pick.FileNames;
        int token = generation;
        busy = true; Buttons();
        var imported = new List<AudioClip>();
        var errors = new List<string>();
        try
        {
            await Task.Run(() =>
            {
                foreach (var file in files)
                    try { imported.Add(AudioLibrary.Import(folder,file,null)); }
                    catch (Exception ex) { errors.Add(Path.GetFileName(file)+"  ·  "+ex.Message); }
            });
            if (token != generation) return;
            if (Save(()=> { foreach(var c in imported) Remember(c); }))
            {
                Folders(imported:true);
                Message($"{imported.Count} ready. {errors.Count} skipped. "+errors.FirstOrDefault(),errors.Count>0);
            }
        }
        catch (Exception ex) { if (token == generation) Message(ex.Message,true); }
        finally { if (token == generation) { busy = false; Buttons(); } }
    }
    private void Remember(AudioClip clip)
    {
        if (library.Clips.All(x => x.File != clip.File)) library.Clips.Add(clip);
    }

    private bool ConfirmOverwrite(Speaker block, string clip)
    {
        var dialog = new Window
        {
            Owner = Window.GetWindow(this), Title = "Overwrite SE2 sound?",
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize, Width = 455, SizeToContent = SizeToContent.Height,
            Background = (Brush)FindResource("Shell"), Foreground = (Brush)FindResource("Text")
        };
        var body = new StackPanel { Margin = new Thickness(20) };
        body.Children.Add(new TextBlock { Text = "Selected Sound will overwrite SE2 assigned sound to this Sound Block.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gold, FontWeight = FontWeights.SemiBold, FontSize = 15 });
        body.Children.Add(new TextBlock { Text = block.Name + "  →  " + clip, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0,12,0,8), Foreground = Brushes.White });
        body.Children.Add(new TextBlock { Text = "Playback will stop and looping will turn off. Unassign restores the previous playlist unless you change it in SE2.",
            TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted") });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0,18,0,0) };
        var replace = new Button { Content = "Overwrite", MinWidth = 104, Margin = new Thickness(0,0,8,0),
            Background = new SolidColorBrush(Color.FromRgb(22,85,113)), Foreground = Brushes.White };
        var cancel = new Button { Content = "Cancel", IsCancel = true, IsDefault = true, MinWidth = 88 };
        replace.Click += (_,_) => dialog.DialogResult = true;
        cancel.Click += (_,_) => dialog.DialogResult = false;
        row.Children.Add(replace);
        row.Children.Add(cancel);
        body.Children.Add(row);
        dialog.Content = body;
        dialog.ContentRendered += (_,_) => cancel.Focus();
        return dialog.ShowDialog() == true;
    }

    private bool SameBlock(Speaker block) => SelectedBlock is { } current &&
        current.Key == block.Key && current.Id == block.Id && current.File == block.File &&
        current.State == block.State && current.LegacyPlaylist == block.LegacyPlaylist &&
        IsVisible && !pending && assigning == null;

    private void Commit(Speaker block,AudioClip? clip,bool remember)
    {
        if (!SameBlock(block) || root == null)
        { Message("Sound block changed. Review the selection and try again.",true); return; }
        if (block.State == null)
        {
            // Older SE2PL plugins can still handle ordinary local assignments.
            if (library.Replaced.ContainsKey(block.Key) || clip != null && (block.LegacyPlaylist || block.Playing))
            { Message("Use the matching Single Player plugin to replace a native sound.",true); return; }
            if (Save(() => {
                if (clip == null) library.Assignments.Remove(block.Key);
                else { if (remember) Remember(clip); library.Assignments[block.Key] = clip; }
            }))
            {
                Message(clip == null ? "Local assignment removed." : $"Assigned {clip.Name} to {block.Name}.");
                RenderSpeakers(speakers);
            }
            return;
        }
        persist?.Invoke();
        var change = new AudioChange(ProfileId!,block.Key,block.File,clip,remember,clip != null && block.State.Occupied);
        if (submit?.Invoke(block,change) != true)
        { Message("Could not send the assignment. Check the block and try again.",true); return; }
        assigning = clip == null ? "Unassigned " + block.Name + "." : $"Assigned {clip.Name} to {block.Name}.";
        Message("Waiting for SE2 to confirm…");
        Buttons();
    }

    internal void FinishAssignment(string? error)
    {
        if (assigning == null || root == null) return;
        string success = assigning;
        assigning = null;
        try
        {
            library = AudioLibrary.Load(root);
            LibraryRevision++;
            if (Folder.SelectedIndex == 1) ListFiles();
            RenderSpeakers(speakers);
            Message(error ?? success,error != null);
        }
        catch (Exception ex) { Message(ex.Message,true); }
        Buttons();
    }

    private async void Assign(object sender,RoutedEventArgs e)
    {
        if (busy || root is not { } folder || Selection is not { } row || SelectedBlock is not { } block ||
            !SameBlock(block)) return;
        int token = generation;
        var source = SourceFolder;
        busy = true; Buttons();
        try
        {
            if (block.State?.Occupied == true && !ConfirmOverwrite(block,row.Name)) return;
            if (token != generation || !SameBlock(block) || Selection != row)
            { Message("Sound block or clip changed. Review it and try again.",true); return; }
            StopPreview();
            var clip = row.BuiltIn?.Prepare(folder) ?? row.Clip ?? await Task.Run(()=>AudioLibrary.Import(folder,row.Path,source));
            if (token != generation || Selection != row) return;
            if (!File.Exists(AudioLibrary.ManagedPath(folder,clip.File))) throw new IOException("Import this clip again.");
            Commit(block,clip,row.BuiltIn == null);
        }
        catch (Exception ex) { if (token == generation) Message(ex.Message,true); }
        finally { if (token == generation) { busy = false; Buttons(); } }
    }
    private void Clear(object sender,RoutedEventArgs e)
    {
        if (busy || SelectedBlock is not { } block) return;
        try { Commit(block,null,false); }
        catch (Exception ex) { Message(ex.Message,true); }
    }
    private void Play(object sender,RoutedEventArgs e)
    {
        if (SelectedBlock is not { } block) return;
        StopPreview();
        send?.Invoke(block,!block.Playing);
        Message(block.Playing ? "Requested stop." : "Requested playback in SE2.");
    }
}
