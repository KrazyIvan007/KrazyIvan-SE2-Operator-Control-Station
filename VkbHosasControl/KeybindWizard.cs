using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SE2VkbHosas;

namespace VkbHosasControl;

public partial class MainWindow
{
    private void OpenKeybindWizard(object sender,RoutedEventArgs e) => Try(() => CreateKeybindWizard().ShowDialog());

    private Window CreateKeybindWizard()
    {
        var window = new Window {
            Owner=this, Title="Custom Keybind Wizard", Width=725, MaxHeight=SystemParameters.WorkArea.Height*.93,
            SizeToContent=SizeToContent.Height, WindowStartupLocation=WindowStartupLocation.CenterOwner,
            ShowInTaskbar=false, Background=(Brush)FindResource("Shell"), Foreground=(Brush)FindResource("Text")
        };
        var body=new StackPanel { Margin=new Thickness(20,12,20,18) };
        window.Content=new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        TextBlock Label(string text,bool title=false) => new() {
            Text=text, TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center,
            Foreground=(Brush)FindResource(title ? "Accent" : "Text"),
            FontSize=title ? 17 : 13, FontWeight=title ? FontWeights.SemiBold : FontWeights.Normal,
            Margin=new Thickness(0,title ? 12 : 2,8,5)
        };
        WrapPanel Line(params UIElement[] controls)
        {
            var row=new WrapPanel();
            foreach (var c in controls) row.Children.Add(c);
            return row;
        }
        Button Btn(string text) => new() { Content=text, MinHeight=31, Margin=new Thickness(0,2,7,3) };
        ComboBox Pick(int width,params string[] options) => new() { Width=width,MinHeight=31,
            ItemsSource=options,SelectedIndex=options.Length>0 ? 0 : -1,Margin=new Thickness(0,2,7,3) };
        TextBox Field(int width,string text) => new() { Width=width,Text=text,MinHeight=30,Padding=new Thickness(6,4,6,4),
            Foreground=Brushes.White,CaretBrush=Brushes.White,Background=new SolidColorBrush(Color.FromRgb(14,32,47)),
            BorderBrush=new SolidColorBrush(Color.FromRgb(81,132,162)),Margin=new Thickness(0,2,7,3) };

        var saved=profile.ReadCustomActions();
        var library=Pick(350,["New binding",..saved.Keys.Select(GameActions.Display).OrderBy(t=>t)]);
        var delete=Btn("Delete action");
        delete.IsEnabled=false;
        body.Children.Add(Line(Label("Profile actions"),library,delete));
        body.Children.Add(Label("1   Choose a control",true));
        var detect=Btn("Detect input");
        var source=Label("");
        source.Width=298;
        var press=Pick(128,"Single","Double","Long");
        body.Children.Add(Line(detect,source,Label("Press"),press));
        var instruction=Label("Use a keyboard key, controller button or hat direction. Long press takes 0.6 seconds.");
        body.Children.Add(instruction);
        body.Children.Add(Label("2   Choose what happens",true));
        var mode=Pick(215,"Direct binding","SE2 action sequence","Keyboard & OCS sequence");
        var name=Field(337,"");
        name.MaxLength=64;
        var nameRow=Line(Label("Name"),name);
        body.Children.Add(Line(mode,nameRow));
        var help=Label("");
        body.Children.Add(help);
        var action=Pick(432);
        _=new BindingSearch(action);
        var add=Btn("Add step");
        var record=Btn("Record keys");
        body.Children.Add(Line(action,add,record));
        var sequence=new StackPanel();
        var steps=new List<CustomStep>();
        var list=new ListBox { Height=114, Margin=new Thickness(0,6,0,6),
            Background=new SolidColorBrush(Color.FromRgb(8,22,33)),Foreground=Brushes.White };
        sequence.Children.Add(list);
        var up=Btn("Move up");
        var down=Btn("Move down");
        var remove=Btn("Remove");
        var delay=Field(72,"0");
        var setDelay=Btn("Set delay");
        sequence.Children.Add(Line(up,down,remove,Label("Wait before step (ms)"),delay,setDelay));
        body.Children.Add(sequence);
        body.Children.Add(Label("3   Review and save",true));
        var info=Label("Review the new binding and any conflicts before saving.");
        var review=Btn("Review binding");
        var save=Btn(ProfileSaveLabel);
        save.Background=new SolidColorBrush(Color.FromRgb(21,84,110));
        save.IsEnabled=false;
        var cancel=Btn("Cancel");
        body.Children.Add(info);
        body.Children.Add(Line(review,save,cancel));

        InputId? trigger=DisplayShortcut.Digital(selectedInput) && selectedInput!.Kind!="AxisDirection" ? selectedInput : null;
        string? editing=null;
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(30) };
        HashSet<MfdButton> held=[];
        bool recording=false;
        Profile? draft=null;
        var game=ReadGameBindings();

