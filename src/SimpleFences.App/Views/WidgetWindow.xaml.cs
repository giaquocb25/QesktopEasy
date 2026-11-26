using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Shell;
using SimpleFences.Shell.Interop;

namespace SimpleFences.App.Views;

/// <summary>What a widget window asks of its owner.</summary>
public interface IWidgetWindowHost
{
    SnapContext GetSnapContext(WidgetViewModel widget, double scale);

    void WidgetMoved(WidgetViewModel widget, PixelRect rect);

    void WidgetResized(WidgetViewModel widget, PixelRect rect);

    void ShowWidgetMenu(WidgetViewModel widget, POINT screenPoint);

    /// <summary>Right-click on a day of a calendar (mark, note, reminder).</summary>
    void ShowDayMenu(WidgetViewModel widget, CalendarDayViewModel day, POINT screenPoint);
}

/// <summary>
/// A widget on the desktop layer, like a box: never activated by an ordinary click and kept directly above the
/// desktop. Activation is allowed only while the user types into a note or a reminder.
/// </summary>
public partial class WidgetWindow : Window
{
    private const int VkAlt = 0x12;

    private readonly WidgetViewModel _vm;
    private readonly IWidgetWindowHost _host;
    private readonly EffectiveGraphics _graphics;
    private IntPtr _hwnd;
    private double _scale = 1;
    private bool _typing;

    private PointerMode _mode;
    private POINT _startCursor;
    private PixelRect _startRect;
    private SnapContext? _snap;
    private bool _moved;

    public WidgetWindow(WidgetViewModel vm, IWidgetWindowHost host, EffectiveGraphics graphics)
    {
        InitializeComponent();
        _vm = vm;
        _host = host;
        _graphics = graphics;
        DataContext = vm;
        if (!graphics.Layered)
        {
            AllowsTransparency = false;
            SetBinding(BackgroundProperty, nameof(WidgetViewModel.Background));
        }

        Surface.MouseLeftButtonDown += Surface_MouseLeftButtonDown;
        Surface.MouseRightButtonUp += Surface_MouseRightButtonUp;
        ResizeGrip.MouseLeftButtonDown += Grip_MouseLeftButtonDown;
        MenuButton.Click += (_, _) => _host.ShowWidgetMenu(_vm, DesktopLayer.GetCursorPosition());
        MouseEnter += (_, _) => MenuButton.Opacity = 1;
        MouseLeave += (_, _) => MenuButton.Opacity = 0;
        PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += (_, _) => EndTyping();
        if (vm is ConverterWidgetViewModel converter)
        {
            AllowDrop = true;
            DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Drop += (_, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                {
                    e.Effects = DragDropEffects.Copy; // the files are only read: never moved
                    Dispatcher.BeginInvoke(() => converter.Drop(files));
                }

                e.Handled = true;
            };
        }
    }

    private enum PointerMode
    {
        None,
        PendingMove,
        Move,
        Resize,
    }

    public IntPtr Handle => _hwnd;

    public double Scale => _scale;

    public WidgetViewModel ViewModel => _vm;

    public bool IsInteracting => _mode is PointerMode.Move or PointerMode.Resize || _typing;

    public void Initialize()
    {
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
        DesktopLayer.ApplyDesktopWindowStyle(_hwnd);
        _scale = DesktopLayer.GetDpi(_hwnd) / 96.0;
        if (!_graphics.Layered)
        {
            SystemVisuals.RoundCorners(_hwnd);
        }

        DesktopLayer.PlaceAboveDesktop([_hwnd]);
    }

