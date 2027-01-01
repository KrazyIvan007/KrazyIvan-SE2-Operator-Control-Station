using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ocs.Toolbars;

namespace VkbHosasControl;

internal partial class ToolbarCustomizer
{
    internal static void Check(string root,string file,Window player)
    {
        if (!MfdCoordinator.IsSelfCheck) throw new InvalidOperationException();
        static void Require(bool ok,string message) { if(!ok) throw new InvalidDataException(message); }
        void Render(Window w,string suffix)
        {
            w.UpdateLayout();
            var image=new RenderTargetBitmap((int)Math.Ceiling(w.ActualWidth),(int)Math.Ceiling(w.ActualHeight),96,96,PixelFormats.Pbgra32);
            image.Render(w);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var output=File.Create(file+"."+suffix+".png");
            encoder.Save(output);
        }
        static void Show(Window w)
        {
            w.ShowInTaskbar=false;
            w.ShowActivated=false;
            w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.Left=-3500; w.Top=10;
            w.Show(); w.UpdateLayout();
        }
        var about=ScreenHelp.Create(player);
        try
        {
            Show(about);
            Require(about.Title=="About Toolbar States" && !ScreenHelp.Include(about),"Incorrect contextual help.");
            Require(player.Template.FindName("AboutScreen",player) is Button {IsVisible:true,IsEnabled:true},"Missing About button.");
            Render(about,"toolbar-help");
        }
        finally { about.Close(); }
        var catalog=ToolbarCatalog.Installed.Value.GetAwaiter().GetResult();
        var original=ToolbarDraft.Blank(null);
        var editor=new ToolbarCustomizer(new ToolbarLibrary(root),null,original,
            (_,_,_)=>throw new InvalidDataException("Editing attempted to apply toolbar changes."));
        try
        {
            Show(editor);
            Require(original.Pages.Length==9 && editor.cells.Count==90,"Missing personal toolbar pages.");
            var sample=catalog.FirstOrDefault(i=>i.Category=="Variants")?.Slot ?? new ToolbarSlot("Kind",[Guid.NewGuid()],null,"Test block");
            var other=catalog.FirstOrDefault(i=>i.Category=="Tools")?.Slot ?? new ToolbarSlot("Tool",[Guid.NewGuid()],null,"Test tool");
            var changed=ToolbarDraft.Blank(null);
            changed.Pages[2][1]=other;
            editor.LiveChanged(changed);
            Require(editor.draft.Layout.Matches(changed),"Unsaved SE2 copy did not update.");
            editor.Change(sample);
            editor.LiveChanged(original);
            Require(editor.draft.Layout.Pages[0][0].Matches(sample) && editor.draft.Layout.Pages[2][1].Matches(other) &&
                original.Pages[0][0].Kind=="Empty" && changed.Pages[0][0].Kind=="Empty","Live and draft toolbars crossed.");
            editor.Select(1,1);
            editor.Change(sample,(0,0));
            Require(editor.draft.Layout.Pages[0][0].Kind=="Empty" && editor.draft.Layout.Pages[1][1].Matches(sample),"Swap failed.");
            editor.draft.Undo();
            editor.Select(0,9);
            editor.Change(other);
            Require(editor.draft.Layout.Pages[0][9].Kind=="Keep","Free hands was editable.");
            editor.Store("Armor kit",true);
            editor.Select(0,1);editor.Change(other);
            editor.Store("Tool kit",true);
            var states=new ToolbarLibrary(root).Read();
            var first=states.Single(t=>t.Name=="Armor kit");
            Require(first.Layout.Pages[0][1].Kind=="Empty" && states.Single(t=>t.Name=="Tool kit").Layout.Pages[0][1].Matches(other)
                && states.Single(t=>t.Backup).Name==ToolbarLibrary.Previous,"Local templates overwrote each other or the backup.");
            bool rejected=false;
            try { editor.Store("armor KIT",true); } catch(InvalidDataException) { rejected=true; }
            Require(rejected,"Save As replaced a template.");
            editor.Templates.SelectedItem=editor.Templates.Items.OfType<SavedToolbar>().Single(t=>t.Name=="Armor kit");
            editor.OpenClick(editor,new RoutedEventArgs());
            Require(editor.draft.Layout.Matches(first.Layout) && !editor.draft.Dirty,"Opening a saved template failed.");
            editor.Search.Text="armor";
            editor.LiveChanged(null);
            Require(!editor.ApplyButton.IsEnabled && !editor.LiveButton.IsEnabled,"Offline toolbar controls still available.");
            Render(editor,"toolbar-editor");
            editor.Width=920;editor.Height=630;
            Render(editor,"toolbar-small");
            Require(editor.Board.ScrollableWidth<=1.0 && editor.Board.ScrollableHeight<=1.0,"Toolbar did not fit at minimum size.");
            File.WriteAllText(file+".customizer.txt","PASS individual drafts, live copy, templates, undo, cross-row edits, backup and About. "+
                string.Join(", ",catalog.GroupBy(t=>t.Category).Select(g=>g.Key+" "+g.Count()))+", "+catalog.Count(c=>c.Icon!=null)+" with local art.");
        }
        finally { editor.draft.Saved(); editor.Close(); }
    }
}
