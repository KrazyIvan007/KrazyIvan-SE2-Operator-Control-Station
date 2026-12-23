using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace VkbHosasControl;

// One catalog for display setup, the physical input editor and the SE2 overview.
// OCS-only actions stay in MfdBindings. Never route their display labels into SE2.
internal sealed record DisplayShortcut(int Display, string Action, string Name)
{
    public string Label => "OCS / " + Name;
    internal static readonly DisplayShortcut[] All = MfdBinding.Actions.SelectMany(a =>
        (MfdBinding.IsShared(a.Id) ? new[]{MfdBinding.Shared} : Enumerable.Range(0,4))
        .Select(d=>new DisplayShortcut(d,a.Id,d<0 ? a.Label : $"MFD {d+1} · {a.Label}"))).ToArray();

    internal static DisplayShortcut? Find(string? label) => All.FirstOrDefault(a=>a.Label==label);
    internal bool Matches(MfdBinding b) => b.Display==Display && b.Action==Action;
    internal static DisplayShortcut? For(MfdBinding b) => All.FirstOrDefault(a=>a.Matches(b));

    internal static bool Digital(InputId? input) =>
        input is {Kind:"AxisDirection", Angle: -1 or 1} || input is { Kind:"Button" or "Hat" or "Keyboard" }
        && int.TryParse(input.Value,out int n) && n>0 &&
        (input.Kind!="Keyboard" || n<=255 && !MfdBinding.Modifiers.Contains(n) && n is not (>=160 and <=165));

    internal MfdBinding? Create(InputId input,string press,bool alternate)
    {
        if (!Digital(input) || Action=="OrbitDockingHat" && (input.Kind!="Hat" || press!="Single")) return null;
        if (input.Kind=="AxisDirection")
            return press=="Single" ? new(Display,Action,[],[new MfdButton(input.Device,0,Axis:input.Value,Direction:input.Angle)]) { Alternate=alternate } : null;
        int n=int.Parse(input.Value);
        int? angle=input.Kind!="Hat" ? null : Action=="OrbitDockingHat" ? MfdButton.AnyPovDirection : input.Angle;
        return new(Display,Action,input.Kind=="Keyboard" ? [n] : [],
            input.Kind=="Keyboard" ? [] : [new MfdButton(input.Device,n,angle)]) { Press=press, Alternate=alternate };
    }
}

internal sealed partial class Profile
{
    private JsonNode? editorNode;
    private MfdBinding[] editorBindings=[];
    internal IEnumerable<MfdBinding> ShortcutsFor(InputId input)
    {
        var node=Data["MfdBindings"];
        if (!ReferenceEquals(node,editorNode))
        {
            editorBindings=ReadMfdBindings().Where(b=>b.ValidTarget && b.Keys!=null && b.Buttons!=null &&
                DisplayShortcut.For(b)!=null).ToArray();
            editorNode=node;
        }
        return editorBindings.Where(b=>BoostConflict.Inputs(b).Any(part=>SameControl(part,input)));
    }

    private IEnumerable<MfdBinding> DirectShortcuts(InputId input,string press) =>
        ShortcutsFor(input).Where(b=>b.Press==press && b.Keys.Length+b.Buttons.Length==1);

    internal string[] EditorAssignments(InputId? input,string press="Single")
    {
        var ordinary=Assignments(input,press);
        if (input==null || input.Kind=="Axis") return ordinary;
        ordinary=ordinary.Select(GameActions.ButtonToken).ToArray();
        if (!DisplayShortcut.Digital(input)) return ordinary;
        return [..DirectShortcuts(input,press).Select(b=>DisplayShortcut.For(b)!.Label),..ordinary];
    }

