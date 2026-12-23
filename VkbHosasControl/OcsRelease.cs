using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace VkbHosasControl;

// Release identity, filename and checksum come from one stable release. Never
// accept an arbitrary URL or filename supplied by a repository asset.
internal sealed record OcsRelease(Version Version, OcsRelease.Setup? Installer)
{
    internal const string Repo="KrazyIvan007/KrazyIvan-SE2-Operator-Control-Station";
    internal const string Releases="https://github.com/"+Repo+"/releases";
    private const string Latest="https://api.github.com/repos/"+Repo+"/releases/latest";
    private static readonly HttpClient Client=new(new HttpClientHandler { AllowAutoRedirect=false })
    {
        Timeout=Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize=2*1024*1024,
        DefaultRequestHeaders = { { "User-Agent","SE2OCS-UpdateCheck/2" } }
    };
    internal static Version Installed { get; } = Version.Parse(typeof(OcsRelease).Assembly.GetName().Version!.ToString(3));
    internal sealed record Setup(string Name, Uri Url, long Size, string Sha256);

    internal static async Task<OcsRelease> CheckAsync(CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var response=await Client.GetAsync(Latest,timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var release=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
        return Parse(release.RootElement);
    }

    internal static OcsRelease Parse(JsonElement release)
    {
        static string Field(JsonElement obj,string key) => obj.ValueKind==JsonValueKind.Object &&
            obj.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.String ? value.GetString()! : "";
        var tag=Field(release,"tag_name");
        var number=tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;
        if (!Version.TryParse(number,out var version) || version.Build<0 || version.Revision>=0 ||
            version.ToString()!=number || !release.TryGetProperty("draft",out var draft) || draft.ValueKind!=JsonValueKind.False ||
            !release.TryGetProperty("prerelease",out var preview) || preview.ValueKind!=JsonValueKind.False)
            throw new InvalidDataException("No stable OCS release was found.");
        string name=$"KrazyIvan-SE2-Controls-{version}-Windows-x64-Setup.exe";
        var url=$"{Releases}/download/{tag}/{name}";
        if (release.TryGetProperty("assets",out var assets) && assets.ValueKind==JsonValueKind.Array)
        foreach (var asset in assets.EnumerateArray())
        {
            if (Field(asset,"name")!=name || Field(asset,"state")!="uploaded" ||
                Field(asset,"browser_download_url")!=url || !asset.TryGetProperty("size",out var size) ||
                size.ValueKind!=JsonValueKind.Number || !size.TryGetInt64(out long length) || length is <1 or >536870912) continue;
            string hash=Field(asset,"digest");
            if (hash.Length==71 && hash.StartsWith("sha256:",StringComparison.OrdinalIgnoreCase) && hash[7..].All(Uri.IsHexDigit))
                return new(version,new(name,new Uri(url),length,hash[7..]));
        }
        return new(version,null);
    }

    private static async Task<HttpResponseMessage> OpenAsset(HttpClient client,Uri url,CancellationToken token)
    {
        for (int i=0;i<4;i++)
        {
            var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
            if (response.StatusCode==HttpStatusCode.OK) return response;
            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) ||
                    response.Headers.Location is not {IsAbsoluteUri:true} next || next.Scheme!="https" ||
                    !next.IsDefaultPort || next.UserInfo!="" || next.IdnHost is not
                        ("release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
                    throw new HttpRequestException("Unexpected installer response.");
                url=next;
            }
        }
        throw new HttpRequestException("Too many redirects.");
    }

    internal async Task<string> DownloadAsync(IProgress<double> progress,CancellationToken cancel,HttpClient? transport=null)
    {
        if (Version<=Installed || Installer is not { } setup) throw new InvalidOperationException("No eligible update.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token=timeout.Token;
        using var response=await OpenAsset(transport ?? Client,setup.Url,token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long n && n!=setup.Size)
            throw new InvalidDataException("The download size did not match the release.");
        await using var input=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var folder=Directory.CreateTempSubdirectory("SE2OCS-Update-");
        var final=Path.Combine(folder.FullName,setup.Name);
        var part=final+".part";
        try
        {
            using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
            {
                var buffer=new byte[81920];
                long total=0, last=-1;
                int count;
                while ((count=await input.ReadAsync(buffer,token).ConfigureAwait(false))>0)
                {
                    total+=count;
                    if (total>setup.Size) throw new InvalidDataException("The download exceeded its expected size.");
                    digest.AppendData(buffer,0,count);
                    await output.WriteAsync(buffer.AsMemory(0,count),token).ConfigureAwait(false);
                    long percentage=total*100/setup.Size;
                    if (percentage!=last) progress.Report(last=percentage);
                }
                if (total!=setup.Size || !Convert.ToHexString(digest.GetHashAndReset()).Equals(setup.Sha256,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The installer failed its release checksum. Nothing was started.");
            }
            token.ThrowIfCancellationRequested();
            // Keep Windows' ordinary downloaded-file protections and Setup prompts.
            if (OperatingSystem.IsWindows())
                File.WriteAllText(part+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\nHostUrl="+setup.Url+"\r\n");
            File.Move(part,final);
            return final;
        }
        catch
        {
            RemoveDownload(part);
            throw;
        }
    }

    // Hold a read lock over the exact file verified on disk through ShellExecute.
    internal async Task<FileStream> LockSetupAsync(string path,CancellationToken token)
    {
        if (Version<=Installed || Installer is not { } setup || Path.GetFileName(path)!=setup.Name)
            throw new InvalidDataException("Unexpected installer.");
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,81920,true);
        try
        {
            if (file.Length!=setup.Size || !Convert.ToHexString(await SHA256.HashDataAsync(file,token).ConfigureAwait(false))
                .Equals(setup.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded installer changed. Nothing was started.");
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal static void RemoveDownload(string file)
    {
        try { File.Delete(file); Directory.Delete(Path.GetDirectoryName(file)!); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
