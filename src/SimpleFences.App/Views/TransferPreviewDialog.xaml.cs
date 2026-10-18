using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using SimpleFences.App.Localization;
using SimpleFences.Core.FileOps;

namespace SimpleFences.App.Views;

/// <summary>One row of the preview: what happens to one item.</summary>
public sealed partial class TransferRow : ObservableObject
{
    [ObservableProperty]
    private bool _include = true;

    public TransferRow(TransferOperation operation)
    {
        Operation = operation;
    }

    public TransferOperation Operation { get; }

    public string SourceName => Path.GetFileName(Operation.Source) is { Length: > 0 } name ? name : Operation.Source;

    /// <summary>Short destination ("Desktop\name") first, since that is what the user decides on.</summary>
    public string Detail
    {
        get
        {
            if (Operation.Kind == TransferKind.UnhideOriginal && Operation.OriginalPath is { } original)
            {
                return Loc.F("Preview_Unhide", ShortPath(original));
            }

            string target = Loc.F("Preview_To", ShortPath(Operation.TargetPath));
            return Operation.Renamed ? target + "  " + Loc.F("Preview_Renamed", Operation.TargetName) : target;
        }
    }

    public string FullDetail => Loc.F("Preview_FromTo", Operation.Source, Operation.TargetPath);

    private static string ShortPath(string path)
    {
        string? parent = Path.GetFileName(Path.GetDirectoryName(path));
        return string.IsNullOrEmpty(parent) ? path : Path.Combine(parent, Path.GetFileName(path));
    }

    public string KindLabel => Loc.T("TransferKind_" + Operation.Kind);
}

/// <summary>
/// Shows exactly which items a bulk operation will move/link and where, and lets the user untick items.
/// Nothing happens until the user confirms.
/// </summary>
public partial class TransferPreviewDialog : Window
{
    private readonly List<TransferRow> _rows;
    private readonly string _confirmFormat;

    private TransferPreviewDialog(string title, string message, string? note, TransferPlan plan, string confirmFormat)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        if (!string.IsNullOrEmpty(note))
        {
            NoteText.Text = note;
            NoteBar.Visibility = Visibility.Visible;
        }

        _confirmFormat = confirmFormat;
        _rows = plan.Actionable.Select(o => new TransferRow(o)).ToList();
        Rows.ItemsSource = _rows;
        UpdateCount();
    }

    /// <summary>Returns the plan restricted to the ticked items, or null if the user cancelled.</summary>
    /// <param name="confirmFormat">Button text with {0} = number of ticked items.</param>
    public static TransferPlan? Show(string title, string message, TransferPlan plan, string confirmFormat, Window? owner = null, string? note = null)
    {
        int renamed = plan.Actionable.Count(o => o.Renamed);
        if (renamed > 0)
        {
            note = string.IsNullOrEmpty(note) ? Loc.F("Preview_RenameNote", renamed) : note + "\n" + Loc.F("Preview_RenameNote", renamed);
        }

        var dialog = CreateForPreview(title, message, plan, confirmFormat, note);
        if (MessageDialog.ShowOwned(dialog, owner) != true)
        {
            return null;
        }

        var chosen = new HashSet<TransferOperation>(dialog._rows.Where(r => r.Include).Select(r => r.Operation));
        return chosen.Count == 0 ? null : plan.Subset(chosen.Contains);
    }

    /// <summary>Creates the dialog without showing it (also used by the UI renderer).</summary>
    internal static TransferPreviewDialog CreateForPreview(string title, string message, TransferPlan plan, string confirmFormat, string? note) =>
        new(title, message, note, plan, confirmFormat);

    private void UpdateCount()
    {
        int included = _rows.Count(r => r.Include);
        CountText.Text = Loc.F("Preview_Count", included, _rows.Count);
        ConfirmButton.Content = string.Format(Loc.Culture, _confirmFormat, included);
        ConfirmButton.IsEnabled = included > 0;
        SelectAll.IsChecked = included == _rows.Count ? true : included == 0 ? false : null;
    }

    private void Row_Click(object sender, RoutedEventArgs e) => UpdateCount();

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        bool value = SelectAll.IsChecked != false;
        foreach (var row in _rows)
        {
            row.Include = value;
        }

        UpdateCount();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
