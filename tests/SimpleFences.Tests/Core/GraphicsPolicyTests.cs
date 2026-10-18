using System.Xml.Linq;
using SimpleFences.App.Infrastructure;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Models;

namespace SimpleFences.Tests.Core;

/// <summary>Graphics presets: Low / Medium / High, the reduce options, battery, recommendations.</summary>
public sealed class GraphicsPolicyTests
{
    private const long GiB = 1024L * 1024 * 1024;
    private static readonly SystemVisualState Normal = SystemVisualState.Default;

    private static EffectiveGraphics Resolve(GraphicsPreset preset, SystemVisualState? system = null, Action<GraphicsOptions>? tweak = null)
    {
        var options = new GraphicsOptions { Preset = preset };
        tweak?.Invoke(options);
        return GraphicsPolicy.Resolve(options, system ?? Normal);
    }

    [Fact]
    public void ThreeLevels_DifferForReal()
    {
        var low = Resolve(GraphicsPreset.Low);
        var medium = Resolve(GraphicsPreset.Medium);
        var high = Resolve(GraphicsPreset.High);

        Assert.Equal(BoxSurface.Solid, low.Surface);
        Assert.False(low.Layered);
        Assert.False(low.Shadow);
        Assert.False(low.Animations);
        Assert.Equal(3, low.WidgetRefreshFactor);

        Assert.Equal(BoxSurface.Translucent, medium.Surface);
        Assert.True(medium.Shadow);
        Assert.Equal(TimeSpan.FromMilliseconds(120), medium.AnimationDuration);
        Assert.False(medium.SlideOnExpand);

        Assert.Equal(BoxSurface.Frosted, high.Surface);
        Assert.True(high.ShadowBlur > medium.ShadowBlur);
        Assert.True(high.AnimationDuration > medium.AnimationDuration);
        Assert.True(high.SlideOnExpand);
        Assert.All(new[] { low, medium, high }, g => Assert.Equal("preset", g.Reason));
    }

    [Fact]
    public void OnBattery_BehavesLikeLow_UnlessTurnedOff()
    {
        var battery = Normal with { OnBattery = true };

        var reduced = Resolve(GraphicsPreset.High, battery);
        Assert.Equal(BoxSurface.Solid, reduced.Surface);
        Assert.False(reduced.Animations);
        Assert.Equal("battery", reduced.Reason);

        var kept = Resolve(GraphicsPreset.High, battery, o => o.ReduceEffectsOnBattery = false);
        Assert.Equal(BoxSurface.Frosted, kept.Surface);
    }

    [Fact]
    public void ReduceOptions_AndWindowsChoices_TurnEffectsOff()
    {
        Assert.Equal(BoxSurface.Solid, Resolve(GraphicsPreset.Medium, tweak: o => o.ReduceTransparency = true).Surface);
        Assert.Equal(BoxSurface.Solid, Resolve(GraphicsPreset.High, Normal with { WindowsTransparencyEnabled = false }).Surface);

        var calm = Resolve(GraphicsPreset.High, tweak: o => o.ReduceAnimations = true);
        Assert.False(calm.Animations);
        Assert.False(calm.SlideOnExpand);
        Assert.Equal(TimeSpan.Zero, calm.HoverDuration);
        Assert.Equal(BoxSurface.Frosted, calm.Surface); // looks stay, only motion stops

        Assert.False(Resolve(GraphicsPreset.Medium, Normal with { WindowsAnimationsEnabled = false }).Animations);
    }

    [Fact]
    public void Frosted_FallsBackToTranslucent_WithoutAWallpaperImage()
    {
        var high = Resolve(GraphicsPreset.High, Normal with { FrostAvailable = false });
        Assert.Equal(BoxSurface.Translucent, high.Surface);
        Assert.Equal("no-wallpaper-image", high.Reason);
        Assert.True(high.Animations);
    }

    [Theory]
    [InlineData(4, 8, false, GraphicsPreset.Low)]     // Pentium G4560: 2 cores / 4 threads, 8 GB
    [InlineData(2, 16, false, GraphicsPreset.Low)]
    [InlineData(8, 4, false, GraphicsPreset.Low)]
    [InlineData(8, 8, true, GraphicsPreset.Medium)]   // ordinary laptop
    [InlineData(12, 16, true, GraphicsPreset.Medium)] // strong laptop: battery life first
    [InlineData(16, 32, false, GraphicsPreset.High)]
    [InlineData(6, 16, false, GraphicsPreset.Medium)]
    public void Recommend_IsConservative(int threads, int memoryGiB, bool battery, GraphicsPreset expected)
    {
        Assert.Equal(expected, GraphicsPolicy.Recommend(new HardwareProfile(threads, memoryGiB * GiB, battery)));
    }

