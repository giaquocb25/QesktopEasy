using System.Security.Cryptography;
using SimpleFences.Core.Geometry;

namespace SimpleFences.Core.Models;

/// <summary>One box on the desktop. Its content is the real folder <see cref="FolderName"/> under the box root.</summary>
public sealed class BoxModel
{
    public string Id { get; set; } = NewId();

    public string Name { get; set; } = string.Empty;

    /// <summary>Folder under the storage root; never renamed after creation (see ADR 0002).</summary>
    public string FolderName { get; set; } = string.Empty;

    /// <summary>Expanded bounds in physical pixels. When collapsed only the title bar is shown.</summary>
    public PixelRect Bounds { get; set; }

    public bool IsCollapsed { get; set; }

    /// <summary>Own appearance; null means the global default style is used.</summary>
    public BoxStyle? StyleOverride { get; set; }

    /// <summary>Own sort order; null means the global default sort is used.</summary>
    public SortSpec? Sort { get; set; }

    /// <summary>File names in the user's order, used when <see cref="Sort"/> is <see cref="SortField.Manual"/>.</summary>
    public List<string>? ItemOrder { get; set; }

    /// <summary>True for boxes created automatically to show an orphaned box folder.</summary>
    public bool IsRecovered { get; set; }

    /// <summary>What the box is for (suggestions and clean-up put matching items here); null = guessed from the name.</summary>
    public Automation.ItemCategory? Category { get; set; }

    /// <summary>Hidden in the current profile (the box and its files stay; it is just not shown).</summary>
    public bool IsHidden { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    public static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));

    public static string FolderNameFor(string id) => "Box_" + id;

    public static BoxModel Create(string name, PixelRect bounds)
    {
        string id = NewId();
        return new BoxModel { Id = id, Name = name, FolderName = FolderNameFor(id), Bounds = bounds };
    }

    public BoxModel Clone() => new()
    {
        Id = Id,
        Name = Name,
        FolderName = FolderName,
        Bounds = Bounds,
        IsCollapsed = IsCollapsed,
        StyleOverride = StyleOverride?.Clone(),
        Sort = Sort?.Clone(),
        ItemOrder = ItemOrder is null ? null : [.. ItemOrder],
        IsRecovered = IsRecovered,
        Category = Category,
        IsHidden = IsHidden,
        CreatedAt = CreatedAt,
    };
}
