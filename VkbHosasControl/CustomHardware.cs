using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SharpDX.DirectInput;

namespace VkbHosasControl;

internal sealed record CustomHardwareDevice(string Name, string? Photo, CustomHardwareWizard.InputRow[] Inputs)
{
    private const int PhotoLimit = 3_000_000;
    internal const string Brand = "Custom";

    internal static CustomHardwareDevice? Read(Profile profile, Slot slot)
    {
        try { return (profile.Data["CustomDevices"] as JsonObject)?[slot.Id]?.Deserialize<CustomHardwareDevice>(); }
        catch (JsonException) { return null; }
    }

    internal void Store(Profile profile, Slot slot)
    {
        if (profile.Data["CustomDevices"] is not JsonObject layouts)
        {
            layouts = new JsonObject();
            profile.Data["CustomDevices"] = layouts;
        }
        layouts[slot.Id] = JsonSerializer.SerializeToNode(this);
    }

    internal Point[] Points(string device, bool photo) => Inputs
        .Where(row => !photo || row.X.HasValue && row.Y.HasValue)
        .Select(row => new Point($"custom/{row.Input.Kind}/{row.Input.Value}", row.Label,
            row.X ?? 0, row.Y ?? 0, row.Input.Kind == "Hat" ? "HatControl" : row.Input.Kind,
            row.Input with { Device = device }, row.Input.Kind == "Hat" ? HatLayout.EightWay : HatLayout.Unspecified))
        .ToArray();

    internal static string EncodePhoto(string path)
    {
        using var source = File.OpenRead(path);
        if (source.Length > 25_000_000) throw new InvalidDataException("Choose an image under 25 MB.");
        var image = Decode(source);
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        if (buffer.Length > PhotoLimit) throw new InvalidDataException("Choose a smaller photo.");
        return Convert.ToBase64String(buffer.ToArray());
    }

    internal ImageSource? Image()
    {
        if (string.IsNullOrWhiteSpace(Photo) || Photo.Length > PhotoLimit * 2) return null;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(Photo));
            return Decode(stream);
        }
        catch (Exception ex) when (ex is FormatException or IOException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    internal static BitmapImage Decode(Stream image)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = 1200;
        bitmap.StreamSource = image;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    internal static bool Valid(CustomHardwareDevice? model) =>
        model is { Name.Length: > 0 and <= 80, Inputs.Length: > 0 and <= 192 } &&
        (model.Photo == null || model.Image() != null) &&
        model.Inputs.All(row => row is { Label.Length: > 0 and <= 100, Input: not null } &&
            (row.Input.Kind == "Axis" && row.Input.Value is "X" or "Y" or "Z" or "RX" or "RY" or "RZ" or "Slider1" or "Slider2" ||
             row.Input.Kind == "Button" && int.TryParse(row.Input.Value, out var button) && button is > 0 and <= 128 ||
             row.Input.Kind == "Hat" && int.TryParse(row.Input.Value, out var pov) && pov is > 0 and <= 4) &&
            (row.X is null && row.Y is null || row.X is >= 0 and <= 1 && row.Y is >= 0 and <= 1)) &&
        model.Inputs.Select(row => (row.Input.Kind, row.Input.Value)).Distinct().Count() == model.Inputs.Length;
}

public partial class MainWindow
{
    private sealed record CustomDetected(SE2VkbHosas.VkbDevices.Device Device)
    {
        public string Name => $"{Device.Info.ProductName.Trim()} · {Device.Info.InstanceGuid.ToString("N")[..8]}";
    }

