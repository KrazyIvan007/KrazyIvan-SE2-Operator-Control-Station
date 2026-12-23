using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Ocs.Lcd;

namespace VkbHosasControl;

internal partial class LcdLogicPage
{
    private void CheckBlockNames(Action<Window,string> render)
    {
        var editor = new LcdLogicPage();
        editor.NewSetup(editor, new RoutedEventArgs());
        if (editor.Layout().Lines.Length != 0 || editor.Apply.IsEnabled)
            throw new InvalidDataException("New setup must be empty and unapplied.");
        editor.Mode.SelectedIndex = 1;
        editor.Refresh(JsonSerializer.SerializeToElement(new { MultiplayerPlaytest = true }));
        if (editor.Snapshot || ((ComboBoxItem)editor.Mode.Items[1]).IsEnabled ||
            !editor.Explanation.Text.Contains("Shared SE2 text") || !editor.Explanation.Text.Contains("Experimental"))
            throw new InvalidDataException("Play Test must offer native text only.");
        editor.Refresh(null);
        if (!((ComboBoxItem)editor.Mode.Items[1]).IsEnabled)
            throw new InvalidDataException("Local image option unavailable after switching sessions.");

        var rows = Demo["Working blocks"].Devices!.Select(d=>d with {Groups=["Bridge"]}).ToArray();
        var picker = new LcdSourceWindow(new("Working blocks","Working blocks"), null, false)
        { ShowActivated=false, ShowInTaskbar=false, Left=-3300, Top=20, WindowStartupLocation=WindowStartupLocation.Manual };
        try
        {
            picker.Show();
            picker.LoadFirstReading(rows);
            picker.UpdateLayout();
            if (picker.Mode.SelectedItem as string != "Pick blocks" || picker.Accept.IsEnabled)
                throw new InvalidDataException("Expected individual status picks.");
            picker.Filter.Text = "Beacon";
            picker.PickShown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            picker.Filter.Clear();
            if (picker.Selection?.Picks?.Length != 1 || !picker.Accept.IsEnabled ||
                !picker.Result.Text.Contains("Beacon  Offline") || picker.Result.Text.Contains("Antenna"))
                throw new InvalidDataException("Filtered status must name only the selected device. "+picker.Result.Text);
            render(picker, "working");
            picker.Mode.SelectedItem="SE2 group";
            picker.GroupOutput.SelectedIndex=2;
            if (picker.Selection is not { IncludeSummary:true,Separate:true } || !picker.Accept.IsEnabled)
                throw new InvalidDataException("Group display options failed.");
            var output=picker.Selection.Resolve("Working blocks",rows).ToArray();
            if (output.Length!=3 || !output[0].Value.Contains("Bridge") || !output[1].Value.Contains("Antenna") ||
                !output[2].Value.Contains("Beacon")) throw new InvalidDataException("Group status omitted a device.");
            render(picker, "group");
        }
        finally { picker.Close(); }
        // Check the three display modes across the catalog, including new block functions.
        foreach (string function in LcdLayout.Functions.Where(f => LcdScope.Source(f) != null))
        foreach (string metric in LcdScope.Metrics(function).Where(m => LcdScope.GroupRows(function,m)))
        {
            var scope = new LcdScope("SE2 group", "Bridge", Metric:metric);
            if (function=="Stock target") scope = scope with { Item="Iron", Target=100 };
            if (function=="Stock quotas") scope = scope with { Options=new(Goals:[new("Iron",100)]) };
            var devices = rows.Select(d=>d with {
                State=metric.StartsWith("Battery") ? "Battery" : d.State,
                Unit="kg", Used=2, Capacity=4, Items=[new("Iron",1)] }).ToArray();
            var summary = scope.Resolve(function,devices).ToArray();
            var members = (scope with {Separate=true}).Resolve(function,devices).ToArray();
            var both = scope with {Separate=true, IncludeSummary=true};
            var detail = both.Resolve(function,devices).ToArray();
            if (!both.Valid(function) || summary.Length==0 || members.Length!=2 ||
                !summary.All(r=>r.Value.StartsWith("Bridge")) || !members.All(r=>r.Value.StartsWith("Bridge")) ||
                detail.Length!=summary.Length+2 || !detail[0].Value.Equals(summary[0].Value) ||
                !detail[^2].Value.Contains("Antenna") || !detail[^1].Value.Contains("Beacon"))
                throw new InvalidDataException($"Group selection failed for {function} / {metric}.");
        }
        var duplicate = rows[1] with {Block=new(rows[0].Block.Name,"8,2,4")};
        var pick = new LcdScope("Pick blocks",Picks:[duplicate.Block],Metric:"Status");
        if (!pick.Resolve("Working blocks",[rows[0],duplicate]).Single().Value.Contains("Antenna (8,2,4)  Offline"))
            throw new InvalidDataException("Duplicate block identity lost.");
        var longNames=rows.Select(d=>d with {Block=d.Block with {Name=new string('A',40)+d.Block.Name}}).ToArray();
        var combined=pick with {Picks=longNames.Select(d=>d.Block).ToArray()};
        var status=combined.Resolve("Working blocks",longNames).Single();
        if (status.Percent!=50 || status.Details?.Length!=2)
            throw new InvalidDataException("Long names changed the combined percentage.");
        var group=new LcdScope("SE2 group","Bridge",Separate:true,IncludeSummary:true);
        var mechanisms=group with {Metric="Position"};
        if (mechanisms.Resolve("Mechanisms",rows).First().Details!=null)
            throw new InvalidDataException("Mechanism summary duplicated individual rows.");
        LcdDevice[] cells = [new(new("Port","1"),["Bridge"],1,2),new(new("Starboard","2"),["Bridge"],8,8)];
        foreach (string type in new[] {"Battery","Cargo","Oxygen","Hydrogen"})
        {
            var layout=new LcdLayout("Test",[new(type,type,Scope:group)]);
            layout=JsonSerializer.Deserialize<LcdLayout>(JsonSerializer.Serialize(layout))!;
            var lines=layout.Render(new Dictionary<string,LcdReading>{{type,new("",Devices:cells)}},40);
            string text=LcdLayout.NativeText(lines);
            if (!layout.Valid() || lines.Length!=3 || !text.Contains("Bridge") || !text.Contains("Port") ||
                !text.Contains("Starboard") || lines[0].Text.Contains(type=="Battery"?"75%":"90%")==false)
                throw new InvalidDataException("Group rollup error "+type+" "+text);
            if ((group with {Separate=false,IncludeSummary=false}).Resolve(type,cells).Count()!=1 ||
                (group with {IncludeSummary=false}).Resolve(type,cells).Count()!=2)
                throw new InvalidDataException("Group modes failed.");
        }
    }
}
