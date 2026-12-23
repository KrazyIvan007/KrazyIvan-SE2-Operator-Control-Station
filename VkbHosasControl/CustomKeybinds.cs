using System.Text.Json;
using System.Text.Json.Nodes;
using SE2VkbHosas;

namespace VkbHosasControl;

internal sealed partial class Profile
{
    internal Profile KeybindDraft() => new(Data.DeepClone().AsObject());

    internal void ApplyKeybindDraft(Profile draft)
    {
        foreach (var key in new[]{"Buttons","KeyboardBindings","MfdBindings","CustomActions"})
            if (draft.Data[key] is { } value) Data[key]=value.DeepClone();
            else Data.Remove(key);
    }

    internal string? PlanBinding(InputId input,string press,string token,string? name,CustomAction? macro,
        List<string> notes,Se2Binding[] native)
    {
        if (!DisplayShortcut.Digital(input) || press is not ("Single" or "Double" or "Long") ||
            input.Kind=="AxisDirection" && press!="Single") return "Detect a key, button or hat direction first.";
        string? old=EditorAssignments(input,press).FirstOrDefault();
        if (macro!=null)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length>64 || name.Any(char.IsControl))
                return "Enter a name of up to 64 characters.";
            if (CheckCustomAction(token,macro,input,press) is { } problem) return problem;
            if (macro.Steps.Any(s=>s.Action.StartsWith("game:",StringComparison.Ordinal) &&
                !GameActions.Available.Any(a=>a.Token==s.Action || a.Type=="Analog" && a.Token+":-1"==s.Action)))
                return "A step is missing from this SE2 version. Remove it or choose another action.";
            if (Data["CustomActions"]?[name]!=null)
                notes.Add($"Updates {name} on every control that uses it.");
            PutCustomAction(name,macro);
        }
        if (string.IsNullOrEmpty(token) || token=="Unassigned") return "Choose an action.";
        if (DisplayShortcut.Find(token) is { } shortcut)
        {
            if (shortcut.Create(input,press,false) is not { } binding) return "Choose a compatible input and press type.";
            if (BoostConflict.ForMfd(this,binding)!=null) return "This shortcut conflicts with the ship Boost control.";
        }
        else if (BoostConflict.ForEdit(this,input,press,GameActions.Stored(old ?? ""),token) is { } conflict)
            return $"Incompatible with Boost. Choose another input for {conflict.Action}.";
        if (old!=null && GameActions.Stored(old)!=token) notes.Add($"Replaces {GameActions.Display(old)} on this press.");
        foreach (var extra in EditorAssignments(input,press).Skip(1)) notes.Add("Also assigned here · "+GameActions.Display(extra));
        foreach (var b in ShortcutsFor(input).Where(b=>b.Keys.Length+b.Buttons.Length>1 && b.Press==press))
            notes.Add($"Shares a control with {DisplayShortcut.For(b)?.Name} · {b.Caption}");
        foreach (var s in MainWindow.ReadHardwareShortcuts(this).Where(s=>SameControl(input,s.Input) && s.Press==press))
            notes.Add("Also sends "+s.Caption);
        if (input.Kind=="Keyboard")
            foreach (var row in MainWindow.ShortcutActions(new(input,press,[int.Parse(input.Value)]),native))
                notes.Add("SE2 also uses this key for "+row.Action);
        if (macro is { Desktop:true })
            foreach (var step in macro.Steps.Where(s=>s.Keys!=null))
            {
                HardwareShortcut keys=new(input,press,step.Keys!);
                var targets=MainWindow.ShortcutActions(keys,native).Select(r=>r.Action).Distinct().ToArray();
                notes.Add(keys.Caption + " → " + (targets.Length>0 ? string.Join(", ",targets) : "No matching SE2 shortcut found"));
                if (ReadMfdBindings().Any(b=>b.Buttons.Length==0 && b.Keys.SequenceEqual(keys.Keys)))
                    notes.Add("An OCS shortcut also uses "+keys.Caption);
            }
        return EditAssignment(input,old,token,press,out var error) ? null : error;
    }

    internal Dictionary<string,CustomAction> ReadCustomActions() =>
        CustomAction.Read(JsonSerializer.SerializeToElement(new { CustomActions = Data["CustomActions"] }));

    internal string[] EditorFunctions(InputId? input, string kind)
    {
        var choices = Functions(input,kind);
        if (Data["CustomActions"] is not JsonObject actions || !DisplayShortcut.Digital(input)) return choices;
        return [choices[0], ..actions.Select(p => "Custom / " + p.Key).OrderBy(s=>s), ..choices.Skip(1)];
    }

    internal void PutCustomAction(string name, CustomAction? action)
    {
        Data["CustomActions"] ??= new JsonObject();
        var actions = Data["CustomActions"]!.AsObject();
        if (action != null)
        {
            actions[name] = JsonSerializer.SerializeToNode(action);
            return;
        }
        actions.Remove(name);
        foreach (var rows in new[] { Buttons, Data["KeyboardBindings"] as JsonArray })
            if (rows!=null)
                for (int i=rows.Count-1; i>=0; i--)
                    if ((string?)rows[i]?["Action"]==CustomAction.Prefix+name) rows.RemoveAt(i);
    }

    internal IEnumerable<(InputId Input,string Press,string Token)> CustomTriggers()
    {
        foreach (var row in Buttons.Concat(Data["KeyboardBindings"] as JsonArray ?? []))
        {
            if (row is not JsonObject item || (string?)item["Action"] is not string token ||
                !token.StartsWith(CustomAction.Prefix,StringComparison.Ordinal)) continue;
            string device=(string?)item["Device"] ?? "";
            InputId? input = (int?)item["VirtualKey"] is int key ? BoostConflict.Key(key) :
                (int?)item["Hat"] is int hat ? new(device,"Hat",hat.ToString(),(int?)item["Angle"] ?? 0) :
                (int?)item["Button"] is int button ? new(device,"Button",button.ToString()) :
                (string?)item["Axis"] is string axis ? new(device,"AxisDirection",axis,(int?)item["Direction"] ?? 0) : null;
            if (DisplayShortcut.Digital(input)) yield return (input!, (string?)item["Press"] ?? "Single",token);
        }
    }

    internal static bool DisplayStep(CustomStep step) => DisplayShortcut.Find(step.Action) is { Action: not "OrbitDockingHat" };
    internal static bool Playable(CustomAction action, HashSet<int> triggers) => action.Valid && (!action.Desktop ||
        action.Steps.All(step => step.Keys is { } keys ? !keys.Any(triggers.Contains) : DisplayStep(step)));

    internal string? CheckCustomAction(string token, CustomAction candidate, InputId input, string press)
    {
        if (!candidate.Valid) return "Check the actions, shortcut keys and delays in this sequence.";
        // A simulated keystroke must never start this or another sequence. Check
        // in both directions so adding a trigger later cannot introduce a loop.
        var bound=CustomTriggers().Where(t=>t.Input.Kind=="Keyboard" &&
            !(SameControl(input,t.Input) && t.Press==press)).Select(t=>int.Parse(t.Input.Value)).ToHashSet();
        if (input.Kind=="Keyboard") bound.Add(int.Parse(input.Value));
        if (candidate.Steps.Any(s=>s.Keys==null && candidate.Desktop && !DisplayStep(s)))
            return "Remove unavailable display commands before saving.";
        if (!Playable(candidate,bound) || input.Kind=="Keyboard" && ReadCustomActions().Any(kv=>
            kv.Key!=token && kv.Value.Steps.Any(s=>s.Keys?.Contains(int.Parse(input.Value))==true)))
            return "A recorded key would trigger another custom action. Choose a different trigger or shortcut.";
        return null;
    }
}

