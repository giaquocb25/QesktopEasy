using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using SimpleFences.App.Localization;
using SimpleFences.App.Services.Conversion;
using SimpleFences.App.ViewModels;

namespace SimpleFences.App.Views;

/// <summary>The file converter window. Files can be dropped anywhere on it; one instance at a time (the app reuses it).</summary>
public partial class ConverterWindow : Window
{
    public ConverterWindow(ConverterViewModel vm)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        ViewModel = vm;
        DataContext = vm;
        vm.PickFiles = PickFiles;
        vm.PickFolder = PickFolder;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ConverterViewModel.SelectedTool))
            {
                PasswordInput.Password = string.Empty;
            }
        };
        PreviewDragOver += (_, e) =>
        {
            if (e.Data.GetDataPresent(PageFormat))
            {
                return; // a page being moved inside the page editor
            }

            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                e.Effects = DragDropEffects.Copy; // only read: never moved
                vm.AcceptFiles(files);
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !vm.IsHome)
            {
                vm.BackCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && vm.IsHome)
            {
                SearchBox.Focus();
                e.Handled = true;
            }
        };
        Loaded += (_, _) => SearchBox.Focus();
        Closed += (_, _) => vm.Close();
    }

    private const string PageFormat = "QesktopEasy.Page";
    private Point _pressAt;
    private PageItemViewModel? _pressed;
    private bool _dragged;

    public ConverterViewModel ViewModel { get; }

    private void Chip_Loaded(object sender, RoutedEventArgs e)
    {
        // "All" starts selected.
        if (sender is RadioButton { DataContext: Choice<ToolCategory?> { Value: null } } all)
        {
            all.IsChecked = ViewModel.Category is null;
        }
    }

    // ---- Page editor: click a page, drag pages to reorder ----------------------------------------------------------

    private void Page_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PageItemViewModel page })
        {
            _pressed = page;
            _pressAt = e.GetPosition(this);
            _dragged = false;
        }
    }

    private void Page_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed is not { } page || e.LeftButton != MouseButtonState.Pressed || ViewModel.PageEditor?.Mode != PageEditMode.Arrange)
        {
            return;
        }

        var delta = e.GetPosition(this) - _pressAt;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragged = true;
        _pressed = null;
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(PageFormat, page), DragDropEffects.Move);
    }

    private void Page_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragged && _pressed is { } page && sender is FrameworkElement { DataContext: PageItemViewModel target } && target == page)
        {
            ViewModel.PageEditor?.ClickCommand.Execute(page);
        }

        _pressed = null;
        _dragged = false;
    }

    private void Page_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(PageFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Page_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(PageFormat) is PageItemViewModel page && sender is FrameworkElement { DataContext: PageItemViewModel target })
        {
            ViewModel.PageEditor?.MoveTo(page, target);
            e.Handled = true;
        }
    }

    private void PasswordInput_PasswordChanged(object sender, RoutedEventArgs e) => ViewModel.Password = PasswordInput.Password;

    private IReadOnlyList<string> PickFiles(ToolItemViewModel tool)
    {
        string patterns = string.Join(";", tool.Tool.Inputs.Select(x => "*" + x));
        var dialog = new OpenFileDialog
        {
            Title = tool.Title,
            Multiselect = true,
            Filter = $"{tool.Title} ({tool.Extensions})|{patterns}|{Loc.T("Converter_AllFiles")}|*.*",
        };
        return dialog.ShowDialog(this) == true ? dialog.FileNames : [];
    }

    private string? PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Converter_ChooseFolder") };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }
}
