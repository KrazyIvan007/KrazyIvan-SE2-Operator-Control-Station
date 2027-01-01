using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VkbHosasControl;

internal sealed partial class Profile
{
    // A game file identifies a control within a device. Never infer the device from
    // its button number, or use the default callouts in place of measured inputs.
    internal static InputId? SourceControl(string alias, ImportInput source)
    {
        var key = source.Key.ToLowerInvariant();
        if (key.StartsWith("joy_")) key = key[4..];
        if (source.Axis)
        {
            var axis = key switch
            {
                "x" or "xaxis" => "X", "y" or "yaxis" => "Y", "z" or "zaxis" => "Z",
                "rotx" or "rxaxis" => "RX", "roty" or "ryaxis" => "RY", "rotz" or "rzaxis" => "RZ",
                "slider1" or "slider1axis" => "Slider1", "slider2" or "slider2axis" => "Slider2",
                _ => null
            };
            return axis == null ? null : new(alias,"Axis",axis);
        }
        if (key.StartsWith("button")) key=key[6..];
        if (int.TryParse(key,System.Globalization.NumberStyles.None,null,out var n) && n>0)
            return new(alias,"Button",n.ToString());
        var pov = Regex.Match(key,@"^(?:hat|pov)([1-9]\d?)_?(up|upright|right|downright|down|downleft|left|upleft)$");
        if (!pov.Success) return null;
        string[] compass = ["up","upright","right","downright","down","downleft","left","upleft"];
        return new(alias,"Hat",pov.Groups[1].Value,Array.IndexOf(compass,pov.Groups[2].Value)*4500);
    }

    private View ImportView(string slot) => new(slot,"Imported inputs","",[],slot,
        slot=="sem" && DeviceSelector(slot)==null ? "left" : slot);

    internal static Profile ImportControllers(Profile original,Profile hardware,IEnumerable<(string Slot,ImportInput Source)> rows)
    {
        var result=ForImport(hardware);
        var staged=rows.ToArray();
        foreach (var (slot,source) in staged) result.StageImport(slot,source);
        // Keep the controller diagrams, but start with a clean set of SE2 assignments.
        // Hardware setup can replace a controller in the import dialog.
        var slots=Catalog.SlotsFor(hardware);
        var unchanged=slots.Where(slot=>(original.Data["Hardware"]==null || original.HardwareFor(slot)==hardware.HardwareFor(slot)) &&
            string.Equals(original.DeviceSelector(original.ImportView(slot.Id).Alias!),
                hardware.DeviceSelector(result.ImportView(slot.Id).Alias!),StringComparison.OrdinalIgnoreCase))
            .Select(s=>s.Id).ToHashSet();
        var previous=new HashSet<string>();
        foreach(var slot in unchanged)
            foreach(var point in original.ImportedPoints(slot)) previous.Add(slot+":"+point.Key);
        var detected=new HashSet<InputId>();
        foreach (var slot in slots.Where(s=>unchanged.Contains(s.Id)))
            if (CustomHardwareDevice.Read(original,slot) is { } controller)
                foreach(var row in controller.Inputs)
                    detected.Add(row.Input with {Device=original.ImportView(slot.Id).Alias!});
        foreach(var field in new[]{"VisualControls","UnlearnedControls","CustomCallouts","HatCallouts","CustomAnalogHats","HatOrbitTuning"})
        {
            if (original.Data[field] is not JsonObject entries) continue;
            var copy=new JsonObject();
            foreach(var (key,value) in entries)
            {
                if (!unchanged.Contains(key.Split(':',2)[0]) || value==null) continue;
                if (field=="VisualControls" && value.Deserialize<InputId>() is { } id) detected.Add(id);
                if (!previous.Contains(key)) copy[key]=value.DeepClone();
            }
            result.Data[field]=copy;
        }
        foreach(var slot in staged.Select(r=>r.Slot).Distinct().Where(unchanged.Contains))
        {
            var view=result.ImportView(slot);
            var old=original.ImportedPoints(slot);
            var points=result.ImportedPoints(slot);
            var duplicates=points.Select(p=>SourceControl(view.Alias!,result.ImportedInput(view,p)!))
                .OfType<InputId>().GroupBy(i=>i).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
            foreach(var point in points)
            {
                var source=result.ImportedInput(view,point)!;
                // Reuse an explicit translation, including a different Windows axis.
                var prior=old.Where(p=>original.ImportedInput(view,p) is { } i &&
                    i.Device==source.Device && i.Key==source.Key && i.Axis==source.Axis)
                    .Select(p=>original.Input(view,p)).OfType<InputId>().Distinct().ToArray();
                var id=prior.Length==1 ? prior[0] : SourceControl(view.Alias!,source);
                if (id==null || !detected.Contains(id) || id.Device!=view.Alias || prior.Length>1 || prior.Length==0 && duplicates.Contains(id)) continue;
                var action=original.Assignments(id).FirstOrDefault(a=>source.Assignments.Any(t=>t.Target==a));
                var reverse=action!=null ? original.AxisReverse(id,action) : original.ImportReverse(id,source);
                result.TryMatchImport(view,point,id,reverse);
            }
        }
        return result;
    }

