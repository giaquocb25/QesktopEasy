namespace SimpleFences.Core.Models;

/// <summary>
/// A Desktop item that SimpleFences hid (Hidden attribute) because it was put into a box in
/// "hide on Desktop" mode. The box shows <see cref="ReferencePath"/>; the file itself stays at
/// <see cref="OriginalPath"/>. This record is what allows the original to be shown again.
/// </summary>
public sealed class HiddenDesktopItem
{
    /// <summary>The shortcut (or shortcut copy) inside a box folder.</summary>
    public string ReferencePath { get; set; } = string.Empty;

    /// <summary>The untouched item on the Desktop.</summary>
    public string OriginalPath { get; set; } = string.Empty;

    /// <summary>The user had already hidden the original: never un-hide it.</summary>
    public bool WasHiddenBefore { get; set; }

    /// <summary>The original is itself a shortcut, so the box shows a copy of it (with the usual arrow).</summary>
    public bool OriginalIsShortcut { get; set; }

    /// <summary>
    /// SimpleFences also set the System attribute ("hide completely", so it stays hidden even when Explorer
    /// shows hidden items). Only attributes SimpleFences added are ever removed again.
    /// </summary>
    public bool AddedSystem { get; set; }

    /// <summary>The original is on the Public Desktop: changing it needs administrator approval (UAC).</summary>
    public bool IsPublic { get; set; }

    public DateTimeOffset HiddenAt { get; set; } = DateTimeOffset.Now;

    public HiddenDesktopItem Clone() => (HiddenDesktopItem)MemberwiseClone();
}
