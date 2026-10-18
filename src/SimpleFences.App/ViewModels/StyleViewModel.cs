using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleFences.Core.Models;

namespace SimpleFences.App.ViewModels;

/// <summary>
/// Editable view of a <see cref="BoxStyle"/>. Shared by the Appearance/Layout settings (global default style)
/// and the per-box style editor. Every change is applied immediately (live preview) through <see cref="Changed"/>.
/// </summary>
public sealed partial class StyleViewModel : ObservableObject
{
    public static IReadOnlyList<string> BackgroundPalette { get; } =
    [
        "#1E1F24", "#2B2D42", "#1F3A5F", "#23493A", "#4A2C40", "#5A3A1E", "#000000",
        "#F6F7F9", "#E8F0FE", "#EAF7EF", "#FDF2E9", "#FBE9EF", "#F3EEFB", "#FFFFFF",
    ];

    public static IReadOnlyList<string> AccentPalette { get; } =
    [
        "#FFFFFF", "#000000", "#9AA0A6", "#0078D4", "#3FA9F5", "#2FB67C", "#F5A524", "#E5484D", "#8B5CF6",
    ];

    public static IReadOnlyList<Option<int>> LabelLineOptions { get; } =
    [
        new(1, Localization.Loc.T("Layout_Lines1")),
        new(2, Localization.Loc.T("Layout_Lines2")),
        new(3, Localization.Loc.T("Layout_Lines3")),
    ];

    private BoxStyle _style;

    public StyleViewModel(BoxStyle style)
    {
        _style = style;
    }

    public event EventHandler? Changed;

    public BoxStyle Style => _style;

    public void Load(BoxStyle style)
    {
        _style = style;
        OnPropertyChanged(string.Empty);
    }

    public string BackgroundColor
    {
        get => _style.BackgroundColor;
        set => SetColor(value, _style.BackgroundColor, v => _style.BackgroundColor = v);
    }

    /// <summary>0 = solid, 100 = fully transparent (what users call "độ trong suốt").</summary>
    public double Transparency
    {
        get => Math.Round((1 - _style.BackgroundOpacity) * 100);
        set => Set(Math.Clamp(1 - value / 100.0, 0, 1), _style.BackgroundOpacity, v => _style.BackgroundOpacity = v);
    }

    public double CornerRadius
    {
        get => _style.CornerRadius;
        set => Set(Math.Round(Math.Clamp(value, BoxStyle.MinCornerRadius, BoxStyle.MaxCornerRadius)), _style.CornerRadius, v => _style.CornerRadius = v);
    }

    public string BorderColor
    {
        get => _style.BorderColor;
        set => SetColor(value, _style.BorderColor, v => _style.BorderColor = v);
    }

    public double BorderOpacityPercent
    {
        get => Math.Round(_style.BorderOpacity * 100);
        set => Set(Math.Clamp(value / 100.0, 0, 1), _style.BorderOpacity, v => _style.BorderOpacity = v);
    }

    public double BorderThickness
    {
        get => _style.BorderThickness;
        set => Set(Math.Round(Math.Clamp(value, BoxStyle.MinBorderThickness, BoxStyle.MaxBorderThickness) * 2) / 2, _style.BorderThickness, v => _style.BorderThickness = v);
    }

    public string TextColor
    {
        get => _style.TextColor;
        set => SetColor(value, _style.TextColor, v => _style.TextColor = v);
    }

    public bool TextShadow
    {
        get => _style.TextShadow;
        set => Set(value, _style.TextShadow, v => _style.TextShadow = v);
    }

    public bool ShowTitle
    {
        get => _style.ShowTitle;
        set => Set(value, _style.ShowTitle, v => _style.ShowTitle = v);
    }

    public bool TitleOnHover
    {
        get => _style.TitleMode == TitleVisibility.OnHover;
        set => Set(value ? TitleVisibility.OnHover : TitleVisibility.Always, _style.TitleMode, v => _style.TitleMode = v);
    }

    public bool TitleCentered
    {
        get => _style.TitleAlignment == TitleAlignment.Center;
        set => Set(value ? TitleAlignment.Center : TitleAlignment.Left, _style.TitleAlignment, v => _style.TitleAlignment = v);
    }

    public double TitleFontSize
    {
        get => _style.TitleFontSize;
        set => Set(Math.Round(Math.Clamp(value, BoxStyle.MinTitleFontSize, BoxStyle.MaxTitleFontSize)), _style.TitleFontSize, v => _style.TitleFontSize = v);
    }

    public double IconSize
    {
        get => _style.IconSize;
        set => Set((int)(Math.Round(Math.Clamp(value, BoxStyle.MinIconSize, BoxStyle.MaxIconSize) / 8) * 8), _style.IconSize, v => _style.IconSize = v);
    }

    public double IconSpacing
    {
        get => _style.IconSpacing;
        set => Set(Math.Round(Math.Clamp(value, BoxStyle.MinIconSpacing, BoxStyle.MaxIconSpacing)), _style.IconSpacing, v => _style.IconSpacing = v);
    }

    public int LabelLines
    {
        get => _style.LabelLines;
        set => Set(Math.Clamp(value, BoxStyle.MinLabelLines, BoxStyle.MaxLabelLines), _style.LabelLines, v => _style.LabelLines = v);
    }

    [RelayCommand]
    private void PickBackground(string color) => BackgroundColor = color;

    [RelayCommand]
    private void PickBorder(string color) => BorderColor = color;

    [RelayCommand]
    private void PickText(string color) => TextColor = color;

    private void SetColor(string? value, string current, Action<string> apply, [CallerMemberName] string? property = null)
    {
        if (!BoxStyle.TryParseColor(value, out _, out _, out _))
        {
            OnPropertyChanged(property); // revert the text box to the valid value
            return;
        }

        Set(value!.ToUpperInvariant(), current, apply, property);
    }

    private void Set<T>(T value, T current, Action<T> apply, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(value, current))
        {
            return;
        }

        apply(value);
        OnPropertyChanged(property);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
