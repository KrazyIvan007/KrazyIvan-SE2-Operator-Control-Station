using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace VkbHosasControl;

internal sealed record LcdTarget(string Grid, string Seat, string Block, string Screen, int Width, int Height, string Label);

internal partial class LcdImagesPage : UserControl
{
    private sealed record FolderChoice(string Path)
    {
        public string Name => System.IO.Path.GetFileName(Path) is { Length: > 0 } name ? name : Path;
        public string Parent => System.IO.Path.GetDirectoryName(Path) is string parent ? "   ·   " + parent : "";
    }

    private sealed record Entry(string Path)
    {
        public string Name => System.IO.Path.GetFileName(Path);
        public string Format => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
    }

    private LcdImageLibrary? library;
    private Action save = null!;
    private string[] catalog = [];
    private int scan, preview;
    private bool refreshing, importing;
    private bool history => HistoryTab.IsChecked == true;
    private Entry? selected => Files.SelectedItem as Entry;
    internal event Action<LcdTarget, string>? PrepareRequested;

    internal LcdImagesPage()
    {
        InitializeComponent();
        SizeChanged += (_, _) =>
        {
            bool compact = ActualWidth < 760;
            Body.Height = Math.Max(compact ? 846 : 538, ActualHeight - 32);
            Grid.SetRow(FolderActions, compact ? 2 : 1);
            Grid.SetColumn(FolderActions, compact ? 0 : 1);
            FolderActions.Margin = compact ? new Thickness(0,8,0,0) : new Thickness(8,0,0,0);
            Grid.SetColumnSpan(Browser, compact ? 2 : 1);
            Grid.SetColumnSpan(Inspector, compact ? 2 : 1);
            Grid.SetColumn(Inspector, compact ? 0 : 1);
            Grid.SetRow(Inspector, compact ? 1 : 0);
            Inspector.Margin = compact ? new Thickness(0,12,0,0) : new Thickness(12,0,0,0);
            Inspector.Height = compact ? 360 : double.NaN;
        };
        Unloaded += (_, _) => { scan++; preview++; Preview.Source = null; };
    }

    internal void Bind(LcdImageLibrary data, string profile, Action persist)
    {
        bool changed = !ReferenceEquals(library, data);
        library = data;
        save = persist;
        IsEnabled = !importing;
        ProfileCaption.Text = $"Profile   ·   {profile}";
        if (changed)
        {
            refreshing = true;
            Search.Clear();
            Status.Text = "";
            HistoryTab.IsChecked = data.Folder == null && data.History.Count > 0;
            LibraryTab.IsChecked = !history;
            refreshing = false;
        }
        if (IsVisible) Reload(changed ? null : selected?.Path);
    }

