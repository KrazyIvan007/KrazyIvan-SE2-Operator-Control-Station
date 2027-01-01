using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Ocs.Production;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private sealed record DisplayChoice(string Id, string Name, string Block, string? Page)
    {
        public string Title => $"{Name}   ·   {Id.Split('/')[0]}" + (Page == null ? "" : "   ·   " + Page);
    }
    private sealed record DisplayFeed(string? Context, DisplayChoice[] Screens, string? CommandId, string? Message);
    private DisplayFeed? productionDisplays;
    private string? lcdRequest, lcdNotice;
    private long lcdSent, lcdReceived;
    private bool bindingDisplays;

    private void RefreshProductionLcd(JsonElement? frame)
    {
        DisplayFeed? next = null;
        if (frame is { } data && data.TryGetProperty("CockpitStreams", out var report) && report.ValueKind == JsonValueKind.Object)
        {
            try { next = report.Deserialize<DisplayFeed>(); }
            catch (JsonException) { }
        }
        bool changed = productionDisplays?.Context != next?.Context;
        if (changed)
        {
            lcdRequest = lcdNotice = null;

        }
        seatedGrid=null;
        if(frame is { } snapshot && snapshot.TryGetProperty("GridId",out var raw) && raw.ValueKind==JsonValueKind.String &&
            int.TryParse(raw.GetString()?.Split('/').Last(),out var number)) seatedGrid=number;
        productionDisplays = next;
        lcdReceived = Environment.TickCount64;
        if (lcdRequest != null && next?.CommandId == lcdRequest)
        {
            lcdNotice = next.Message;
            lcdRequest = null;
        }
        else if (lcdRequest != null && lcdReceived - lcdSent > 7000)
        {
            lcdNotice = "No confirmation received. Check the selected LCD before retrying.";
            lcdRequest = null;
        }
        var screens = next?.Screens?.Where(s => !string.IsNullOrWhiteSpace(s.Block) && !string.IsNullOrWhiteSpace(s.Id)).ToArray() ?? [];
        foreach(var group in displayGroups) RefreshDisplays(group,screens,changed);
    }

    private int? seatedGrid;
    private sealed record OutputRow(ComboBox Screen,Button Stream,Button Remove,WrapPanel Line);
    private sealed record Outputs(string Page,StackPanel Panel,Button Add,TextBlock Note,List<OutputRow> Rows);
    private readonly List<Outputs> displayGroups=new();
    private UIElement CreateManagerDisplays(string page)
    {
        var box=new StackPanel();
        box.Children.Add(Caption(page==ProductionDisplay.Page ? "Production Quotas LCDs" : page==ProductionDisplay.Gas ? "O₂ / H₂ LCDs" : "Power LCDs",true));
        var group=new Outputs(page,new(),new(){Content="Add another LCD",HorizontalAlignment=HorizontalAlignment.Left},Caption(""),[]);
        displayGroups.Add(group);
        box.Children.Add(new ScrollViewer{Content=group.Panel,MaxHeight=148,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        box.Children.Add(group.Add);
        box.Children.Add(group.Note);
        group.Add.Click+=(_,_)=>{
            var row=AddDisplay(group);
            RefreshDisplays(group,productionDisplays?.Screens ?? [],false);
            row.Screen.Focus();
            row.Line.BringIntoView();
        };
        AddDisplay(group);
        return DisplayPanel(box);
    }

    private static Border DisplayPanel(UIElement body)=>new()
    {
        Child=body,Background=Panel,Padding=new Thickness(12,4,12,8),Margin=new Thickness(0,12,0,4),
        BorderBrush=System.Windows.Media.Brushes.SteelBlue,BorderThickness=new Thickness(0,1,0,0)
    };

    private OutputRow AddDisplay(Outputs group)
    {
        var row=new OutputRow(new(){Width=260,DisplayMemberPath="Title",MaxDropDownHeight=260},
            new(){Content="Start Stream"},new(){Content="Remove"},new());
        group.Rows.Add(row);
        foreach(var control in new Control[]{row.Screen,row.Stream,row.Remove})
        {
            control.Margin=new Thickness(0,3,6,3);
            row.Line.Children.Add(control);
        }
        group.Panel.Children.Add(row.Line);
        row.Screen.SelectionChanged+=(_,_)=>{if(!bindingDisplays) RefreshDisplays(group,productionDisplays?.Screens ?? [],false);};
        row.Remove.Click+=(_,_)=>{
            group.Rows.Remove(row);
            group.Panel.Children.Remove(row.Line);
            RefreshDisplays(group,productionDisplays?.Screens ?? [],false);
        };
        row.Stream.Click+=(_,_)=>{
            if(row.Screen.SelectedItem is DisplayChoice choice && seatedGrid is int id && row.Stream.IsEnabled)
                SendDisplay(choice,group.Page,id);
        };
        return row;
    }

    private void RefreshDisplays(Outputs group,DisplayChoice[] screens,bool reset)
    {
        if(reset)
        {
            group.Rows.Clear();
            group.Panel.Children.Clear();
            AddDisplay(group);
        }
        bindingDisplays=true;
        foreach(var row in group.Rows)
        {
            var old=row.Screen.SelectedItem as DisplayChoice;
            if(!screens.SequenceEqual(row.Screen.Items.Cast<DisplayChoice>()))
            {
                row.Screen.ItemsSource=screens;
                row.Screen.SelectedItem=screens.FirstOrDefault(c=>c.Id==old?.Id && c.Block==old.Block && (c.Page==null || c.Page==group.Page));
            }
        }
        foreach(var active in screens.Where(c=>c.Page==group.Page))
        {
            if(group.Rows.Any(r=>Equals(r.Screen.SelectedItem,active))) continue;
            var row=group.Rows.FirstOrDefault(r=>r.Screen.SelectedItem==null) ?? AddDisplay(group);
            row.Screen.ItemsSource=screens;
            row.Screen.SelectedItem=active;
        }
        bindingDisplays=false;
        bool correctGrid=group.Page!=ProductionDisplay.Page || OnProductionGrid && Equals(productionGrid.SelectedValue,seatedGrid);
        bool ready=correctGrid && seatedGrid!=null && !string.IsNullOrWhiteSpace(productionDisplays?.Context) && lcdRequest==null;
        foreach(var row in group.Rows)
        {
            var screen=row.Screen.SelectedItem as DisplayChoice;
            bool active=screen?.Page==group.Page;
            bool duplicate=screen!=null && group.Rows.TakeWhile(r=>r!=row).Any(r=>Equals(r.Screen.SelectedItem,screen));
            row.Screen.IsEnabled=ready && (!active || duplicate);
            row.Stream.Content=active ? "Stop Stream" : "Start Stream";
            row.Stream.IsEnabled=ready && !duplicate && screen!=null && (active || screen.Page==null);
            row.Remove.IsEnabled=(!active || duplicate) && group.Rows.Count>1 && lcdRequest==null;
        }
        group.Add.IsEnabled=correctGrid;
        group.Note.Text=!correctGrid ? "Sit on the selected grid to manage its LCDs." : lcdRequest!=null ? "Waiting for confirmation…" : screens.Length==0 || !ready ? "No writable LCDs on the seated grid." :
            lcdNotice ?? "Choose an unused LCD for each row. Stop Stream restores its previous display.";
    }

    private bool OnProductionGrid => productionGrid.SelectedValue is int id && cargoView is { } view &&
        view.Context == $"{view.World:N}/{id}" && view.Production?.ContainsKey(id) == true;

    private void UpdateDisplayControls()
    {
        foreach(var group in displayGroups) RefreshDisplays(group,productionDisplays?.Screens ?? [],false);
    }

    private void SendDisplay(DisplayChoice selected,string page,int grid)
    {
        if(page==ProductionDisplay.Page && (!OnProductionGrid || !Equals(productionGrid.SelectedValue,grid))) return;
        if(lcdRequest!=null || productionDisplays?.Context is not { } context || !productionDisplays.Screens.Contains(selected)
            || selected.Page!=null && selected.Page!=page) return;
        if (Environment.TickCount64 - lcdReceived > 4500)
        {
            lcdNotice = "Waiting for current screen information from SE2.";
            UpdateDisplayControls();
            return;
        }
        var command = new { Context = context, CommandId = Guid.NewGuid().ToString("N"), Screen = selected.Id,
            selected.Block, ProductionGrid = grid, ManagerPage=page,
            Page = selected.Page == page ? null : page };
        string path = remoteBase + ".cockpit-command.json";
        string temp = path + "." + command.CommandId + ".tmp";
        try
        {
            try { File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(command)); File.Move(temp, path); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            lcdRequest = command.CommandId;
            lcdSent = Environment.TickCount64;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { lcdNotice = File.Exists(path) ? "Another LCD command is pending. Try again shortly." : e.Message; }
        UpdateDisplayControls();
    }
}
