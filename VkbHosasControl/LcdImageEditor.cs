using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private Window? lcdManagement;
    private Action? refreshLcdManagement;
    private readonly LcdImagesPage lcdImages = new();

    private void BindLcdLibrary()
    {
        if (Owner is MainWindow main) main.BindLcdImages(lcdImages);
        UpdateLcdScreens();
    }

    private bool LocalLcdAvailable => live && !OnRemotePage && gridManagementUnavailable == null &&
        report is { RemoteToken: null };

    private void UpdateLcdScreens()
    {
        if (!LocalLcdAvailable || report is not { } current)
        {
            lcdImages.SetScreens([]);
            return;
        }
        var targets = new List<LcdTarget>();
        foreach (var block in current.Items)
        {
            if (block.Settings is not { Length: > 0 } rows) continue;
            if (!Array.Exists(rows, static row => row.SurfaceWidth.HasValue)) continue;
            foreach (var screen in Screens(rows))
                if (screen.Sized)
                    targets.Add(new(current.GridId, current.SeatId, block.Id, screen.Key,
                        screen.Width!.Value, screen.Height!.Value, $"{block.Name} · {screen.Title} · {screen.Width} × {screen.Height}"));
        }
        lcdImages.SetScreens(targets.ToArray());
    }

    private void PrepareLibraryImage(LcdTarget target, string path)
    {
        if (!LocalLcdAvailable || report is not { } current || current.GridId != target.Grid ||
            current.SeatId != target.Seat || current.Items.FirstOrDefault(b => b.Id == target.Block) is not { } block) return;
        var screen = Screens(block.Settings ?? []).FirstOrDefault(s => s.Key == target.Screen &&
            s.Width == target.Width && s.Height == target.Height);
        if (screen != null) PrepareImage(this, current, block, screen, path);
    }

    private void OpenLcdManagement(Equipment block)
    {
        if (report is not { } context) return;
        if (lcdManagement != null) { lcdManagement.Activate(); return; }
        var dialog = new Window
        {
            Owner = this, Title = $"LCD Screen Management · {block.Name}", Width = 620, Height = 690,
            MinWidth = 355, MinHeight = 310, Background = Shell, Foreground = Text,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        var picker = new ComboBox { DisplayMemberPath = nameof(SurfaceChoice.Title), SelectedValuePath = nameof(SurfaceChoice.Key) };
        var banner = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
        var settings = new StackPanel();
        var layout = new DockPanel { Margin = new Thickness(16) };
        var header = new StackPanel();
        header.Children.Add(new Label { Content = "Screen", Target = picker, Foreground = Text });
        header.Children.Add(picker);
        header.Children.Add(banner);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(new ScrollViewer { Content = settings, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dialog.Content = layout;
        lcdManagement = dialog;
        bool updatingPicker = false;
        string? lastKeys = null;
        string? lastRender = null;
        picker.SelectionChanged += (_, _) => { if (!updatingPicker) Refresh(); };
        refreshLcdManagement = Refresh;
        dialog.Closed += (_, _) =>
        {
            refreshLcdManagement = null;
            lcdManagement = null;
        };
        Refresh();
        dialog.Show();

        void Refresh()
        {
            var latest = live && report?.GridId == context.GridId && report?.SeatId == context.SeatId
                ? report.Items.FirstOrDefault(item => item.Id == block.Id)
                : null;
            var rows = latest?.Settings ?? [];
            var screens = Screens(rows).ToArray();
            string keys = JsonSerializer.Serialize(screens);
            if (keys != lastKeys)
            {
                lastKeys = keys;
                var previous = picker.SelectedValue as string;
                updatingPicker = true;
                picker.ItemsSource = screens;
                picker.SelectedValue = screens.Any(screen => screen.Key == previous) ? previous : screens.FirstOrDefault()?.Key;
                updatingPicker = false;
            }
            var selected = picker.SelectedItem as SurfaceChoice;
            bool ready = selected != null && pending == null && gridManagementUnavailable == null;
            var options = selected == null ? [] : rows.Where(row => row.Id.StartsWith(selected.Key + "-", StringComparison.Ordinal)).ToArray();
            string render = JsonSerializer.Serialize(new { Options = options, Ready = ready });
            if (render == lastRender) return;
            lastRender = render;
            banner.Text = selected == null ? "Return to this block’s grid to edit its screens."
                : $"{selected.Width} × {selected.Height} px" + (ready ? "" : " · Editing unavailable");
            settings.Children.Clear();
            if (selected is { Sized: true } && Owner is MainWindow)
            {
                AddSection("OCS Image Tools");
                settings.Children.Add(ActionButton("Prepare Image…", () => PrepareImage(dialog, context, block, selected)));
            }
            if (options.Length > 0) AddSection("Native SE2 Options");
            foreach (var option in options)
                AddBlockSetting(option, [option], [block.Id], ready, settings, dialog);

            void AddSection(string title) => settings.Children.Add(new TextBlock
            {
                Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 6)
            });
        }
    }

    private sealed record SurfaceChoice(string Key, string Title, int? Width, int? Height, bool SupportsLocalImages)
    {
        internal bool Sized => Width is > 0 and <= 4096 && Height is > 0 and <= 4096;
    }

    private static IEnumerable<SurfaceChoice> Screens(BlockSetting[] rows) => rows
        .Where(row => row.Id.StartsWith("lcd-", StringComparison.Ordinal) && row.Id.EndsWith("-text", StringComparison.Ordinal))
        .Select(row => new SurfaceChoice(row.Id[..^5], row.Label.EndsWith(" Text", StringComparison.OrdinalIgnoreCase)
            ? row.Label[..^5] : row.Label, row.SurfaceWidth, row.SurfaceHeight, row.SupportsLocalImages));

    private void PrepareImage(Window owner, Report context, Equipment block, SurfaceChoice screen, string? path = null)
    {
        if (!screen.Sized) return;
        // Control Panel can open the editor before anyone visits the Library tab.
        if (path == null && Owner is MainWindow main) main.BindLcdImages(lcdImages);
        lcdImages.OpenEditor(owner, $"{block.Name} · {screen.Title}", screen.Width!.Value, screen.Height!.Value,
            screen.SupportsLocalImages ? id =>
            {
                var current = report?.Items.FirstOrDefault(item => item.Id == block.Id);
                if (!live || pending != null || gridManagementUnavailable != null || report?.GridId != context.GridId ||
                    report.SeatId != context.SeatId || report.RemoteToken != context.RemoteToken ||
                    !Screens(current?.Settings ?? []).Contains(screen))
                    throw new InvalidOperationException("Return to the same grid and screen and wait for any pending changes.");
                Send("ApplyLocalLcdImage", itemIds: [block.Id], name: screen.Key[4..], value: id.ToString("N"));
                if (pending == null) throw new IOException("Could not send the LCD image request.");
            } : null, path);
    }
}

public partial class MainWindow
{
    private Profile? lcdProfile;
    private LcdImageLibrary? lcdLibrary;
    private LcdImageLibrary CurrentLcdLibrary()
    {
        if (lcdLibrary == null || !ReferenceEquals(lcdProfile, profile))
        {
            lcdLibrary = LcdImageLibrary.Read(profile.Data[LcdImageLibrary.Key]);
            lcdProfile = profile;
        }
        return lcdLibrary;
    }

    private void SaveLibrary(LcdImageLibrary library)
    {
        if (!ReferenceEquals(profile, lcdProfile) || !ReferenceEquals(library, lcdLibrary)) return;
        try { library.Save(profile, Profile.Active, selectedProfilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Change("Could not save the LCD library. " + ex.Message);
            throw new IOException("Could not save the library. Use Save Changes to retry. " + ex.Message, ex);
        }
    }

    internal void BindLcdImages(LcdImagesPage page)
    {
        try
        {
            var library = CurrentLcdLibrary();
            page.Bind(library, ProfileDisplayName(selectedProfilePath), () => SaveLibrary(library));
        }
        catch (JsonException) { page.Unavailable("The LCD library in this profile could not be read."); }
    }
}

internal sealed class LcdImageEditor : Window
{
    private readonly LcdImageLibrary library;
    private readonly Action changed;
    private readonly int width;
    private readonly int height;
    private readonly ComboBox catalog = new() { MinWidth = 220, MaxWidth = 345 };
    private readonly ComboBox history = new() { MinWidth = 220, MaxWidth = 345 };
    private readonly ComboBox folder = new() { MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left,
        DisplayMemberPath = nameof(ImageEntry.Name), SelectedValuePath = nameof(ImageEntry.Path) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Image preview = new() { Stretch = Stretch.Uniform };
    private readonly ComboBox mode = new() { ItemsSource = new[] { "Fit", "Fill" }, SelectedIndex = 0 };
    private readonly Slider zoom = new() { Minimum = 1, Maximum = 4, Value = 1 };
    private readonly Slider horizontal = new() { Minimum = -1, Maximum = 1 };
    private readonly Slider vertical = new() { Minimum = -1, Maximum = 1 };
    private readonly Button export = new() { Content = "Export LCD PNG…", IsEnabled = false };
    private readonly Button applyDirect = new() { Content = "Apply Local Image…", IsEnabled = false };
    private BitmapSource? source;
    private string? sourcePath;
    private bool updating;

    internal LcdImageEditor(string surface, int width, int height, LcdImageLibrary library, Action changed,
        Action<Guid>? apply = null, string? initialPath = null)
    {
        this.width = width;
        this.height = height;
        this.library = library;
        this.changed = changed;
        Title = "LCD Image Manager";
        Width = 680;
        Height = 760;
        MinWidth = 440;
        MinHeight = 415;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)FindResource("Shell");
        Foreground = (Brush)FindResource("Text");

        var body = new StackPanel { Margin = new Thickness(18) };
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        body.Children.Add(new TextBlock
        {
            Text = $"{surface} · {width} × {height} px", FontSize = 20,
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        Row(Button("Choose Library Folder…", ChooseFolder), Button("Import PNG or JPG…", Browse));
        Adjust("Library folder", folder);
        folder.SelectionChanged += (_, _) =>
        {
            if (folder.SelectedValue is string selected && !LcdImageLibrary.Paths.Equals(selected, library.Folder))
                Run(() => { library.SelectFolder(selected); changed(); RefreshLists(); });
        };
        Picker("Image Library", catalog);
        Picker("Load History", history);
        var drop = new Border
        {
            Child = preview, AllowDrop = true, Height = 265, Background = Brushes.Black,
            BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 8, 0, 0), ToolTip = "Drop a PNG or JPG here."
        };
        drop.Drop += (_, args) =>
        {
            if (args.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
                Run(() => Load(files[0], offerCopy: true));
        };
        body.Children.Add(drop);
        body.Children.Add(new TextBlock { Text = "Drop a PNG or JPG on the preview", Margin = new Thickness(0, 4, 0, 0) });
        Adjust("Fit or Fill", mode);
        Adjust("Zoom", zoom);
        Adjust("Horizontal position", horizontal);
        Adjust("Vertical position", vertical);
        mode.SelectionChanged += (_, _) => UpdateFraming();
        foreach (var slider in new[] { zoom, horizontal, vertical })
            slider.ValueChanged += (_, _) => UpdateFraming();
        export.Click += (_, _) => Run(Export);
        if (apply != null)
        {
            applyDirect.Margin = new Thickness(0,0,8,0);
            applyDirect.Click += (_, _) => Run(() => ApplyDirect(apply));
            Row(applyDirect, export);
        }
        else Row(export);
        body.Children.Add(new TextBlock
        {
            Text = apply != null
                ? "Apply Local Image is an experimental Single Player preview. Use Export PNG to prepare an image for the SE2 Mod SDK."
                : "Register the exported PNG with the SE2 Mod SDK. After SE2 loads the image, select it in this LCD’s image list.",
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(status);
        Run(RefreshLists);
        if (initialPath != null) Run(() => Load(initialPath, offerCopy: false));

        void Row(params UIElement[] elements)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            foreach (var element in elements) row.Children.Add(element);
            body.Children.Add(row);
        }

        void Picker(string caption, ComboBox picker)
        {
            picker.DisplayMemberPath = "Name";
            picker.SelectedValuePath = "Path";
            var label = new Label { Content = caption, Target = picker, Foreground = Foreground };
            Row(label, picker, Button("Open", () =>
            {
                if (picker.SelectedValue is string path) Load(path, offerCopy: false);
            }));
        }

        void Adjust(string caption, Control control)
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
            var label = new Label { Content = caption, Target = control, Width = 155, Foreground = Foreground };
            DockPanel.SetDock(label, Dock.Left);
            row.Children.Add(label);
            row.Children.Add(control);
            body.Children.Add(row);
        }
    }

    private Button Button(string name, Action action)
    {
        var button = new Button { Content = name, Margin = new Thickness(0, 0, 8, 0) };
        button.Click += (_, _) => Run(action);
        return button;
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception error) when (LcdImageLibrary.ImageError(error))
        {
            status.Text = error.Message;
        }
    }

    private void RefreshLists()
    {
        folder.ItemsSource = library.Folders.Select(p => new ImageEntry(
            $"{new DirectoryInfo(p).Name}  ·  {p}",p)).ToArray();
        folder.SelectedValue = library.Folder;
        folder.ToolTip = library.Folder;
        folder.IsEnabled = library.Folders.Count > 0;
        catalog.ItemsSource = LcdImageLibrary.Catalog(library.Folder).Select(Entry).ToArray();
        history.ItemsSource = library.History.Select(Entry).ToArray();
        catalog.SelectedValue = history.SelectedValue = sourcePath;

        static ImageEntry Entry(string path) => new(Path.GetFileName(path), path);
    }

    private void ChooseFolder()
    {
        var picker = new OpenFolderDialog { Title = "Choose an LCD image library folder" };
        if (Directory.Exists(library.Folder)) picker.InitialDirectory = library.Folder!;
        if (picker.ShowDialog(this) != true) return;
        library.SelectFolder(picker.FolderName);
        changed();
        RefreshLists();
    }

    private void Browse()
    {
        var picker = new OpenFileDialog { Filter = LcdImageLibrary.Filter, CheckFileExists = true };
        if (picker.ShowDialog(this) == true) Load(picker.FileName, offerCopy: true);
    }

    private void Load(string path, bool offerCopy)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException("That image is no longer available. Browse to its new location.");
        var bitmap = LcdImageLibrary.Decode(file.FullName, 4096, out _, out _);
        string selected = file.FullName;
        status.Text = "";
        if (!library.InLibrary(selected) && offerCopy && Directory.Exists(library.Folder))
        {
            if (LcdImageLibrary.AlreadyStored(selected, library.Folder!))
                status.Text = "The library already contains a file with the same name and size.";
            else if (MessageBox.Show(this, "Add to your library folder?", Title, MessageBoxButton.YesNo,
                MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                selected = LcdImageLibrary.CopyToFolder(selected, library.Folder!).Path;
            }
        }
        library.Remember(selected);
        source = bitmap;
        sourcePath = selected;
        var saved = library.Framing.GetValueOrDefault(FramingKey) ?? new(false, 1, 0, 0);
        updating = true;
        mode.SelectedIndex = saved.Fill ? 1 : 0;
        zoom.Value = saved.Zoom;
        horizontal.Value = saved.X;
        vertical.Value = saved.Y;
        updating = false;
        export.IsEnabled = true;
        applyDirect.IsEnabled = true;
        RefreshLists();
        RenderPreview();
        changed();
    }

    private string FramingKey => $"{width}x{height}|{sourcePath}";

    internal void CheckLoadedImage(string path, double expectedZoom)
    {
        if (sourcePath != path || zoom.Value != expectedZoom || preview.Source == null || catalog.SelectedValue as string != path)
            throw new InvalidDataException("The selected LCD image did not reopen with the saved framing.");
    }

    private void UpdateFraming()
    {
        if (updating || source == null) return;
        library.Framing[FramingKey] = new(mode.SelectedIndex == 1, zoom.Value, horizontal.Value, vertical.Value);
        RenderPreview();
        changed();
    }

    private void RenderPreview()
    {
        double scale = Math.Min(600d / width, 265d / height);
        preview.Source = Render(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    private BitmapSource Render(int targetWidth, int targetHeight)
    {
        var bitmap = source!;
        double xScale = (double)targetWidth / bitmap.PixelWidth;
        double yScale = (double)targetHeight / bitmap.PixelHeight;
        double scale = (mode.SelectedIndex == 1 ? Math.Max(xScale, yScale) : Math.Min(xScale, yScale)) * zoom.Value;
        double imageWidth = bitmap.PixelWidth * scale;
        double imageHeight = bitmap.PixelHeight * scale;
        double x = (targetWidth - imageWidth) * .5 + horizontal.Value * Math.Abs(targetWidth - imageWidth) * .5;
        double y = (targetHeight - imageHeight) * .5 + vertical.Value * Math.Abs(targetHeight - imageHeight) * .5;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.Black, null, new Rect(0, 0, targetWidth, targetHeight));
            drawing.DrawImage(bitmap, new Rect(x, y, imageWidth, imageHeight));
        }
        var result = new RenderTargetBitmap(targetWidth, targetHeight, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        return result;
    }

    private void Export()
    {
        var picker = new SaveFileDialog { Filter = "PNG image|*.png", DefaultExt = ".png",
            FileName = $"{Path.GetFileNameWithoutExtension(sourcePath)}-{width}x{height}.png" };
        if (picker.ShowDialog(this) != true) return;
        if (string.Equals(picker.FileName, sourcePath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a different file name to keep the original image.");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Render(width, height)));
        using var stream = File.Create(picker.FileName);
        encoder.Save(stream);
        status.Text = $"Exported {width} × {height} PNG. Register it in the SE2 Mod SDK before selecting it on the LCD.";
    }

    private void ApplyDirect(Action<Guid> apply)
    {
        if (MessageBox.Show(this,
            "Replace the image rotation on this LCD with the prepared image? This local preview requires the matching OCS game plugin.",
            Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        LcdDds.Store(Render(width, height), apply);
        status.Text = "Sent. Check the Control Panel for confirmation and the selected LCD for the image.";
    }

    private sealed record ImageEntry(string Name, string Path);
}

internal static class LcdDds
{
    internal static void Store(BitmapSource bitmap, Action<Guid> apply)
    {
        var id = Guid.NewGuid();
        string directory = Path.Combine(App.DataHome,
            "SpaceEngineers2", "AppData", "OcsLcdImages");
        Directory.CreateDirectory(directory);
        string asset = Path.Combine(directory, id.ToString("N") + ".dds");
        string temporary = asset + ".tmp";
        try
        {
            using (var stream = File.Open(temporary, FileMode.CreateNew))
                Write(stream, bitmap);
            File.Move(temporary, asset);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        try { apply(id); }
        catch
        {
            File.Delete(asset);
            throw;
        }
    }
    internal static void Write(Stream stream, BitmapSource bitmap)
    {
        int width = bitmap.PixelWidth;
        int height = bitmap.PixelHeight;
        int pitch = checked(width * 4);
        var pixels = new byte[checked(pitch * height)];
        bitmap.CopyPixels(pixels, pitch, 0);
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(0x20534444u); // DDS magic
        writer.Write(124u);
        writer.Write(0x100Fu); // Caps, dimensions, pitch, and pixel format
        writer.Write(height);
        writer.Write(width);
        writer.Write(pitch);
        writer.Write(0u); // Depth
        writer.Write(1u); // One mip level
        for (int i = 0; i < 11; i++) writer.Write(0u);
        writer.Write(32u);
        writer.Write(4u); // FourCC
        writer.Write(0x30315844u); // DX10
        for (int i = 0; i < 5; i++) writer.Write(0u);
        writer.Write(0x1000u); // Texture
        for (int i = 0; i < 4; i++) writer.Write(0u);
        writer.Write(91u); // DXGI_FORMAT_B8G8R8A8_UNORM_SRGB
        writer.Write(3u); // D3D10_RESOURCE_DIMENSION_TEXTURE2D
        writer.Write(0u);
        writer.Write(1u); // One texture
        writer.Write(3u); // Opaque alpha
        writer.Write(pixels);
    }
}
