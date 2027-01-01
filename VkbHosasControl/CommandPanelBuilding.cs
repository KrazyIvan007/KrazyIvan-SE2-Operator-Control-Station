using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ocs.Toolbars;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal partial class FlightPanelWindow
{
    private readonly List<BuildingBoard> buildingBoards = [];
    private readonly DispatcherTimer buildingTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
    private (int Process, Guid Session, string Seat)? buildingSource;
    private Guid buildingRevision;
    private Guid catalogVersion;
    private BuildingRequest? buildingRead;
    private bool buildingActive;

    private void AddBuilding(DockPanel content, DockPanel header)
    {
        var view = new BuildingBoard(PickSlot);
        view.EnableLibrary(Samples,action=>PollBoard(command:action),()=>owner.OpenToolbarStates(this));
        buildingBoards.Add(view);
        if (draft == null)
        {
            // The title and connection label occupy opposite edges. Center the
            // selected item in the full instrument, independent of either label.
            var bar=new Grid();
            var title=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Left };
            while (header.Children.Count>0)
            {
                var item=header.Children[0];
                header.Children.RemoveAt(0);
                title.Children.Add(item);
            }
            bar.Children.Add(title);
            view.Status.HorizontalAlignment=HorizontalAlignment.Right;
            bar.Children.Add(view.Status);
            bar.Children.Add(view.Caption);
            bar.SizeChanged+=(_,_)=>{
                double pad=Math.Min(112,bar.ActualWidth*.31);
                title.MaxWidth=pad;
                view.Status.MaxWidth=pad;
                view.Caption.Margin=new Thickness(pad,0,pad,0);
            };
            header.Children.Add(bar);
        }
        else
        {
            DockPanel.SetDock(view.Status,Dock.Top);
            content.Children.Add(view.Status);
            DockPanel.SetDock(view.Caption,Dock.Top);
            content.Children.Add(view.Caption);
        }
        content.Children.Add(view.Host);
        if (Samples)
        {
            view.Display(BuildingPreview.Rows, 1, 0, true);
            view.SampleLibrary();
            view.Message("Sample", false);
        }
        else view.Clear(WaitingForToolbar);
    }

    private void PickSlot(int page, int slot, Guid? variant)
    {
        if (Samples)
        {
            foreach (var board in buildingBoards) board.PreviewSelection(page,slot,variant);
            return;
        }
        if (!Running || !buildingActive || buildingRevision == Guid.Empty) return;
        if (buildingRead?.Select == true) return;
        // A tap takes precedence over a pending passive refresh.
        PollBoard(page,slot,variant);
    }

    private void ClearBuilding()
    {
        buildingTimer.Stop();
        buildingTimer.Tick -= BuildingTick;
        ResetBoard("");
        buildingBoards.Clear();
    }

    private void ResetBoard(string reason, bool keepSource=false)
    {
        buildingRead = null;
        buildingRevision = Guid.Empty;
        catalogVersion = Guid.Empty;
        // A waiting reply invalidates the tiles, not the process/session/seat.
        // Retain that identity until a real source change or panel teardown.
        if (!keepSource) buildingSource = null;
        buildingActive = false;
        foreach (var board in buildingBoards)
        {
            if (keepSource && board.SlotCount==0 && board.Status.Text==reason) continue;
            board.ResetLibrary();
            board.Clear(reason);
        }
    }

    private void BuildingActivity(bool visible)
    {
        if (buildingBoards.Count == 0 || Samples) return;
        if (!visible)
        {
            buildingTimer.Stop();
            ResetBoard(WaitingForToolbar);
            return;
        }
        buildingTimer.Tick -= BuildingTick;
        buildingTimer.Tick += BuildingTick;
        buildingTimer.Start();
        PollBoard();
    }

    private void BuildingTick(object? sender, EventArgs args) => PollBoard();

    private string WaitingForToolbar=>Live ? "Waiting for the grid toolbar" :
        onFoot ? "Waiting for the FPS toolbar" : "Waiting for the SE2 toolbar";
    private (int Process, Guid Session, string Seat)? BoardSource() =>
        (Live || PlayerLive && onFoot) && owner.PanelInputProcess is int pid &&
        Guid.TryParse(String(frame,"ToolbarSession"),out var id) && id != Guid.Empty ? (pid,id,toolbarSeat) : null;

    private async void PollBoard(int page=-1,int slot=-1,Guid? variant=null,LibraryCommand? command=null)
    {
        if(command!=null && (!Running || !buildingActive || Samples || buildingRead?.Select==true ||
            buildingRevision==Guid.Empty || catalogVersion==Guid.Empty))return;
        if (BoardSource() is not { } source)
        {
            if (buildingSource != null) ResetBoard(WaitingForToolbar);
            return;
        }
        if (source != buildingSource)
        {
            ResetBoard(WaitingForToolbar);
            buildingSource = source;
            if (page >= 0 || command!=null) return;
        }
        if (page < 0 && command==null && buildingRead != null) return;
        if(command!=null && source.Seat.Length>0)return;
        var request=new BuildingRequest(Guid.NewGuid(),source.Session,DateTimeOffset.UtcNow,buildingRevision,page,slot,
            RowOnly:page>=0 && slot==-1,Grid:source.Seat.Length>0,Variant:variant,
            LibraryVersion:source.Seat.Length==0?catalogVersion:null,Command:command);
        buildingRead=request;
        try
        {
            var result=await ExchangeBoard(owner.PanelExchange,source.Process,request);
            if (buildingRead != request || BoardSource()!=source) return;
            if (result!=null && (result.Grid!=request.Grid || result.Revision==Guid.Empty))
            {
                ResetBoard(result.Grid!=request.Grid ? WaitingForToolbar : result.Notice ?? WaitingForToolbar,keepSource:true);
                return;
            }
            if (result == null ||
                result.Rows==null && result.Revision!=buildingRevision ||
                result.Rows!=null && !BuildingBoard.Supported(result.Rows) ||
                result.Library!=null && !BuildingBoard.ValidLibrary(result.Library))
            {
                ResetBoard("Toolbar unavailable. Check the SE2 plugin and session.",keepSource:true);
                return;
            }
            buildingRevision=result.Revision;
            catalogVersion=result.LibraryVersion;
            buildingActive=result.Active;
            foreach (var board in buildingBoards)
            {
                board.Display(result.Rows,result.Page,result.Slot,buildingActive);
                board.UpdateLibrary(result,command);
                board.Message(result.Grid ? "Grid" : "FPS",!buildingActive);
                if(result.Notice!=null) board.Status.ToolTip=result.Notice;
            }
            if (result.Notice != null && request.Select) FlashMessage(result.Notice);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            if (buildingRead==request) ResetBoard("Could not read the SE2 toolbar. Retrying…",keepSource:true);
        }
        finally { if (buildingRead==request) buildingRead=null; }
    }

    private static async Task<BuildingReply?> ExchangeBoard(string root,int pid,BuildingRequest req)
    {
        // One fixed request/reply pair per game process, separate from Toolbar States.
        // A late response can never be used in another session or for another tap.
        string path=ToolbarFiles.BuildingView(root,pid);
        ToolbarFiles.Write(ToolbarFiles.BuildingInbox(root,pid),req,4096);
        var previous=DateTime.MinValue;
        for (int i=0;i<20;i++)
        {
            await Task.Delay(60);
            var stamp=File.GetLastWriteTimeUtc(path);
            if (stamp==previous || !File.Exists(path)) continue;
            previous=stamp;
            var response=ToolbarFiles.Read<BuildingReply>(path);
            if (response.Session==req.Session && response.Id==req.Id) return response;
        }
        return null;
    }
}
