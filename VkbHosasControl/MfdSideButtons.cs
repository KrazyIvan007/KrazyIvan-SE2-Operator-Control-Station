using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shell;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private readonly Thumb leftDivider = new(), rightDivider = new();
    private double minimumSideWidth;
    private double preferredSideWidth;
    private Action<double>? saveSideWidth;

    internal void ConfigureSideWidth(double width, Action<double> save)
    {
        preferredSideWidth = double.IsFinite(width) ? width : 0;
        saveSideWidth = save;
        FitSideButtons();
    }

    private void SetupSideDividers()
    {
        // Measure the longest unbreakable label fragment. ScrollViewer reserves its own scrollbar.
        foreach (var (page, button) in pageButtons)
        {
            var measure = new TextBlock { FontFamily = button.FontFamily, FontSize = button.FontSize,
                FontWeight = button.FontWeight };
            foreach (string word in ButtonTitle(page).Split(' '))
            {
                measure.Text = word;
                measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double width = Math.Ceiling(measure.DesiredSize.Width + button.Padding.Left + button.Padding.Right +
                    button.BorderThickness.Left + button.BorderThickness.Right) + 2;
                minimumSideWidth = Math.Max(minimumSideWidth, width);
            }
        }
        horizontalButtons.MinWidth=Pages.Length*Math.Max(MinHorizontalTabWidth,minimumSideWidth+2);
        AddDivider(leftDivider, Dock.Left);
        AddDivider(rightDivider, Dock.Right);
        pageLayout.SizeChanged += (_, e) => { if (e.WidthChanged) FitSideButtons(); };
    }

    private void AddDivider(Thumb grip, Dock edge)
    {
        grip.Width = 9;
        grip.Template = (ControlTemplate)FindResource("MfdSideDivider");
        grip.Cursor = Cursors.SizeWE;
        grip.ToolTip = "Drag to resize page buttons. Double-click to fit.";
        System.Windows.Automation.AutomationProperties.SetName(grip, $"Resize {edge} page buttons");
        WindowChrome.SetIsHitTestVisibleInChrome(grip, true);
        DockPanel.SetDock(grip, edge);
        pageLayout.Children.Add(grip);
        grip.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            e.Handled = true;
            CommitSideWidth(0);
        };
        double initial = 0;
        grip.DragStarted += (_, _) => initial = preferredSideWidth;
        grip.DragDelta += (_, e) =>
        {
            // Thumb reports movement from the grab point relative to its current location.
            double delta = edge == Dock.Left ? e.HorizontalChange : -e.HorizontalChange;
            preferredSideWidth = ClampSideWidth(leftButtons.Width + delta);
            FitSideButtons();
        };
        grip.DragCompleted += (_, e) =>
        {
            if (e.Canceled)
            {
                preferredSideWidth = initial;
                FitSideButtons();
            }
            else if (preferredSideWidth != initial) CommitSideWidth(preferredSideWidth);
        };
    }

    private void CommitSideWidth(double width)
    {
        preferredSideWidth = width <= minimumSideWidth ? 0 : width;
        FitSideButtons();
        saveSideWidth?.Invoke(preferredSideWidth);
    }

    private double ClampSideWidth(double width)
    {
        int sides = settings.PageButtonPosition == MfdPageButtonPosition.BothSides ? 2 : 1;
        // Keep at least half the face for the page. Never save a resize caused by a small window.
        double maximum = Math.Floor(pageLayout.ActualWidth / (2 * sides)) - 18;
        return Math.Clamp(Math.Round(width), minimumSideWidth, Math.Max(minimumSideWidth, maximum));
    }

    private void FitSideButtons()
    {
        if (leftDivider.Visibility == Visibility.Collapsed && rightDivider.Visibility == Visibility.Collapsed) return;
        leftButtons.Width = rightButtons.Width = ClampSideWidth(preferredSideWidth);
    }

    internal void CheckSideButtons(string path)
    {
        UpdateLayout();
        var grip = leftDivider.IsVisible ? leftDivider : rightDivider;
        var text = (TextBlock)pageButtons["Autopilot"].Content;
        if (!grip.IsVisible || text.ActualHeight > 20 || text.ActualWidth < text.DesiredSize.Width - .1 ||
            leftButtons.Width != minimumSideWidth)
            throw new InvalidOperationException("Autopilot does not fit in the default side menu.");
        leftTabs.ScrollToBottom();
        rightTabs.ScrollToBottom();
        CapturePreview(path + ".fit.png");
        void Drag(double delta, bool cancel = false)
        {
            grip.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            grip.RaiseEvent(new DragDeltaEventArgs(grip == leftDivider ? delta : -delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, cancel) { RoutedEvent = Thumb.DragCompletedEvent });
            UpdateLayout();
        }
        Drag(16);
        if (rightButtons.Width != minimumSideWidth + 16 || leftButtons.Width != rightButtons.Width)
            throw new InvalidOperationException("Side button drag did not increase width.");
        Drag(-12, true);
        if (rightButtons.Width != minimumSideWidth + 16)
            throw new InvalidOperationException("Cancelled side button drag changed width.");
        CapturePreview(path + ".wide.png");
        Drag(-200);
        if (leftButtons.Width != minimumSideWidth || preferredSideWidth != 0)
            throw new InvalidOperationException("Side button drag clipped a label.");
    }
}
