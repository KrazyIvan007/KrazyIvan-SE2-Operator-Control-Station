using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Ocs.Lcd;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private readonly LcdVideosPage lcdVideos = new();
    private void RefreshLcdVideos()
    {
        if (Owner is MainWindow main) main.BindVideos(lcdVideos);
        lcdVideos.Refresh(latestLocalFrame,remoteBase + ".cockpit-command.json");
    }
}

public partial class MainWindow
{
    internal void BindVideos(LcdVideosPage page)
    {
        var origin = profile;
        page.Bind(origin,ProfileDisplayName(selectedProfilePath),data =>
        {
            if (!ReferenceEquals(origin,profile)) throw new IOException("The selected profile changed.");
            Profile.SaveField(Profile.Active,selectedProfilePath,LcdVideosPage.Key,data);
            origin.Data[LcdVideosPage.Key] = data.DeepClone();
        });
    }
}

internal partial class LcdVideosPage : UserControl
{
    internal const string Key = "LcdVideoLibrary";
    private sealed record Entry(string Path)
    {
        public string Name => System.IO.Path.GetFileName(Path);
        public string? Folder => System.IO.Path.GetDirectoryName(Path);
    }
    private sealed record Cue(string? Id,string Name);
    private sealed class LibraryState
    {
        public List<string> Folders { get; set; } = [];
        public List<string> History { get; set; } = [];
        public int Rate { get; set; } = 24;
        public int Duration { get; set; } = 4;
        public bool Crop { get; set; }
        public bool Loop { get; set; }
        public bool Muted { get; set; } = true;
    }
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static bool Video(string file) => System.IO.Path.GetExtension(file).ToLowerInvariant()
        is ".mp4" or ".m4v" or ".mov" or ".avi" or ".wmv";
    private readonly DispatcherTimer clock = new(){ Interval = TimeSpan.FromMilliseconds(120) };
    private MediaPlayer? player;
    private CancellationTokenSource? capturing;
    private LibraryState data = new();
    private Profile? profile;
    private Action<JsonNode>? persist;
    private bool syncing, history, playing, busy, opened, multiplayer;
    private int generation, request;
    private string[] items = [];
    private string path = "";
    private string? waiting;
    private long sent;
    private LogicFrame? feed;
    private LogicScreen? Target => Screen.SelectedItem as LogicScreen;
    internal LcdVideosPage()
    {
        InitializeComponent();
        syncing = true;
        Fps.ItemsSource = LcdVideoLoop.Rates; Length.ItemsSource = new[] { 1,2,3,4 };
        Fps.SelectedItem = 24; Length.SelectedItem = 4;
        syncing = false;
        Fps.SelectionChanged += (_,_)=>Save(); Length.SelectionChanged += (_,_)=>Save();
        Repeat.Click += (_,_)=>Save();
        clock.Tick += (_,_)=>Tick();
        IsVisibleChanged += (_,_) =>
        {
            if (!IsVisible) { Release(); request++; }
            else { RefreshFolder(); }
        };
        Unloaded += (_,_)=> Release();
        Buttons();
    }
    internal void Bind(Profile current,string name,Action<JsonNode> save)
    {
        if (profile == current) return;
        Release();
        profile = current;
        ProfileCaption.Text = name + "   ·   Local files";
        persist = save;
        try { data = current.Data[Key]?.Deserialize<LibraryState>() ?? new(); }
        catch (JsonException) { data = new(); persist = null; Notice.Text = "Unable to read this library. Saving is disabled."; }
        data.Folders = (data.Folders ?? []).Where(p=>!string.IsNullOrWhiteSpace(p) && System.IO.Path.IsPathFullyQualified(p)).Distinct(Paths).ToList();
        data.History = (data.History ?? []).Where(p=>!string.IsNullOrWhiteSpace(p) && Video(p)).Distinct(Paths).Take(100).ToList();
        syncing = true;
        Fit.SelectedIndex = data.Crop ? 1 : 0;
        Mute.IsChecked = data.Muted; Repeat.IsChecked = data.Loop;
        Length.SelectedItem = Math.Clamp(data.Duration,1,4);
        Fps.SelectedItem = LcdVideoLoop.Rates.Contains(data.Rate) ? data.Rate : 24;
        syncing = false;
        history = data.Folders.Count == 0 && data.History.Count > 0;
        RefreshFolder();
    }
    private void Save()
    {
        if (syncing || persist == null) return;
        data.Duration = (int)Length.SelectedItem; data.Rate = (int)Fps.SelectedItem;
        data.Loop = Repeat.IsChecked == true; data.Crop = Fit.SelectedIndex == 1; data.Muted = Mute.IsChecked == true;
        try { persist(JsonSerializer.SerializeToNode(data)!); }
        catch (Exception ex) { Notice.Text = "Could not save the video library. " + ex.Message; }
    }
    private void AddFolder(object sender,RoutedEventArgs e)
    {
        var pick = new OpenFolderDialog { Title = "Choose a video library folder" };
        if (pick.ShowDialog(Window.GetWindow(this)) == true) Activate(pick.FolderName);
    }
    private void Activate(string folder)
    {
        data.Folders.RemoveAll(p=>Paths.Equals(p,folder));
        data.Folders.Insert(0,folder); history = false; Save(); RefreshFolder();
    }
    private void RemoveFolder(object sender,RoutedEventArgs e)
    {
        if (Folder.SelectedItem is string path) data.Folders.Remove(path);
        Save(); RefreshFolder();
    }
    private void ChooseFolder(object sender,SelectionChangedEventArgs e)
    {
        if (!syncing && Folder.SelectedItem is string path) Activate(path);
    }
    private void ShowLibrary(object sender,RoutedEventArgs e) { history=false; RefreshFolder(); }
    private void ShowHistory(object sender,RoutedEventArgs e) { history=true; RefreshFolder(); }
    private void ForgetFile(object sender,RoutedEventArgs e)
    {
        if (Videos.SelectedItem is Entry entry) data.History.Remove(entry.Path);
        Save(); RefreshFolder();
    }
    private void Reload(object sender,RoutedEventArgs e) => RefreshFolder();
    private async void RefreshFolder(string? select=null)
    {
        int active = ++request;
        syncing = true;
        Folder.ItemsSource = data.Folders.ToArray(); Folder.SelectedIndex = data.Folders.Count > 0 ? 0 : -1;
        syncing = false;
        Library.Background = history ? (Brush)FindResource("Panel") : new SolidColorBrush(Color.FromRgb(21,83,114));
        History.Background = !history ? (Brush)FindResource("Panel") : new SolidColorBrush(Color.FromRgb(21,83,114));
        Forget.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        var folder = data.Folders.FirstOrDefault();
        string[] files;
        try
        {
            files = history ? data.History.ToArray() : folder == null ? [] :
                await Task.Run(()=>Directory.EnumerateFiles(folder).Where(Video).Order(Paths).ToArray());
        }
        catch(Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        { files = []; if (active == request) Notice.Text = ex.Message; }
        if (active != request) return;
        items = files;
        Filter();
        if (select != null) Videos.SelectedItem = Videos.Items.OfType<Entry>().FirstOrDefault(v=>Paths.Equals(v.Path,select));
    }
    private void Search(object sender,TextChangedEventArgs e) => Filter();
    private void Filter()
    {
        Videos.ItemsSource = items.Where(p=>System.IO.Path.GetFileName(p).Contains(Query.Text,StringComparison.OrdinalIgnoreCase)).Select(p=>new Entry(p)).ToArray();
        Empty.Visibility = Videos.Items.Count==0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Browse(object sender,RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "Videos|*.mp4;*.m4v;*.mov;*.avi;*.wmv",Multiselect=true };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) Import(picker.FileNames);
    }
    private void DragFiles(object sender,DragEventArgs e)
    {
        e.Effects = !busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private void DropFiles(object sender,DragEventArgs e)
    {
        e.Handled = true;
        if (!busy && e.Data.GetData(DataFormats.FileDrop) is string[] paths) Import(paths);
    }
    private void Import(string[] paths)
    {
        var valid = paths.Where(p=>Video(p)&&File.Exists(p)).Distinct(Paths).Take(100).ToArray();
        if (valid.Length == 0) { Notice.Text = "Choose a supported video file."; return; }
        foreach (string file in valid.Reverse())
        {
            data.History.RemoveAll(p=>Paths.Equals(file,p));
            if (!data.Folders.Contains(System.IO.Path.GetDirectoryName(file)!,Paths)) data.History.Insert(0,file);
        }
        data.History = data.History.Take(100).ToList();
        Query.Clear();
        string folder = System.IO.Path.GetDirectoryName(valid[0])!;
        history = !data.Folders.Contains(folder,Paths);
        if (!history) { data.Folders.RemoveAll(p=>Paths.Equals(p,folder)); data.Folders.Insert(0,folder); }
        Save(); RefreshFolder(valid[0]);
    }
    private void Release()
    {
        capturing?.Cancel();
        generation++; clock.Stop(); opened = playing = false;
        var old = player; player = null; old?.Close();
        Preview.Source = null; Placeholder.Visibility = Visibility.Visible;
        Time.Text = "00:00 / 00:00"; Buttons();
    }
    private void ChooseVideo(object sender,SelectionChangedEventArgs e)
    {
        Release();
        if (Videos.SelectedItem is not Entry entry || !IsVisible) return;
        if (!File.Exists(entry.Path)) { Notice.Text = "The video has moved or is offline."; return; }
        var video = player = new MediaPlayer { ScrubbingEnabled = true, IsMuted = Mute.IsChecked == true, Volume = .55 };
        video.MediaFailed += (_,args) =>
        {
            if (video != player) return;
            Release(); Notice.Text = "Windows could not open this video. " + args.ErrorException.Message;
        };
        video.MediaOpened += (_,_) =>
        {
            if (video != player) return;
            if (!video.NaturalDuration.HasTimeSpan || !video.HasVideo || video.NaturalVideoWidth == 0 ||
                video.NaturalDuration.TimeSpan <= TimeSpan.Zero) { Release(); Notice.Text = "No playable video track."; return; }
            opened = true; Seek.Maximum = video.NaturalDuration.TimeSpan.TotalSeconds;
            video.Pause(); video.Position = TimeSpan.Zero;
            Placeholder.Visibility = Visibility.Collapsed;
            UpdateImage(); Buttons(); Tick();
            Notice.Text = $"{entry.Name}   ·   {video.NaturalVideoWidth} × {video.NaturalVideoHeight}" +
                (video.HasAudio ? "   ·   Audio available in preview" : "   ·   Silent");
        };
        video.MediaEnded += (_,_) =>
        {
            if (video != player || busy) return;
            if (Repeat.IsChecked == true) { video.Position = TimeSpan.Zero; video.Play(); }
            else { video.Pause(); playing = false; clock.Stop(); Tick(); Buttons(); }
        };
        try { video.Open(new Uri(entry.Path,UriKind.Absolute)); }
        catch (Exception ex) { Release(); Notice.Text = ex.Message; }
    }
    private void Tick()
    {
        if (!opened || player == null) return;
        syncing = true; Seek.Value = player.Position.TotalSeconds; syncing = false;
        Time.Text = Format(Seek.Value)+" / "+Format(Seek.Maximum);
        static string Format(double value) => $"{(int)value/60:00}:{(int)value%60:00}";
    }
    private void TogglePlay(object sender,RoutedEventArgs e)
    {
        if (!opened || player == null) return;
        if (playing) { player.Pause(); clock.Stop(); }
        else { if (Seek.Value >= Seek.Maximum-.05) player.Position = TimeSpan.Zero; player.Play(); clock.Start(); }
        playing = !playing; Buttons();
    }
    private void Restart(object sender,RoutedEventArgs e)
    {
        if (player != null) { player.Position = TimeSpan.Zero; Tick(); }
    }
    private void Scrub(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if (!syncing && opened && player != null) { player.Position = TimeSpan.FromSeconds(e.NewValue); Tick(); }
    }
    private void ChangeMute(object sender,RoutedEventArgs e) { if (player != null) player.IsMuted = Mute.IsChecked == true; Save(); }
    private void ChangedTarget(object sender,SelectionChangedEventArgs e)
    {
        if (!IsInitialized || syncing) return;
        if (sender==Fit) Save();
        UpdateImage(); Buttons();
    }
    private void Buttons()
    {
        Play.Content = playing ? "Pause" : "Play";
        Play.IsEnabled = Seek.IsEnabled = Reset.IsEnabled = opened && !busy;
        Apply.IsEnabled = opened && !multiplayer && !busy && waiting==null && Target is { Page:null } && feed?.Context!=null;
        Apply.ToolTip = multiplayer ? "Local video loops require Single Player." : "Select a video and a free LCD on the occupied grid.";
        ToolTipService.SetShowOnDisabled(Apply,true);
    }
    private void UpdateImage()
    {
        if (player == null || !opened) return;
        var width = Target?.Width ?? player.NaturalVideoWidth;
        var height = Target?.Height ?? player.NaturalVideoHeight;
        Preview.Source = new DrawingImage(Frame(player,width,height,Fit.SelectedIndex==1));
    }
    private static DrawingGroup Frame(MediaPlayer source,int width,int height,bool crop)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        var area = new Rect(0,0,width,height);
        dc.DrawRectangle(Brushes.Black,null,area);
        dc.PushClip(new RectangleGeometry(area));
        var sx = width/(double)source.NaturalVideoWidth;
        var sy = height/(double)source.NaturalVideoHeight;
        double scale = crop ? Math.Max(sx,sy) : Math.Min(sx,sy);
        double w = scale*source.NaturalVideoWidth,h = scale*source.NaturalVideoHeight;
        dc.DrawVideo(source,new Rect((width-w)/2,(height-h)/2,w,h)); dc.Pop();
        return group;
    }
    internal void Refresh(JsonElement? frame,string command)
    {
        path = command;
        LogicFrame? next = null;
        var cues = new List<Cue> { new(null,"None · Silent") };
        multiplayer = false;
        if (frame is { } raw)
        {
            multiplayer = raw.TryGetProperty("MultiplayerPlaytest",out var mp) && mp.ValueKind == JsonValueKind.True;
            if (raw.TryGetProperty("CockpitStreams",out var stream) && stream.ValueKind == JsonValueKind.Object)
                try { next = stream.Deserialize<LogicFrame>(); } catch (JsonException) { }
            if (!multiplayer && raw.TryGetProperty("ControlPanel",out var panel) && panel.ValueKind == JsonValueKind.Object &&
                panel.TryGetProperty("Items",out var blocks) && blocks.ValueKind == JsonValueKind.Array)
                foreach (var block in blocks.EnumerateArray())
                    if (block.TryGetProperty("Settings",out var settings) && settings.ValueKind == JsonValueKind.Array &&
                        settings.EnumerateArray().Any(s=>s.GetProperty("Id").GetString()=="sound-playback" && s.GetProperty("Value").GetString()=="Stopped"))
                        cues.Add(new(block.GetProperty("Id").GetString(),block.GetProperty("Name").GetString() ?? "Sound block"));
        }
        if (waiting != null && (next?.CommandId == waiting || feed?.Context != next?.Context || Environment.TickCount64-sent > 12000))
        {
            Notice.Text = next?.CommandId == waiting ? next!.Message ?? "SE2 confirmed the request." : "SE2 did not confirm the request.";
            waiting = null;
        }
        var available = next?.Screens?.Where(s=>!string.IsNullOrEmpty(s.Block)&&s.Width>0&&s.Height>0).ToArray() ?? [];
        bool same = next?.Context == feed?.Context;
        feed = next;
        if (!same || !(Screen.ItemsSource as LogicScreen[] ?? []).Select(s=>(s.Block,s.Id,s.Title)).SequenceEqual(available.Select(s=>(s.Block,s.Id,s.Title))))
        {
            var old = Target;
            Screen.ItemsSource = available;
            Screen.SelectedItem = same ? available.FirstOrDefault(s=>s.Block==old?.Block && s.Id==old?.Id) : null;
        }
        if (!same || !(Sound.ItemsSource as Cue[] ?? []).SequenceEqual(cues))
        {
            var old = Sound.SelectedItem as Cue;
            Sound.ItemsSource = cues.ToArray();
            Sound.SelectedItem = same && old != null && cues.Contains(old) ? old : cues[0];
        }
        Buttons();
    }

