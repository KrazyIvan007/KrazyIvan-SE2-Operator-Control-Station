using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Effects;

namespace VkbHosasControl;

public partial class MainWindow
{
    internal void CheckUpdateFlow(string screenshot,Action<string,bool,Window?> render)
    {
        var installed=OcsRelease.Installed;
        var next=new Version(installed.Major,installed.Minor,installed.Build+1);
        byte[] data="OCS offline installer test. No executable code."u8.ToArray();
        var name=$"KrazyIvan-SE2-Controls-{next}-Windows-x64-Setup.exe";
        var url=$"{OcsRelease.Releases}/download/v{next}/{name}";
        var hash="sha256:"+Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        OcsRelease Sample(string address,string digest) => OcsRelease.Parse(JsonSerializer.SerializeToElement(new
        {
            tag_name="v"+next, draft=false, prerelease=false,
            assets=new[]{new {name, size=data.Length, state="uploaded", digest, browser_download_url=address}}
        }));
        var sample=Sample(url,hash);
        if (sample.Installer==null || Sample(url,"").Installer!=null || Sample(url+".zip",hash).Installer!=null)
            throw new InvalidDataException("Release asset selection failed.");
        Task.Run(async ()=>
        {
            var progress=new Progress<double>();
            using var client=new HttpClient(new TestAsset(data));
            string file=await sample.DownloadAsync(progress,default,client);
            try
            {
                using (await sample.LockSetupAsync(file,default)) { }
                if (OperatingSystem.IsWindows() && !File.ReadAllText(file+":Zone.Identifier").Contains("ZoneId=3"))
                    throw new InvalidDataException("Missing Internet zone.");
                File.WriteAllBytes(file,new byte[data.Length]);
                try
                {
                    using var unexpected=await sample.LockSetupAsync(file,default);
                    throw new InvalidOperationException("Modified installer accepted.");
                }
                catch (InvalidDataException) { }
            }
            finally { OcsRelease.RemoveDownload(file); }
            async Task Reject(byte[] content, string? destination=null)
            {
                using var bad=new HttpClient(new TestAsset(content,destination));
                try
                {
                    var unexpected=await sample.DownloadAsync(progress,default,bad);
                    OcsRelease.RemoveDownload(unexpected);
                    throw new InvalidOperationException("Unexpected installer accepted.");
                }
                catch (Exception ex) when (ex is InvalidDataException or HttpRequestException) { }
            }
            await Reject(data[..^1]);
            await Reject(new byte[data.Length]);
            await Reject(data,"https://example.invalid/installer.exe");
            using var canceled=new CancellationTokenSource();
            canceled.Cancel();
            try
            {
                var unwanted=await sample.DownloadAsync(progress,canceled.Token,client);
                OcsRelease.RemoveDownload(unwanted);
                throw new InvalidOperationException("Canceled transfer continued.");
            }
            catch (OperationCanceledException) { }
        }).GetAwaiter().GetResult();

        var disabled=DisableHomeMotion.IsChecked;
        bool wasRunning=gameRunning;
        try
        {
            DisableHomeMotion.IsChecked=true;
            SetGameRunning(false);
            ApplyReleaseVersion(next);
            bool Pulse()=>ReleaseStatusButton.Effect is DropShadowEffect { HasAnimatedProperties:true };
            if (!Pulse()) throw new InvalidDataException("Home motion preference stopped update notification.");
            SetGameRunning(true);
            if (Pulse()) throw new InvalidDataException("Update pulse continued during SE2.");
            SetGameRunning(false);
            if (!Pulse()) throw new InvalidDataException("Update pulse did not resume.");
            ApplyReleaseVersion(installed);
            if (Pulse()) throw new InvalidDataException("Current release pulsed.");
            ApplyReleaseVersion(new Version(0,0,0));
            if (Pulse()) throw new InvalidDataException("Preview release pulsed.");
        }
        finally { DisableHomeMotion.IsChecked=disabled; SetGameRunning(wasRunning); }
        var window=new OcsUpdateWindow(this,preview:true)
        {
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-3000,Top=20,ShowInTaskbar=false
        };
        window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>
        {
            try
            {
                window.ShowRelease(sample with {Installer=sample.Installer with {Size=73504370}});
                render(screenshot+".updates.png",true,window);
                window.ShowRelease(new(new Version(1,6,0),null));
                render(screenshot+".preview.png",true,window);
            }
            finally {window.Close();}
        }));
        window.ShowDialog();
    }

    private sealed class TestAsset(byte[] body,string? destination=null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.RequestUri!.Host=="github.com")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
                    { Headers={Location=new Uri(destination ?? "https://release-assets.githubusercontent.com/sample")} });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){ Content=new ByteArrayContent(body) });
        }
    }
}
