using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using SimpleFences.App.Infrastructure;
using SimpleFences.Core.Geometry;
using SimpleFences.Shell;

namespace SimpleFences.App.Views;

/// <summary>
/// Full-screen overlay to draw a new box with the mouse (opened from the tray, box menu or hotkey).
/// Drawing directly on Explorer's desktop would need a global mouse hook, which SimpleFences avoids.
/// </summary>
public partial class DrawBoxOverlay : Window
{
    private PixelRect _virtualScreen;
    private PixelPoint? _start;

    private readonly double _minWidthDip;
    private readonly double _minHeightDip;
    private readonly bool _wholeMonitorOnEnter;

    public DrawBoxOverlay()
        : this(null, 60, 40, wholeMonitorOnEnter: false)
    {
    }

    /// <summary>Also used to choose the area of a screenshot or recording (Enter = the whole monitor under the mouse).</summary>
    public DrawBoxOverlay(string? hint, double minWidthDip, double minHeightDip, bool wholeMonitorOnEnter)
    {
        InitializeComponent();
        _minWidthDip = minWidthDip;
        _minHeightDip = minHeightDip;
        _wholeMonitorOnEnter = wholeMonitorOnEnter;
        if (hint is not null)
        {
            HintText.Text = hint;
        }

        SourceInitialized += (_, _) => CoverAllMonitors();
        Loaded += (_, _) => PositionHint();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
            }
            else if (e.Key == Key.Enter && _wholeMonitorOnEnter)
            {
                var c = DesktopLayer.GetCursorPosition();
                Result = ScreenInfo.ToPixelRect(ScreenInfo.MonitorAt(new PixelPoint(c.X, c.Y)).Bounds);
                DialogResult = true;
            }
        };
        MouseRightButtonUp += (_, _) => DialogResult = false;
    }

    /// <summary>The drawn rectangle in physical pixels.</summary>
    public PixelRect? Result { get; private set; }

    private double Scale => DesktopLayer.GetDpi(new WindowInteropHelper(this).Handle) / 96.0;

    private void CoverAllMonitors()
    {
        var monitors = DisplayMonitors.GetAll();
        int left = monitors.Min(m => m.Bounds.Left), top = monitors.Min(m => m.Bounds.Top);
        int right = monitors.Max(m => m.Bounds.Right), bottom = monitors.Max(m => m.Bounds.Bottom);
        _virtualScreen = PixelRect.FromEdges(left, top, right, bottom);
        DesktopLayer.SetBounds(new WindowInteropHelper(this).Handle, left, top, right - left, bottom - top);
    }

    private void PositionHint()
    {
        var primary = ScreenInfo.Primary();
        Hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double x = (primary.Bounds.Left - _virtualScreen.X) / Scale + (primary.Bounds.Width / Scale - Hint.DesiredSize.Width) / 2;
        double y = (primary.Bounds.Top - _virtualScreen.Y) / Scale + 40;
        Canvas.SetLeft(Hint, x);
        Canvas.SetTop(Hint, y);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var c = DesktopLayer.GetCursorPosition();
        _start = new PixelPoint(c.X, c.Y);
        CaptureMouse();
        Selection.Visibility = Visibility.Visible;
        UpdateSelection(_start.Value);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_start is not null)
        {
            var c = DesktopLayer.GetCursorPosition();
            UpdateSelection(new PixelPoint(c.X, c.Y));
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_start is not { } start)
        {
            return;
        }

        ReleaseMouseCapture();
        var c = DesktopLayer.GetCursorPosition();
        var rect = PixelRect.FromPoints(start, new PixelPoint(c.X, c.Y));
        _start = null;
        if (rect.Width < _minWidthDip * Scale || rect.Height < _minHeightDip * Scale)
        {
            Selection.Visibility = Visibility.Collapsed;
            return; // too small: probably a click, keep drawing
        }

        Result = rect;
        DialogResult = true;
    }

    private void UpdateSelection(PixelPoint current)
    {
        var rect = PixelRect.FromPoints(_start!.Value, current);
        double s = Scale;
        Canvas.SetLeft(Selection, (rect.X - _virtualScreen.X) / s);
        Canvas.SetTop(Selection, (rect.Y - _virtualScreen.Y) / s);
        Selection.Width = Math.Max(1, rect.Width / s);
        Selection.Height = Math.Max(1, rect.Height / s);
    }
}
