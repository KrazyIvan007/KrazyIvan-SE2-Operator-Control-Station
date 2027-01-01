using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using Microsoft.Win32;

namespace VkbHosasControl;

internal sealed class ImportBindingsWindow : Window
{
    private sealed record GameChoice(ImportGame Game,string Label);
    private sealed record SlotChoice(Slot Slot,string Label);
    private readonly ComboBox game=new() { DisplayMemberPath="Label",MinWidth=220 };
    private readonly ComboBox scheme=new() { DisplayMemberPath="Name",MinWidth=340,IsEnabled=false };
    private readonly TextBlock folderText=new() { TextWrapping=TextWrapping.Wrap };
    private readonly TextBlock status=new() { TextWrapping=TextWrapping.Wrap };
    private readonly Button browse=new() { Content="Choose folder…",IsEnabled=false };
    private readonly Button save=new() { Content="Create imported profile",IsEnabled=false,IsDefault=true };
    private readonly TextBox name=new() { MinWidth=300 };
    private readonly StackPanel devices=new();
    private readonly ListBox preview=new() { MinHeight=115,MaxHeight=170 };
    private readonly Dictionary<string,ComboBox> slots=new(StringComparer.Ordinal);
    private readonly Dictionary<ImportGame,string> folders=new();
    private ImportPreview? proposed;
    private readonly Profile draft;
    private readonly Profile source;
    private readonly CheckBox loadProfile=new() { Content="Load this profile after import", VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,14,0) };
    private Profile? prepared;
    private bool refreshingSlots;
    public bool LoadAfterImport => loadProfile.IsChecked==true;

    public string? SavedPath { get; private set; }

    public ImportBindingsWindow(Profile template,string outputFolder,Func<Window,Profile,bool> editHardware)
    {
        source=template;
        draft=Profile.ForImport(template);
        Title="Import Bindings from another game";
        Width=750;
        SizeToContent=SizeToContent.Height;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=(Brush)FindResource("Shell");
        Foreground=(Brush)FindResource("Text");
        var body=new StackPanel { Margin=new Thickness(20) };
        body.Children.Add(new TextBlock { Text=Title,FontSize=24/AppTextSize.Factor,Margin=new Thickness(0,0,0,10),TextWrapping=TextWrapping.Wrap });
        AddField(body,"Game",game);
        game.ItemsSource=new[]{new GameChoice(ImportGame.StarCitizen,"Star Citizen"),new GameChoice(ImportGame.EliteDangerous,"Elite Dangerous")};
        game.SelectedIndex=-1;
        body.Children.Add(new TextBlock { Text="Saved bindings folder",Margin=new Thickness(0,10,0,4) });
        body.Children.Add(folderText);
        browse.HorizontalAlignment=HorizontalAlignment.Left;
        browse.Margin=new Thickness(0,5,0,0);
        body.Children.Add(browse);
        AddField(body,"Saved control scheme",scheme);
        AddField(body,"New SE2 Controls profile name",name);
        var hardware=new Button { Content="Hardware setup…",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,4) };
        hardware.Click+=(_,_)=>{
            if(!editHardware(this,draft)) return;
            refreshingSlots=true;
            try
            {
                foreach(var selector in slots.Values)
                    UpdateSlotChoices(selector,(selector.SelectedItem as SlotChoice)?.Slot.Id);
            }
            finally { refreshingSlots=false; }
            MatchControls();
        };
        body.Children.Add(hardware);
        body.Children.Add(devices);
        body.Children.Add(preview);
        body.Children.Add(new TextBlock {
            Text="Check each device slot. OCS reuses detected controls and creates a separate profile. Load it and open OCS Keybindings → Imported inputs to detect any remaining controls.",
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,9,0,4) });
        body.Children.Add(status);
        var buttons=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0) };
        buttons.Children.Add(loadProfile);
        buttons.Children.Add(new Button { Content="Cancel",IsCancel=true,Margin=new Thickness(0,0,8,0) });
        buttons.Children.Add(save);
        body.Children.Add(buttons);
        Content=new ScrollViewer { Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        MaxHeight=SystemParameters.WorkArea.Height-32;
        AppTextSize.FitDialog(this,body,560);

        game.SelectionChanged+=(_,_)=>RefreshSchemes();
        browse.Click+=(_,_) => {
            if (game.SelectedItem is not GameChoice choice) return;
            var current=folders[choice.Game];
            var chooser=new OpenFolderDialog { Title=$"Find {choice.Label} saved bindings",
                InitialDirectory=Directory.Exists(current) ? current : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            if (chooser.ShowDialog(this)==true) { folders[choice.Game]=chooser.FolderName; RefreshSchemes(); }
        };
        scheme.SelectionChanged+=(_,_)=>LoadPreview();
        name.TextChanged+=(_,_)=>UpdateSave();
        save.Click+=(_,_)=>{
            if (prepared==null) return;
            try
            {
                var profile=prepared;
                var output=Path.Combine(outputFolder,name.Text.Trim()+".se2controls");
                profile.Save(output,overwrite:false);
                SavedPath=output;
                DialogResult=true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { status.Text=error.Message; }
        };
    }

    private static void AddField(StackPanel body,string label,FrameworkElement field)
    {
        body.Children.Add(new TextBlock { Text=label,Margin=new Thickness(0,8,0,4) });
        AutomationProperties.SetName(field,label);
        field.Margin=new Thickness(0,0,0,3);
        body.Children.Add(field);
    }

    private void RefreshSchemes()
    {
        scheme.ItemsSource=null;
        scheme.IsEnabled=false;
        if(game.SelectedItem is not GameChoice choice) return;
        browse.IsEnabled=true;
        try
        {
            if(!folders.TryGetValue(choice.Game,out var folder))
                folders[choice.Game]=folder=BindingImporter.DefaultFolder(choice.Game);
            folderText.Text=folder;
            var files=BindingImporter.Schemes(choice.Game,folder);
            scheme.ItemsSource=files;
            scheme.IsEnabled=files.Length>0;
            status.Text=files.Length==0 ? "No saved control schemes were found. Choose the folder containing your exported bindings." : "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { status.Text=error.Message; }
    }

    private void LoadPreview()
    {
        proposed=null;
        prepared=null;
        devices.Children.Clear();
        slots.Clear();
        preview.ItemsSource=null;
        UpdateSave();
        if(game.SelectedItem is not GameChoice choice || scheme.SelectedItem is not SourceScheme selected) return;
        try
        {
            proposed=BindingImporter.Read(choice.Game,selected.Path);
            name.Text=Path.GetFileNameWithoutExtension(selected.Path).Replace("layout_","",StringComparison.OrdinalIgnoreCase)
                .Replace("_exported","",StringComparison.OrdinalIgnoreCase)+" to SE2";
            foreach(var device in proposed.Inputs.GroupBy(item=>item.Device))
            {
                var selector=new ComboBox { DisplayMemberPath="Label" };
                var suggested=device.Where(item=>item.Axis).GroupBy(item=>item.Slot).OrderByDescending(item=>item.Count())
                    .FirstOrDefault()?.Key ?? device.First().Slot;
                if (device.Key.StartsWith("Joystick 1 ",StringComparison.Ordinal)) suggested="left";
                if (device.Key.StartsWith("Joystick 2 ",StringComparison.Ordinal)) suggested="right";
                if (device.Key.Contains("pedal",StringComparison.OrdinalIgnoreCase)) suggested="pedals";
                if (device.Key.Contains("throttle",StringComparison.OrdinalIgnoreCase)) suggested="left";
                if (device.Key.Contains("gamepad",StringComparison.OrdinalIgnoreCase)) suggested="gamepad";
                UpdateSlotChoices(selector,suggested);
                slots.Add(device.Key,selector);
                selector.SelectionChanged+=(_,_)=>MatchControls();
                AddField(devices,$"{device.Key} · SE2 hardware slot",selector);
            }
            MatchControls();
        }
        catch (Exception error) when (error is XmlException or InvalidDataException or IOException or UnauthorizedAccessException)
        { status.Text=error.Message; }
        UpdateSave();
    }

    private void MatchControls()
    {
        if (refreshingSlots || proposed==null) return;
        if (proposed.Inputs.Any(item=>!slots.TryGetValue(item.Device,out var box) || box.SelectedItem is not SlotChoice))
        {
            prepared=null;
            preview.ItemsSource=null;
            status.Text="Choose a hardware slot for each device to continue.";
            UpdateSave();
            return;
        }
        var rows=proposed.Inputs.Select(item=>(((SlotChoice)slots[item.Device].SelectedItem).Slot.Id,item)).ToArray();
        prepared=Profile.ImportControllers(source,draft,rows);
        var lines=new List<string>();
        var ready=0;
        foreach(var slot in rows.Select(r=>r.Id).Distinct())
        {
            var view=new View(slot,"Imported inputs","",[],slot);
            foreach (var p in prepared.ImportedPoints(slot))
            {
                var id=prepared.Input(view,p);
                if (id!=null) ready++;
                lines.Add((id==null ? "Detect" : "Matched · "+id.Display)+"   |   "+prepared.ImportedInput(view,p)!.Summary);
            }
        }
        preview.ItemsSource=lines;
        status.Text=rows.Length==0 ? "This scheme has no supported controller mappings."
            : $"{ready} matched automatically · {rows.Length-ready} to detect · {proposed.Skipped} skipped (unsupported or duplicate).";
        UpdateSave();
    }

    private void UpdateSlotChoices(ComboBox selector,string? selected)
    {
        var options=Catalog.SlotsFor(draft).Select(slot=>{
            var model=draft.HardwareFor(slot).Model;
            return new SlotChoice(slot,$"{slot.Label}  ·  {(model=="None" ? "Choose hardware in setup" : model)}");
        }).ToArray();
        selector.ItemsSource=options;
        selector.SelectedItem=options.SingleOrDefault(item=>item.Slot.Id==selected);
    }

    private void UpdateSave()
    {
        var value=name.Text.Trim();
        save.IsEnabled=prepared!=null && proposed?.Inputs.Length>0 && value.Length is >0 and <=100 &&
            value.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !value.EndsWith('.') && value is not ("." or "..");
    }
}
