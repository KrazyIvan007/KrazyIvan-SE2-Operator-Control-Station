using System.Windows;
using System.Windows.Controls;
using Ocs.Lcd;
using System.Globalization;

namespace VkbHosasControl;

internal partial class LcdSourceWindow
{
    private readonly TextBox pattern=new(), yes=new(), no=new(), quotas=new(), limit=new();
    private readonly ComboBox category=new(), field=new();
    private readonly LcdDevice[]? gps;
    private string optionsHint="";
    private void Settings(LcdOptions? previous)
    {
        var initial=previous??new();
        void AddField(string label,Control widget)
        {
            var panel=new DockPanel { Margin=new Thickness(0,6,0,0) };
            panel.Children.Add(new TextBlock {Text=label,Width=166,VerticalAlignment=VerticalAlignment.Center});
            widget.Height=30;
            if(widget is TextBox box)
            {
                box.MaxLength=128; box.VerticalContentAlignment=VerticalAlignment.Center; box.Padding=new Thickness(5,0,5,0);
                box.TextChanged+=(_,_)=>PreviewReading();
            }
            if(widget is ComboBox combo) combo.SelectionChanged+=(_,_)=>PreviewReading();
            panel.Children.Add(widget); OptionsPanel.Children.Add(panel);
        }
        pattern.Text=initial.Match;
        limit.Text=initial.Limit.ToString();
        yes.Text=initial.On; no.Text=initial.Off;
        var list=devices??[];
        switch(function)
        {
            case "Stock quotas":
                var items=list.SelectMany(d=>d.Items??[]).Select(i=>i.Name).Distinct().Order().ToArray();
                if(items.Length>0)
                {
                    var find=new ComboBox {ItemsSource=items};
                    AddField("Insert from cargo",find);
                    find.SelectionChanged+=(_,_)=>{
                        if(find.SelectedItem is not string name) return;
                        quotas.Text=(quotas.Text.Trim().Length>0?quotas.Text.Trim()+Environment.NewLine:"")+name+" = 100";
                        quotas.Focus(); quotas.Select(quotas.Text.Length-3,3);
                        find.SelectedIndex=-1;
                    };
                }
                AddField("Item targets",quotas);
                quotas.Height=72; quotas.MaxLength=3600; quotas.AcceptsReturn=true;
                quotas.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                quotas.VerticalContentAlignment=VerticalAlignment.Top;
                quotas.Text=string.Join(Environment.NewLine,(initial.Goals??[]).Select(q=>q.Name+" = "+q.Amount.ToString(CultureInfo.InvariantCulture)));
                optionsHint="One exact item per line, e.g. Steel Plate = 100. Leave blank to use configured Grid Cargo Manager quotas. Choose Shortage to hide stocked items.";
                break;
            case "Cargo contents":
                category.ItemsSource=new[]{"All categories"}.Concat(list.SelectMany(d=>d.Items??[]).Select(i=>i.Category)
                    .Append(initial.Category).Where(c=>c!="").Distinct().Order()).ToArray();
                category.SelectedItem=initial.Category==""?"All categories":initial.Category;
                AddField("Category",category);
                AddField("Item name contains",pattern);
                optionsHint="Filter the list by category and part of a name. Bars represent total mass used in the selected holds.";
                break;
            case "Item capacity":
                AddField("Exact item (optional)",pattern);
                optionsHint="Enter an item for empty or mixed holds, or leave blank for a single-item hold. Estimates use remaining mass. Estimates include known stack limits.";
                break;
            case "Top consumers":
                AddField("Show top (1–24)",limit);
                optionsHint="Rank measured input power, including charging batteries. Allow space for other rows.";
                break;
            case "Block details":
                AddField("Setting name contains",pattern);
                optionsHint="Read visible switches, choices and numbers. Pick one block for a short report.";
                break;
            case "Switch property": case "Number property":
                bool toggle=function=="Switch property";
                var fields=list.SelectMany(d=>d.Fields??[]).Where(f=>toggle?f.Toggle:f.Numeric).DistinctBy(f=>f.Id).OrderBy(f=>f.Name).ToList();
                if (initial.Match!="" && fields.All(f=>f.Id!=initial.Match)) fields.Add(new(initial.Match,initial.Match,""));
                field.DisplayMemberPath="Name"; field.SelectedValuePath="Id"; field.ItemsSource=fields;
                if(initial.Match!="") field.SelectedValue=initial.Match; else field.SelectedIndex=0;
                AddField("Readable setting",field);
                if(toggle) { AddField("On text",yes); AddField("Off text",no); }
                optionsHint="Only blocks with this readable setting produce a row. Check the live settings before applying a sample setup.";
                break;
            case "Block to GPS":
                AddField("GPS name or coordinates",pattern);
                optionsHint="Use a unique visible name or paste GPS:Station:100:200:300: to measure from each selected block.";
                break;
            case "Count by type":
                Mode.ItemsSource=new[]{"All","Pick blocks","Name contains"};
                if(Mode.SelectedIndex<0) Mode.SelectedIndex=0;
                optionsHint="Select block types on the seated grid. Name filters match types, including armor.";
                break;
            case "Build integrity":
                optionsHint="Health and construction are separate. Bars track health except for Incomplete only, which tracks build progress.";
                break;
            case "Power used": case "Power flow": case "Generation":
                optionsHint="Input includes charging. Generation excludes battery discharge. Bars track input except on output readings.";
                break;
        }
        if (OptionsPanel.Children.Count>0) { Height=742; MinHeight=645; }
    }

    private LcdOptions? Options()
    {
        var o=new LcdOptions();
        switch(function)
        {
            case "Stock quotas":
                List<LcdStock> entries=[];
                foreach(var row in quotas.Text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
                {
                    int i=row.LastIndexOf('=');
                    if(i<1 || !double.TryParse(row[(i+1)..].Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n))
                        return o with {Goals=[]};
                    entries.Add(new(row[..i].Trim(),n));
                }
                if(entries.Count>0) o=o with {Goals=entries.ToArray()};
                break;
            case "Top consumers":
                o=o with {Limit=int.TryParse(limit.Text,out var max)?max:0}; break;
            case "Switch property": case "Number property":
                o=o with {Match=field.SelectedValue as string??"",On=yes.Text.Trim(),Off=no.Text.Trim()}; break;
            default:
                o=o with {Match=pattern.Text.Trim(),Category=category.SelectedIndex>0?(string)category.SelectedItem:""}; break;
        }
        return o==new LcdOptions()?null:o;
    }
}