    // Editing a single press cannot erase a chord or the other input slot.
    internal bool EditAssignment(InputId input,string? previous,string next,string press,out string? error)
    {
        error=null;
        if (previous!=null) previous=GameActions.Stored(previous);
        next=GameActions.Stored(next);
        if (next.StartsWith(SE2VkbHosas.CustomAction.Prefix,StringComparison.Ordinal))
        {
            if (!ReadCustomActions().TryGetValue(next,out var custom))
            {
                error="That action is unavailable. Open Custom Keybind Wizard to review it.";
                return false;
            }
            if ((error=CheckCustomAction(next,custom,input,press))!=null) return false;
        }
        var oldAction=DisplayShortcut.Find(previous);
        var choice=DisplayShortcut.Find(next);
        if (choice==null && oldAction==null)
        {
            Assign(input,previous,next,press);
            return true;
        }
        var old=oldAction==null ? null : DirectShortcuts(input,press).FirstOrDefault(oldAction.Matches);
        if (oldAction!=null && old==null)
        {
            error="That shortcut changed. Select the control again.";
            return false;
        }
        if (previous==next) return true;
        MfdBinding? created=null;
        if (choice!=null)
        {
            var used=ReadMfdBindings().Where(choice.Matches).ToArray();
            var alternate=used.Any(b=>!b.Alternate);
            if (alternate && used.Any(b=>b.Alternate))
            {
                error="Both slots are in use. Open MFD Bindings to replace Primary or Alternate.";
                return false;
            }
            created=choice.Create(input,press,alternate);
            if (created==null)
            {
                error="Choose a compatible key, button or hat. Whole-hat orbit requires a single press on a POV hat.";
                return false;
            }
        }
        if (old!=null) SetMfdBinding(old.Display,old.Action,null,old.Alternate);
        else if (previous is not (null or "Unassigned")) Assign(input,previous,"Unassigned",press);
        if (created!=null) SetMfdBinding(created.Display,created.Action,created,created.Alternate);
        else if (next!="Unassigned") Assign(input,null,next,press);
        return true;
    }

    internal const string ProfileSection="OCS profile";
    internal IEnumerable<Se2Binding> ProfileRows()
    {
        static Se2Binding Row(string name,string primary,string alternate,string label,string aliases="") =>
            new(Guid.Empty,ProfileSection,name,primary,alternate,label,"OCS",[],Se2ControlContext.None,[])
            { SearchAliases="OCS profile "+aliases };
        var shortcuts=ReadMfdBindings();
        foreach (var choice in DisplayShortcut.All)
        {
            string Caption(bool alternate) => shortcuts.FirstOrDefault(b=>choice.Matches(b) && b.Alternate==alternate)
                is { Keys:not null, Buttons:not null } binding ? $"{binding.Caption} · {binding.Press}" : "";
            yield return Row(choice.Name,Caption(false),Caption(true),choice.Label,choice.Action);
        }
        foreach (var group in BindingReview.Assignments(this).Where(p=>p.Action!="Unassigned").GroupBy(p=>p.Action))
        {
            var label=GameActions.Display(group.Key);
            yield return Row(label,group.First().Input,string.Join("\n",group.Skip(1).Select(p=>p.Input)),label,group.Key);
        }
        foreach (var shortcut in MainWindow.ReadHardwareShortcuts(this))
            yield return Row("Send "+shortcut.Caption,$"{shortcut.Input.Device} · {shortcut.Input.Display} · {shortcut.Press}",
                "","Keyboard shortcut");
    }
}