public partial class MainWindow
{
    private Dictionary<string,CustomAction> desktopActions = [];
    private readonly CustomRun desktopRun = new();

    private IEnumerable<MfdBinding> DesktopTriggers()
    {
        desktopRun.Cancel();
        shortcutOutput.Cancel();
        var bindings = profile.CustomTriggers().ToArray();
        var triggers = bindings.Where(t=>t.Input.Kind=="Keyboard").Select(t=>int.Parse(t.Input.Value)).ToHashSet();
        desktopActions = profile.ReadCustomActions().Where(kv=>kv.Value.Desktop && Profile.Playable(kv.Value,triggers))
            .ToDictionary(kv=>kv.Key,kv=>kv.Value);
        foreach (var (input,press,token) in bindings)
        {
            if (!desktopActions.ContainsKey(token)) continue;
            int number = input.Kind=="AxisDirection" ? 0 : int.Parse(input.Value);
            yield return new MfdBinding(MfdBinding.Shared,token,input.Kind=="Keyboard" ? [number] : [],
                input.Kind=="Keyboard" ? [] : input.Kind=="AxisDirection" ?
                [new MfdButton(input.Device,0,Axis:input.Value,Direction:input.Angle)] :
                [new MfdButton(input.Device,number,input.Kind=="Hat" ? input.Angle : null)]) { Press=press };
        }
    }

    private void RunDesktopStep(bool active,long now)
    {
        if (!active || shortcutOutput.Failed) { desktopRun.Cancel(); return; }
        if (!shortcutOutput.Idle || desktopRun.Tick(now) is not { } step) return;
        if (step.Keys!=null) shortcutOutput.Enqueue(step.Keys);
        else if (DisplayShortcut.Find(step.Action) is { } display) MfdCommand(display.Display,display.Action);
        else desktopRun.Cancel();
    }
}
