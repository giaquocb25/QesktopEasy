using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SimpleFences.Core.Items;

namespace SimpleFences.App.ViewModels;

/// <summary>A file/folder tile inside a box.</summary>
public sealed partial class BoxItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _displayName;

    [ObservableProperty]
    private ImageSource? _icon;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isRenaming;

    [ObservableProperty]
    private string _renameText = string.Empty;

    /// <summary>The tile is SimpleFences' shortcut standing in for a hidden Desktop file: shown without the arrow.</summary>
    [ObservableProperty]
    private bool _suppressArrow;

    public BoxItemViewModel(BoxItem item)
    {
        Item = item;
        _displayName = item.DefaultDisplayName;
    }

    public BoxItem Item { get; private set; }

    public string FullPath => Item.FullPath;

    public bool IsShortcut => Item.IsShortcut;

    public bool IsDirectory => Item.IsDirectory;

    /// <summary>Pixel size and timestamp of the loaded icon, to know when it must be reloaded.</summary>
    public (int Size, DateTime Stamp) LoadedIcon { get; set; }

    public string ToolTipText => Item.IsDirectory
        ? DisplayName
        : $"{DisplayName}\n{Item.LastWriteTimeUtc.ToLocalTime():dd/MM/yyyy HH:mm}";

    /// <returns>True if the file changed on disk (icon must be reloaded).</returns>
    public bool Update(BoxItem item)
    {
        bool changed = item.LastWriteTimeUtc != Item.LastWriteTimeUtc;
        Item = item;
        if (changed)
        {
            OnPropertyChanged(nameof(ToolTipText));
        }

        return changed;
    }

    partial void OnDisplayNameChanged(string value) => OnPropertyChanged(nameof(ToolTipText));
}