    private bool ImportReverse(InputId input, ImportInput source) =>
        Data["AxisDefaults"]?[input.Device+":"+input.Value] is JsonValue configured
            ? configured.GetValue<bool>()
            : input.Value=="Y" && source.Positive is "forward" or "nose up" or "up";

    private bool TryMatchImport(View view, Point point, InputId input,bool reverse)
    {
        var source=ImportedInput(view,point)!;
        if (Input(view,point)!=null || Data["UnlearnedControls"]?[HatKey(view,point)]!=null ||
            Data["ConfirmedImports"]?[HatKey(view,point)]!=null ||
            source.Assignments.Any(a=>BoostConflict.ForEdit(this,input,a.Press,null,a.Target)!=null) ||
            !ConfirmImportedInput(view,point,input,reverse)) return false;
        Learn(view,point,input);
        return true;
    }

    // Explicit repair for profiles saved with older versions. Never replace a
    // user-edited binding or silently move an analog function off another axis.
    internal int MatchMissingImports(View view)
    {
        var points=ImportedPoints(view.Slot ?? view.Device);
        var known=new HashSet<InputId>();
        if (Data["VisualControls"] is JsonObject controls)
            foreach (var value in controls.Select(kvp=>kvp.Value).OfType<JsonObject>())
                if (value.Deserialize<InputId>() is { } id && id.Device==view.Alias) known.Add(id);
        var matches=0;
        foreach (var point in points)
        {
            var source=ImportedInput(view,point)!;
            var current=Input(view,point);
            var id=current ?? SourceControl(view.Alias!,source);
            if (id==null || !known.Contains(id) || source.Assignments.Length==0 ||
                source.Assignments.Any(a=>EditorAssignments(id,a.Press).Length!=0 ||
                    BoostConflict.ForEdit(this,id,a.Press,null,a.Target)!=null)) continue;
            if (current==null && (Data["UnlearnedControls"]?[HatKey(view,point)]!=null ||
                points.Count(p=>SourceControl(view.Alias!,ImportedInput(view,p)!)==id)>1)) continue;
            if(!ConfirmImportedInput(view,point,id,ImportReverse(id,source))) continue;
            Learn(view,point,id);
            matches++;
        }
        return matches;
    }

    private void MatchDetectedInput(View current,InputId input)
    {
        var slot=current.Slot ?? current.Device;
        if (current.Name=="Imported inputs" || Data["ImportedControls"]?[slot]==null) return;
        var view=ImportView(slot);
        var matches=ImportedPoints(slot).Where(p=>SourceControl(view.Alias!,ImportedInput(view,p)!)==input).ToArray();
        if (matches.Length==1)
            TryMatchImport(view,matches[0],input,ImportReverse(input,ImportedInput(view,matches[0])!));
    }
}