    public void ApplyBounds(PixelRect rect)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        DesktopLayer.SetBounds(_hwnd, rect.X, rect.Y, rect.Width, rect.Height);
        _vm.UpdateFrost(rect);
    }

    public PixelRect CurrentRect()
    {
        var r = DesktopLayer.GetWindowRect(_hwnd);
        return PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom);
    }

    // ---- Typing (notes, reminders) ----------------------------------------------------------

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<TextBox>(e.OriginalSource) is not { } box)
        {
            return;
        }

        if (!_typing)
        {
            _typing = true;
            DesktopLayer.SetNoActivate(_hwnd, false);
            Activate();
            DesktopLayer.BringToForeground(_hwnd); // the z-order guard keeps the widget on the desktop layer
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => box.Focus());
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_typing && e.Key == Key.Escape)
        {
            Keyboard.ClearFocus();
            EndTyping();
            e.Handled = true;
        }
    }

    private void EndTyping()
    {
        if (!_typing)
        {
            return;
        }

        _typing = false;
        DesktopLayer.SetNoActivate(_hwnd, true);
    }

    // ---- Move / resize / menu -----------------------------------------------------------------

    private void Surface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ButtonBase>(e.OriginalSource) is not null || FindAncestor<TextBox>(e.OriginalSource) is not null
            || FindAncestor<ScrollBar>(e.OriginalSource) is not null)
        {
            return;
        }

        e.Handled = true;
        BeginPointer(PointerMode.PendingMove);
    }

    private void Grip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        BeginPointer(PointerMode.Resize);
    }

    private void Surface_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<TextBox>(e.OriginalSource) is not null)
        {
            return; // the text box has its own copy/paste menu
        }

        e.Handled = true;
        if (FindAncestor<Button>(e.OriginalSource) is { DataContext: CalendarDayViewModel day })
        {
            _host.ShowDayMenu(_vm, day, DesktopLayer.GetCursorPosition());
            return;
        }

        _host.ShowWidgetMenu(_vm, DesktopLayer.GetCursorPosition());
    }

    private void BeginPointer(PointerMode mode)
    {
        _mode = mode;
        _moved = false;
        _startCursor = DesktopLayer.GetCursorPosition();
        _startRect = CurrentRect();
        _snap = null;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_mode == PointerMode.None)
        {
            return;
        }

        var cursor = DesktopLayer.GetCursorPosition();
        int dx = cursor.X - _startCursor.X, dy = cursor.Y - _startCursor.Y;
        if (_mode == PointerMode.PendingMove)
        {
            if (Math.Abs(dx) < 4 && Math.Abs(dy) < 4)
            {
                return;
            }

            _mode = PointerMode.Move;
        }

        _snap ??= _host.GetSnapContext(_vm, _scale);
        var options = DesktopLayer.IsKeyDown(VkAlt) ? SnapOptions.None : _snap.Options;
        PixelRect rect = _mode == PointerMode.Move
            ? LayoutMath.SnapMove(_startRect.Offset(dx, dy), options, _snap.Others, _snap.WorkAreas)
            : LayoutMath.SnapResize(
                LayoutMath.Resize(_startRect, ResizeEdges.Bottom | ResizeEdges.Right, dx, dy, _snap.MinWidth, _snap.MinHeight),
                ResizeEdges.Bottom | ResizeEdges.Right, options, _snap.Others, _snap.WorkAreas, _snap.MinWidth, _snap.MinHeight);
        ApplyBounds(rect);
        _moved = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_mode != PointerMode.None)
        {
            FinishPointer();
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_mode != PointerMode.None)
        {
            FinishPointer();
        }
    }

    private void FinishPointer()
    {
        var mode = _mode;
        _mode = PointerMode.None;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        if (!_moved)
        {
            if (mode == PointerMode.PendingMove && _vm is ConverterWidgetViewModel converter)
            {
                converter.OpenCommand.Execute(null); // a click (not a drag) opens the converter
            }

            return;
        }

        if (mode == PointerMode.Move)
        {
            _host.WidgetMoved(_vm, CurrentRect());
        }
        else if (mode == PointerMode.Resize)
        {
            _host.WidgetResized(_vm, CurrentRect());
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _scale = newDpi.DpiScaleX;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmMouseActivate = 0x0021;
        if (msg == WmMouseActivate && _typing)
        {
            return IntPtr.Zero; // clicks inside the text box while typing
        }

        if (DesktopLayer.ProcessWindowMessage(msg, wParam, lParam) is IntPtr result)
        {
            handled = true;
            return result;
        }

        return IntPtr.Zero;
    }

    /// <summary>The month grid tells its calendar how big a day cell is (large cells write holiday names in full).</summary>
    private void CalendarDays_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MonthCalendarViewModel calendar } grid)
        {
            calendar.SetCellSize(grid.ActualWidth / 7, grid.ActualHeight / 6);
        }
    }

    private static T? FindAncestor<T>(object? source)
        where T : DependencyObject
    {
        for (var current = source as DependencyObject; current is not null; current = current is System.Windows.Media.Visual
                 ? System.Windows.Media.VisualTreeHelper.GetParent(current)
                 : LogicalTreeHelper.GetParent(current))
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }
}
