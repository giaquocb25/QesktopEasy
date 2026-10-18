using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Items;

namespace SimpleFences.App.Views;

/// <summary>
/// Visual of a box. Pure presentation: the desktop window (<see cref="BoxWindow"/>) attaches the
/// interactions; previews in Settings use it as is.
/// </summary>
public partial class BoxView : UserControl
{
    private Border? _hoverLayer;

    public BoxView()
    {
        InitializeComponent();
        ItemsHost.MouseMove += (_, e) => SetHover(HoverLayerUnder(e.OriginalSource));
        ItemsHost.MouseLeave += (_, _) => SetHover(null);
    }

    /// <summary>Fades the item area in when a collapsed box opens (nothing happens without animations).</summary>
    public void AnimateContentIn(TimeSpan duration, bool slide)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        Scroller.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration));
        if (slide)
        {
            var shift = new TranslateTransform();
            Scroller.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, 0, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    private Border? HoverLayerUnder(object? source)
    {
        if (ItemFrom(source) is not { } item || ItemsHost.ItemContainerGenerator.ContainerFromItem(item) is not DependencyObject container)
        {
            return null;
        }

        return FindDescendant<Border>(container, "HoverLayer");
    }

    /// <summary>One highlighted tile at a time; the fade length comes from the graphics preset (0 = instant).</summary>
    private void SetHover(Border? layer)
    {
        if (ReferenceEquals(layer, _hoverLayer))
        {
            return;
        }

        Fade(_hoverLayer, 0);
        Fade(layer, 1);
        _hoverLayer = layer;
    }

    private void Fade(Border? layer, double to)
    {
        if (layer is null)
        {
            return;
        }

        var duration = (DataContext as BoxViewModel)?.HoverDuration ?? TimeSpan.Zero;
        if (duration <= TimeSpan.Zero)
        {
            layer.BeginAnimation(OpacityProperty, null);
            layer.Opacity = to;
            return;
        }

        layer.BeginAnimation(OpacityProperty, new DoubleAnimation(to, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    public FrameworkElement TitleBarElement => TitleBar;

    public FrameworkElement GripElement => Grip;

    public TextBox TitleEditorBox => TitleEditor;

    public Button CollapseButtonElement => CollapseButton;

    public Button MenuButtonElement => MenuButton;

    public ItemsControl ItemsHostElement => ItemsHost;

    public ScrollViewer ScrollerElement => Scroller;

    /// <summary>Bounds of every tile (including its margin) relative to <see cref="ItemsHostElement"/>, in item order.</summary>
    public IReadOnlyList<TileBounds> GetTileBounds()
    {
        var result = new List<TileBounds>(ItemsHost.Items.Count);
        for (int i = 0; i < ItemsHost.Items.Count; i++)
        {
            if (ItemsHost.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement { ActualWidth: > 0 } container)
            {
                return []; // not laid out (collapsed box): indexes would not match the items
            }

            var r = container.TransformToAncestor(ItemsHost).TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
            result.Add(new TileBounds(r.X, r.Y, r.Width, r.Height));
        }

        return result;
    }

    /// <summary>The tile view model under an element that received a mouse event, if any.</summary>
    public static BoxItemViewModel? ItemFrom(object? source)
    {
        for (var current = source as DependencyObject; current is not null; current = GetParent(current))
        {
            if (current is FrameworkElement { DataContext: BoxItemViewModel item })
            {
                return item;
            }

            if (current is ItemsControl or BoxView)
            {
                break;
            }
        }

        return null;
    }

    /// <summary>The rename text box inside the tile of <paramref name="item"/>.</summary>
    public TextBox? FindRenameBox(BoxItemViewModel item)
    {
        if (ItemsHost.ItemContainerGenerator.ContainerFromItem(item) is not DependencyObject container)
        {
            return null;
        }

        return FindDescendant<TextBox>(container, "RenameBox");
    }

    private static DependencyObject? GetParent(DependencyObject child) =>
        child is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(child) : LogicalTreeHelper.GetParent(child);

    private static T? FindDescendant<T>(DependencyObject root, string name)
        where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && match.Name == name)
            {
                return match;
            }

            if (FindDescendant<T>(child, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
