using System.IO;
using Ocs.Lcd;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private readonly Func<IReadOnlyDictionary<string,string>?>? lcdPalette;

    internal static LcdLandingView LandingForLcd(LandingSettings settings)
    {
        string Color(string key) => settings.Colors?.GetValueOrDefault(key) is { } value && LcdLandingView.Hex(value)
            ? value : LandingSettings.Defaults[key];
        return new(settings.DetectionRange,settings.ConnectorId,settings.NamedOnly,settings.HighlightLockable,
            Color("Ship connector"),Color("Grid connector"),Color("Ready / locked"));
    }

    internal static Ocs.Lcd.LcdRadarView RadarViewForLcd(MfdDisplaySettings display,
        IReadOnlyDictionary<string,string>? colors, MfdNavigation nav, JsonElement? snapshot) =>
        new(display.RadarZoom,(int)display.RadarContacts & 15,(int)display.RadarDetails & 15,
            display.RadarShowGps,display.RadarShowRadio,
            nav.Selected(NavigationWorld(snapshot))?.Take(256).ToArray(),
            RadarPalette.Defaults.ToDictionary(c=>c.Key,c=>colors?.GetValueOrDefault(c.Key) ?? c.Value));

    internal static LcdTopoView TopoForLcd(MfdDisplaySettings display, MfdDisplayWindow? window,
        TopoOrbit orbit, int range, int transparency, TopoViewSettings preferences)
    {
        if (window?.ShowingGroundRadar == true && ReferenceEquals(display,window.settings))
        {
            orbit = window.groundRadar.Orbit;
            display.LiveDockingCamera = window.groundRadar.DockingCamera;
        }
        var camera = display.LiveDockingCamera ?? display.DockingCamera ?? new DockingCameraView(0,Math.Atan2(.56,.78),1);
        int limit = preferences.RangeFor(display,false);
        int spaceMeters = preferences.RangeFor(display,true);
        return new(limit,display.TopoDockingView && !display.TopoManualDocking,
            display.TopoManualDocking && display.ManualDockingActive,range,transparency,
            orbit.Yaw,orbit.Tilt,camera.Yaw,camera.Pitch,camera.Zoom, Math.Clamp(display.AsteroidStyle,0,2),spaceMeters==100,spaceMeters,orbit.Zoom);
    }

    private sealed record StreamScreen(string Id, string Name, string? Page, string Block, int Slot)
    {
        internal string Source => Page == null ? "" : PageTitle(Page) + (Slot > 0 ? $" · MFD {Slot}" : "");
        public string Label => Page == null ? Name : $"{Name} · {Source}";

        internal static StreamScreen Read(JsonElement item) => new(String(item,"Id"),String(item,"Name"),
            String(item,"Page") is { Length:>0 } assigned ? assigned : null,String(item,"Block"),
            item.TryGetProperty("SourceSlot",out var slot) && slot.TryGetInt32(out int n) ? n : 0);
    }

    private Button? streamButton;
    private TextBlock? streamFeedback;
    private WrapPanel? streamControls;
    private string? pendingStream;
    private string? pendingStreamContext;
    private long streamSentAt;

    private UIElement BuildCockpitStreamControls()
    {
        streamButton = NavigationButton("Stream to Cockpit", ChooseCockpitStream);
        streamFeedback = Label("", Muted, 11);
        streamFeedback.MaxWidth = 270;
        streamFeedback.TextWrapping = TextWrapping.Wrap;
        streamFeedback.VerticalAlignment = VerticalAlignment.Center;
        streamControls = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        streamControls.Children.Add(streamButton);
        streamControls.Children.Add(streamFeedback);
        return streamControls;
    }

    private static bool IsCockpitTextPage(string page) =>
        page is "Systems" or "Cargo" or "Mining" or "Connected Grids" or "Radio" or "Combat";

    internal static JsonElement? GraphicScreens(JsonElement? report) =>
        Member(report, "PilotScreens") is { ValueKind: JsonValueKind.Array } privateScreens
            ? privateScreens : Member(report, "Screens");

    private JsonElement? StreamScreens(JsonElement? report) =>
        LcdRadarView.IsGraphic(settings.Page) ? GraphicScreens(report) : Member(report, "Screens");

    private void RefreshCockpitStreamControls()
    {
        if (streamControls == null || streamButton == null || streamFeedback == null) return;
        var report = Member(frame, "CockpitStreams");
        bool liveRadar = LcdRadarView.IsGraphic(settings.Page) && (Bool(frame,"MultiplayerPlaytest") != true ||
            Member(report, "PilotScreens") is { ValueKind: JsonValueKind.Array });
        streamControls.Visibility = navigation != null && (IsCockpitTextPage(settings.Page) || liveRadar)
            ? Visibility.Visible : Visibility.Collapsed;
        string context = String(report, "Context");
        if (pendingStream != null && context != pendingStreamContext)
        {
            pendingStream = null;
            streamFeedback.Text = "";
        }
        if (pendingStream != null && String(report, "CommandId") == pendingStream)
        {
            pendingStream = null;
            streamFeedback.Text = String(report, "Message");
        }
        if (pendingStream != null && Environment.TickCount64 - streamSentAt > 10000)
        {
            pendingStream = null;
            streamFeedback.Text = "SE2 did not confirm the request.";
        }
        streamButton.IsEnabled = pendingStream == null;
        bool assignedToPage = StreamScreens(report) is { ValueKind: JsonValueKind.Array } screens &&
            screens.EnumerateArray().Any(screen => String(screen, "Page") == settings.Page);
        streamButton.Content = assignedToPage ? "Manage Cockpit Stream" : "Stream to Cockpit";
        streamButton.ToolTip = CockpitStreamUnavailable(report) ?? (liveRadar
            ? Member(report, "PilotScreens") is { ValueKind: JsonValueKind.Array }
                ? "Experimental · Draw on your occupied seat’s LCDs for you alone."
                : $"Draw live {PageTitle(settings.Page)} on an in-game LCD at up to 24 fps in Single Player."
            : "Send this page to a cockpit or grid LCD.");
        ToolTipService.SetShowOnDisabled(streamButton, true);
    }

    private void ChooseCockpitStream()
    {
        var report = Member(frame, "CockpitStreams");
        string context = String(report, "Context");
        string page = settings.Page;
        if (CockpitStreamUnavailable(report) is { } reason)
        {
            streamFeedback!.Text = reason;
            return;
        }
        if (navigation == null ||
            StreamScreens(report) is not { ValueKind: JsonValueKind.Array } available) return;
        var screens = available.EnumerateArray().Select(StreamScreen.Read).ToArray();
        string profile = navigation.RadarProfile;
        string? sendError = null;
        var picker = new ComboBox
        {
            ItemsSource = screens, DisplayMemberPath = nameof(StreamScreen.Label),
            SelectedItem = screens.FirstOrDefault(screen => screen.Page == page && screen.Slot == cockpitSlot) ??
                screens.FirstOrDefault(screen => screen.Page == page) ??
                (LcdRadarView.IsGraphic(page) ? null : screens.FirstOrDefault()),
            MinHeight = 30, Margin = new Thickness(0, 8, 0, 12)
        };
        var dialog = new Window
        {
            Owner = this, Title = $"Stream {PageTitle(page)} from MFD {cockpitSlot} to Cockpit", Width = 580, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Background = Shell, Foreground = Ink
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        var hint = Label(LcdRadarView.IsGraphic(page) && Member(report,"PilotScreens") is { ValueKind: JsonValueKind.Array }
            ? $"Multiplayer Play Test · Experimental. Only you see MFD {cockpitSlot} on this seat. The feed continues when you switch pages or hide the MFD. Standing up removes the overlay. Other players still see the original LCD."
            : LcdRadarView.IsGraphic(page)
            ? $"{(page == "Ground Radar" ? "Topo Radar and Docking View follow" : PageTitle(page) + " follows")} MFD {cockpitSlot} at up to 24 fps. Switching pages or hiding the MFD keeps the stream live. Standing up restores the LCD. Sit on this grid with the same profile to resume. Stop Stream removes the assignment."
            : "Choose a screen on the current grid. OCS saves the assignment for this cockpit and updates that LCD while you are seated.", Ink, 12);
        hint.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(hint);
        if (page == "Ground Radar")
        {
            var mode = Label($"MFD {cockpitSlot} · " + (settings.TopoDockingView ? "Auto Docking View on" :
                TopoManualDockingActive ? "Manual Docking View active" :
                "Docking View off. Enable Auto Docking View on this MFD to switch near a connector."), Accent, 12);
            mode.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(mode);
        }
        var identify = NavigationButton("Identify Screens", () => Send(null, identifyRequest:
            Bool(Member(frame,"CockpitStreams"),"Identifying") != true));
        identify.ToolTip = "Show the SE2 name and number on each screen of your seat until you turn this off or stand up.";
        identify.HorizontalAlignment = HorizontalAlignment.Left;
        identify.Margin = new Thickness(0,10,0,0);
        panel.Children.Add(identify);
        panel.Children.Add(picker);
        var actions = new WrapPanel();
        var assign = NavigationButton("Start Stream", () => Send(page));
        var stop = NavigationButton("Stop Stream", () => Send(null));
        var previous = NavigationButton("Previous Page", () => Send(null, -1));
        var next = NavigationButton("Next Page", () => Send(null, 1));
        var cancel = NavigationButton("Close", dialog.Close);
        actions.Children.Add(assign);
        actions.Children.Add(stop);
        actions.Children.Add(previous);
        actions.Children.Add(next);
        actions.Children.Add(cancel);
        panel.Children.Add(actions);
        var feedback = Label("", Muted, 11);
        feedback.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(feedback);
        dialog.Content = panel;
        picker.SelectionChanged += (_, _) => { sendError = null; UpdateButtons(); };
        UpdateButtons();
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        refresh.Tick += (_, _) =>
        {
            var latest = Member(frame, "CockpitStreams");
            if (String(latest, "Context") == context &&
                StreamScreens(latest) is { ValueKind: JsonValueKind.Array } current)
            {
                var changed = current.EnumerateArray().Select(StreamScreen.Read).ToArray();
                if (!screens.SequenceEqual(changed))
                {
                    string? selectedId = (picker.SelectedItem as StreamScreen)?.Id;
                    screens = changed;
                    picker.ItemsSource = screens;
                    picker.SelectedItem = screens.FirstOrDefault(item => item.Id == selectedId);
                }
            }
            UpdateButtons();
        };
        refresh.Start();
        try { dialog.ShowDialog(); }
        finally { refresh.Stop(); }

        StreamScreen[] PreviousScreens(StreamScreen destination) =>
            screens.Where(s => LcdStreamRoute.MovesFrom(destination.Id, page, cockpitSlot, s.Id, s.Page, s.Slot)).ToArray();

        void UpdateButtons()
        {
            var screen = picker.SelectedItem as StreamScreen;
            bool sameSeat = String(Member(frame, "CockpitStreams"), "Context") == context &&
                navigation.RadarProfile == profile;
            bool ready = pendingStream == null && IsNavigationFrameFresh && sameSeat;
            bool identifying = Bool(Member(frame,"CockpitStreams"),"Identifying") == true;
            identify.Visibility = Bool(frame,"MultiplayerPlaytest") == true &&
                Member(report,"PilotScreens") is not { ValueKind: JsonValueKind.Array } ? Visibility.Collapsed : Visibility.Visible;
            identify.Content = identifying ? "Stop Identifying" : "Identify Screens";
            identify.Foreground = identifying ? Accent : Ink;
            identify.IsEnabled = ready;
            bool radar = LcdRadarView.IsGraphic(page) || LcdRadarView.IsGraphic(screen?.Page);
            if (radar) ready &= String(Member(frame,"CockpitStreams"),"RadarProfile") == navigation.RadarProfile;
            assign.IsEnabled = ready && screen != null;
            var from = screen == null ? [] : PreviousScreens(screen);
            bool sameFeed = screen?.Page == page && screen.Slot == cockpitSlot;
            assign.Content = from.Length > 0 ? (sameFeed ? "Keep Only Here" :
                screen?.Page != null ? "Move & Replace" : "Move Stream") :
                screen?.Page != null ? "Replace Stream" : "Start Stream";
            stop.IsEnabled = ready && screen?.Page != null && (!radar || screen.Page == page);
            previous.IsEnabled = next.IsEnabled = ready && screen?.Page != null && !radar;
            previous.Visibility = next.Visibility = radar ? Visibility.Collapsed : Visibility.Visible;
            feedback.Foreground = sendError != null || !sameSeat ? Amber : Muted;
            if (!sameSeat) feedback.Text = "Seat or profile changed. Reopen the picker.";
            else if (sendError != null) feedback.Text = sendError;
            else if (pendingStream != null || !ready) feedback.Text = "Waiting for SE2…";
            else if (screen == null) feedback.Text = "Select an LCD.";
            else
            {
                string action = sameFeed ? "Already streaming here." :
                    screen.Page != null ? $"Replaces {screen.Source}." : "Uses the selected LCD.";
                feedback.Text = from.Length == 0 ? action :
                    $"{action} Restores {string.Join(", ", from.Select(s => s.Name))} unless edited.";
            }
        }

        void Send(string? selectedPage, int direction = 0, bool? identifyRequest = null)
        {
            if (pendingStream != null) return;
            var screen = picker.SelectedItem as StreamScreen;
            if (!identifyRequest.HasValue && screen == null) return;
            if (!IsNavigationFrameFresh || String(Member(frame, "CockpitStreams"), "Context") != context ||
                navigation.RadarProfile != profile)
                return;
            sendError = null;
            var moveFrom = selectedPage == null ? null :
                PreviousScreens(screen!).ToDictionary(s => s.Id, s => s.Block);
            try
            {
                LcdRadarView? view = LcdRadarView.IsGraphic(selectedPage)
                    ? RadarViewForLcd(settings, lcdPalette?.Invoke(), navigation, frame) : null;
                if (view != null && selectedPage == "Ground Radar")
                    view = view with { Topo = TopoForLcd(settings,this,groundRadar.Orbit,dockingViewRange,groundRadar.ShipTransparency,TopoViews) };
                if (view != null && selectedPage == "Landing Assist")
                    view = view with { Landing = LandingForLcd(LandingPreferences?.Invoke(String(frame,"GridId")) ?? new()) };
                pendingStream = identifyRequest.HasValue
                    ? navigation.SendCockpitStream(context,null,null,0,identify:identifyRequest)
                    : navigation.SendCockpitStream(context, screen!.Id, selectedPage, cockpitSlot, direction,
                        view, screen.Block, LcdRadarView.IsGraphic(page), expectedPage:screen.Page,
                        expectedSlot:screen.Slot, expectedProfile:selectedPage == null ? null : profile, moveFrom:moveFrom);
                pendingStreamContext = context;
                streamSentAt = Environment.TickCount64;
                streamFeedback!.Text = "Waiting for SE2…";
                if (direction == 0 && !identifyRequest.HasValue) dialog.Close();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                sendError = "Could not queue the request. Wait for the current request or return to the cockpit.";
            }
        }
    }

    private string? CockpitStreamUnavailable(JsonElement? report)
    {
        if (!IsNavigationFrameFresh)
            return "OCS needs live telemetry from Space Engineers 2. Launch the game from OCS and take a control seat.";
        if (String(report, "Context").Length == 0)
            return String(report, "Message") is { Length: > 0 } reason ? reason : "Take a control seat on the grid with the LCD.";
        return StreamScreens(report) is { ValueKind: JsonValueKind.Array } screens && screens.GetArrayLength() > 0
            ? null : "No supported LCD surfaces were found on the current grid.";
    }
}
