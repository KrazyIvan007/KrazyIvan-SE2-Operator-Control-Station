using System.IO;
using SE2VkbHosas;

namespace VkbHosasControl;

public partial class MainWindow
{
    private static void CheckCustomBindings()
    {
        var profile=Profile.Empty();
        var button=new InputId("left","Button","30");
        var key=BoostConflict.Key(80);
        var axis=new InputId("left","Axis","X");
        var buttons=Profile.Functions(button,"Button");
        var axes=Profile.Functions(axis,"Axis");
        var toolbar=GameActions.Available.First(a=>a.Name=="SelectAdjacentTile" && a.Type=="Analog");
        foreach (var action in GameActions.Available.Where(a=>a.Type=="Analog"))
        {
            var raw=action.Token;
            string positive=GameActions.Display(GameActions.ButtonToken(raw));
            string negative=GameActions.Display(raw+":-1");
            if (!buttons.Contains(positive) || !buttons.Contains(negative) || axes.Contains(positive) ||
                axes.Contains(negative) || !axes.Contains(GameActions.Display(raw)) ||
                GameActions.Token(positive)!=raw || GameActions.Token(negative)!=raw+":-1")
                throw new InvalidDataException($"Signed mapping failed for {action.Name}.");
        }
        var left=toolbar.Token;
        var right=left+":-1";
        float? Value(params string[] tokens)
        {
            float? value=null;
            NativeButton.Collect(tokens.ToHashSet(),(id,amount)=> { if (id==toolbar.Id) value=amount; });
            return value;
        }
        if (Value(left)!=1 || Value(right)!=-1 || Value(left,right)!=null ||
            !GameActions.Display(GameActions.ButtonToken(left)).Contains("Left") || !GameActions.Display(right).Contains("Right"))
            throw new InvalidDataException("Unexpected toolbar direction.");
        profile.Assign(button,null,left);
        if (profile.PlanBinding(button,"Single",right,null,null,[],[])!=null || !profile.Assignments(button).SequenceEqual([right]))
            throw new InvalidDataException("Legacy button was duplicated.");
        profile.Assign(axis,null,left);
        var run=new CustomRun();
        CustomAction macro=new(false,[new(left,0),new(right,150),new(right,0)]);
        run.Start(macro,100);
        if (run.Tick(100)?.Action!=left || run.Tick(115)!=null || run.Tick(249)!=null ||
            run.Tick(250)?.Action!=right || run.Tick(251)!=null || run.Tick(252)?.Action!=right || run.Running)
            throw new InvalidDataException("Macro delay, release or ordering failed.");
        run.Start(macro,300);
        run.Cancel();
        if (run.Tick(900)!=null || new CustomAction(false,[new(left,-1)]).Valid ||
            new CustomAction(true,[new("Keys",0,[18,115])]).Valid || new CustomAction(false,[new("custom:test",0)]).Valid)
            throw new InvalidDataException("Unsafe or cancelled macro accepted.");
        var mfd=DisplayShortcut.All.First(s=>s.Action==MfdBinding.ToggleFps);
        CustomAction mixed=new(true,[new(mfd.Label,0),new("Keys",500,[17,77])]);
        if (profile.PlanBinding(key,"Single",mfd.Label,null,null,[],[])!=null ||
            !profile.EditorAssignments(key).Contains(mfd.Label) ||
            profile.PlanBinding(button,"Long","custom:Scroll","Scroll",macro,[],[])!=null ||
            profile.PlanBinding(key,"Double","custom:Crew","Crew",mixed,[],[])!=null ||
            profile.CheckCustomAction("custom:Loop",mixed,BoostConflict.Key(77),"Single")==null)
            throw new InvalidDataException("Wizard trigger or shortcut feedback check failed.");
        string path=Path.GetTempFileName();
        try
        {
            profile.Save(path);
            var copy=Profile.Open(path);
            var saved=copy.ReadCustomActions();
            if (saved.Count!=2 || saved["custom:Scroll"].Steps[1].Action!=right ||
                !saved["custom:Crew"].Steps[1].Keys!.SequenceEqual([17,77]) || copy.CustomTriggers().Count()!=2 ||
                !copy.EditorFunctions(button,"Button").Contains("Custom / Scroll") ||
                !copy.Assignments(button).Contains(right) || !copy.Assignments(axis).Contains(left))
                throw new InvalidDataException("Custom actions did not survive a profile round trip.");
            copy.PutCustomAction("Scroll",null);
            if (copy.Assignments(button,"Long").Length>0 || !copy.Assignments(button).Contains(right))
                throw new InvalidDataException("Deleting an action changed another gesture.");
        }
        finally { File.Delete(path); }
    }
}
