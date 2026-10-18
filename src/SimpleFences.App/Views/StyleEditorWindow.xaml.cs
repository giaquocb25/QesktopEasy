using System.ComponentModel;
using System.Windows;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Models;

namespace SimpleFences.App.Views;

/// <summary>Callbacks the per-box editor needs.</summary>
public interface IStyleEditorHost
{
    BoxStyle DefaultStyle { get; }

    /// <summary>Applies <paramref name="styleOverride"/> (null = use the shared style) to the box live.</summary>
    void PreviewBoxStyle(BoxModel box, BoxStyle? styleOverride);

    void CommitBoxStyle(BoxModel box);

    void ApplyStyleToAllBoxes(BoxStyle style);
}

/// <summary>Per-box appearance editor. Every change is previewed on the real box; Cancel restores the original.</summary>
public partial class StyleEditorWindow : Window
{
    private readonly IStyleEditorHost _host;
    private readonly BoxModel _box;
    private readonly BoxStyle? _original;
    private readonly BoxStyle _working;
    private readonly StyleViewModel _styleVm;
    private bool _finished;

    public StyleEditorWindow(IStyleEditorHost host, BoxModel box, BoxViewModel boxViewModel)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        _host = host;
        _box = box;
        _original = box.StyleOverride?.Clone();
        _working = (box.StyleOverride ?? host.DefaultStyle).Clone();
        _styleVm = new StyleViewModel(_working);
        _styleVm.Changed += (_, _) => Apply();

        Title = Loc.F("Editor_Title", box.Name);
        TitleText.Text = Title;
        Preview.DataContext = boxViewModel;
        Controls.DataContext = _styleVm;
        UseDefault.IsChecked = box.StyleOverride is null;
        Controls.IsEnabled = box.StyleOverride is not null;
    }

    private void UseDefault_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded && UseDefault.IsChecked == (_box.StyleOverride is null))
        {
            return;
        }

        if (UseDefault.IsChecked == false)
        {
            // Start the own style from what the box currently shows.
            _styleVm.Load(_working);
        }

        Controls.IsEnabled = UseDefault.IsChecked == false;
        Apply();
    }

    private void Apply() => _host.PreviewBoxStyle(_box, UseDefault.IsChecked == true ? null : _working.Clone());

    private void ApplyAll_Click(object sender, RoutedEventArgs e)
    {
        var style = UseDefault.IsChecked == true ? _host.DefaultStyle.Clone() : _working.Clone();
        if (!MessageDialog.Confirm(Loc.T("Editor_ApplyAllTitle"), Loc.T("Editor_ApplyAllMessage"), Loc.T("Editor_ApplyAllConfirm"), owner: this))
        {
            return;
        }

        _finished = true;
        _host.ApplyStyleToAllBoxes(style);
        Close();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        _finished = true;
        Apply();
        _host.CommitBoxStyle(_box);
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_finished)
        {
            _host.PreviewBoxStyle(_box, _original?.Clone());
            _host.CommitBoxStyle(_box);
        }
    }
}
