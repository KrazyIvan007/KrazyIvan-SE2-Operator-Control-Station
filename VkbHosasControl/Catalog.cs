using System.Windows;
using System.Windows.Controls;

namespace VkbHosasControl;

// Each physical slot stores a catalog choice. New hardware can add models and photo views independently.
internal sealed record Slot(string Id, string Label, string Type, string DefaultModel);
internal sealed record Model(string Brand, string Name, string Type, string ViewKey);
internal static class Catalog
{
    public static readonly Slot[] Slots =
    [
        new("left","Left stick / throttle","Stick","Gladiator NXT Premium + Omni adapter"),
        new("right","Right stick","Stick","Gladiator NXT Standard"),
        new("pedals","Pedals","Pedals",""),
        new("wheel","Steering wheel","Steering wheel",""),
        new("sem","Panel 1","Panel","GNX SEM"),
        new("panel2","Panel 2","Panel",""),
        new("panel3","Panel 3","Panel",""),
        new("gamepad","Game controller","Game controller","")
    ];
    public static readonly Model[] Models =
    [
        new("VKB","Gladiator NXT Premium + Omni adapter","Stick","left"),
        new("VKB","Gladiator NXT Standard","Stick","right"),
        new("VKB","GNX SEM","Panel","sem"),
        new("Thrustmaster","T.16000M FCS","Stick","t16000m"),
        .. from hand in new[]{"Left","Right"}
           from grip in new[]{"Standard","Premium"}
           from mount in new[]{"Straight","Omni"}
           from family in new[]{"Gladiator NXT EVO","Gunfighter Mk.IV SCG"}
           select new Model("VKB",$"{family} {grip} · {hand} · {mount}","Stick",
               ScgViews.Key(family == "Gunfighter Mk.IV SCG",hand == "Left",grip == "Premium")),
        .. from edition in StecsViews.Editions
           from family in StecsViews.Families
           select new Model("VKB",StecsViews.Key(family,edition),"Throttle",StecsViews.Key(family,edition)),
        new("VKB","GNX FSM-GA","Panel","FSMGA"),
        new("VKB","GNX SEM-V","Panel","SEMV"),
        new("VKB","GNX THQ","Throttle","THQ"),
        new("VKB","GNX THQ-V","Throttle","THQV"),
        new("VKB","T-Rudders Mk.V","Pedals","VKBRudders"),
        new("VIRPIL","WarBRD-D + Constellation ALPHA Prime L","Stick","PrimeL"),
        new("VIRPIL","WarBRD-D + Constellation ALPHA Prime R","Stick","PrimeR"),
        new("VIRPIL","Universal Control Panel #1","Panel","VPC1"),
        new("VIRPIL","Universal Control Panel #2","Panel","VPC2"),
        new("VIRPIL","Universal Control Panel #3","Panel","VPC3"),
        new("VIRPIL","ACE-Collection Rudder Pedals","Pedals","AceCollection"),
        new("VIRPIL","ACE-Flight Rudder Pedals","Pedals","AceFlight"),
        new("VIRPIL","ACE-Interceptor Rudder Pedals","Pedals","AceInterceptor"),
        new("VIRPIL","ACE-Torq Rudder Pedals","Pedals","AceTorq"),
        new("VIRPIL","VMAX Prime Throttle","Throttle","VMax"),
        new("VIRPIL","MongoosT-50CM2 Throttle","Throttle",VirpilCm2Views.Key),
        new("VIRPIL","MongoosT-50CM3 Throttle","Throttle",VirpilThrottleViews.Cm3),
        new("VIRPIL","MongoosT-50CM4 Throttle","Throttle",VirpilThrottleViews.Cm4),
        new("VIRPIL","CDT-VMAX Throttle","Throttle",VirpilThrottleViews.Cdt),
        new("Thrustmaster","SOL-R Flightstick Left (SOL-R 2 HOSAS)","Stick","SolRL"),
        new("Thrustmaster","SOL-R Flightstick Right (SOL-R 2 HOSAS)","Stick","SolRR"),
        new("Thrustmaster","SOL-6 Throttle","Throttle","Sol6"),
        new("Thrustmaster","TWCS Throttle","Throttle","TWCS"),
        new("Thrustmaster","TFRP Rudder Pedals","Pedals","TFRP"),
        .. from model in new[]{"X52","X52 Pro"}
           select new Model("Logitech / Saitek",$"{model} HOTAS (stick + throttle)","Stick",model.Replace(" ","")),
        .. from model in new[]{"X55 Rhino","X56"}
           from part in new[]{"Stick","Throttle"}
           select new Model("Logitech / Saitek",$"{model} HOTAS {part}",part,(model == "X55 Rhino" ? "X55" : model)+part),
        new("Logitech / Saitek","Flight Rudder Pedals","Pedals","LogiFlightPedals"),
        new("Logitech / Saitek","Flight Switch Panel","Panel","FlightSwitch"),
        new("Logitech / Saitek","Flight Multi Panel","Panel","FlightMulti"),
        new("Logitech","G29 Driving Force","Steering wheel","WheelG29"),
        new("Logitech","G920 Driving Force","Steering wheel","WheelG920"),
        new("Logitech","G923 (PlayStation / PC)","Steering wheel","WheelG923PS"),
        new("Logitech","G923 (Xbox / PC)","Steering wheel","WheelG923Xbox"),
        new("MOZA","R5 Base + ES Wheel","Steering wheel","MozaES"),
        new("MOZA","AB6 Force Feedback Base","Stick",""),
        new("MOZA","AB9 Force Feedback Base","Stick",""),
        new("VPforce","Rhino Force Feedback Base","Stick",""),
        new("Logitech","PRO Racing Wheel","Steering wheel",""),
        new("Fanatec","CSL DD","Steering wheel",""),
        new("Fanatec","Gran Turismo DD Pro","Steering wheel",""),
        new("Fanatec","ClubSport DD","Steering wheel",""),
        new("Fanatec","ClubSport DD+","Steering wheel",""),
        new("Thrustmaster","T128","Steering wheel",""),
        new("Thrustmaster","T150","Steering wheel",""),
        new("Thrustmaster","TMX","Steering wheel",""),
        new("Thrustmaster","T248","Steering wheel",""),
        new("Thrustmaster","T248R","Steering wheel",""),
        new("Thrustmaster","T300","Steering wheel",""),
        new("Thrustmaster","TX","Steering wheel",""),
        new("Thrustmaster","T-GT","Steering wheel",""),
        new("Thrustmaster","T-GT II","Steering wheel",""),
        new("Thrustmaster","TS-PC Racer","Steering wheel",""),
        new("Thrustmaster","TS-XW Racer","Steering wheel",""),
        new("Thrustmaster","T598","Steering wheel",""),
        new("Thrustmaster","T818","Steering wheel",""),
        new("Simucube","ActivePedal","Pedals",""),
        new("MOZA","mBooster Active Pedal","Pedals",""),
        new("MOZA","SR-P Lite Pedals","Pedals","MozaLite"),
        new("Azeron","Cyborg I (1)","Keypad","AzeronCyborg1"),
        new("Azeron","Cyborg II (2)","Keypad","AzeronCyborg2"),
        new("Elgato","Stream Deck (keyboard hotkeys)","Panel","keyboard"),
        new("Generic","Xbox / PC controller","Game controller","XboxPC"),
        new("Generic","Windows DirectInput controller","Game controller","DirectInput"),
        new("Microsoft","Xbox Wireless Controller","Game controller","Xbox"),
        new("Microsoft","Xbox Elite Wireless Controller Series 2","Game controller","Elite"),
        new("Logitech","Gamepad F310","Game controller","F310"),
        new("Logitech","Rumble Gamepad F510","Game controller","F510"),
        new("Logitech","Wireless Gamepad F710","Game controller","F710"),
        new("Sony","DualShock 4","Game controller","DS4"),
        new("Sony","DualSense","Game controller","DualSense")
    ];
    public static readonly string[] Types = ["Stick","Throttle","Pedals","Steering wheel","Panel","Game controller","Keypad"];
}