        void ResetReview()
        {
            draft=null;
            save.IsEnabled=false;
            info.Foreground=window.Foreground;
            info.Text="Review the new binding and any conflicts before saving.";
        }
        void Warn(string message)
        {
            ResetReview();
            info.Text=message;
            info.Foreground=Brushes.Gold;
        }
        string Caption(InputId? id) => id==null ? "Waiting for a control" : id.Kind=="Keyboard" ?
            "Keyboard · "+MfdBinding.KeyName(int.Parse(id.Value)) :
            (Catalog.Slots.FirstOrDefault(s=>s.Id==id.Device)?.Label ?? id.Device)+" · "+id.Display;
        void Options()
        {
            ResetReview();
            source.Text=Caption(trigger);
            bool direct=mode.SelectedIndex==0, desktop=mode.SelectedIndex==2;
            nameRow.Visibility=add.Visibility=sequence.Visibility=direct ? Visibility.Collapsed : Visibility.Visible;
            record.Visibility=desktop ? Visibility.Visible : Visibility.Collapsed;
            help.Text=direct ? "Search for an SE2 or OCS action. Button directions are marked (+1) and (-1)." :
                desktop ? "Add OCS commands or record a key combination. Playback stops when SE2 loses focus." :
                "Add one SE2 action to give it a name, or add more to make a macro. Each step is one tap.";
            var input=trigger ?? BoostConflict.Key(75);
            var choices=direct ? profile.EditorFunctions(input,input.Kind).Skip(1) :
                desktop ? DisplayShortcut.All.Where(d=>d.Action!="OrbitDockingHat").Select(d=>d.Label) :
                Profile.Functions(input,input.Kind).Where(s=>new CustomStep(GameActions.Token(s),0).GameAction);
            var labels=choices.ToArray();
            var previous=action.SelectedItem as string;
            action.ItemsSource=labels;
            BindingSearch.Restore(action,previous!=null && labels.Contains(previous) ? previous : "");
        }
        void ShowSteps(int index)
        {
            ResetReview();
            list.ItemsSource=steps.Select((s,i)=>$"{i+1:00}    {s.DelayMs,5} ms    " +
                (s.Keys==null ? GameActions.Display(GameActions.ButtonToken(s.Action)) :
                 string.Join(" + ",s.Keys.Select(MfdBinding.KeyName)))).ToArray();
            list.SelectedIndex=Math.Min(index,steps.Count-1);
            if (list.SelectedIndex>=0) list.ScrollIntoView(list.SelectedItem);
            up.IsEnabled=down.IsEnabled=remove.IsEnabled=setDelay.IsEnabled=steps.Count>0;
        }
        void Add(CustomStep step)
        {
            if (steps.Count>=CustomAction.MaxSteps) { Warn("A sequence can have up to 32 steps."); return; }
            steps.Add(step);
            ShowSteps(steps.Count-1);
        }
        void Move(int delta)
        {
            int i=list.SelectedIndex, j=i+delta;
            if (i<0 || j<0 || j>=steps.Count) return;
            (steps[i],steps[j])=(steps[j],steps[i]);
            ShowSteps(j);
        }
        up.Click+=(_,_)=>Move(-1);
        down.Click+=(_,_)=>Move(1);
        remove.Click+=(_,_)=>{ int i=list.SelectedIndex; if(i>=0){steps.RemoveAt(i); ShowSteps(i);} };
        list.SelectionChanged+=(_,_)=>delay.Text=list.SelectedIndex is var i && i>=0 && i<steps.Count ?
            steps[i].DelayMs.ToString() : "0";
        setDelay.Click+=(_,_)=>
        {
            int i=list.SelectedIndex;
            if (i<0) return;
            if (!int.TryParse(delay.Text,out int ms) || ms is <0 or >CustomAction.MaxDelay)
            { Warn("Enter a delay between 0 and 60,000 milliseconds."); return; }
            steps[i]=steps[i] with { DelayMs=ms };
            ShowSteps(i);
        };
        add.Click+=(_,_)=>
        {
            if (action.SelectedItem is not string value) { Warn("Select an action to add."); return; }
            Add(new(GameActions.Token(value),0));
        };

