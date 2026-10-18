using System.Globalization;

namespace SimpleFences.Core.Models;

public enum ThemeKind
{
    Dark,
    Light,
}

public enum ThemePreference
{
    Dark,
    Light,
    System,
}

public enum TitleVisibility
{
    Always,
    OnHover,
}

public enum TitleAlignment
{
    Left,
    Center,
}

/// <summary>Appearance of a box. Colours are "#RRGGBB"; opacities are 0..1; sizes are DIPs.</summary>
public sealed class BoxStyle
{
    public const double MinCornerRadius = 0, MaxCornerRadius = 24;
    public const double MinBorderThickness = 0, MaxBorderThickness = 4;
    public const double MinTitleFontSize = 10, MaxTitleFontSize = 22;
    public const int MinIconSize = 24, MaxIconSize = 96;
    public const double MinIconSpacing = 0, MaxIconSpacing = 24;
    public const int MinLabelLines = 1, MaxLabelLines = 3;

    public string BackgroundColor { get; set; } = "#1E1F24";

    public double BackgroundOpacity { get; set; } = 0.62;

    public double CornerRadius { get; set; } = 10;

    public string BorderColor { get; set; } = "#FFFFFF";

    public double BorderOpacity { get; set; } = 0.14;

    public double BorderThickness { get; set; } = 1;

    public string TextColor { get; set; } = "#FFFFFF";

    public bool TextShadow { get; set; } = true;

    public bool ShowTitle { get; set; } = true;

    public TitleVisibility TitleMode { get; set; } = TitleVisibility.Always;

    public double TitleFontSize { get; set; } = 13;

    public TitleAlignment TitleAlignment { get; set; } = TitleAlignment.Left;

    public int IconSize { get; set; } = 48;

    public double IconSpacing { get; set; } = 4;

    public int LabelLines { get; set; } = 2;

    public static BoxStyle CreateDefault(ThemeKind theme)
    {
        var style = new BoxStyle();
        style.ApplyThemeColors(theme);
        return style;
    }

    /// <summary>Switches colours to the theme preset while keeping sizes and layout options.</summary>
    public void ApplyThemeColors(ThemeKind theme)
    {
        if (theme == ThemeKind.Light)
        {
            BackgroundColor = "#F6F7F9";
            BackgroundOpacity = 0.74;
            BorderColor = "#000000";
            BorderOpacity = 0.10;
            TextColor = "#1B1B1F";
            TextShadow = false;
        }
        else
        {
            BackgroundColor = "#1E1F24";
            BackgroundOpacity = 0.62;
            BorderColor = "#FFFFFF";
            BorderOpacity = 0.14;
            TextColor = "#FFFFFF";
            TextShadow = true;
        }
    }

    public BoxStyle Clone() => (BoxStyle)MemberwiseClone();

    /// <summary>Copies every value from <paramref name="other"/> into this instance (keeps object identity for bindings).</summary>
    public void CopyFrom(BoxStyle other)
    {
        BackgroundColor = other.BackgroundColor;
        BackgroundOpacity = other.BackgroundOpacity;
        CornerRadius = other.CornerRadius;
        BorderColor = other.BorderColor;
        BorderOpacity = other.BorderOpacity;
        BorderThickness = other.BorderThickness;
        TextColor = other.TextColor;
        TextShadow = other.TextShadow;
        ShowTitle = other.ShowTitle;
        TitleMode = other.TitleMode;
        TitleFontSize = other.TitleFontSize;
        TitleAlignment = other.TitleAlignment;
        IconSize = other.IconSize;
        IconSpacing = other.IconSpacing;
        LabelLines = other.LabelLines;
    }

    /// <summary>Theme the colours belong to (light text means a dark box).</summary>
    public ThemeKind ColorTheme()
    {
        TryParseColor(TextColor, out byte r, out byte g, out byte b);
        double luminance = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
        return luminance > 0.5 ? ThemeKind.Dark : ThemeKind.Light;
    }

    /// <summary>Clamps every value into its valid range. Returns true if anything changed.</summary>
    public bool Normalize()
    {
        var before = Clone();
        BackgroundColor = NormalizeColor(BackgroundColor, "#1E1F24");
        BorderColor = NormalizeColor(BorderColor, "#FFFFFF");
        TextColor = NormalizeColor(TextColor, "#FFFFFF");
        BackgroundOpacity = Clamp(BackgroundOpacity, 0, 1, 0.62);
        BorderOpacity = Clamp(BorderOpacity, 0, 1, 0.14);
        CornerRadius = Clamp(CornerRadius, MinCornerRadius, MaxCornerRadius, 10);
        BorderThickness = Clamp(BorderThickness, MinBorderThickness, MaxBorderThickness, 1);
        TitleFontSize = Clamp(TitleFontSize, MinTitleFontSize, MaxTitleFontSize, 13);
        IconSize = Math.Clamp(IconSize, MinIconSize, MaxIconSize);
        IconSpacing = Clamp(IconSpacing, MinIconSpacing, MaxIconSpacing, 4);
        LabelLines = Math.Clamp(LabelLines, MinLabelLines, MaxLabelLines);
        if (!Enum.IsDefined(TitleMode))
        {
            TitleMode = TitleVisibility.Always;
        }

        if (!Enum.IsDefined(TitleAlignment))
        {
            TitleAlignment = TitleAlignment.Left;
        }

        return !SameAs(before);
    }

    public bool SameAs(BoxStyle other) =>
        BackgroundColor == other.BackgroundColor && BackgroundOpacity.Equals(other.BackgroundOpacity)
        && CornerRadius.Equals(other.CornerRadius) && BorderColor == other.BorderColor
        && BorderOpacity.Equals(other.BorderOpacity) && BorderThickness.Equals(other.BorderThickness)
        && TextColor == other.TextColor && TextShadow == other.TextShadow && ShowTitle == other.ShowTitle
        && TitleMode == other.TitleMode && TitleFontSize.Equals(other.TitleFontSize)
        && TitleAlignment == other.TitleAlignment && IconSize == other.IconSize
        && IconSpacing.Equals(other.IconSpacing) && LabelLines == other.LabelLines;

    /// <summary>Accepts "#RRGGBB" (case-insensitive) and returns it upper-cased, or the fallback.</summary>
    public static string NormalizeColor(string? value, string fallback)
    {
        if (TryParseColor(value, out _, out _, out _))
        {
            return value!.ToUpperInvariant();
        }

        return fallback;
    }

    public static bool TryParseColor(string? value, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (value is not { Length: 7 } || value[0] != '#')
        {
            return false;
        }

        if (!uint.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            return false;
        }

        r = (byte)(rgb >> 16);
        g = (byte)(rgb >> 8);
        b = (byte)rgb;
        return true;
    }

    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
