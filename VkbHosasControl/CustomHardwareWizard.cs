using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed class CustomHardwareWizard : Window
{
    internal sealed record InputRow(InputId Input, string Label, double? X = null, double? Y = null);

    private sealed class EditableInput(InputRow row) : INotifyPropertyChanged
    {
        private string label = row.Label;

        public string InputName => row.Input.Display;
        public string Label
        {
            get => label;
            set
            {
                label = value;
                Notify();
            }
        }
        public string Callout => X.HasValue && Y.HasValue ? "Placed" : "";
        internal double? X { get; private set; } = row.X;
        internal double? Y { get; private set; } = row.Y;

        internal void Place(double? x, double? y)
        {
            X = x;
            Y = y;
            Notify(nameof(Callout));
        }

        internal InputRow Freeze() => new(row.Input, string.IsNullOrWhiteSpace(Label) ? InputName : Label.Trim(), X, Y);

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private static readonly Brush ForegroundBrush = MfdDisplayWindow.ColorBrush("#E0F1F9");
    private static readonly Brush BackgroundBrush = MfdDisplayWindow.ColorBrush("#101B27");
    private static readonly Brush SurfaceBrush = MfdDisplayWindow.ColorBrush("#0B141E");
    private static readonly Brush AccentBrush = MfdDisplayWindow.ColorBrush("#6CD7EE");
    private static readonly Brush MutedBrush = MfdDisplayWindow.ColorBrush("#A8BBC9");

    private readonly EditableInput[] rows;
    private readonly TextBox name;
    private readonly DataGrid inputs;
    private readonly Grid preview = new() { Background=SurfaceBrush, ClipToBounds=true, MinHeight=120 };
    private readonly Image photo = new() { Stretch=Stretch.Uniform, IsHitTestVisible=false };
    private readonly Canvas markers = new() { IsHitTestVisible=false };
    private readonly TextBlock photoMessage = new()
    {
        Text = "No photo selected", Foreground=MutedBrush, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(14),
        HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center
    };
    private readonly TextBlock status = new() { TextWrapping=TextWrapping.Wrap, Foreground=MutedBrush };
    private readonly Button clearPlacement = new() { Content="Clear placement", IsEnabled=false };
    private readonly Button removePhoto = new() { Content="Remove photo", IsEnabled=false };
    private BitmapSource? bitmap;

    internal string ModelName { get; private set; } = "";
    internal string? PhotoPath { get; private set; }
    internal bool PhotoRemoved { get; private set; }
    internal bool SaveProfile { get; private set; }
    internal IReadOnlyList<InputRow> Inputs { get; private set; } = [];

    internal CustomHardwareWizard(string suggestedName, IEnumerable<InputRow> detected, BitmapSource? existingPhoto = null, Guid? deviceId = null, bool allowProfileSave = true)
    {
        rows = detected.Select(row => new EditableInput(row)).ToArray();
        Title = "Add custom hardware";
        Width = 850;
        Height = 570;
        MinWidth = 650;
        MinHeight = 430;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = BackgroundBrush;
        Foreground = ForegroundBrush;
        FontSize = 13;

        var shell = new DockPanel { Margin=new Thickness(18), LastChildFill=true };
        Content = shell;
        var intro = new StackPanel { Margin=new Thickness(0,0,0,12) };
        intro.Children.Add(MfdDisplayWindow.Label("Add custom hardware",AccentBrush,23));
        var naming = new DockPanel { Margin=new Thickness(0,6,0,0) };
        var nameLabel = new Label { Content="_Model name", Foreground=ForegroundBrush, Padding=new Thickness(0,0,10,0), VerticalAlignment=VerticalAlignment.Center };
        DockPanel.SetDock(nameLabel,Dock.Left);
        naming.Children.Add(nameLabel);
        name = new TextBox { Text=suggestedName, MaxLength=80, Padding=new Thickness(5,3,5,3) };
        nameLabel.Target = name;
        AutomationProperties.SetName(name,"Model name");
        naming.Children.Add(name);
        intro.Children.Add(naming);
        if (deviceId is Guid instance) intro.Children.Add(new HardwareFeedbackTest(this, instance));
        DockPanel.SetDock(intro,Dock.Top);
        shell.Children.Add(intro);

        var footer = new DockPanel { Margin=new Thickness(0,14,0,0), LastChildFill=true };
        var actions = new StackPanel { Orientation=Orientation.Horizontal };
        var cancel = new Button { Content="Cancel", IsCancel=true, MinWidth=78, Margin=new Thickness(0,0,6,0) };
        var finish = new Button { Content="Create hardware", IsDefault=true, MinWidth=135, Margin=new Thickness(0,0,6,0) };
        finish.Click += (_,_) => { SaveProfile = false; Finish(); };
        var save = new Button { Content=MainWindow.ProfileSaveLabel, ToolTip="Create hardware and save the current profile." };
        save.Click += (_,_) => { SaveProfile = true; Finish(); };
        actions.Children.Add(cancel);
        actions.Children.Add(finish);
        if (allowProfileSave) actions.Children.Add(save);
        DockPanel.SetDock(actions,Dock.Right);
        footer.Children.Add(actions);
        status.Margin = new Thickness(0,0,12,0);
        footer.Children.Add(status);
        DockPanel.SetDock(footer,Dock.Bottom);
        shell.Children.Add(footer);

        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star), MinWidth=265 });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(12) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star), MinWidth=275 });
        shell.Children.Add(content);

        var inputPane = new DockPanel();
        var inputHeader = new StackPanel { Margin=new Thickness(0,0,0,5) };
        inputHeader.Children.Add(MfdDisplayWindow.Label("Windows inputs",AccentBrush,16));
        inputHeader.Children.Add(MfdDisplayWindow.Label(rows.Length == 0
            ? "No inputs were detected. You can save the model and detect controls later."
            : "Double-click a label to rename it. Select a row to place its callout.",MutedBrush,12));
        DockPanel.SetDock(inputHeader,Dock.Top);
        inputPane.Children.Add(inputHeader);
        inputs = new DataGrid
        {
            ItemsSource=rows, AutoGenerateColumns=false, CanUserAddRows=false, CanUserDeleteRows=false,
            CanUserSortColumns=false, CanUserReorderColumns=false, SelectionMode=DataGridSelectionMode.Single,
            HeadersVisibility=DataGridHeadersVisibility.Column, SelectionUnit=DataGridSelectionUnit.FullRow,
            Background=SurfaceBrush, RowBackground=SurfaceBrush, AlternatingRowBackground=BackgroundBrush,
            Foreground=ForegroundBrush, GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush=BackgroundBrush
        };
        var headers = new Style(typeof(DataGridColumnHeader));
        headers.Setters.Add(new Setter(Control.ForegroundProperty,ForegroundBrush));
        headers.Setters.Add(new Setter(Control.BackgroundProperty,BackgroundBrush));
        headers.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(5,4,3,4)));
        inputs.ColumnHeaderStyle = headers;
        var cells = new Style(typeof(DataGridCell));
        cells.Setters.Add(new Setter(Control.ForegroundProperty,ForegroundBrush));
        var selection = new Trigger { Property=DataGridCell.IsSelectedProperty, Value=true };
        selection.Setters.Add(new Setter(Control.BackgroundProperty,MfdDisplayWindow.ColorBrush("#21475C")));
        cells.Triggers.Add(selection);
        inputs.CellStyle = cells;
        var editor = new Style(typeof(TextBox));
        editor.Setters.Add(new Setter(Control.ForegroundProperty,ForegroundBrush));
        editor.Setters.Add(new Setter(Control.BackgroundProperty,BackgroundBrush));

        AutomationProperties.SetName(inputs,"Detected Windows inputs");
        inputs.Columns.Add(new DataGridTextColumn { Header="Windows input", Binding=new Binding(nameof(EditableInput.InputName)), IsReadOnly=true, Width=new DataGridLength(100) });
        inputs.Columns.Add(new DataGridTextColumn { Header="Label", Binding=new Binding(nameof(EditableInput.Label)), EditingElementStyle=editor, Width=new DataGridLength(1,DataGridLengthUnitType.Star) });
        inputs.Columns.Add(new DataGridTextColumn { Header="Photo", Binding=new Binding(nameof(EditableInput.Callout)), IsReadOnly=true, Width=new DataGridLength(58) });
        inputs.SelectionChanged += (_,_) => DrawMarkers();
        inputPane.Children.Add(inputs);
        content.Children.Add(inputPane);

        var photoPane = new DockPanel();
        var photoHeader = new StackPanel { Margin=new Thickness(0,0,0,5) };
        photoHeader.Children.Add(MfdDisplayWindow.Label("Hardware photo (optional)",AccentBrush,16));
        photoHeader.Children.Add(MfdDisplayWindow.Label("Choose a photo, select an input, then click the control in the photo.",MutedBrush,12));
        var photoButtons = new WrapPanel { Margin=new Thickness(0,2,0,0) };
        var choosePhoto = new Button { Content="Choose photo", Margin=new Thickness(0,0,5,0) };
        choosePhoto.Click += (_,_) => ChoosePhoto();
        removePhoto.Margin = new Thickness(0,0,5,0);
        if (existingPhoto != null)
        {
            bitmap = existingPhoto;
            photo.Source = existingPhoto;
            removePhoto.IsEnabled = true;
            photoMessage.Visibility = Visibility.Collapsed;
        }
        removePhoto.Click += (_,_) => { PhotoRemoved = true; SetPhoto(null,null); };
        clearPlacement.Click += (_,_) =>
        {
            if (inputs.SelectedItem is not EditableInput selected) return;
            selected.Place(null,null);
            DrawMarkers();
        };
        photoButtons.Children.Add(choosePhoto);
        photoButtons.Children.Add(removePhoto);
        photoButtons.Children.Add(clearPlacement);
        photoHeader.Children.Add(photoButtons);
        DockPanel.SetDock(photoHeader,Dock.Top);
        photoPane.Children.Add(photoHeader);
        preview.Children.Add(photo);
        preview.Children.Add(photoMessage);
        preview.Children.Add(markers);
        preview.SizeChanged += (_,_) => DrawMarkers();
        preview.MouseLeftButtonDown += (_,e) => PlaceSelected(e.GetPosition(preview));
        photoPane.Children.Add(preview);
        Grid.SetColumn(photoPane,2);
        content.Children.Add(photoPane);
        if (rows.Length != 0) inputs.SelectedIndex = 0;
    }

    private void ChoosePhoto()
    {
        var chooser = new OpenFileDialog
        {
            Title="Choose a hardware photo",
            Filter="Image files (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png",
            CheckFileExists=true
        };
        if (chooser.ShowDialog(this) != true) return;
        try
        {
            using var stream = File.OpenRead(chooser.FileName);
            if (stream.Length > 16 * 1024 * 1024)
                throw new InvalidDataException("Choose a JPEG or PNG smaller than 16 MB.");
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 1600;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            PhotoRemoved = false;
            SetPhoto(chooser.FileName,image);
            status.Text = "The photo is ready. Select an input and click its location.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or System.Runtime.InteropServices.COMException)
        {
            status.Text = $"Could not load photo. {ex.Message}";
        }
    }

    private void SetPhoto(string? path, BitmapSource? image)
    {
        if (!string.Equals(path,PhotoPath,StringComparison.OrdinalIgnoreCase) || path == null)
            foreach (var row in rows) row.Place(null,null);
        PhotoPath = path;
        bitmap = image;
        photo.Source = image;
        photoMessage.Visibility = image != null ? Visibility.Collapsed : Visibility.Visible;
        removePhoto.IsEnabled = image != null;
        DrawMarkers();
    }

    private Rect PhotoBounds()
    {
        if (bitmap == null || preview.ActualWidth <= 0 || preview.ActualHeight <= 0)
            return Rect.Empty;
        double scale = Math.Min(preview.ActualWidth / bitmap.Width, preview.ActualHeight / bitmap.Height);
        double width = bitmap.Width * scale, height = bitmap.Height * scale;
        return new Rect((preview.ActualWidth-width)/2,(preview.ActualHeight-height)/2,width,height);
    }

    private void PlaceSelected(WpfPoint position)
    {
        if (inputs.SelectedItem is not EditableInput selected) return;
        var bounds = PhotoBounds();
        if (bounds.IsEmpty || !bounds.Contains(position)) return;
        selected.Place((position.X-bounds.Left)/bounds.Width,(position.Y-bounds.Top)/bounds.Height);
        DrawMarkers();
    }

    private void DrawMarkers()
    {
        if (inputs == null) return;
        markers.Children.Clear();
        var selected = inputs.SelectedItem as EditableInput;
        clearPlacement.IsEnabled = selected is { X: not null, Y: not null };
        var bounds = PhotoBounds();
        if (bounds.IsEmpty) return;
        foreach (var row in rows)
        {
            if (row.X is not double x || row.Y is not double y) continue;
            double size = row == selected ? 13 : 8;
            var marker = new Ellipse
            {
                Width=size, Height=size, Fill=row == selected ? AccentBrush : Brushes.White,
                Stroke=SurfaceBrush, StrokeThickness=1.5
            };
            Canvas.SetLeft(marker,bounds.Left+x*bounds.Width-size/2);
            Canvas.SetTop(marker,bounds.Top+y*bounds.Height-size/2);
            markers.Children.Add(marker);
        }
    }

    private void Finish()
    {
        inputs.CommitEdit(DataGridEditingUnit.Cell,true);
        inputs.CommitEdit(DataGridEditingUnit.Row,true);
        var candidate = name.Text.Trim();
        if (candidate.Length == 0)
        {
            status.Text = "Enter a model name.";
            name.Focus();
            return;
        }
        ModelName = candidate;
        Inputs = rows.Select(row => row.Freeze()).ToArray();
        DialogResult = true;
    }
}
