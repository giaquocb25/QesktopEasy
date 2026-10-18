namespace SimpleFences.Core.Graphics;

/// <summary>Graphics level chosen by the user. Every level keeps every feature; only effects differ.</summary>
public enum GraphicsPreset
{
    /// <summary>Light: flat surfaces, no animation. For low-end and office PCs.</summary>
    Low,

    /// <summary>Balanced (default): moderate transparency, soft shadow, short animations.</summary>
    Medium,

    /// <summary>Premium: frosted-glass surfaces, deeper shadow, smoother animations.</summary>
    High,
}

/// <summary>How a box surface is drawn. The cost grows from top to bottom.</summary>
public enum BoxSurface
{
    /// <summary>Opaque colour in a normal (non-layered) window: composed by DWM on the GPU, nothing copied back to the CPU.</summary>
    Solid,

    /// <summary>Per-pixel transparency (layered window).</summary>
    Translucent,

    /// <summary>Translucent tint over a blurred copy of the wallpaper (blurred once, not per frame).</summary>
    Frosted,
}

/// <summary>Persisted graphics choices (Settings → Appearance).</summary>
public sealed class GraphicsOptions
{
    public GraphicsPreset Preset { get; set; } = GraphicsPreset.Medium;

    public bool ReduceAnimations { get; set; }

    public bool ReduceTransparency { get; set; }

    /// <summary>On battery, behave like Low (no transparency effects, no animation).</summary>
    public bool ReduceEffectsOnBattery { get; set; } = true;

    public GraphicsOptions Clone() => (GraphicsOptions)MemberwiseClone();
}

/// <summary>What Windows reports right now (read on startup and on change events, never polled).</summary>
public sealed record SystemVisualState(
    bool OnBattery,
    bool WindowsTransparencyEnabled,
    bool WindowsAnimationsEnabled,
    bool FrostAvailable)
{
    public static SystemVisualState Default { get; } = new(false, true, true, true);
}

/// <summary>Hardware facts that can be read safely without probing the GPU.</summary>
public sealed record HardwareProfile(int LogicalProcessors, long TotalMemoryBytes, bool HasBattery);

/// <summary>Effects actually applied, after the preset, the reduce options and the system state.</summary>
public sealed record EffectiveGraphics(
    BoxSurface Surface,
    bool Shadow,
    double ShadowBlur,
    TimeSpan AnimationDuration,
    TimeSpan HoverDuration,
    bool SlideOnExpand,
    int WidgetRefreshFactor,
    string Reason)
{
    public bool Animations => AnimationDuration > TimeSpan.Zero;

    public bool Layered => Surface != BoxSurface.Solid;
}

public static class GraphicsPolicy
{
    private const long GiB = 1024L * 1024 * 1024;

    /// <summary>Every value <see cref="EffectiveGraphics.Reason"/> can contain besides "preset" (each has a UI text).</summary>
    public static IReadOnlyList<string> ReasonCodes { get; } =
        ["battery", "reduce-transparency", "windows-transparency-off", "no-wallpaper-image", "reduce-animations", "windows-animations-off"];

    /// <summary>The single place that turns choices into effects (pure; unit tested).</summary>
    public static EffectiveGraphics Resolve(GraphicsOptions options, SystemVisualState system)
    {
        var preset = options.Preset;
        var reasons = new List<string>();
        if (system.OnBattery && options.ReduceEffectsOnBattery && preset != GraphicsPreset.Low)
        {
            preset = GraphicsPreset.Low;
            reasons.Add("battery");
        }

        var surface = preset switch
        {
            GraphicsPreset.Low => BoxSurface.Solid,
            GraphicsPreset.High => BoxSurface.Frosted,
            _ => BoxSurface.Translucent,
        };

        if (surface != BoxSurface.Solid && (options.ReduceTransparency || !system.WindowsTransparencyEnabled))
        {
            surface = BoxSurface.Solid;
            reasons.Add(options.ReduceTransparency ? "reduce-transparency" : "windows-transparency-off");
        }

        if (surface == BoxSurface.Frosted && !system.FrostAvailable)
        {
            surface = BoxSurface.Translucent;
            reasons.Add("no-wallpaper-image");
        }

        bool animate = preset != GraphicsPreset.Low;
        if (animate && (options.ReduceAnimations || !system.WindowsAnimationsEnabled))
        {
            animate = false;
            reasons.Add(options.ReduceAnimations ? "reduce-animations" : "windows-animations-off");
        }

        bool high = preset == GraphicsPreset.High;
        return new EffectiveGraphics(
            surface,
            Shadow: surface != BoxSurface.Solid,
            ShadowBlur: high ? 18 : 12,
            AnimationDuration: animate ? TimeSpan.FromMilliseconds(high ? 200 : 120) : TimeSpan.Zero,
            HoverDuration: animate ? TimeSpan.FromMilliseconds(high ? 140 : 90) : TimeSpan.Zero,
            SlideOnExpand: animate && high,
            WidgetRefreshFactor: preset == GraphicsPreset.Low ? 3 : 1,
            Reason: reasons.Count == 0 ? "preset" : string.Join(",", reasons));
    }

    /// <summary>
    /// Suggested level. Conservative on purpose: the GPU is never assumed to be strong (a discrete card says
    /// nothing reliable about it), so High is only suggested for machines with plenty of CPU and memory.
    /// </summary>
    public static GraphicsPreset Recommend(HardwareProfile hardware)
    {
        if (hardware.TotalMemoryBytes < 7 * GiB || hardware.LogicalProcessors <= 2)
        {
            return GraphicsPreset.Low;
        }

        if (hardware.TotalMemoryBytes <= 8 * GiB + GiB / 2 && hardware.LogicalProcessors <= 4)
        {
            return GraphicsPreset.Low; // e.g. Pentium G4560 (2 cores / 4 threads) with 8 GB
        }

        if (hardware.TotalMemoryBytes >= 16 * GiB - GiB / 2 && hardware.LogicalProcessors >= 8 && !hardware.HasBattery)
        {
            return GraphicsPreset.High;
        }

        return GraphicsPreset.Medium;
    }

    /// <summary>"Use recommended settings": the suggested level, plus the Windows accessibility choices.</summary>
    public static GraphicsOptions RecommendedOptions(HardwareProfile hardware, SystemVisualState system) => new()
    {
        Preset = Recommend(hardware),
        ReduceAnimations = !system.WindowsAnimationsEnabled,
        ReduceTransparency = !system.WindowsTransparencyEnabled,
        ReduceEffectsOnBattery = true,
    };
}