    private static string[] Prepare(string source,double start,int rate,int count,LogicScreen target,
        bool crop,string directory,CancellationToken cancel,IProgress<int>? progress = null)
    {
        double scale = Math.Min(1d,512d/Math.Max(target.Width,target.Height));
        int w = Math.Max(1,(int)Math.Round(scale*target.Width)), h = Math.Max(1,(int)Math.Round(scale*target.Height));
        var folder = System.IO.Path.Combine(directory,"Frames");
        Directory.CreateDirectory(folder);
        string[] frames = LcdVideoDecoder.Decode(source,start,rate,count,w,h,crop,
            image => Store(image,folder),cancel,progress);
        cancel.ThrowIfCancellationRequested();
        if (frames.Distinct().Count() < 2) throw new InvalidDataException("All frames were identical. Choose a moving section.");
        new LcdVideoLoop(rate,frames).Save(directory);
        return frames;
    }

    private static string Store(BitmapSource frame,string directory)
    {
        using var bytes = new MemoryStream();
        LcdDds.Write(bytes,frame);
        var hash = System.Security.Cryptography.SHA256.HashData(bytes.GetBuffer().AsSpan(0,(int)bytes.Length));
        string id = new Guid(hash.AsSpan(0,16)).ToString("N");
        string file = System.IO.Path.Combine(directory,id + ".dds");
        LcdVideoLoop.WriteOnce(file,bytes.WriteTo);
        return id;
    }
    private async void ApplyClip(object sender,RoutedEventArgs e)
    {
        if (!Apply.IsEnabled || Target is not { } target || feed?.Context is not { } context || player is not { } video ||
            Videos.SelectedItem is not Entry entry) return;
        int token = generation, rate = (int)Fps.SelectedItem;
        string? speaker = (Sound.SelectedItem as Cue)?.Id;
        video.Pause(); playing = false; clock.Stop(); Buttons(); Tick();
        double start = Seek.Value;
        int count = Math.Min(rate*(int)Length.SelectedItem,(int)Math.Floor((Seek.Maximum-start)*rate+.001));
        if (count < 2) { Notice.Text = "Move the playhead earlier. At least two frames are required."; return; }
        if (MessageBox.Show(Window.GetWindow(this),
            $"Replace text and image rotation on {target.Title} with a local {count}-frame loop at {rate} fps?" +
            (speaker == null ? "" : "\nPlay the selected block’s configured sound once?") +
            "\nThe video soundtrack stays in the preview.","LCD Videos",MessageBoxButton.YesNo,MessageBoxImage.Question,
            MessageBoxResult.No) != MessageBoxResult.Yes) return;
        bool Valid() => generation == token && IsVisible && !multiplayer && feed?.Context == context && Target?.Id == target.Id &&
            Target.Block == target.Block && Target.Page == null && Target.Width == target.Width && Target.Height == target.Height;
        if (!Valid()) return;
        busy = true; IsEnabled = false;
        using var cancel = capturing = new CancellationTokenSource();
        try
        {
            var crop = Fit.SelectedIndex == 1;
            Notice.Text = $"Preparing {count} frames…";
            var progress = new Progress<int>(n =>
            {
                if (capturing != cancel) return;
                if (!Valid()) cancel.Cancel();
                else Notice.Text = $"Preparing frame {n} of {count}…";
            });
            string directory = System.IO.Path.Combine(App.DataHome,
                "SpaceEngineers2","AppData","OcsLcdImages","Clips");
            var ids = await Task.Run(()=>Prepare(entry.Path,start,rate,count,target,crop,directory,cancel.Token,progress));
            if (!Valid() || cancel.IsCancellationRequested) throw new OperationCanceledException();
            var message = new { Context=context,CommandId=Guid.NewGuid().ToString("N"),Screen=target.Id,target.Block,
                Clip=ids,FramesPerSecond=rate,Speaker=speaker };
            string temporary = path+"."+message.CommandId+".tmp";
            try { File.WriteAllText(temporary,JsonSerializer.Serialize(message)); File.Move(temporary,path); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            waiting = message.CommandId; sent = Environment.TickCount64;
            Notice.Text = "Waiting for SE2 to confirm the loop…";
        }
        catch(OperationCanceledException) { Notice.Text = "Capture canceled. The LCD or video changed."; }
        catch(Exception ex) { Notice.Text = "Could not prepare this video. " + ex.Message; }
        finally
        {
            capturing = null; busy = false; IsEnabled = true;
            if (video == player) video.Position = TimeSpan.FromSeconds(start);
            Buttons();
        }
    }
}