    private (Slot Slot, bool SaveProfile)? ShowCustomHardware(Window owner, Profile draft, Slot[] available, int initialSlot, bool allowProfileSave)
    {
        (Slot Slot, bool SaveProfile)? result = null;
        var body = new StackPanel { Margin = new Thickness(22) };
        var dialog = new Window
        {
            Owner = owner, Title = "Add Custom Hardware", Width = 560, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground
        };
        dialog.Content = body;
        body.Children.Add(new TextBlock { Text = "Choose a slot and the connected Windows controller.", TextWrapping = TextWrapping.Wrap });
        var slots = new ComboBox { ItemsSource = available, DisplayMemberPath = "Label", SelectedIndex = initialSlot,
            Margin = new Thickness(0, 10, 0, 8) };
        var devices = new ComboBox { DisplayMemberPath = "Name", Margin = new Thickness(0, 0, 0, 8) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 5) };
        var buttons = new WrapPanel();
        var edit = new Button { Content = "Set up device", Margin = new Thickness(0, 0, 6, 5) };
        var rescan = new Button { Content = "Scan again", Margin = new Thickness(0, 0, 6, 5) };
        var import = new Button { Content = "Import layout…", Margin = new Thickness(0, 0, 6, 5) };
        var export = new Button { Content = "Export layout…", Margin = new Thickness(0, 0, 0, 5) };
        buttons.Children.Add(edit);
        buttons.Children.Add(rescan);
        buttons.Children.Add(import);
        buttons.Children.Add(export);
        body.Children.Add(slots); body.Children.Add(devices); body.Children.Add(buttons); body.Children.Add(status);
        var hwnd = new WindowInteropHelper(this).Handle;
        hardware ??= new SE2VkbHosas.VkbDevices(_ => { });
        var snapshot = hardware.Poll(hwnd).Select(item => new CustomDetected(item)).ToArray();
        devices.ItemsSource = snapshot;
        devices.SelectedIndex = snapshot.Length == 1 ? 0 : -1;
        void Update()
        {
            edit.IsEnabled = import.IsEnabled = devices.SelectedItem is CustomDetected;
            export.IsEnabled = slots.SelectedItem is Slot slot && CustomHardwareDevice.Read(draft, slot) is not null;
            status.Text = devices.Items.Count == 0 ? "Connect a controller, then scan again." :
                "Use the detected Windows inputs as a starting point. A photo and callouts are optional.";
        }
        async void Rescan(object? _, RoutedEventArgs __)
        {
            rescan.IsEnabled = false;
            status.Text = "Scanning for Windows controllers…";
            await Task.Delay(2050);
            if (!dialog.IsVisible) return;
            Try(() =>
            {
                var previous = (devices.SelectedItem as CustomDetected)?.Device.Info.InstanceGuid;
                var found = hardware.Poll(hwnd).Select(item => new CustomDetected(item)).ToArray();
                devices.ItemsSource = found;
                devices.SelectedItem = found.FirstOrDefault(item => item.Device.Info.InstanceGuid == previous)
                    ?? (found.Length == 1 ? found[0] : null);
            });
            rescan.IsEnabled = true;
            Update();
        }
        rescan.Click += Rescan;
        slots.SelectionChanged += (_, _) => Update();
        devices.SelectionChanged += (_, _) => Update();
        void InDialog(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
                ArgumentException or InvalidOperationException or NotSupportedException or SharpDX.SharpDXException)
            {
                status.Text = ex.Message;
            }
        }
        void Accept(Slot slot, CustomDetected device, CustomHardwareDevice layout, bool saveProfile = false)
        {
            if (!CustomHardwareDevice.Valid(layout)) throw new InvalidDataException("The custom device has invalid or duplicate inputs.");
            if (available.Any(other => other.Id != slot.Id &&
                Guid.TryParse(draft.DeviceSelector(other.Id), out var selected) && selected == device.Device.Info.InstanceGuid))
                throw new InvalidDataException("This Windows device is already paired with another slot. Unpair it there before moving it.");
            layout = layout with { Inputs = layout.Inputs.Select(row => row with { Input = row.Input with { Device = "" } }).ToArray() };
            layout.Store(draft, slot);
            draft.SetHardware(slot, draft.HardwareFor(slot).Type, CustomHardwareDevice.Brand, layout.Name,
                device.Device.Info.InstanceGuid.ToString("D"));
            result = (slot, saveProfile);
            dialog.DialogResult = true;
        }
        edit.Click += (_, _) => InDialog(() =>
        {
            if (slots.SelectedItem is not Slot slot || devices.SelectedItem is not CustomDetected device) return;
            var saved = CustomHardwareDevice.Read(draft,slot);
            var detected = DetectCustomInputs(device.Device).Select(row => saved?.Inputs.FirstOrDefault(prior =>
                prior.Input.Kind == row.Input.Kind && prior.Input.Value == row.Input.Value) ?? row).ToArray();
            if (detected.Length == 0) throw new InvalidDataException("Windows reported no supported inputs for this device.");
            var wizard = new CustomHardwareWizard(saved?.Name ?? device.Device.Info.ProductName.Trim(), detected,
                saved?.Image() as BitmapSource, device.Device.Info.InstanceGuid, allowProfileSave) { Owner = dialog };
            if (wizard.ShowDialog() != true) return;
            string? photo = wizard.PhotoRemoved ? null : wizard.PhotoPath is { Length: > 0 } path ? CustomHardwareDevice.EncodePhoto(path) : saved?.Photo;
            Accept(slot,device,new CustomHardwareDevice(wizard.ModelName.Trim(),photo,wizard.Inputs.ToArray()),wizard.SaveProfile);
        });
        import.Click += (_, _) => InDialog(() =>
        {
            if (slots.SelectedItem is not Slot slot || devices.SelectedItem is not CustomDetected device) return;
            var picker = new OpenFileDialog { Filter = "SE2 device layout (*.se2device)|*.se2device" };
            if (picker.ShowDialog(dialog) != true) return;
            var file = new FileInfo(picker.FileName);
            if (file.Length > 6_000_000) throw new InvalidDataException("The layout file is too large.");
            var model = JsonSerializer.Deserialize<CustomHardwareDevice>(File.ReadAllText(file.FullName));
            if (!CustomHardwareDevice.Valid(model)) throw new InvalidDataException("The selected file is not a valid SE2 device layout.");
            var detected = DetectCustomInputs(device.Device).Select(row => (row.Input.Kind, row.Input.Value)).ToHashSet();
            if (model!.Inputs.Any(row => !detected.Contains((row.Input.Kind, row.Input.Value))))
                throw new InvalidDataException("This layout includes inputs absent from the selected Windows controller.");
            Accept(slot,device,model);
        });
        export.Click += (_, _) => InDialog(() =>
        {
            if (slots.SelectedItem is not Slot slot || CustomHardwareDevice.Read(draft,slot) is not { } layout) return;
            var picker = new SaveFileDialog { Filter = "SE2 device layout (*.se2device)|*.se2device", FileName = "Custom device", DefaultExt = ".se2device" };
            if (picker.ShowDialog(dialog) != true) return;
            File.WriteAllText(picker.FileName,JsonSerializer.Serialize(layout,new JsonSerializerOptions { WriteIndented = true }));
            status.Text = "Layout exported. It includes the optional photo and input labels and positions.";
        });
        Update();
        return dialog.ShowDialog() == true ? result : null;
    }

    private static CustomHardwareWizard.InputRow[] DetectCustomInputs(SE2VkbHosas.VkbDevices.Device device)
    {
        var rows = new List<CustomHardwareWizard.InputRow>();
        var axisTypes = new Dictionary<Guid,string>
        {
            [ObjectGuid.XAxis]="X", [ObjectGuid.YAxis]="Y", [ObjectGuid.ZAxis]="Z",
            [ObjectGuid.RxAxis]="RX", [ObjectGuid.RyAxis]="RY", [ObjectGuid.RzAxis]="RZ"
        };
        int sliders = 0;
        foreach (var input in device.Stick.GetObjects())
        {
            if (!axisTypes.TryGetValue(input.ObjectType, out string? axis))
            {
                if (input.ObjectType != ObjectGuid.Slider || sliders >= 2) continue;
                axis = "Slider" + (++sliders).ToString(CultureInfo.InvariantCulture);
            }
            if (rows.All(row => row.Input.Value != axis)) rows.Add(new(new("","Axis",axis),$"Axis {axis}"));
        }
        int buttonCount = Math.Min(128,device.Stick.Capabilities.ButtonCount);
        int povCount = Math.Min(4,device.Stick.Capabilities.PovCount);
        for (int i = 1; i <= buttonCount; i++) rows.Add(new(new("","Button",i.ToString(CultureInfo.InvariantCulture)),$"Button {i}"));
        for (int i = 1; i <= povCount; i++) rows.Add(new(new("","Hat",i.ToString(CultureInfo.InvariantCulture)),$"POV {i}"));
        return rows.ToArray();
    }

    private static void CheckCustomHardware()
    {
        var slot = Catalog.Slots[0];
        var profile = Profile.Blank();
        var definition = new CustomHardwareDevice("Test controller", null,
            [new(new("", "Axis", "X"), "Steering axis", .4, .6), new(new("", "Button", "1"), "Lights"),
             new(new("", "Hat", "1"), "POV")]);
        if (!CustomHardwareDevice.Valid(definition)) throw new InvalidDataException("The sample custom layout was rejected.");
        var draft = Profile.ForImport(profile);
        definition.Store(draft,slot);
        draft.SetHardware(slot,slot.Type,CustomHardwareDevice.Brand,definition.Name,"test device");
        if (CustomHardwareDevice.Read(profile,slot) != null || profile.DeviceSelector(slot.Id) == "test device")
            throw new InvalidDataException("The custom hardware draft changed the profile before Save.");
        profile.CopyHardwareFrom(draft);
        var imported = Profile.ForImport(profile);
        if (CustomHardwareDevice.Read(imported,slot)?.Name != definition.Name)
            throw new InvalidDataException("The import draft lost the custom layout.");
        (definition with { Name = "Edited layout" }).Store(imported,slot);
        if (CustomHardwareDevice.Read(imported,slot)?.Name != "Edited layout" ||
            CustomHardwareDevice.Read(profile,slot)?.Name != definition.Name)
            throw new InvalidDataException("Custom hardware layouts leaked between profiles.");
        var path = Path.GetTempFileName();
        try
        {
            profile.Save(path);
            var reloaded = Profile.Open(path);
            var restored = CustomHardwareDevice.Read(reloaded,slot);
            if (restored?.Name != definition.Name || reloaded.HardwareFor(slot).Model != definition.Name ||
                restored.Points(slot.Id,true) is not [ { X: .4, Y: .6, Label: "Steering axis" } ] ||
                restored.Points(slot.Id,false) is not [_, { Known.Kind: "Button" }, { Hat: HatLayout.EightWay }] ||
                reloaded.DeviceSelector(slot.Id) != "test device")
                throw new InvalidDataException("The custom layout or device pairing was lost on save.");
        }
        finally { File.Delete(path); }
    }

    private void DrawCustomInputs(View current)
    {
        AddCallout.IsEnabled = false;
        Place(Text("Custom inputs",24,"Accent"),18,22);
        Place(Text("Choose an input to assign a game action. Open each POV to bind directions.",14,"Muted"),18,59);
        var points = profile.Points(current);
        for (int index = 0; index < points.Length; index++)
        {
            var point = points[index];
            double x = 18 + index % 3 * 311, y = 98 + index / 3 * 145;
            if (HatSlots.IsHat(point))
            {
                var hat = new Button { Content = $"{point.Label} · Open directions", Width = 287 };
                hat.Click += (_, _) => OpenHat(point);
                Place(hat,x,y);
            }
            else DrawHatSlot(point,point.Label,profile.Input(current,point),x,y,287,showDouble:point.Kind == "Button");
        }
        Diagram.Height = Math.Max(Diagram.Height,98 + ((points.Length + 2) / 3) * 145);
    }
}