        void EndCapture()
        {
            timer.Stop();
            recording=false;
            instruction.Text="Use a keyboard key, controller button or hat direction. Long press takes 0.6 seconds.";
            instruction.Foreground=window.Foreground;
        }
        void BeginCapture(bool keys)
        {
            EndCapture();
            ResetReview();
            recording=keys;
            instruction.Foreground=Brushes.Gold;
            instruction.Text=keys ? "Press a key or hold Ctrl, Shift or Alt with a key. Esc cancels." :
                "Press a keyboard key, controller button or hat direction now. Esc cancels.";
            if (!keys) { held=ReadMfdControllerButtons(); timer.Start(); }
        }
        detect.Click+=(_,_)=>Try(()=>BeginCapture(false));
        record.Click+=(_,_)=>BeginCapture(true);
        timer.Tick+=(_,_)=>
        {
            if (!window.IsActive) { EndCapture(); return; }
            try
            {
                var current=ReadMfdControllerButtons();
                var fresh=current.Except(held).FirstOrDefault();
                held=current;
                if (fresh==null) return;
                EndCapture();
                trigger=fresh.Input;
                Options();
            }
            catch (Exception ex) { EndCapture(); Warn(ex.Message); }
        };
        window.Deactivated+=(_,_)=>EndCapture();
        window.Closed+=(_,_)=>EndCapture();
        window.PreviewKeyDown+=(_,e)=>
        {
            if (!timer.IsEnabled && !recording) return;
            e.Handled=true;
            var key=e.Key==Key.System ? e.SystemKey : e.Key;
            if (key==Key.Escape) { EndCapture(); return; }
            int vk=KeyInterop.VirtualKeyFromKey(key);
            if (e.IsRepeat || vk is <8 or >254 or 16 or 17 or 18 or 91 or 92 or >=160 and <=165) return;
            bool keys=recording;
            EndCapture();
            var mods=e.KeyboardDevice.Modifiers;
            if (!keys)
            {
                if (mods!=ModifierKeys.None) { Warn("Choose one trigger key without modifiers."); return; }
                trigger=BoostConflict.Key(vk);
                Options();
                return;
            }
            var chord=ShortcutKeys(vk,mods);
            if (mods.HasFlag(ModifierKeys.Windows) || !CustomStep.ValidChord(chord))
            { Warn("Choose a game shortcut without a reserved Windows combination."); return; }
            Add(new("Keys",0,chord));
        };
        action.SelectionChanged+=(_,_)=>ResetReview();
        press.SelectionChanged+=(_,_)=>ResetReview();
        name.TextChanged+=(_,_)=>ResetReview();
        delay.TextChanged+=(_,_)=>ResetReview();
        mode.SelectionChanged+=(_,_)=>{ steps.Clear(); ShowSteps(-1); Options(); };
        library.SelectionChanged+=(_,_)=>
        {
            EndCapture();
            editing=library.SelectedIndex>0 ? GameActions.Token((string)library.SelectedItem) : null;
            delete.IsEnabled=editing!=null;
            name.IsReadOnly=editing!=null;
            mode.IsEnabled=editing==null;
            name.Text=editing?[CustomAction.Prefix.Length..] ?? "";
            steps.Clear();
            if (editing!=null && saved.TryGetValue(editing,out var macro))
            {
                mode.SelectedIndex=macro.Desktop ? 2 : 1;
                steps.AddRange(macro.Steps);
                var bound=profile.CustomTriggers().FirstOrDefault(t=>t.Token==editing);
                if (bound.Input!=null) { trigger=bound.Input; press.SelectedItem=bound.Press; }
            }
            else mode.SelectedIndex=0;
            Options();
            ShowSteps(0);
        };
        delete.Click+=(_,_)=>
        {
            if (editing==null) return;
            EndCapture();
            Warn($"Saving removes “{name.Text}” and all its trigger assignments from this profile.");
            draft=profile.KeybindDraft();
            draft.PutCustomAction(name.Text,null);
            save.IsEnabled=true;
        };
        review.Click+=(_,_)=>Try(()=>
        {
            EndCapture();
            ResetReview();
            if (trigger==null) { Warn("Use Detect input to choose your control."); return; }
            string gesture=(string)press.SelectedItem;
            string? title=null;
            CustomAction? macro=null;
            string token;
            if (mode.SelectedIndex==0)
            {
                if (action.SelectedItem is not string selected) { Warn("Choose an action first."); return; }
                token=GameActions.Token(selected);
            }
            else
            {
                title=name.Text.Trim();
                token=CustomAction.Prefix+title;
                if (editing==null && saved.ContainsKey(token)) { Warn("Select this name under Profile actions to edit it, or choose another name."); return; }
                if (steps.Count==0) { Warn("Add at least one step."); return; }
                if (list.SelectedIndex>=0 && delay.Text!=steps[list.SelectedIndex].DelayMs.ToString())
                { Warn("Click Set delay to apply the edited wait time."); return; }
                macro=new(mode.SelectedIndex==2,steps.ToArray());
            }
            var notes=new List<string>();
            var next=profile.KeybindDraft();
            if (next.PlanBinding(trigger,gesture,token,title,macro,notes,game) is { } error) { Warn(error); return; }
            draft=next;
            info.Text=$"{Caption(trigger)} · {gesture}  →  {GameActions.Display(GameActions.ButtonToken(token))}"+
                (macro==null ? "" : $"  ·  {steps.Count} step(s)")+
                (notes.Count==0 ? "\nNo conflicts found in the available bindings." : "\n"+string.Join("\n",notes.Distinct()));
            info.Foreground=notes.Count==0 ? (Brush)FindResource("Accent") : Brushes.Gold;
            save.IsEnabled=true;
            save.BringIntoView();
        });
        save.Click+=(_,_)=>Try(()=>
        {
            if (draft==null) return;
            var before=profile.KeybindDraft();
            profile.ApplyKeybindDraft(draft);
            if (!SaveChangesToProfile(window,msg=>info.Text=msg))
            {
                profile.ApplyKeybindDraft(before);
                return;
            }
            mfdBindingProfile=shortcutProfile=null;
            mfdSetup?.RefreshBindings();
            bindingsWindow?.RefreshProfile();
            RefreshInspector();
            Render();
            window.Close();
        });
        cancel.Click+=(_,_)=>window.Close();
        Options();
        ShowSteps(-1);
        return window;
    }
}
