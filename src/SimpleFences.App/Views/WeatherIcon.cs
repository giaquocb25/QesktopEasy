using System.Windows;
using System.Windows.Media;
using SimpleFences.Core.Weather;

namespace SimpleFences.App.Views;

/// <summary>Small vector weather symbols (sun, moon, cloud, rain, thunder, snow, fog), drawn in the widget's colours.</summary>
public sealed class WeatherIcon : FrameworkElement
{
    public static readonly DependencyProperty ConditionProperty = DependencyProperty.Register(
        nameof(Condition), typeof(WeatherCondition), typeof(WeatherIcon), new FrameworkPropertyMetadata(WeatherCondition.Unknown, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsNightProperty = DependencyProperty.Register(
        nameof(IsNight), typeof(bool), typeof(WeatherIcon), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
        nameof(Foreground), typeof(Brush), typeof(WeatherIcon), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush SunBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x3D)));
    private static readonly Brush MoonBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xE6, 0xA6)));
    private static readonly Pen SunPen = Frozen(new Pen(SunBrush, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen RainPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x4D, 0xA3, 0xFF))), 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    public WeatherCondition Condition
    {
        get => (WeatherCondition)GetValue(ConditionProperty);
        set => SetValue(ConditionProperty, value);
    }

    public bool IsNight
    {
        get => (bool)GetValue(IsNightProperty);
        set => SetValue(IsNightProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0)
        {
            return;
        }

        dc.PushTransform(new TranslateTransform((ActualWidth - size) / 2, (ActualHeight - size) / 2));
        dc.PushTransform(new ScaleTransform(size / 48, size / 48));
        var cloud = Foreground.Clone();
        cloud.Opacity = 0.92;
        switch (Condition)
        {
            case WeatherCondition.Clear:
                Celestial(dc, 24, 24, 9.5);
                break;
            case WeatherCondition.PartlyCloudy:
                Celestial(dc, 17, 16, 7);
                Cloud(dc, cloud, 9, 17, 0.95);
                break;
            case WeatherCondition.Cloudy:
            case WeatherCondition.Unknown:
                Cloud(dc, cloud, 4, 10, 1.0);
                break;
            case WeatherCondition.Fog:
                Cloud(dc, cloud, 6, 4, 0.9);
                var fog = new Pen(Foreground, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(fog, new Point(8, 35), new Point(40, 35));
                dc.DrawLine(fog, new Point(12, 41), new Point(36, 41));
                break;
            case WeatherCondition.Rain:
                Cloud(dc, cloud, 4, 4, 1.0);
                foreach (double x in new[] { 15.0, 24.0, 33.0 })
                {
                    dc.DrawLine(RainPen, new Point(x, 35), new Point(x - 3, 43));
                }

                break;
            case WeatherCondition.Thunder:
                Cloud(dc, cloud, 4, 4, 1.0);
                var bolt = new StreamGeometry();
                using (var g = bolt.Open())
                {
                    g.BeginFigure(new Point(25, 30), true, true);
                    g.LineTo(new Point(18, 39), true, false);
                    g.LineTo(new Point(23, 39), true, false);
                    g.LineTo(new Point(20, 47), true, false);
                    g.LineTo(new Point(30, 36), true, false);
                    g.LineTo(new Point(25, 36), true, false);
                }

                dc.DrawGeometry(SunBrush, null, bolt);
                break;
            case WeatherCondition.Snow:
                Cloud(dc, cloud, 4, 4, 1.0);
                foreach (var (x, y) in new[] { (14.0, 38.0), (24.0, 42.0), (34.0, 38.0) })
                {
                    dc.DrawEllipse(Foreground, null, new Point(x, y), 2.4, 2.4);
                }

                break;
            case WeatherCondition.Sleet:
                Cloud(dc, cloud, 4, 4, 1.0);
                dc.DrawLine(RainPen, new Point(16, 35), new Point(13, 42));
                dc.DrawEllipse(Foreground, null, new Point(24, 40), 2.4, 2.4);
                dc.DrawLine(RainPen, new Point(34, 35), new Point(31, 42));
                break;
        }

        dc.Pop();
        dc.Pop();
    }

    private void Celestial(DrawingContext dc, double cx, double cy, double r)
    {
        if (IsNight)
        {
            var moon = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(new Point(cx, cy), r * 1.25, r * 1.25),
                new EllipseGeometry(new Point(cx + r * 0.6, cy - r * 0.45), r * 1.05, r * 1.05));
            dc.DrawGeometry(MoonBrush, null, moon);
            return;
        }

        dc.DrawEllipse(SunBrush, null, new Point(cx, cy), r, r);
        for (int i = 0; i < 8; i++)
        {
            double a = i * Math.PI / 4;
            dc.DrawLine(SunPen, new Point(cx + Math.Cos(a) * (r + 3), cy + Math.Sin(a) * (r + 3)), new Point(cx + Math.Cos(a) * (r + 6.5), cy + Math.Sin(a) * (r + 6.5)));
        }
    }

    private static void Cloud(DrawingContext dc, Brush brush, double x, double y, double scale)
    {
        var shape = new GeometryGroup { FillRule = FillRule.Nonzero };
        shape.Children.Add(new RectangleGeometry(new Rect(0, 12, 40, 14), 7, 7));
        shape.Children.Add(new EllipseGeometry(new Point(12, 14), 9, 9));
        shape.Children.Add(new EllipseGeometry(new Point(24, 11), 11, 11));
        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(scale, scale));
        transform.Children.Add(new TranslateTransform(x, y));
        shape.Transform = transform;
        dc.DrawGeometry(brush, null, shape);
    }

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
