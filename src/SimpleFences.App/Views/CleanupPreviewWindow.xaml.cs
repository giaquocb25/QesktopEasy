using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using SimpleFences.App.Localization;
using SimpleFences.Core.Automation;

namespace SimpleFences.App.Views;

public sealed partial class CleanupFileItem : ObservableObject
{
    public CleanupFileItem(DesktopEntry entry)
    {
        Entry = entry;
    }

    public DesktopEntry Entry { get; }

    public string Name => Entry.Name;

    [ObservableProperty]
    private bool _isChecked = true;
}

public sealed partial class CleanupGroupItem : ObservableObject
{
    private bool _updating;

    public CleanupGroupItem(CleanupGroup group, string destination)
    {
        Group = group;
        Header = Loc.T("Category_" + group.Category);
        Destination = destination;
        Items = group.Items.Select(i => new CleanupFileItem(i)).ToList();
        foreach (var item in Items)
        {
            item.PropertyChanged += OnItemChanged;
        }
    }

    public CleanupGroup Group { get; }

    public string Header { get; }

    public string Destination { get; }

    public IReadOnlyList<CleanupFileItem> Items { get; }

    /// <summary>Ticks or unticks the whole group; null when only some items are ticked.</summary>
    public bool? IsChecked
    {
        get => Items.All(i => i.IsChecked) ? true : Items.Any(i => i.IsChecked) ? null : false;
        set
        {
            _updating = true;
            foreach (var item in Items)
            {
                item.IsChecked = value ?? false;
            }

            _updating = false;
            OnPropertyChanged();
        }
    }

    public event Action? SelectionChanged;

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_updating)
        {
            OnPropertyChanged(nameof(IsChecked));
        }

        SelectionChanged?.Invoke();
    }
}

/// <summary>What the clean-up will do, per kind of item, with every item ticked by default and nothing done until confirmed.</summary>
public partial class CleanupPreviewWindow : Window
{
    private readonly List<CleanupGroupItem> _groups;

    public CleanupPreviewWindow(IReadOnlyList<CleanupGroup> groups, Func<string, string> boxName)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        _groups = groups.Select(g => new CleanupGroupItem(g, g.BoxId is { } id
            ? Loc.F("Cleanup_IntoBox", boxName(id))
            : Loc.F("Cleanup_IntoNewBox", Loc.T("CategoryBox_" + g.Category)))).ToList();
        foreach (var group in _groups)
        {
            group.SelectionChanged += UpdateCount;
        }

        Groups.ItemsSource = _groups;
        UpdateCount();
    }

    public IReadOnlyList<CleanupGroup> ChosenGroups() =>
        _groups.Select(g => g.Group with { Items = g.Items.Where(i => i.IsChecked).Select(i => i.Entry).ToList() })
            .Where(g => g.Items.Count > 0)
            .ToList();

    private void UpdateCount()
    {
        int count = _groups.Sum(g => g.Items.Count(i => i.IsChecked));
        int total = _groups.Sum(g => g.Items.Count);
        CountText.Text = Loc.F("Preview_Count", count, total);
        ConfirmButton.Content = Loc.F("Cleanup_Confirm", count);
        ConfirmButton.IsEnabled = count > 0;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
