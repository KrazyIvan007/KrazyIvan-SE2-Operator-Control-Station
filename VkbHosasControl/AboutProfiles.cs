using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace VkbHosasControl;

public partial class MainWindow
{
    private static readonly (string Category, string Details)[] SavedProfileCategories =
    [
        ("Home", "Engineer, music volume, mute, and animation settings save automatically when you change them."),
        ("Personal Notes", "A profile links to its local notebooks by game save. Use Export to take the actual notes to another PC."),
        ("LCD Images", "Library folders, load history and framing per image and screen resolution. Image files stay on this PC."),
        ("Hardware setup", "Controller slots, device matches, hardware shortcuts, and custom device layouts."),
        ("Flight and vehicle controls", "Vehicle mode, axes and inversion, keyboard and controller bindings, learned controls, and custom diagram callouts."),
        ("Imported bindings and hat controls", "Imported control maps, confirmed imports, hat assignments, third-person orbit bindings, and orbit tuning."),
        ("Head tracking", "Tracking source, device model, port, dead zone, and the enabled ship, vehicle, and on-foot modes."),
        ("Flight MFD layouts and shortcuts", "Display pages, bindings, size and monitor placement, opacity, always-on-top, bezel styles, page buttons, default and seat-specific layouts, seat locks, and visibility outside a seat."),
        ("Radar and Topo Radar", "Contact colors, stream rates, filters and labels, zoom, terrain scan range, and Docking View mode, range, camera angle, zoom, and ship transparency."),
        ("FPS Radar", "Detection range and saved camera view."),
        ("Landing Assist", "Per-grid connector selection, detection range, colors, stream rate, lockable highlighting, and thrust-limit settings."),
        ("Autopilot and boost", "Speed limit, clearances, Escape Gravity timing, and the Boost Thrusters enable setting."),
        ("Navigation and MFD page views", "GPS sector filters, radio frequencies, targeting display settings, cargo display filters, expanded rows, and scroll positions."),
        ("Grid Management views", "Selected tab, Control Panel search and filters, group visibility and expansion, and Cargo Manager grid, container, and category selections.")
    ];

    private void AboutProfilesClick(object sender, RoutedEventArgs e) => CreateAboutProfilesDialog().ShowDialog();

    internal Window CreateAboutProfilesDialog()
    {
        var document = new FlowDocument
        {
            FontFamily = FontFamily, FontSize = 14, Foreground = (Brush)FindResource("Text"),
            TextAlignment = TextAlignment.Left, PagePadding = new Thickness(0, 0, 18, 0)
        };
        document.Blocks.Add(new Paragraph(new Run(
            "A saved profile keeps your control setup and the OCS settings you use with it. Use Save changes to profile to update the active profile or Save Profile As to keep a separate copy."))
        { Margin = new Thickness(0, 0, 0, 12) });
        var list = new System.Windows.Documents.List { MarkerStyle = TextMarkerStyle.Disc, Margin = new Thickness(0, 0, 0, 12) };
        foreach (var (category, details) in SavedProfileCategories)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 7) };
            paragraph.Inlines.Add(new Bold(new Run(category + ". ")));
            paragraph.Inlines.Add(new Run(details));
            list.ListItems.Add(new ListItem(paragraph));
        }
        document.Blocks.Add(list);
        document.Blocks.Add(new Paragraph(new Run(
            "OCS stores general app preferences, FPS Radar colors and stream rate, cargo sorting rules, and player history separately. GPS markers belong to the game save."))
        { Margin = new Thickness(0) });

        var body = new DockPanel { Margin = new Thickness(20) };
        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), MinWidth = 86 };
        DockPanel.SetDock(close, Dock.Bottom);
        body.Children.Add(close);
        body.Children.Add(new FlowDocumentScrollViewer
        {
            Document = document, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsToolBarVisible = false, Background = Brushes.Transparent
        });
        return new Window
        {
            Title = "About Profiles", Owner = this, Content = body,
            Width = 660, Height = 680, MinWidth = 420, MinHeight = 300,
            MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 40),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("Shell"), Foreground = (Brush)FindResource("Text")
        };
    }
}
