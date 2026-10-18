using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;

namespace SimpleFences.App.ViewModels;

/// <summary>State and resolved appearance of one box (used by the desktop window and the previews).</summary>
public sealed partial class BoxViewModel : ObservableObject
{
    private const double LabelLineHeight = 16;
    private BoxStyle _style = BoxStyle.CreateDefault(ThemeKind.Dark);
    private FrostedBackdrop? _frost;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContent), nameof(ShowTitleRow), nameof(TitleTextVisible), nameof(CollapseGlyph), nameof(CollapseToolTip), nameof(ShowSeparator), nameof(ShowGrip), nameof(ShowTitleButtons))]
    private bool _isCollapsed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContent), nameof(ShowSeparator))]
    private bool _isHoverExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleTextVisible), nameof(ShowGrip), nameof(ShowTitleButtons))]
    private bool _isHovered;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleTextVisible), nameof(ShowTitleButtons), nameof(ShowTitleRow), nameof(ShowSeparator), nameof(ShowGrip))]
    private bool _isRenaming;

    [ObservableProperty]
    private string _renameText = string.Empty;

    [ObservableProperty]
    private bool _isDropTarget;

    [ObservableProperty]
    private string _dropHint = string.Empty;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _showShortcutArrows = true;

    [ObservableProperty]
    private ImageSource? _linkOverlay;

    /// <summary>The box uses the user's own order, so drops land where the insertion bar shows.</summary>
    [ObservableProperty]
    private bool _isManualOrder;

    [ObservableProperty]
    private bool _showInsertMarker;

    [ObservableProperty]
    private double _insertMarkerX;

    [ObservableProperty]
    private double _insertMarkerY;

    [ObservableProperty]
    private double _insertMarkerHeight;

    public BoxViewModel(BoxModel model)
    {
        Model = model;
        _name = model.Name;
        _isCollapsed = model.IsCollapsed;
    }

    public BoxModel Model { get; }

    public ObservableCollection<BoxItemViewModel> Items { get; } = [];

    public BoxStyle Style => _style;

    // ---- Derived visibility ---------------------------------------------------------------

    public bool ShowContent => !IsCollapsed || IsHoverExpanded;

    /// <summary>The title row is shown when enabled, and always while collapsed or renaming (otherwise the box would be invisible).</summary>
    public bool ShowTitleRow => _style.ShowTitle || IsCollapsed || IsRenaming;

    public bool TitleTextVisible => ShowTitleRow && (_style.TitleMode == TitleVisibility.Always || IsHovered || IsRenaming || IsCollapsed || !_style.ShowTitle);

    public bool ShowTitleButtons => IsHovered && !IsRenaming && ShowTitleRow;

    public bool ShowSeparator => ShowContent && ShowTitleRow;

    /// <summary>Thin drag handle shown on hover when the title is turned off.</summary>
    public bool ShowGrip => IsHovered && !ShowTitleRow;

    public string CollapseGlyph => IsCollapsed ? "\uE70D" : "\uE70E";

    public string CollapseToolTip => Loc.T(IsCollapsed ? "Box_Expand" : "Box_Collapse");

    public string EmptyHint => Loc.T("Box_EmptyHint");

    public string MenuToolTip => Loc.T("Box_MenuTooltip");

    /// <summary>Shows the insertion bar centred on the gap at <paramref name="x"/> (item-panel coordinates).</summary>
    public void ShowInsertionAt(double x, double y, double height)
    {
        InsertMarkerX = x - 1.5;
        InsertMarkerY = y + 4;
        InsertMarkerHeight = Math.Max(0, height - 8);
        ShowInsertMarker = height > 0;
    }

    // ---- Appearance resolved from the style ----------------------------------------------

    public Brush Background { get; private set; } = Brushes.Transparent;

    public Brush BorderBrush { get; private set; } = Brushes.Transparent;

    public Thickness BorderThickness { get; private set; }

    public CornerRadius CornerRadius { get; private set; }

    public CornerRadius InnerCornerRadius { get; private set; }

    public Brush TextBrush { get; private set; } = Brushes.White;

    public Brush SubtleTextBrush { get; private set; } = Brushes.White;

    public Brush ShadowBrush { get; private set; } = Brushes.Black;

    public bool TextShadow { get; private set; }

    public Brush HoverBrush { get; private set; } = Brushes.Transparent;

    public Brush SelectedBrush { get; private set; } = Brushes.Transparent;

    public Brush SelectedBorderBrush { get; private set; } = Brushes.Transparent;

    public Brush SeparatorBrush { get; private set; } = Brushes.Transparent;

    public Brush DropBrush { get; private set; } = Brushes.Transparent;

    public Brush DropBorderBrush { get; private set; } = Brushes.Transparent;

    public Brush ButtonHoverBrush { get; private set; } = Brushes.Transparent;

    public double TitleFontSize { get; private set; }

    public double TitleHeight { get; private set; }

    public HorizontalAlignment TitleAlignment { get; private set; }

    public double IconSize { get; private set; }

    public double ArrowSize { get; private set; }

    public double TileWidth { get; private set; }

    public Thickness TileMargin { get; private set; }

    public double LabelMaxHeight { get; private set; }

    public int LabelLines { get; private set; }

    /// <summary>Effects in use (graphics preset after the reduce options and the system state).</summary>
    public EffectiveGraphics Graphics { get; private set; } = GraphicsPolicy.Resolve(new GraphicsOptions(), SystemVisualState.Default);

    /// <summary>Blurred wallpaper behind the box (High preset); null otherwise.</summary>
    public ImageBrush? FrostBrush { get; private set; }

    public bool ShowFrost => FrostBrush is not null;

    public TimeSpan HoverDuration => Graphics.HoverDuration;

    /// <summary>Points the frosted backdrop at what lies behind the box (screen rectangle in physical pixels).</summary>
    public void UpdateFrost(PixelRect screenRect)
    {
        if (FrostBrush is not null && _frost is { IsAvailable: true } frost)
        {
            FrostBrush.Viewbox = frost.ViewboxFor(screenRect);
        }
    }

    public void ApplyStyle(BoxStyle style, Color accent, bool showShortcutArrows, EffectiveGraphics? graphics = null, FrostedBackdrop? frost = null)
    {
        _style = style.Clone();
        Graphics = graphics ?? Graphics;
        _frost = frost;
        var text = ThemeInfo.ParseColor(style.TextColor);
        bool lightText = Luminance(text) > 0.5;

        // Alpha 1/255 at minimum: fully transparent pixels of a layered window do not receive clicks or drops.
        // A Solid (non-layered) surface is opaque: the colour itself, without transparency.
        double opacity = Graphics.Surface == BoxSurface.Solid ? 1 : Math.Max(style.BackgroundOpacity, 1 / 255.0);
        Background = ThemeInfo.Brush(ThemeInfo.ParseColor(style.BackgroundColor, opacity));
        FrostBrush = Graphics.Surface == BoxSurface.Frosted && frost is { IsAvailable: true }
            ? new ImageBrush(frost.Image) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, Viewbox = new Rect(0, 0, 1, 1) }
            : null;
        BorderBrush = ThemeInfo.Brush(ThemeInfo.ParseColor(style.BorderColor, style.BorderOpacity));
        BorderThickness = new Thickness(style.BorderThickness);
        CornerRadius = new CornerRadius(style.CornerRadius);
        InnerCornerRadius = new CornerRadius(Math.Max(0, style.CornerRadius - style.BorderThickness));
        TextBrush = ThemeInfo.Brush(text);
        SubtleTextBrush = ThemeInfo.Brush(text with { A = 0xA0 });
        ShadowBrush = ThemeInfo.Brush(lightText ? Color.FromArgb(0xA0, 0, 0, 0) : Color.FromArgb(0x90, 255, 255, 255));
        TextShadow = style.TextShadow;
        HoverBrush = ThemeInfo.Brush(lightText ? Color.FromArgb(0x1F, 255, 255, 255) : Color.FromArgb(0x12, 0, 0, 0));
        ButtonHoverBrush = ThemeInfo.Brush(lightText ? Color.FromArgb(0x2A, 255, 255, 255) : Color.FromArgb(0x1A, 0, 0, 0));
        SelectedBrush = ThemeInfo.Brush(accent with { A = 0x5C });
        SelectedBorderBrush = ThemeInfo.Brush(accent with { A = 0xC0 });
        SeparatorBrush = ThemeInfo.Brush(text with { A = 0x1C });
        DropBrush = ThemeInfo.Brush(accent with { A = 0x26 });
        DropBorderBrush = ThemeInfo.Brush(accent with { A = 0xE6 });

        TitleFontSize = style.TitleFontSize;
        TitleHeight = Math.Round(style.TitleFontSize + 19);
        TitleAlignment = style.TitleAlignment == Core.Models.TitleAlignment.Center ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        IconSize = style.IconSize;
        ArrowSize = Math.Round(style.IconSize * 0.42);
        TileWidth = style.IconSize + 34;
        TileMargin = new Thickness(style.IconSpacing / 2);
        LabelLines = style.LabelLines;
        LabelMaxHeight = style.LabelLines * LabelLineHeight + 1;
        ShowShortcutArrows = showShortcutArrows;

        OnPropertyChanged(string.Empty);
    }

    /// <summary>Applies a freshly scanned and sorted folder listing while keeping existing tiles (icons, selection).</summary>
    /// <returns>Tiles whose icon must be (re)loaded.</returns>
    public List<BoxItemViewModel> SyncItems(IReadOnlyList<BoxItem> sorted)
    {
        var existing = Items.ToDictionary(i => i.FullPath, StringComparer.OrdinalIgnoreCase);
        var needIcons = new List<BoxItemViewModel>();
        var target = new List<BoxItemViewModel>(sorted.Count);
        foreach (var item in sorted)
        {
            if (existing.TryGetValue(item.FullPath, out var vm))
            {
                if (vm.Update(item))
                {
                    needIcons.Add(vm);
                }
            }
            else
            {
                vm = new BoxItemViewModel(item);
                needIcons.Add(vm);
            }

            target.Add(vm);
        }

        var keep = new HashSet<BoxItemViewModel>(target);
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(Items[i]))
            {
                Items.RemoveAt(i);
            }
        }

        for (int i = 0; i < target.Count; i++)
        {
            int current = Items.IndexOf(target[i]);
            if (current < 0)
            {
                Items.Insert(i, target[i]);
            }
            else if (current != i)
            {
                Items.Move(current, i);
            }
        }

        IsEmpty = Items.Count == 0;
        return needIcons;
    }

    public IReadOnlyList<BoxItemViewModel> SelectedItems => Items.Where(i => i.IsSelected).ToList();

    public void ClearSelection()
    {
        foreach (var item in Items)
        {
            item.IsSelected = false;
        }
    }

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
}
