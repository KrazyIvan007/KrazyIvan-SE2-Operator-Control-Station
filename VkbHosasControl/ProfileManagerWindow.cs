using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace VkbHosasControl;

internal sealed class ProfileManagerWindow : Window
{
    private readonly StackPanel rows = new() { MinWidth=710 };
    private readonly TextBlock status = new() { TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0) };
    private readonly TextBlock editing = new() { Margin=new Thickness(0,8,0,0),TextWrapping=TextWrapping.Wrap };
    private readonly List<(string Path,CheckBox Check)> entries = [];
    private readonly Button backup = new() { Content="Back Up Selected Profiles" };
    private readonly Button remove = new() { Content="Delete Selected Profiles" };
    private readonly Button rename = new() { Content="Rename Selected Profile" };
    private readonly Button match = new() { Content = "Load and Match Controllers" };
    private readonly Func<IEnumerable<string>> paths;
    private readonly Func<string?> active;
    private readonly Func<string> editingName;
    private readonly Brush foreground;

    public ProfileManagerWindow(Func<IEnumerable<string>> paths,Func<string?> active,Func<string> editingName,
        Func<Window,string[],int> delete, Action<Window,string> renameProfile,Action<Window> openApplied,
        Action apply,Action<Window> setFolder,Func<string> profileFolder,Func<string> backupFolder,Action<Window>? importBindings=null,
        Action<Window,string>? matchControllers=null, Action<Window>? saveAs=null)
    {
        this.paths=paths;
        this.active=active;
        this.editingName=editingName;
        Title="Profile Manager";
        Width=890;
        SizeToContent=SizeToContent.Height;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=(Brush)FindResource("Shell");
        foreground=(Brush)FindResource("Text");
        Foreground=foreground;
        var body = new StackPanel { Margin=new Thickness(20) };
        body.Children.Add(new TextBlock { Text="Saved profiles",FontSize=24/AppTextSize.Factor,Margin=new Thickness(0,0,0,8) });
        var selection = new WrapPanel { Margin=new Thickness(0,0,0,8) };
        selection.Children.Add(ActionButton("Check All",() => SetChecks(true)));
        selection.Children.Add(ActionButton("Uncheck All",() => SetChecks(false)));
        body.Children.Add(selection);
        body.Children.Add(new ScrollViewer { Content=rows,MinHeight=170,MaxHeight=340,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto });
        var actions = new WrapPanel { Margin=new Thickness(0,12,0,0) };
        foreach(var button in new[]{rename,backup,remove})
        {
            button.Margin = new Thickness(0,0,8,5);
            actions.Children.Add(button);
        }
        if (matchControllers != null)
        {
            match.Margin = new Thickness(0, 0, 8, 5);
            actions.Children.Add(match);
            match.Click += (_, _) => Run(() =>
            {
                if (CheckedPaths() is [var file]) matchControllers(this, file);
            });
        }
        if (importBindings != null) actions.Children.Add(ActionButton("Import Bindings from another game",() => importBindings(this)));
        body.Children.Add(actions);
        body.Children.Add(editing);
        var applied = new WrapPanel { Margin=new Thickness(0,8,0,0) };
        applied.Children.Add(ActionButton("Save Active Profile",apply));
        if (saveAs != null)
        {
            var saveCopy=ActionButton("Save Profile As",() => {
                status.Text="";
                saveAs(this);
            });
            saveCopy.ToolTip="Save the setup you are editing under a new name and switch to that copy.";
            applied.Children.Add(saveCopy);
        }
        applied.Children.Add(ActionButton("Load Active Profile",() => openApplied(this)));
        applied.Children.Add(ActionButton("Choose Backup Folder",() => setFolder(this)));
        applied.Children.Add(ActionButton("Open Profile Folder",() => OpenFolder(profileFolder())));
        applied.Children.Add(ActionButton("Open Backup Folder",() => OpenFolder(backupFolder())));
        applied.Children.Add(new Button { Content="Close",IsCancel=true,Margin=new Thickness(0,0,8,5) });
        body.Children.Add(applied);
        body.Children.Add(status);
        Content=body;
        AppTextSize.FitDialog(this,body,710);
        rename.Click += (_,_) => Run(() => {
            if (CheckedPaths() is [var file]) renameProfile(this,file);
        });
        backup.Click += (_,_) => Run(() => {
            var folder = new OpenFolderDialog { Title="Choose a folder for the profile backups",InitialDirectory=backupFolder() };
            if (folder.ShowDialog(this) != true) return;
            var saved = 0;
            var skipped = 0;
            var failures = new List<string>();
            foreach (var file in CheckedPaths())
            {
                try
                {
                    var name = SamePath(file,Profile.Active) ? "Active profile.se2controls" : Path.GetFileName(file);
                    var destination=Path.Combine(folder.FolderName,name);
                    if (File.Exists(destination)) { skipped++; continue; }
                    File.Copy(file,destination,overwrite:false);
                    saved++;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { failures.Add(Path.GetFileName(file) + " · " + error.Message); }
            }
            status.Text=$"Backed up {saved}. Skipped {skipped} existing files.";
            if (failures.Count > 0) status.Text += "\n" + string.Join("\n",failures);
        });
        remove.Click += (_,_) => Run(() => {
            var count = delete(this,CheckedPaths().Where(path => !SamePath(path,Profile.Active)).ToArray());
            if (count > 0) status.Text=$"Deleted {count} saved profile(s).";
        });
        Reload();
    }

    private Button ActionButton(string text,Action action)
    {
        var button = new Button { Content=text,Margin=new Thickness(0,0,8,5) };
        button.Click += (_,_) => Run(action);
        return button;
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or System.Text.Json.JsonException or InvalidDataException or System.ComponentModel.Win32Exception) { status.Text=error.Message; }
        Reload();
    }

    internal static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
    }

    private void SetChecks(bool value)
    {
        foreach (var entry in entries) entry.Check.IsChecked=value;
        UpdateActions();
    }

    private static bool SamePath(string? left,string? right) => string.Equals(left,right,StringComparison.OrdinalIgnoreCase);
    private string[] CheckedPaths() => entries.Where(entry => entry.Check.IsChecked==true).Select(entry => entry.Path).ToArray();

    private void UpdateActions()
    {
        var checkedPaths = CheckedPaths();
        backup.IsEnabled = checkedPaths.Length > 0;
        rename.IsEnabled = match.IsEnabled = checkedPaths.Length == 1;
        remove.IsEnabled = checkedPaths.Any(path => !SamePath(path,Profile.Active));
    }

    private void Reload()
    {
        var checkedPaths = CheckedPaths().ToHashSet(StringComparer.OrdinalIgnoreCase);
        entries.Clear();
        rows.Children.Clear();
        AddRow(new TextBlock { Text="✓" },"Profile","Active","Folder",true);
        var appliedPath = active();
        if (appliedPath == null || !File.Exists(appliedPath)) appliedPath=Profile.Active;
        var files = paths().Where(path => !SamePath(path,Profile.Active))
            .Append(appliedPath).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Path.GetFileName);
        foreach (var path in files)
        {
            var name = SamePath(path,Profile.Active) ? "Active profile" : Path.GetFileNameWithoutExtension(path);
            var check = new CheckBox { IsChecked=checkedPaths.Contains(path),VerticalAlignment=VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(check,"Check " + name);
            entries.Add((path,check));
            check.Checked += (_,_) => UpdateActions();
            check.Unchecked += (_,_) => UpdateActions();
            AddRow(check,name,SamePath(path,appliedPath) ? "Active" : "",Path.GetDirectoryName(path) ?? "",false);
        }
        editing.Text="Editing: " + editingName();
        UpdateActions();
    }

    private void AddRow(UIElement first,string name,string activeLabel,string location,bool header)
    {
        var row = new Grid { Background=(Brush)FindResource(header ? "Line" : "Panel"),Margin=new Thickness(0,0,0,1) };
        foreach (var width in new GridLength[]{new(42),new(225),new(82),new(1,GridUnitType.Star)})
            row.ColumnDefinitions.Add(new ColumnDefinition { Width=width });
        var cell = new Border { Child=first,Padding=new Thickness(10,4,4,4) };
        row.Children.Add(cell);
        int column = 1;
        foreach (var value in new[]{name,activeLabel,location})
        {
            var text = new TextBlock { Text=value,ToolTip=value,Foreground=foreground,TextTrimming=TextTrimming.CharacterEllipsis,
                FontWeight=header || column==2 ? FontWeights.SemiBold : FontWeights.Normal, Margin=new Thickness(6,4,6,4) };
            Grid.SetColumn(text,column++);
            row.Children.Add(text);
        }
        rows.Children.Add(row);
    }
}