    internal void OpenEditor(Window owner, string title, int width, int height, Action<Guid>? apply, string? path)
    {
        if (library == null)
        {
            MessageBox.Show(owner, Status.Text, "LCD Images", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        bool modified = false;
        try
        {
            new LcdImageEditor(title, width, height, library, () => modified = true, apply, path)
                { Owner = owner }.ShowDialog();
            if (modified) save();
        }
        catch (Exception ex) when (LcdImageLibrary.ImageError(ex))
        {
            MessageBox.Show(owner, ex.Message, "LCD Images", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        if (IsVisible) Reload(selected?.Path);
    }

    internal void Unavailable(string message)
    {
        library = null;
        scan++;
        preview++;
        catalog = [];
        Folder.ItemsSource = Files.ItemsSource = null;
        Preview.Source = null;
        ProfileCaption.Text = "";
        IsEnabled = false;
        Notice(message, true);
    }

    private void Notice(string message, bool error = false)
    {
        Status.Foreground = error ? Brushes.Khaki : (Brush)FindResource("Accent");
        Status.Text = message;
    }

    private void Commit(string message)
    {
        try { save(); Notice(message); }
        catch (IOException ex) { Notice(ex.Message, true); }
    }

    private async void Reload(string? prefer = null)
    {
        if (library is not { } data) return;
        int ticket = ++scan;
        refreshing = true;
        Folder.ItemsSource = data.Folders.Select(f => new FolderChoice(f)).ToArray();
        Folder.SelectedValue = data.Folder;
        Folder.IsEnabled = Forget.IsEnabled = data.Folder != null;
        NoFolder.Visibility = data.Folder == null ? Visibility.Visible : Visibility.Collapsed;
        refreshing = false;
        catalog = [];
        ShowFiles(history ? prefer : null);
        if (data.Folder is not string path) return;
        if (!history) EmptyList.Text = "Reading folder…";
        try
        {
            var items = await Task.Run(() =>
            {
                if (!Directory.Exists(path)) throw new DirectoryNotFoundException("Library folder unavailable. Reconnect it or choose another folder.");
                return LcdImageLibrary.Catalog(path);
            });
            if (ticket != scan) return;
            catalog = items;
            if (!history) ShowFiles(prefer);
            else LibraryTab.Content = $"Image Library  ({catalog.Length})";
        }
        catch (Exception ex) when (LcdImageLibrary.ImageError(ex))
        {
            if (ticket == scan) Notice(ex.Message, true);
        }
    }

    private void ShowFiles(string? prefer = null)
    {
        if (library == null) return;
        LibraryTab.Content = $"Image Library  ({catalog.Length})";
        HistoryTab.Content = $"Load History  ({library.History.Count})";
        HistoryActions.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        DropHint.Text = history ? "Images loaded outside your library folders. Forgetting an entry keeps the original file."
            : library.Folder == null ? "Add a folder to browse its images. Imports without a folder go to Load History."
            : "Drop PNG or JPEG files here to import them.";
        string term = Search.Text.Trim();
        IEnumerable<string> paths = history ? library.History : catalog;
        var entries = paths.Select(p => new Entry(p)).Where(e => e.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        Files.ItemsSource = entries;
        EmptyList.Text = entries.Length != 0 ? "" : term.Length > 0 ? "No matching images."
            : history ? "No images in Load History." : library.Folder == null ? "Add your first library folder to get started."
            : "No PNG or JPEG images in this folder.";
        Files.SelectedItem = entries.FirstOrDefault(e => LcdImageLibrary.Paths.Equals(e.Path, prefer)) ?? entries.FirstOrDefault();
        if (selected != null) Files.ScrollIntoView(selected);
        else ClearPreview();
    }

    private void ClearPreview()
    {
        preview++;
        Preview.Source = null;
        FileName.Text = "Preview";
        Location.Text = Dimensions.Text = "";
        PreviewMessage.Text = "Select an image to preview it.";
        UpdateActions();
    }

    // Only realized list rows need thumbnails. A recycled row may be showing
    // a different image by the time an earlier file read completes.
    private readonly SemaphoreSlim thumbnailSlots = new(2);
    private void ShowThumbnail(object sender, RoutedEventArgs e) => LoadThumbnail((Image)sender);
    private void ThumbnailChanged(object sender, DependencyPropertyChangedEventArgs e) => LoadThumbnail((Image)sender);
    private void HideThumbnail(object sender, RoutedEventArgs e)
    {
        var image = (Image)sender;
        image.Tag = null;
        image.Source = null;
    }

    private async void LoadThumbnail(Image image)
    {
        if (!image.IsLoaded || image.DataContext is not Entry item || ReferenceEquals(image.Tag, item)) return;
        image.Tag = item;
        image.Source = null;
        await thumbnailSlots.WaitAsync();
        try
        {
            if (!ReferenceEquals(image.Tag, item)) return;
            var bitmap = await Task.Run(() => LcdImageLibrary.Decode(item.Path, 108, out _, out _));
            if (ReferenceEquals(image.Tag, item)) image.Source = bitmap;
        }
        catch (Exception ex) when (LcdImageLibrary.ImageError(ex)) { /* Selection explains unavailable files. */ }
        finally { thumbnailSlots.Release(); }
    }

    private async void SelectFile(object sender, SelectionChangedEventArgs e)
    {
        ClearPreview();
        if (selected is not { } item) return;
        int ticket = preview;
        FileName.Text = item.Name;
        Location.Text = item.Path;
        PreviewMessage.Text = "Loading preview…";
        try
        {
            var info = await Task.Run(() =>
            {
                var image = LcdImageLibrary.Decode(item.Path, 1200, out int width, out int height);
                return (image, width, height);
            });
            if (ticket != preview) return;
            Preview.Source = info.image;
            PreviewMessage.Text = "";
            Dimensions.Text = $"{info.width} × {info.height} px";
            UpdateActions();
        }
        catch (Exception ex) when (LcdImageLibrary.ImageError(ex))
        {
            if (ticket == preview) PreviewMessage.Text = "Image unavailable. Check the file and click Refresh.";
        }
    }

    private void FilterChanged(object sender, TextChangedEventArgs e)
    {
        if (!refreshing) ShowFiles(selected?.Path);
    }

    private void ChangeSource(object sender, RoutedEventArgs e)
    {
        if (library == null || refreshing) return;
        if (Search.Text.Length > 0) Search.Clear();
        else ShowFiles();
    }

    private void RefreshClick(object sender, RoutedEventArgs e)
    {
        Notice("");
        Reload(selected?.Path);
    }

    private void AddFolder(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Add an LCD image folder" };
        if (library?.Folder != null) picker.InitialDirectory = library.Folder;
        if (picker.ShowDialog(Window.GetWindow(this)) == true) Activate(picker.FolderName);
    }

    private void ChooseFolder(object sender, SelectionChangedEventArgs e)
    {
        if (!refreshing && Folder.SelectedValue is string path) Activate(path);
    }

    private void Activate(string path)
    {
        library!.SelectFolder(path);
        Commit("Library folder saved to this profile.");
        SwitchView(false);
    }

    private void ForgetFolder(object sender, RoutedEventArgs e)
    {
        if (library?.Folder == null || MessageBox.Show(Window.GetWindow(this),
            $"Remove this folder from the profile? Files will stay on disk.\n\n{library.Folder}", "LCD Images",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        library.ForgetFolder();
        Commit("Folder removed from this profile. Files are unchanged.");
        SwitchView(false);
    }

    private void ForgetImage(object sender, RoutedEventArgs e)
    {
        if (library == null || selected == null || !history) return;
        library.History.Remove(selected.Path);
        Commit("Entry removed from Load History. The original file is unchanged.");
        ShowFiles();
    }

    private void SwitchView(bool recent, string? prefer = null)
    {
        refreshing = true;
        Search.Clear();
        (recent ? HistoryTab : LibraryTab).IsChecked = true;
        refreshing = false;
        Reload(prefer);
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = LcdImageLibrary.Filter, Multiselect = true, CheckFileExists = true };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) OfferImport(picker.FileNames);
    }

    private void DragFiles(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropFiles(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) OfferImport(paths);
    }

    private async void CopySelected(object sender, RoutedEventArgs e)
    {
        if (selected != null && history) await ImportFiles([selected.Path], true);
    }

    private async void OfferImport(string[] paths)
    {
        if (library == null || importing) return;
        if (!paths.Any(LcdImageLibrary.IsImage)) { Notice("Choose PNG or JPEG images.", true); return; }
        bool copy = false;
        if (library.Folder is string folder && paths.Any(path => LcdImageLibrary.IsImage(path) && !library.InLibrary(path)))
        {
            try
            {
                if (paths.All(p => LcdImageLibrary.AlreadyStored(p, folder)))
                {
                    await ImportFiles(paths,true);
                    return;
                }
            }
            catch (Exception ex) when (LcdImageLibrary.ImageError(ex)) { Notice(ex.Message,true); return; }
            var result = MessageBox.Show(Window.GetWindow(this),
                $"Add the selected images to your library folder?\n\n{folder}\n\nChoose No to keep external images in Load History only.",
                "LCD Images", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (result == MessageBoxResult.Cancel) return;
            copy = result == MessageBoxResult.Yes;
        }
        await ImportFiles(paths, copy);
    }

    private async Task ImportFiles(string[] paths, bool copy)
    {
        if (library is not { } data || importing) return;
        importing = true;
        IsEnabled = false;
        Notice("Checking images…");
        string? destination = copy ? data.Folder : null;
        var results = new List<(string Path,bool Copied)>();
        int errors = 0;
        string? error = null;
        try
        {
            await Task.Run(() =>
            {
                foreach (string path in paths.Distinct(LcdImageLibrary.Paths))
                {
                    try
                    {
                        LcdImageLibrary.Decode(path, 128, out _, out _);
                        results.Add(destination == null ? (path,false) : LcdImageLibrary.CopyToFolder(path, destination));
                    }
                    catch (Exception ex) when (LcdImageLibrary.ImageError(ex))
                    {
                        errors++;
                        error ??= $"{Path.GetFileName(path)} could not be loaded or copied.";
                    }
                }
            });
            if (!ReferenceEquals(library, data)) return;
            if (results.Count == 0) { Notice(error ?? "Choose PNG or JPEG images.", true); return; }
            foreach (var result in results) data.Remember(result.Path);
            var last = results[^1].Path;
            bool outside = !data.InLibrary(last);
            if (!outside) data.SelectFolder(Path.GetDirectoryName(last)!);
            int added = results.Count(r => r.Copied);
            string summary = destination == null ? $"Loaded {results.Count}." : $"Copied {added}.";
            if (destination != null && results.Count > added) summary += $" Skipped {results.Count-added} already in the folder.";
            Commit(errors == 0 ? summary : $"{summary} Failed to import {errors}. {error}");
            SwitchView(outside, last);
        }
        finally { importing = false; IsEnabled = library != null; }
    }

    internal void SetScreens(LcdTarget[] targets)
    {
        if (Screens.ItemsSource is LcdTarget[] previous && previous.SequenceEqual(targets)) return;
        var chosen = Screens.SelectedItem as LcdTarget;
        Screens.ItemsSource = targets;
        Screens.SelectedItem = targets.FirstOrDefault(t => t == chosen) ?? (targets.Length == 1 ? targets[0] : null);
        Screens.Visibility = targets.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoScreen.Visibility = targets.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateActions();
    }

    private void UpdateActions()
    {
        Prepare.IsEnabled = Preview.Source != null && Screens.SelectedItem != null;
        Copy.IsEnabled = Preview.Source != null && library?.Folder != null;
        Remove.IsEnabled = history && selected != null;
    }

    private void ScreenChanged(object sender, SelectionChangedEventArgs e) => UpdateActions();
    private void PrepareClick(object sender, RoutedEventArgs e)
    {
        if (selected != null && Screens.SelectedItem is LcdTarget target && Preview.Source != null)
            PrepareRequested?.Invoke(target, selected.Path);
    }
}
