using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Items;
using SimpleFences.Shell;
using SimpleFences.Shell.Interop;

namespace SimpleFences.App.Views;

/// <summary>
/// A box on the desktop layer (ADR 0001): never activated by clicks, kept directly above the desktop,
/// moved/resized in physical pixels, accepts real OLE drops, and starts real shell drags.
/// </summary>
public partial class BoxWindow : Window
{
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkAlt = 0x12;

    private readonly BoxViewModel _vm;
    private readonly IBoxActions _actions;
    private readonly DropTargetHelper _dropHelper = new();
    private readonly DispatcherTimer _expandTimer;
    private readonly DispatcherTimer _collapseTimer;

    private IntPtr _hwnd;
    private double _scale = 1;
    private PixelRect _expandedBounds;

    private PointerMode _mode;
    private POINT _startCursor;
    private PixelRect _startRect;
    private ResizeEdges _edges;
    private SnapContext? _snap;
    private bool _moved;

    private BoxItemViewModel? _pressedItem;
    private BoxItemViewModel? _anchorItem;
    private Point _pressPoint;
    private bool _menuOpen;

    private IReadOnlyList<string> _dragPaths = [];
    private DropEffects _dragEffect;
    private bool _arranging;
    private int? _insertIndex;

    private readonly EffectiveGraphics _graphics;
    private readonly double _shadowDip;
    private bool _shownCollapsed = true;