    [Fact]
    public void RecommendedOptions_FollowWindowsAccessibilityChoices()
    {
        var options = GraphicsPolicy.RecommendedOptions(
            new HardwareProfile(16, 32 * GiB, false),
            Normal with { WindowsAnimationsEnabled = false, WindowsTransparencyEnabled = false });

        Assert.Equal(GraphicsPreset.High, options.Preset);
        Assert.True(options.ReduceAnimations);
        Assert.True(options.ReduceTransparency);
        Assert.True(options.ReduceEffectsOnBattery);
    }

    [Fact]
    public void Validator_ResetsAnUnknownPreset_AndOldConfigsGetMedium()
    {
        var config = new AppConfig();
        config.Settings.Graphics = new GraphicsOptions { Preset = (GraphicsPreset)42 };
        var fixes = ConfigValidator.Normalize(config);
        Assert.Equal(GraphicsPreset.Medium, config.Settings.Graphics.Preset);
        Assert.Contains("graphics preset reset", fixes);

        config.Settings.Graphics = null!;
        ConfigValidator.Normalize(config);
        Assert.Equal(GraphicsPreset.Medium, config.Settings.Graphics.Preset);

        var copy = config.Settings.Clone();
        copy.Graphics.Preset = GraphicsPreset.Low;
        Assert.Equal(GraphicsPreset.Medium, config.Settings.Graphics.Preset);
    }

    // ---- Wallpaper layout (what lies behind a box) ------------------------------------------

    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);

    [Theory]
    [InlineData(WallpaperPosition.Fill, 3840, 1600, -336, 0, 2592, 1080)]
    [InlineData(WallpaperPosition.Fit, 3840, 1600, 0, 140, 1920, 800)]
    [InlineData(WallpaperPosition.Stretch, 800, 600, 0, 0, 1920, 1080)]
    [InlineData(WallpaperPosition.Center, 800, 600, 560, 240, 800, 600)]
    public void Wallpaper_IsPlacedLikeWindowsDoes(WallpaperPosition position, double w, double h, double x, double y, double width, double height)
    {
        var place = WallpaperLayout.Place(w, h, Monitor, position, Monitor);
        Assert.Equal((x, y, width, height), (place.X, place.Y, place.Width, place.Height));
    }

    [Fact]
    public void Wallpaper_SpanCoversEveryMonitor_TileRepeats()
    {
        var virtualScreen = new PixelRect(-1920, 0, 3840, 1080);
        var span = WallpaperLayout.Place(3840, 1080, Monitor, WallpaperPosition.Span, virtualScreen);
        Assert.Equal((-1920.0, 0.0, 3840.0, 1080.0), (span.X, span.Y, span.Width, span.Height));

        var tile = WallpaperLayout.Place(64, 64, Monitor, WallpaperPosition.Tile, Monitor);
        Assert.True(tile.Tiled);
        Assert.Equal(64, tile.Width);
    }

    // ---- Blur ----------------------------------------------------------------------------------

    [Fact]
    public void Blur_KeepsAFlatImageFlat_AndSpreadsAnEdge()
    {
        const int w = 20, h = 6;
        var flat = Enumerable.Repeat((byte)120, w * h * 4).ToArray();
        FrostedBackdrop.BoxBlur(flat, w, h, 3);
        Assert.All(flat, b => Assert.Equal(120, b));

        var edge = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = w / 2; x < w; x++)
            {
                for (int c = 0; c < 4; c++)
                {
                    edge[(y * w + x) * 4 + c] = 255;
                }
            }
        }

        FrostedBackdrop.BoxBlur(edge, w, h, 3);
        byte Left(int x) => edge[(2 * w + x) * 4];
        Assert.Equal(0, Left(0));
        Assert.Equal(255, Left(w - 1));
        Assert.InRange(Left(w / 2 - 1), 1, 254); // the hard edge became a gradient
        Assert.True(Left(w / 2 - 2) < Left(w / 2 + 1));
    }

    // ---- Every code the UI can show has a text in every language -----------------------------

    [Fact]
    public void EveryGraphicsTextExists_InEveryLanguage()
    {
        var keys = GraphicsPolicy.ReasonCodes.Select(r => "Graphics_Reason_" + r)
            .Concat(Enum.GetNames<BoxSurface>().Select(s => "Graphics_Surface_" + s))
            .Concat(Enum.GetNames<GraphicsPreset>().SelectMany(p => new[] { "Graphics_" + p, "Graphics_" + p + "Desc" }))
            .ToList();

        foreach (string file in new[] { "Strings.resx", "Strings.en.resx" })
        {
            var names = XDocument.Load(Path.Combine(RepositoryRoot(), "src", "SimpleFences.App", "Localization", file))
                .Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet();
            Assert.All(keys, key => Assert.Contains(key, names));
        }
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SimpleFences.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
