using System.IO;
using System.Text.Json;
namespace VkbHosasControl;
internal static class ProjectionClient
{
    internal static string? Configure(System.Windows.Controls.Button button,GridFloorPlan? layout,bool copying)
    {
        string? issue=copying?"Preparing the projection. Keep SE2 unpaused…":
            layout==null?"Check the project dimensions and quantities.":layout.CopyIssue();
        button.IsEnabled=issue==null;
        button.ToolTip=issue??"Experimental · Copy to the Single Player grid clipboard. Ctrl+V places a finished grid in Creative. Test welding in a Survival save.";
        return issue;
    }
    internal static async Task<string> Copy(GridFloorPlan layout)
    {
        if(layout.CopyIssue() is string error)return error;
        string folder=Path.Combine(Path.GetTempPath(),"SE2OperatorControlStation");
        string file=Path.Combine(folder,"telemetry.json");
        const string offline="Load a Single Player save with the matching OCS plugin before copying.";
        if(!File.Exists(file))return offline;
        using var report=JsonDocument.Parse(await File.ReadAllBytesAsync(file));
        var root=report.RootElement;
        var age=DateTimeOffset.UtcNow-root.GetProperty("CapturedUtc").GetDateTimeOffset();
        if(age.TotalSeconds is < 0 or > 5 || !root.TryGetProperty("Frame",out var frame) ||
            frame.ValueKind!=JsonValueKind.Object)return offline;
        if(frame.TryGetProperty("MultiplayerPlaytest",out var multiplayer) && multiplayer.ValueKind==JsonValueKind.True)
            return "You can plan and save layouts in Play Test. Copy to SE2 requires a Single Player save.";
        if(!frame.TryGetProperty("WorldId",out var id) || !Guid.TryParse(id.GetString(),out Guid world) || world==Guid.Empty)return offline;
        var request=new ProjectionRequest(Guid.NewGuid(),world,root.GetProperty("ProcessId").GetInt32(),layout.BuildPlan);
        string path=Path.Combine(folder,request.FileNameForPlan()),temp=path+"."+request.Token.ToString("N");
        string answer=path+".reply";
        try
        {
            var payload=JsonSerializer.SerializeToUtf8Bytes(request);
            if(payload.Length>512000)return "This layout is too large to transfer. Reduce the number of edited items.";
            await File.WriteAllBytesAsync(temp,payload);
            if(File.Exists(path) && File.GetLastWriteTimeUtc(path)>DateTime.UtcNow.AddSeconds(-6))return "A grid copy is already waiting for SE2.";
            File.Move(temp,path,true);
            for(int i=0;i<360;i++)
            {
                await Task.Delay(125);
                if(i==48 && layout.EditedSurfaces && File.Exists(path))
                    return "Edited floors and roofs need the matching OCS game plugin. Update the plugin and keep SE2 unpaused.";
                if(!File.Exists(answer))continue;
                var result=JsonSerializer.Deserialize<ProjectionReply>(await File.ReadAllBytesAsync(answer));
                if(result?.Token==request.Token)return result.Message;
            }
            return "SE2 did not confirm the copy. Keep the game running and unpaused, then try again.";
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
