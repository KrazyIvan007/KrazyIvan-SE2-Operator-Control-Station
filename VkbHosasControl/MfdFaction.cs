using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private sealed record PilotChoice(Guid Key,string Name);
    private StackPanel? playerControls;
    private ComboBox? playerList;
    private TextBlock? playerHint;
    private Button? flyMember,checkMember;

    private void CreateMemberPicker(StackPanel parent)
    {
        var block=playerControls=new StackPanel { Visibility=Visibility.Collapsed,Margin=new Thickness(0,3,0,6) };
        block.Children.Add(new TextBlock { Text="Faction rendezvous · Experimental",Foreground=Brushes.Gold });
        var row=new DockPanel { Margin=new Thickness(0,4,0,3) };
        flyMember=NavigationButton("Fly to player",()=>SendFlight("Player"));
        checkMember=NavigationButton("Check",()=>SendFlight("CheckPlayer"));
        checkMember.ToolTip="Check the route to the selected faction member.";
        flyMember.ToolTip="Stay seated. Approach the player’s current position and stop short. Contact loss triggers braking.";
        foreach (var button in new[]{flyMember,checkMember})
        {
            button.IsEnabled=false;
            button.Margin=new Thickness(5,0,0,0);
            DockPanel.SetDock(button,Dock.Right);
            row.Children.Add(button);
        }
        playerList=new ComboBox { DisplayMemberPath=nameof(PilotChoice.Name), MinHeight=27, ToolTip="Choose a faction member visible to SE2" };
        playerList.SelectionChanged+=(_,_)=> { nextFlightRead=0; flyMember.IsEnabled=checkMember.IsEnabled=false; };
        row.Children.Add(playerList);
        block.Children.Add(row);
        block.Children.Add(playerHint=new TextBlock { Foreground=Muted,TextWrapping=TextWrapping.Wrap });
        parent.Children.Add(block);
    }

    private static IEnumerable<(PilotChoice Pilot,double Metres)> Members(JsonElement? source)
    {
        if (Bool(source,"MultiplayerPlaytest")!=true || Bool(source,"SeatOccupied")!=true) yield break;
        foreach (var contact in Items(Member(source,"FlightMembers")))
            if (Guid.TryParse(String(contact,"Key"),out var key) && key!=Guid.Empty &&
                String(contact,"Name") is { Length:>0 } name && OptionalNumber(contact,"Metres") is double metres &&
                double.IsFinite(metres) && metres>=0) yield return (new(key,name),metres);
    }

    private void RefreshMemberPicker(JsonElement snapshot,JsonElement? report,bool ready,bool active)
    {
        bool visible=Bool(snapshot,"MultiplayerPlaytest")==true && Member(snapshot,"FlightMembers") is { ValueKind:JsonValueKind.Array };
        bool flying=active && Guid.TryParse(String(report,"Member"),out _);
        playerControls!.Visibility=visible && (!active || flying) ? Visibility.Visible : Visibility.Collapsed;
        var entries=Members(snapshot).ToArray();
        var choices=entries.Select(e=>e.Pilot).ToArray();
        var selected=playerList!.SelectedItem as PilotChoice;
        if (!playerList.Items.Cast<PilotChoice>().SequenceEqual(choices))
        {
            playerList.ItemsSource=choices;
            playerList.SelectedItem=choices.FirstOrDefault(c=>c.Key==selected?.Key);
        }
        if (flying && Guid.TryParse(String(report,"Member"),out var current))
        {
            playerList.SelectedItem=choices.FirstOrDefault(c=>c.Key==current);
            gpsControls!.Visibility=Visibility.Collapsed;
        }
        var pilot=playerList.SelectedItem as PilotChoice;
        bool live=ready && visible && IsNavigationFrameFresh;
        playerList.IsEnabled=live && entries.Length>0;
        flyMember!.IsEnabled=checkMember!.IsEnabled=live && pilot!=null;
        string hint=entries.Length==0 ? "No visible faction members. Check player tracking in SE2." :
            pilot==null ? "Select a player. The ship stops short of their position." :
            $"{entries.First(e=>e.Pilot.Key==pilot.Key).Metres:N0} m away · " +
            (flying ? $"Approaching {String(report,"MemberName")}" : "Stops at your space clearance or farther.");
        playerHint!.Text=hint;
    }

    private void CheckMemberPicker(string path)
    {
        var id=Guid.NewGuid();
        var guest=JsonSerializer.SerializeToElement(new { MultiplayerPlaytest=true, GuestFlight=true, SeatOccupied=true,
            FlightMembers=new[] { new { Key=id,Name="Navigator",Metres=4200 },new {Key=Guid.NewGuid(),Name="Navigator",Metres=6700} } });
        RefreshDockPicker(guest,null,true,false);
        RefreshMemberPicker(guest,null,true,false);
        if (playerList!.Items.Count!=2 || playerList.SelectedIndex!=-1) throw new InvalidDataException("Unexpected player destination");
        playerList.SelectedIndex=0;
        RefreshMemberPicker(guest,null,true,false);
        CapturePreview(path+".faction.png");
        var lost=JsonSerializer.SerializeToElement(new { MultiplayerPlaytest=true,SeatOccupied=true,
            FlightMembers=new[] { new {Key=Guid.NewGuid(),Name="Navigator",Metres=4200} } });
        RefreshMemberPicker(lost,null,true,false);
        if (playerList.SelectedItem!=null || flyMember!.IsEnabled) throw new InvalidDataException("Player selection followed a duplicate name");
        RefreshMemberPicker(JsonSerializer.SerializeToElement(new {MultiplayerPlaytest=false}),null,false,false);
        if (playerControls!.Visibility!=Visibility.Collapsed) throw new InvalidDataException("Player picker shown in Single Player");
    }
}