    public BoxWindow(BoxViewModel vm, IBoxActions actions, EffectiveGraphics graphics)
    {
        InitializeComponent();
        _vm = vm;
        _actions = actions;
        _graphics = graphics;
        DataContext = vm;

        // Low preset: a normal window composed by DWM (no layered-window copy to the CPU on every redraw).
        // Must be decided before the native window exists.
        if (!graphics.Layered)
        {
            AllowsTransparency = false;
            SetBinding(BackgroundProperty, nameof(BoxViewModel.Background));
        }

        // Medium/High: a transparent margin around the box holds a cached soft shadow. Everything outside this
        // class keeps working with the box rectangle: the margin is added and removed only here.
        _shadowDip = graphics.Shadow ? Math.Ceiling(graphics.ShadowBlur * 0.75) + 3 : 0;
        if (_shadowDip > 0)
        {
            BoxArea.Margin = new Thickness(_shadowDip);
            ShadowSource.Margin = new Thickness(_shadowDip);
            Shadow.BlurRadius = graphics.ShadowBlur;
            ShadowHost.Visibility = Visibility.Visible;
            Root.SizeChanged += (_, _) => ClipShadowToOutside();
        }

        _expandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _expandTimer.Tick += (_, _) => ExpandOnHover();
        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _collapseTimer.Tick += (_, _) => CollapseAfterHover();

        View.TitleBarElement.MouseLeftButtonDown += Title_MouseLeftButtonDown;
        View.GripElement.MouseLeftButtonDown += Title_MouseLeftButtonDown;
        View.CollapseButtonElement.Click += (_, _) => _actions.ToggleCollapse(_vm);
        View.MenuButtonElement.Click += MenuButton_Click;
        View.ItemsHostElement.PreviewMouseLeftButtonDown += Items_PreviewMouseLeftButtonDown;
        View.ItemsHostElement.PreviewMouseLeftButtonUp += Items_PreviewMouseLeftButtonUp;
        View.PreviewMouseRightButtonUp += View_PreviewMouseRightButtonUp;
        View.PreviewMouseLeftButtonDown += View_PreviewMouseLeftButtonDown;
        View.TitleEditorBox.LostKeyboardFocus += (_, _) => EndRename(commit: true);

        foreach (var grip in Grips.Children.OfType<FrameworkElement>())
        {
            grip.MouseLeftButtonDown += Grip_MouseLeftButtonDown;
        }

        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += (_, _) => EndRename(commit: true);
        Closed += (_, _) => _dropHelper.Dispose();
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

    public BoxViewModel ViewModel => _vm;

    /// <summary>Expanded bounds currently displayed (physical pixels).</summary>
    public PixelRect ExpandedBounds => _expandedBounds;

    public bool IsInteracting => _mode is PointerMode.Move or PointerMode.Resize || _menuOpen;

    /// <summary>Height of the window while collapsed: just the title bar.</summary>
    public int CollapsedHeightPx =>
        (int)Math.Ceiling((_vm.TitleHeight + _vm.BorderThickness.Top + _vm.BorderThickness.Bottom) * _scale);

    /// <summary>Creates the native window (hidden) and applies the desktop-layer styles.</summary>
    public void Initialize()
    {
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
        DesktopLayer.ApplyDesktopWindowStyle(_hwnd);
        _scale = DesktopLayer.GetDpi(_hwnd) / 96.0;
        if (!_graphics.Layered)
        {
            SystemVisuals.RoundCorners(_hwnd); // Windows 11 rounds the corners of the plain window
        }

        // New windows start at the top of the z-order. Anchor to the desktop layer while still hidden,
        // so the box never flashes above other applications when it is shown.
        DesktopLayer.PlaceAboveDesktop([_hwnd]);
    }

    /// <summary>Shows the box at <paramref name="expanded"/> (or just its title bar when collapsed).</summary>
    public void ApplyBounds(PixelRect expanded)
    {
        _expandedBounds = expanded;
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        bool showCollapsed = _vm.IsCollapsed && !_vm.IsHoverExpanded;
        int height = showCollapsed ? Math.Min(CollapsedHeightPx, expanded.Height) : expanded.Height;
        SetBoxBounds(new PixelRect(expanded.X, expanded.Y, expanded.Width, height));
        if (_shownCollapsed && !showCollapsed && IsVisible)
        {
            View.AnimateContentIn(_graphics.AnimationDuration, _graphics.SlideOnExpand);
        }

        _shownCollapsed = showCollapsed;
    }

    /// <summary>Rectangle of the box itself (without the shadow margin), in physical pixels.</summary>
    public PixelRect CurrentWindowRect()
    {
        var r = DesktopLayer.GetWindowRect(_hwnd);
        int m = ShadowMarginPx;
        return PixelRect.FromEdges(r.Left + m, r.Top + m, r.Right - m, r.Bottom - m);
    }

    /// <summary>Shows the window; layered boxes fade in when the preset has animations.</summary>
    public void ShowAnimated()
    {
        if (!_graphics.Layered || !_graphics.Animations)
        {
            Show();
            return;
        }

        Opacity = 0;
        Show();
        BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, _graphics.AnimationDuration));
    }

    private int ShadowMarginPx => (int)Math.Round(_shadowDip * _scale);

    /// <summary>The only place that turns a box rectangle into a window rectangle (adds the shadow margin).</summary>
    private void SetBoxBounds(PixelRect box)
    {
        int m = ShadowMarginPx;
        DesktopLayer.SetBounds(_hwnd, box.X - m, box.Y - m, box.Width + 2 * m, box.Height + 2 * m);
        _vm.UpdateFrost(box);
    }

    private void ClipShadowToOutside()
    {
        double w = Root.ActualWidth, h = Root.ActualHeight, m = _shadowDip, r = _vm.CornerRadius.TopLeft;
        if (w <= 2 * m || h <= 2 * m)
        {
            return;
        }

        var outside = new System.Windows.Media.CombinedGeometry(
            System.Windows.Media.GeometryCombineMode.Exclude,
            new System.Windows.Media.RectangleGeometry(new Rect(0, 0, w, h)),
            new System.Windows.Media.RectangleGeometry(new Rect(m, m, w - 2 * m, h - 2 * m), r, r));
        outside.Freeze();
        ShadowHost.Clip = outside;
    }

    // ---- Rename ---------------------------------------------------------------------------

    public void BeginRename()
    {
        EndRename(commit: true);
        if (_vm.IsCollapsed && !_vm.IsHoverExpanded && !_vm.Style.ShowTitle)
        {
            ApplyBounds(_expandedBounds);
        }

        _vm.RenameText = _vm.Name;
        _vm.IsRenaming = true;
        ActivateForTyping();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            View.TitleEditorBox.Focus();
            View.TitleEditorBox.SelectAll();
        });
    }

    public void BeginItemRename(BoxItemViewModel item)
    {
        EndRename(commit: true);
        item.RenameText = item.DisplayName;
        item.IsRenaming = true;
        ActivateForTyping();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (View.FindRenameBox(item) is not { } box)
            {
                return;
            }

            box.LostKeyboardFocus -= ItemRenameBox_LostFocus;
            box.LostKeyboardFocus += ItemRenameBox_LostFocus;
            box.Focus();
            int dot = item.IsDirectory ? -1 : box.Text.LastIndexOf('.');
            box.Select(0, dot > 0 ? dot : box.Text.Length);
        });
    }

    private void ItemRenameBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => EndRename(commit: true);

    private void ActivateForTyping()
    {
        // Typing needs keyboard focus, so allow activation for the duration of the rename only.
        // The z-order guard keeps the box on the desktop layer even while active.
        DesktopLayer.SetNoActivate(_hwnd, false);
        Activate();
        DesktopLayer.BringToForeground(_hwnd);
    }

    private void EndRename(bool commit)
    {
        bool any = false;
        if (_vm.IsRenaming)
        {
            any = true;
            _vm.IsRenaming = false;
            if (commit)
            {
                _actions.RenameBox(_vm, _vm.RenameText);
            }
        }

        foreach (var item in _vm.Items.Where(i => i.IsRenaming).ToList())
        {
            any = true;
            item.IsRenaming = false;
            if (commit && item.RenameText != item.DisplayName)
            {
                _actions.RenameItem(_vm, item, item.RenameText);
            }
        }

        if (any)
        {
            DesktopLayer.SetNoActivate(_hwnd, true);
            if (_vm.IsCollapsed && !_vm.IsHoverExpanded)
            {
                ApplyBounds(_expandedBounds);
            }
        }
    }

    private bool IsAnyRenameActive => _vm.IsRenaming || _vm.Items.Any(i => i.IsRenaming);

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsAnyRenameActive)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            EndRename(commit: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            EndRename(commit: false);
            e.Handled = true;
        }
    }

    // ---- Move / resize --------------------------------------------------------------------

    private void Title_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsAnyRenameActive || IsInside<Button>(e.OriginalSource))
        {
            return;
        }

        e.Handled = true;
        if (e.ClickCount == 2)
        {
            CancelPointer();
            _actions.TitleDoubleClicked(_vm);
            return;
        }

        BeginPointer(PointerMode.PendingMove, ResizeEdges.None);
    }

    private void Grip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } || IsAnyRenameActive)
        {
            return;
        }

        var edges = tag switch
        {
            "Left" => ResizeEdges.Left,
            "Right" => ResizeEdges.Right,
            "Top" => ResizeEdges.Top,
            "Bottom" => ResizeEdges.Bottom,
            "TopLeft" => ResizeEdges.Top | ResizeEdges.Left,
            "TopRight" => ResizeEdges.Top | ResizeEdges.Right,
            "BottomLeft" => ResizeEdges.Bottom | ResizeEdges.Left,
            _ => ResizeEdges.Bottom | ResizeEdges.Right,
        };
        e.Handled = true;
        BeginPointer(PointerMode.Resize, edges);
    }

    private void BeginPointer(PointerMode mode, ResizeEdges edges)
    {
        _mode = mode;
        _edges = edges;
        _moved = false;
        _startCursor = DesktopLayer.GetCursorPosition();
        _startRect = CurrentWindowRect();
        _snap = null;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_mode == PointerMode.None)
        {
            CheckItemDragStart(e);
            return;
        }

        var cursor = DesktopLayer.GetCursorPosition();
        int dx = cursor.X - _startCursor.X;
        int dy = cursor.Y - _startCursor.Y;
        if (_mode == PointerMode.PendingMove)
        {
            if (Math.Abs(dx) < 4 && Math.Abs(dy) < 4)
            {
                return;
            }

            _mode = PointerMode.Move;
        }

        // Hold Alt to place freely without snapping.
        bool snapping = !DesktopLayer.IsKeyDown(VkAlt);
        _snap ??= _actions.GetSnapContext(_vm, _scale, true);
        var options = snapping ? _snap.Options : SnapOptions.None;

        PixelRect rect;
        if (_mode == PointerMode.Move)
        {
            rect = LayoutMath.SnapMove(_startRect.Offset(dx, dy), options, _snap.Others, _snap.WorkAreas);
        }
        else
        {
            rect = LayoutMath.Resize(_startRect, _edges, dx, dy, _snap.MinWidth, _snap.MinHeight);
            rect = LayoutMath.SnapResize(rect, _edges, options, _snap.Others, _snap.WorkAreas, _snap.MinWidth, _snap.MinHeight);
        }

        SetBoxBounds(rect);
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
            return;
        }

        var rect = CurrentWindowRect();
        if (mode == PointerMode.Move)
        {
            _actions.BoxMoved(_vm, rect);
        }
        else if (mode == PointerMode.Resize)
        {
            _actions.BoxResized(_vm, rect);
        }
    }

    private void CancelPointer()
    {
        _mode = PointerMode.None;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    // ---- Items: selection, open, drag out ---------------------------------------------------

    private void View_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // A click anywhere outside the rename editors ends the rename.
        if (IsAnyRenameActive && !IsInside<TextBox>(e.OriginalSource))
        {
            EndRename(commit: true);
        }
    }

    private void Items_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInside<TextBox>(e.OriginalSource))
        {
            return;
        }

        var item = BoxView.ItemFrom(e.OriginalSource);
        if (item is null)
        {
            _vm.ClearSelection();
            _anchorItem = null;
            return;
        }

        bool ctrl = DesktopLayer.IsKeyDown(VkControl);
        bool shift = DesktopLayer.IsKeyDown(VkShift);
        e.Handled = true;

        if (e.ClickCount == 2 && !ctrl && !shift)
        {
            _pressedItem = null;
            if (!_actions.Settings.OpenWithSingleClick)
            {
                _actions.OpenItem(_vm, item);
            }

            return;
        }

        if (ctrl)
        {
            item.IsSelected = !item.IsSelected;
            _anchorItem = item;
        }
        else if (shift && _anchorItem is not null)
        {
            int a = _vm.Items.IndexOf(_anchorItem), b = _vm.Items.IndexOf(item);
            for (int i = 0; i < _vm.Items.Count; i++)
            {
                _vm.Items[i].IsSelected = i >= Math.Min(a, b) && i <= Math.Max(a, b);
            }
        }
        else if (!item.IsSelected)
        {
            _vm.ClearSelection();
            item.IsSelected = true;
            _anchorItem = item;
        }

        _pressedItem = item;
        _pressPoint = e.GetPosition(this);
    }

    private void Items_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressedItem is not { } item)
        {
            return;
        }

        _pressedItem = null;
        bool modifiers = DesktopLayer.IsKeyDown(VkControl) || DesktopLayer.IsKeyDown(VkShift);
        if (!modifiers)
        {
            // Plain click on one of several selected items selects just that item.
            foreach (var other in _vm.Items.Where(i => i != item))
            {
                other.IsSelected = false;
            }

            _anchorItem = item;
            if (_actions.Settings.OpenWithSingleClick)
            {
                _actions.OpenItem(_vm, item);
            }
        }
    }

    private void CheckItemDragStart(MouseEventArgs e)
    {
        if (_pressedItem is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var delta = e.GetPosition(this) - _pressPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var paths = _vm.SelectedItems.Select(i => i.FullPath).ToList();
        _pressedItem = null;
        if (paths.Count == 0)
        {
            return;
        }

        Mouse.Capture(null);
        // Real shell drag: dropping on the desktop or an Explorer window moves/copies like Explorer does.
        ShellDragDrop.DoDragDrop(_hwnd, paths, DropEffects.Move | DropEffects.Copy | DropEffects.Link);
    }

    // ---- Menus ----------------------------------------------------------------------------

    private void View_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (IsAnyRenameActive)
        {
            return;
        }

        e.Handled = true;
        var point = DesktopLayer.GetCursorPosition();
        var item = BoxView.ItemFrom(e.OriginalSource);
        RunMenu(() =>
        {
            if (item is not null)
            {
                if (!item.IsSelected)
                {
                    _vm.ClearSelection();
                    item.IsSelected = true;
                    _anchorItem = item;
                }

                _actions.ShowItemMenu(_vm, _vm.SelectedItems, point, DesktopLayer.IsKeyDown(VkShift));
            }
            else
            {
                _actions.ShowBoxMenu(_vm, point);
            }
        });
    }

    private void MenuButton_Click(object sender, RoutedEventArgs e)
    {
        var button = View.MenuButtonElement;
        var corner = button.PointToScreen(new Point(0, button.ActualHeight));
        RunMenu(() => _actions.ShowBoxMenu(_vm, new POINT((int)corner.X, (int)corner.Y)));
    }

    private void RunMenu(Action show)
    {
        _menuOpen = true;
        try
        {
            show();
        }
        finally
        {
            _menuOpen = false;
            RecheckHover();
        }
    }

    // ---- Hover expand / collapse ----------------------------------------------------------

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _vm.IsHovered = true;
        _collapseTimer.Stop();
        if (_vm.IsCollapsed && !_vm.IsHoverExpanded && _actions.Settings.ExpandCollapsedOnHover)
        {
            _expandTimer.Start();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_menuOpen || _mode != PointerMode.None)
        {
            return;
        }

        _vm.IsHovered = false;
        _expandTimer.Stop();
        if (_vm.IsHoverExpanded)
        {
            _collapseTimer.Start();
        }
    }

    private void ExpandOnHover()
    {
        _expandTimer.Stop();
        if (_vm.IsHovered && _vm.IsCollapsed && !_vm.IsHoverExpanded)
        {
            _vm.IsHoverExpanded = true;
            ApplyBounds(_expandedBounds);
        }
    }

    private void CollapseAfterHover()
    {
        _collapseTimer.Stop();
        if (_menuOpen || _mode != PointerMode.None || CursorInsideWindow() || IsAnyRenameActive)
        {
            return;
        }

        _vm.IsHovered = false;
        if (_vm.IsHoverExpanded)
        {
            _vm.IsHoverExpanded = false;
            ApplyBounds(_expandedBounds);
        }
    }

    /// <summary>Called when the collapsed state changes from outside (menu, double-click).</summary>
    public void OnCollapsedChanged()
    {
        _expandTimer.Stop();
        _collapseTimer.Stop();
        _vm.IsHoverExpanded = false;
        ApplyBounds(_expandedBounds);
    }

    private void RecheckHover()
    {
        bool inside = CursorInsideWindow();
        _vm.IsHovered = inside;
        if (!inside && _vm.IsHoverExpanded)
        {
            _collapseTimer.Start();
        }
    }

    private bool CursorInsideWindow()
    {
        var c = DesktopLayer.GetCursorPosition();
        return CurrentWindowRect().Contains(new PixelPoint(c.X, c.Y));
    }

    // ---- Drop target ----------------------------------------------------------------------

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        _dragPaths = e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];
        var allowed = (DropEffects)e.AllowedEffects;

        // Dragging the box's own icons arranges them; nothing moves on disk.
        _arranging = _dragPaths.Count > 0 && _actions.IsOwnItems(_vm, _dragPaths);
        _dragEffect = _arranging ? (allowed.HasFlag(DropEffects.Move) ? DropEffects.Move : DropEffects.None)
            : _dragPaths.Count == 0 ? DropEffects.None
            : _actions.QueryDrop(_vm, _dragPaths, allowed);
        _vm.IsDropTarget = !_arranging && _dragEffect != DropEffects.None;
        _collapseTimer.Stop();
        if (_vm.IsCollapsed && !_vm.IsHoverExpanded)
        {
            _vm.IsHoverExpanded = true;
            ApplyBounds(_expandedBounds);
        }

        _dropHelper.DragEnter(_hwnd, e.Data, DesktopLayer.GetCursorPosition(), _dragEffect);
        e.Effects = (DragDropEffects)_dragEffect;
        e.Handled = true;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        if (_dragEffect != DropEffects.None && (_arranging || _vm.IsManualOrder))
        {
            UpdateInsertion(e);
        }

        AutoScroll(e);
        _dropHelper.DragOver(DesktopLayer.GetCursorPosition(), _dragEffect);
        e.Effects = (DragDropEffects)_dragEffect;
        e.Handled = true;
    }

    private void UpdateInsertion(DragEventArgs e)
    {
        var tiles = View.GetTileBounds();
        var point = e.GetPosition(View.ItemsHostElement);
        var insertion = ManualOrder.FindInsertion(tiles, point.X, point.Y);
        _insertIndex = insertion.Index;
        if (tiles.Count == 0)
        {
            _vm.ShowInsertMarker = false;
            return;
        }

        _vm.ShowInsertionAt(insertion.MarkerX, insertion.MarkerY, insertion.MarkerHeight);
    }

    /// <summary>Scrolls the item list while the cursor hovers near its top or bottom edge.</summary>
    private void AutoScroll(DragEventArgs e)
    {
        var scroller = View.ScrollerElement;
        double y = e.GetPosition(scroller).Y;
        double zone = Math.Min(28, scroller.ActualHeight / 4);
        if (y >= 0 && y < zone)
        {
            scroller.LineUp();
        }
        else if (y <= scroller.ActualHeight && y > scroller.ActualHeight - zone)
        {
            scroller.LineDown();
        }
    }

    private void EndInsertion()
    {
        _vm.ShowInsertMarker = false;
        _insertIndex = null;
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        _vm.IsDropTarget = false;
        EndInsertion();
        _dropHelper.DragLeave();
        if (_vm.IsHoverExpanded)
        {
            _collapseTimer.Start();
        }
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        var paths = _dragPaths;
        bool moveAllowed = ((DropEffects)e.AllowedEffects).HasFlag(DropEffects.Move);
        bool arranging = _arranging && _dragEffect != DropEffects.None;
        int? insertIndex = _vm.IsManualOrder || arranging ? _insertIndex : null;
        _vm.IsDropTarget = false;
        EndInsertion();
        _dropHelper.Drop(e.Data, DesktopLayer.GetCursorPosition(), _dragEffect);

        // Optimized-move protocol: the app performs the operation itself and reports "none",
        // so the drag source never deletes anything. The work runs after the OLE call returns, which
        // keeps Explorer responsive and lets the app show a confirmation if needed.
        e.Effects = DragDropEffects.None;
        e.Handled = true;
        if (arranging && insertIndex is int index)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _actions.ReorderItems(_vm, paths, index));
        }
        else if (paths.Count > 0 && !arranging)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _actions.DropItems(_vm, paths, moveAllowed, insertIndex));
        }

        if (_vm.IsHoverExpanded)
        {
            _collapseTimer.Start();
        }
    }

    // ---- Native ---------------------------------------------------------------------------

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _scale = newDpi.DpiScaleX;
        if (_mode == PointerMode.None)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _actions.DpiChanged(_vm));
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmMouseActivate = 0x0021;
        if (msg == WmMouseActivate && IsAnyRenameActive)
        {
            return IntPtr.Zero; // allow clicks inside the editor while renaming
        }

        if (DesktopLayer.ProcessWindowMessage(msg, wParam, lParam) is IntPtr result)
        {
            handled = true;
            return result;
        }

        return IntPtr.Zero;
    }

    private static bool IsInside<T>(object? source)
        where T : DependencyObject
    {
        for (var current = source as DependencyObject; current is not null; current = current is System.Windows.Media.Visual
                 ? System.Windows.Media.VisualTreeHelper.GetParent(current)
                 : LogicalTreeHelper.GetParent(current))
        {
            if (current is T)
            {
                return true;
            }
        }

        return false;
    }
}