public partial class MainWindow
{
    private readonly TextBlock relatedShortcuts=new() { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,6,0,0) };
    private Se2Binding[]? nativeKeys;

    private static void CheckSharedBindings()
    {
        var profile=Profile.Blank();
        var stick=new InputId("left","Button","25");
        var key=BoostConflict.Key(0x79);
        var hat=new InputId("right","Hat","2",9000);
        var action=DisplayShortcut.All.Single(a=>a.Action==MfdBinding.ToggleFlight);
        var choices=Profile.Functions(stick,stick.Kind);
        if (DisplayShortcut.All.Any(a=>!Profile.Functions(hat,hat.Kind).Contains(a.Label)) ||
            !choices.Contains(action.Label) || choices.Any(l=>l.EndsWith("Whole Hat Orbit")) ||
            Profile.Functions(new("left","Axis","X"),"Axis").Any(l=>l.StartsWith("OCS / ")))
            throw new InvalidDataException("OCS action catalog does not match the device.");

        profile.SetMfdBinding(action.Display,action.Action,action.Create(stick,"Double",false));
        if (!profile.EditorAssignments(stick,"Double").SequenceEqual(new[]{action.Label}) ||
            !profile.EditAssignment(key,null,action.Label,"Long",out _) ||
            profile.Assignments(key,"Long").Length!=0 || profile.EditAssignment(hat,null,action.Label,"Single",out _))
            throw new InvalidDataException("Display controls must share two slots and never emit native actions.");
        var inspected=profile;
        var preview=new Se2BindingsWindow { CurrentProfile=()=>inspected };
        try
        {
            Se2Binding Read()
            {
                preview.RefreshProfile();
                preview.Search.Text="Toggle Flight MFDs";
                return preview.Bindings.Items.Cast<Se2Binding>().Single();
            }
            var row=Read();
            if(!row.Primary.Contains("Button 25") || !row.Primary.Contains("Double") ||
                !row.Secondary.Contains("Long") || Se2Bindings.CanEditNativeButtonSlot(row,0))
                throw new InvalidDataException("SE2 keybinds did not show both OCS assignments.");
            preview.Bindings.SelectedItem=row;
            if(preview.ResetAction.IsEnabled || preview.EditPrimary.IsEnabled || preview.OpenOcs.Visibility!=Visibility.Visible)
                throw new InvalidDataException("An OCS action cannot be reset as a native binding.");
            inspected=Profile.Blank();
            if(Read().Primary.Length>0) throw new InvalidDataException("Profile shortcut leaked into another profile.");
            inspected=profile;
            if(!profile.EditAssignment(stick,action.Label,"Unassigned","Double",out _) ||
                Read().Primary.Length!=0 || Read().Secondary.Length==0)
                throw new InvalidDataException("Clearing Primary changed Alternate.");
            var perDisplay=DisplayShortcut.All.Single(a=>a.Display==3 && a.Action=="ShowHide");
            if(!profile.EditAssignment(stick,null,perDisplay.Label,"Single",out _) ||
                profile.ReadMfdBindings().Single(b=>b.Display==3).Action!="ShowHide")
                throw new InvalidDataException("Wrong individual MFD.");
            profile.SetMfdBinding(3,"ShowHide",new MfdBinding(3,"ShowHide",[0x11,0x79],[]));
            if(profile.EditorAssignments(key).Length>0 || profile.ShortcutsFor(key).Count()!=2 ||
                profile.EditorAssignments(stick).Length!=0)
                throw new InvalidDataException("Chord treated as an individual key or stale shortcut.");
            var whole=DisplayShortcut.All.First(a=>a.Action=="OrbitDockingHat");
            if(!profile.EditAssignment(hat,null,whole.Label,"Single",out _) ||
                !profile.EditorAssignments(hat with {Angle=0}).Contains(whole.Label))
                throw new InvalidDataException("Whole-hat binding not shared.");
        }
        finally { preview.Close(); }
    }


    internal void NativeKeysChanged(Se2Binding[] rows)
    {
        nativeKeys=rows;
        RefreshRelatedShortcuts();
    }

    private void RefreshRelatedShortcuts()
    {
        var labels=new List<string>();
        if (selectedInput is { } input)
        {
            foreach (var b in profile.ShortcutsFor(input))
                labels.Add($"{DisplayShortcut.For(b)!.Name} · {(b.Alternate?"Alternate":"Primary")} · {b.Press}\n{b.Caption}");
            foreach(var shortcut in ReadHardwareShortcuts(profile).Where(s=>profile.SameControl(input,s.Input)))
                labels.Add($"{shortcut.Press} · Send {shortcut.Caption}");
            if(input.Kind=="Keyboard" && int.TryParse(input.Value,out var key))
            {
                nativeKeys??=ReadGameBindings();
                foreach(var row in ShortcutActions(new(input,"Single",[key]),nativeKeys))
                    labels.Add("SE2 · "+row.Action);
            }
        }
        relatedShortcuts.Text=string.Join("\n",labels.Distinct());
        relatedShortcuts.Visibility=labels.Count>0 ? Visibility.Visible : Visibility.Collapsed;
    }
}

