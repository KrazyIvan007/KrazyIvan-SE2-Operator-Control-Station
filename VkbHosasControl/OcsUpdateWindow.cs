using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed class OcsUpdateWindow : Window
{
    private readonly MainWindow home;
    private readonly TextBlock latest=Value("Checking…");
    private readonly TextBlock status=new() { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,14,0,0) };
    private readonly Button update=new() {Content="Update OCS",IsEnabled=false,MinWidth=118,Padding=new Thickness(14,7,14,7)};
    private readonly Button close=new() {Content="Close",IsCancel=true,MinWidth=88,Padding=new Thickness(12,7,12,7)};
    private readonly Button retry=new() {Content="Check again",Visibility=Visibility.Collapsed};
    private readonly ProgressBar bar=new() { Height=6,Margin=new Thickness(0,14,0,0),Minimum=0,Maximum=100,
        Foreground=Brushes.Turquoise,Visibility=Visibility.Collapsed };
    private readonly CancellationTokenSource lifetime = new();
    private OcsRelease? release;
    private bool downloading;
    private static TextBlock Value(string text) => new() {Text=text,FontSize=19,FontWeight=FontWeights.SemiBold};
    private static StackPanel Column(string caption,TextBlock value) => new()
    {
        Children={new TextBlock { Text=caption,Foreground=Brushes.LightSteelBlue,Margin=new Thickness(0,0,0,3) },value}
    };

    internal OcsUpdateWindow(MainWindow parent, bool preview=false)
    {
        home=parent;
        Owner=parent;
        Title="SE2OCS Updates";
        Width=464;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        ResizeMode=ResizeMode.NoResize;
        SizeToContent=SizeToContent.Height;
        Background=(Brush)parent.FindResource("Shell");
        Foreground=(Brush)parent.FindResource("Text");
        FontSize=14;
        var versionRow=new Grid();
        versionRow.ColumnDefinitions.Add(new());
        versionRow.ColumnDefinitions.Add(new());
        versionRow.Children.Add(Column("Installed version",Value("v"+OcsRelease.Installed)));
        var available=Column("Latest release",latest);
        Grid.SetColumn(available,1);
        versionRow.Children.Add(available);
        var actions=new DockPanel { LastChildFill=false,Margin=new Thickness(0,18,0,0) };
        update.Margin=new Thickness(10,0,0,0);
        DockPanel.SetDock(update,Dock.Right);
        DockPanel.SetDock(close,Dock.Right);
        actions.Children.Add(update);
        actions.Children.Add(close);
        actions.Children.Add(retry);
        var body=new StackPanel { Margin=new Thickness(20),Children={
            new Border {Background=new SolidColorBrush(Color.FromRgb(21,43,60)),CornerRadius=new CornerRadius(6),
                Padding=new Thickness(15,12,15,12),Child=versionRow},status,bar,actions } };
        Content=body;
        AppTextSize.FitDialog(this,body,380);
        close.Click+=(_,_)=>Close();
        retry.Click+=async (_,_)=>await Check();
        if (!preview)
        {
            Loaded+=async (_,_)=>await Check();
            update.Click+=async (_,_)=>await Install();
        }
        Closing+=(_,e)=>
        {
            lifetime.Cancel();
            if (downloading)
            {
                e.Cancel=true;
                close.IsEnabled=false;
                status.Text="Canceling the download…";
            }
        };
        Closed+=(_,_)=>lifetime.Dispose();
        status.Text="Checking the latest SE2OCS release on GitHub…";
    }

    private async Task Check()
    {
        retry.Visibility=Visibility.Collapsed;
        latest.Text="Checking…";
        status.Foreground=Foreground;
        status.Text="Checking the latest SE2OCS release on GitHub…";
        try
        {
            var found=await OcsRelease.CheckAsync(lifetime.Token);
            if (!IsLoaded) return;
            home.ApplyReleaseVersion(found.Version);
            ShowRelease(found);
        }
        catch (Exception) when (!IsLoaded) { }
        catch (Exception)
        {
            latest.Text="Unavailable";
            status.Text="Couldn’t check GitHub. Check your connection and try again.";
            status.Foreground=Brushes.LightSalmon;
            retry.Visibility=Visibility.Visible;
        }
    }

    internal void ShowRelease(OcsRelease found)
    {
        retry.Visibility=Visibility.Collapsed;
        status.Foreground=Foreground;
        release=found;
        latest.Text="v"+found.Version;
        int order=found.Version.CompareTo(OcsRelease.Installed);
        latest.Foreground=order>0 ? Brushes.LightSkyBlue : order==0 ? Brushes.Aquamarine : Brushes.Khaki;
        update.IsEnabled=order>0 && found.Installer!=null;
        status.Text=order==0 ? "You have the latest release." :
            order<0 ? "Your installed build is newer than the public release. There’s no update to install." :
            found.Installer is not { } setup ? "The release has no verifiable Windows installer yet. Please check again later." :
            $"Update OCS downloads Windows Setup ({setup.Size/1048576d:0.#} MB) from GitHub and checks the file. OCS closes when Setup starts. Save your work and exit SE2 first.";
        if (order>0 && !update.IsEnabled) retry.Visibility=Visibility.Visible;
    }

    private async Task Install()
    {
        if (downloading || release is not { Installer:not null } selected || selected.Version<=OcsRelease.Installed) return;
        if (Se2Bindings.GameRunning())
        {
            status.Text="Exit Space Engineers 2, then choose Update OCS again.";
            return;
        }
        downloading=true;
        close.Content="Cancel";
        update.IsEnabled=false;
        bar.Value=0;
        bar.Visibility=Visibility.Visible;
        status.Foreground=Foreground;
        status.Text="Starting download…";
        string? file=null;
        bool launched=false;
        var token=lifetime.Token;
        try
        {
            var progress=new Progress<double>(value=>
            {
                if (!downloading || token.IsCancellationRequested) return;
                bar.Value=value;
                status.Text=value>=100 ? "Verifying Setup…" : $"Downloading v{selected.Version}   ·   {value:0}%";
            });
            file=await selected.DownloadAsync(progress,token);
            token.ThrowIfCancellationRequested();
            using var verified=await selected.LockSetupAsync(file,token);
            token.ThrowIfCancellationRequested();
            if (Se2Bindings.GameRunning())
            {
                status.Text="SE2 is running. Exit the game and try again.";
                return;
            }
            if (!home.PrepareForUpdate(this))
            {
                status.Text="Update canceled. Save any pending changes before trying again.";
                return;
            }
            token.ThrowIfCancellationRequested();
            using var process=Process.Start(new ProcessStartInfo(file) {UseShellExecute=true,
                WorkingDirectory=Path.GetDirectoryName(file)!}) ?? throw new IOException("Setup did not start.");
            launched=true;
            home.UpdateAccepted();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            status.Foreground=Brushes.LightSalmon;
            status.Text=e is InvalidDataException ? e.Message :
                file==null ? "Download failed. Check your connection and free disk space, then try again." :
                "Windows didn’t start Setup. OCS is still open. You can try again.";
        }
        finally
        {
            if (!launched && file!=null) OcsRelease.RemoveDownload(file);
            downloading=false;
            if (launched) DialogResult=true;
            else if (token.IsCancellationRequested) Close();
            else
            {
                close.Content="Close";
                bar.Visibility=Visibility.Collapsed;
                update.IsEnabled=true;
            }
        }
    }
}
