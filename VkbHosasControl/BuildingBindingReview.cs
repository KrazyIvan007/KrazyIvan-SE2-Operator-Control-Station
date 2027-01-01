using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Input;
using Ocs.Building;

namespace VkbHosasControl;

internal static partial class BindingReview
{
    private static string Normalize(string key)=>key.Split("::").Last() switch {
        "LeftCtrl" or "RightCtrl" or "LeftControl" or "RightControl" or "Ctrl" => "Control",
        "LeftAlt" or "RightAlt" => "Alt", "LeftShift" or "RightShift"=>"Shift",
        "Enter"=>"Return","Middle"=>"Middle Click","XButton1"=>"Mouse 4","XButton2"=>"Mouse 5",
        var name=>name
    };
    private static string Key(int k)=>k switch {4=>"Middle Click",5=>"Mouse 4",6=>"Mouse 5",_=>Normalize(MfdBinding.KeyName(k))};
    private static string Chord(IEnumerable<string> keys)=>string.Join(" + ",keys.Select(Normalize).Distinct()
        .OrderBy(k=>k is "Control" or "Shift" or "Alt"?0:1).ThenBy(k=>k,StringComparer.Ordinal));
    internal static string Signature(SamplerBinding b)=>Chord(new[]{(2,"Control"),(1,"Alt"),(4,"Shift")}
        .Where(m=>(b.Modifiers&m.Item1)!=0).Select(m=>m.Item2).Append(Key(b.Key)));
    private static string Native(string signature)=>Chord(signature.Split(" + "));
    internal static void CheckBuildingInputs(string path)
    {
        var defaults=ToolSettings.Defaults;
        var expected=new[]{"Shift + Middle Click","Alt + Middle Click","Alt + Control + Middle Click","Alt + Control + Middle Click","Control + Shift + Middle Click"};
        if(!defaults.Valid || !expected.SequenceEqual(Enumerable.Range(0,5).Select(i=>Signature(defaults[i]))) ||
            Native("Keyboard::LeftCtrl + Keyboard::Alt + Mouse::Middle")!=Signature(defaults.Pull) ||
            defaults.Replace(0,defaults.Deposit).Valid)throw new InvalidDataException("Building tool binding mismatch.");
        var profile=Profile.Blank();
        profile.Data["KeyboardBindings"]=new JsonArray(new JsonObject { ["Action"]="Lights",["VirtualKey"]=75 });
        profile.SetMfdBinding(0,"ShowHide",new MfdBinding(0,"ShowHide",[75],[]));
        var report=Review(profile);
        File.WriteAllText(path+".input-review.txt",report);
        if(!report.Contains("Show / hide") || !report.Contains("Lights",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Review missed MFD and keyboard overlap.");
        var line=new PullLine("Motor",10,3);
        if(line.Request(30,4.9,1,false)!=4 || line.Request(3,100,1,false)!=3 ||
            line.Request(4,0,1,false)!=0 || line.Credit(4).Remaining!=3 || line.Credit(12).Remaining!=0 ||
            line.Request(5,2.5,1,true)!=2.5)throw new InvalidDataException("Partial inventory plan failed.");
    }
    internal static string Review(Profile profile)
    {
        var notes=new List<string>();
        var inputs=new List<(string Keys,string Action,bool Tool)>();
        try
        {
            var settings=ToolSettings.Read(BuildingToolsWindow.SettingsPath);
            for(int i=0;i<ToolSettings.Names.Length;i++)
                if(settings[i].Enabled)inputs.Add((Signature(settings[i]),ToolSettings.Names[i]+(settings[i].Double?" (double press)":""),true));
        }
        catch(Exception ex){notes.Add("Building tools unavailable. "+ex.Message);}
        if(profile.Data["KeyboardBindings"] is JsonArray keys)
            foreach(var k in keys.OfType<JsonObject>())
                if(ReadNumber(k,"VirtualKey") is int key && ReadText(k,"Action") is {} action && action!="Unassigned")
                    inputs.Add((Key(key),GameActions.Display(GameActions.ButtonToken(action))+" · "+Press(k),false));
        foreach(var b in profile.ReadMfdBindings().Where(x=>x.ValidTarget && x.Keys is {Length:>0} && x.Buttons is {Length:0}))
            inputs.Add((Chord(b.Keys.Select(Key)),(DisplayShortcut.For(b)?.Name??b.Action)+" · "+b.Press,false));
        foreach(var b in MainWindow.ReadHardwareShortcuts(profile))
            inputs.Add((Chord(b.Keys.Select(Key)),"Hardware output · "+b.Input.Display,false));
        var conflicts=new List<string>();
        var potential=new List<string>();
        foreach(var g in inputs.GroupBy(x=>x.Keys))
            if(g.Count()>1 && !g.All(x=>x.Tool))conflicts.Add(g.Key+"    "+string.Join(" / ",g.Select(x=>x.Action)));
        var physical=Assignments(profile).Where(x=>!x.Input.StartsWith("Keyboard") && x.Action!="Unassigned").Select(x=>(x.Input,x.Action)).ToList();
        foreach(var b in profile.ReadMfdBindings().Where(b=>b.ValidTarget && b.Buttons is {Length:>0}))
        {
            string name=DisplayShortcut.For(b)?.Name??b.Action;
            foreach(var input in BoostConflict.Inputs(b).Distinct())
                foreach(var action in profile.Assignments(input,b.Press))
                    if(action!="Unassigned")conflicts.Add(input.Display+"    "+name+" / "+GameActions.Display(action));
        }
        foreach(var g in physical.GroupBy(x=>x.Input).Where(g=>g.Count()>1))
            conflicts.Add(g.Key+"    "+string.Join(" / ",g.Select(x=>GameActions.Display(x.Action))));
        try
        {
            var game=Installation.GameFolder();
            var steam=Directory.GetParent(game)!.Parent!.FullName;
            foreach(var (folder,options,label) in new[]{("SpaceEngineers2","SpaceEngineers2","Single Player"),("SpaceEngineers2Playtest","SpaceEngineers2_Playtest","Play Test")})
            {
                var path=Path.Combine(steam,folder,"Game2");
                if(!Directory.Exists(path)){notes.Add(label+" files unavailable.");continue;}
                try
                {
                    var native=Se2Bindings.Read(Path.Combine(App.DataHome,options,"AppData","EngineOptions","CustomizedControlsOptionsPart"),path);
                    foreach(var pair in native.Duplicates())
                        conflicts.Add(Native(pair.Input)+"    "+label+" · "+string.Join(" / ",pair.Actions.Select(a=>a.Action)));
                    foreach(var row in native.Rows)
                    foreach(var sig in row.Controls.SelectMany(Se2Bindings.InputSignatures).Distinct())
                    {
                        var value=Native(sig);
                        foreach(var input in inputs)
                        {
                            string line=input.Keys+"    "+input.Action+" / "+label+" · "+row.Action+" ("+row.Section+")";
                            if(input.Keys==value)conflicts.Add(line);
                            else if(input.Keys.EndsWith(" + "+value,StringComparison.Ordinal) || value.EndsWith(" + "+input.Keys,StringComparison.Ordinal))
                                potential.Add(line);
                        }
                    }
                }
                catch(Exception ex){notes.Add(label+" bindings unavailable. "+ex.Message);}
            }
        }
        catch(Exception ex){notes.Add("SE2 checks unavailable. "+ex.Message);}
        string Section(List<string> list)=>list.Count==0?"None found":string.Join(Environment.NewLine,list.Distinct().Order());
        return string.Join(Environment.NewLine+Environment.NewLine,new[]{string.Join(Environment.NewLine,notes),
            "SHARED INPUTS"+Environment.NewLine+Section(conflicts),
            "POSSIBLE MODIFIER OVERLAPS"+Environment.NewLine+Section(potential),
            "MULTIPLE INPUTS FOR ONE ACTION"+Environment.NewLine+Report(profile)}.Where(x=>x.Length>0));
    }
}
