using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleFences.App.Localization;
using SimpleFences.App.Services.Conversion;
using SimpleFences.Core.Conversion;
using SimpleFences.Core.Diagnostics;

namespace SimpleFences.App.ViewModels;

/// <summary>What clicking a page does in the page editor, chosen by the tool.</summary>
public enum PageEditMode
{
    /// <summary>Click selects pages (extract, PDF to images).</summary>
    Select,

    /// <summary>Click marks pages to delete.</summary>
    Delete,

    /// <summary>Drag or arrows to change the order (merge, reorder, images to PDF); pages can be turned and removed.</summary>
    Arrange,

    /// <summary>Each page has turn buttons; click selects pages to turn together.</summary>
    Rotate,

    /// <summary>Scissors between pages mark where a new file starts.</summary>
    Split,
}

/// <summary>One page (or one image) in the editor.</summary>
public sealed partial class PageItemViewModel : ObservableObject
{
    [ObservableProperty]
    private ImageSource? _thumbnail;

    [ObservableProperty]
    private int _rotation;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isDeleted;

    [ObservableProperty]
    private bool _cutAfter;

    [ObservableProperty]
    private bool _isLast;

    [ObservableProperty]
    private string _label = string.Empty;

    public PageItemViewModel(int file, int page, string fileName, double aspect)
    {
        File = file;
        Page = page;
        FileName = fileName;
        Aspect = aspect;
    }

    public int File { get; }

    /// <summary>1-based page number in its file (1 for an image).</summary>
    public int Page { get; }

    public string FileName { get; }

    /// <summary>Width / height of the page as stored (before the user's rotation), for the placeholder while it renders.</summary>
    public double Aspect { get; }

    public double PlaceholderHeight => Math.Clamp(PageEditorViewModel.ThumbWidth / Math.Max(0.2, Aspect), 40, 220);

    public bool IsTurned => Rotation % 180 != 0;

    public string RotationText => Rotation == 0 ? string.Empty : Rotation + "°";

    partial void OnRotationChanged(int value)
    {
        OnPropertyChanged(nameof(IsTurned));
        OnPropertyChanged(nameof(RotationText));
    }
}

/// <summary>
/// Pages of the chosen PDF(s) or images as thumbnails, so pages are picked, removed, turned, moved and cut by looking at
/// them instead of typing page numbers. Produces a <see cref="PagePlan"/> for the converter.
/// </summary>
public sealed partial class PageEditorViewModel : ObservableObject
{
    public const double ThumbWidth = 118;

    /// <summary>More pages than this are not shown as thumbnails (page numbers are typed instead).</summary>
    public const int MaxPages = 400;

    private readonly ConvertTool _tool;
    private CancellationTokenSource? _loading;
    private bool _syncing;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _error = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    public PageEditorViewModel(ConvertTool tool)
    {
        _tool = tool;
        Mode = ModeFor(tool.Id) ?? PageEditMode.Select;
    }

    /// <summary>Selection changed by clicking (the converter shows it as page numbers).</summary>
    public event Action? Changed;

    public PageEditMode Mode { get; }

    public ObservableCollection<PageItemViewModel> Pages { get; } = [];

    public bool IsImages => _tool.Id == "img2pdf";

    public bool CanRemove => _tool.Id is "merge" or "img2pdf";

    public bool ShowMove => Mode == PageEditMode.Arrange;

    public bool ShowTurn => Mode is PageEditMode.Arrange or PageEditMode.Rotate;

    public bool ShowCut => Mode == PageEditMode.Split;

    public bool ShowSelectAll => Mode is PageEditMode.Select or PageEditMode.Delete or PageEditMode.Rotate;

    public bool ShowRotateSelected => Mode == PageEditMode.Rotate;

    public bool ClickSelects => Mode is PageEditMode.Select or PageEditMode.Rotate;

    public string Hint => Loc.T("PageEditor_Hint_" + (_tool.Id is "pdf2jpg" or "pdf2png" ? "Images" : _tool.Id));

    /// <summary>The page editor mode of a tool, or null for tools without one.</summary>
    public static PageEditMode? ModeFor(string toolId) => toolId switch
    {
        "extract" or "pdf2jpg" or "pdf2png" => PageEditMode.Select,
        "delete" => PageEditMode.Delete,
        "merge" or "reorder" or "img2pdf" => PageEditMode.Arrange,
        "rotate" => PageEditMode.Rotate,
        "split" => PageEditMode.Split,
        _ => null,
    };

    /// <summary>Loads the pages of <paramref name="files"/> (in order). False when there are too many pages or a file cannot be opened.</summary>
    public async Task<bool> LoadAsync(IReadOnlyList<string> files, string? password)
    {
        _loading?.Cancel();
        var cancel = (_loading = new CancellationTokenSource()).Token;
        Pages.Clear();
        Error = string.Empty;
        IsLoading = true;
        try
        {
            var renders = new List<Func<Task>>();
            for (int f = 0; f < files.Count; f++)
            {
                string path = files[f];
                string name = Path.GetFileName(path);
                if (IsImages)
                {
                    var item = new PageItemViewModel(f, 1, name, 0.75) { Label = name };
                    Pages.Add(item);
                    renders.Add(async () => item.Thumbnail = await Task.Run(() => Thumbnails.LoadImage(path, (int)(ThumbWidth * 2)), cancel));
                    continue;
                }

                var pdf = await ConvertEngine.LoadWindowsPdfAsync(path, new ConvertOptions { Password = password });
                if (Pages.Count + pdf.PageCount > MaxPages)
                {
                    Error = Loc.F("PageEditor_TooMany", MaxPages);
                    Pages.Clear();
                    return false;
                }

                for (uint p = 0; p < pdf.PageCount; p++)
                {
                    using var page = pdf.GetPage(p);
                    var item = new PageItemViewModel(f, (int)p + 1, name, page.Size.Width / Math.Max(1, page.Size.Height))
                    {
                        Label = files.Count > 1 ? $"{(char)('A' + f % 26)}·{p + 1}" : (p + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    };
                    Pages.Add(item);
                    uint index = p;
                    renders.Add(async () =>
                    {
                        using var pdfPage = pdf.GetPage(index);
                        item.Thumbnail = await Thumbnails.RenderPageAsync(pdfPage, (int)(ThumbWidth * 2));
                    });
                }
            }

            UpdateFlags();
            IsLoading = false;
            foreach (var render in renders)
            {
                if (cancel.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    await render();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Warn("Page thumbnail could not be drawn.", ex); // the page stays a numbered placeholder
                }
            }

            return true;
        }
        catch (ConvertException ex)
        {
            Error = ex.Message;
            Pages.Clear();
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void Cancel() => _loading?.Cancel();

    /// <summary>The result as the user arranged it.</summary>
    public PagePlan Plan()
    {
        var pages = Mode switch
        {
            PageEditMode.Select => Pages.Where(p => p.IsSelected),
            PageEditMode.Delete => Pages.Where(p => !p.IsDeleted),
            _ => Pages,
        };
        var list = pages.Select(p => new PlannedPage(p.File, p.Page, p.Rotation)).ToList();
        var cuts = Mode == PageEditMode.Split
            ? Pages.Select((p, i) => (p, i)).Where(x => x.p.CutAfter && x.i < Pages.Count - 1).Select(x => x.i).ToHashSet()
            : null;
        return new PagePlan(list, cuts);
    }

    /// <summary>A problem to show instead of running (nothing selected, everything deleted, nothing turned).</summary>
    public string? Problem() => Mode switch
    {
        PageEditMode.Select when _tool.Id == "extract" && !Pages.Any(p => p.IsSelected) => Loc.T("PageEditor_NeedSelection"),
        PageEditMode.Delete when !Pages.Any(p => p.IsDeleted) => Loc.T("PageEditor_NeedDelete"),
        PageEditMode.Delete when Pages.All(p => p.IsDeleted) => Loc.T("Convert_DeleteAll"),
        PageEditMode.Rotate when Pages.All(p => p.Rotation == 0) => Loc.T("PageEditor_NeedRotation"),
        PageEditMode.Arrange when Pages.Count == 0 => Loc.T("Convert_NoPages"),
        _ => null,
    };

    /// <summary>Selected (or deleted) pages as numbers, for the page box: "1-3, 7".</summary>
    public string PagesText => Mode switch
    {
        PageEditMode.Select or PageEditMode.Rotate => PagePlan.Describe(Pages.Where(p => p.IsSelected).Select(p => p.Page)),
        PageEditMode.Delete => PagePlan.Describe(Pages.Where(p => p.IsDeleted).Select(p => p.Page)),
        _ => string.Empty,
    };

    /// <summary>Page numbers typed in the page box select (or mark) the same pages here.</summary>
    public void ApplyPagesText(string text)
    {
        if (_syncing || Mode is not (PageEditMode.Select or PageEditMode.Delete or PageEditMode.Rotate) || Pages.Count == 0)
        {
            return;
        }

        IReadOnlyList<int> pages;
        try
        {
            pages = string.IsNullOrWhiteSpace(text) ? [] : PageRanges.Parse(text, Pages.Count);
        }
        catch (FormatException)
        {
            return; // still typing
        }

        var set = pages.ToHashSet();
        foreach (var page in Pages)
        {
            if (Mode == PageEditMode.Delete)
            {
                page.IsDeleted = set.Contains(page.Page);
            }
            else
            {
                page.IsSelected = set.Contains(page.Page);
            }
        }

        UpdateSummary();
    }

    [RelayCommand]
    private void Click(PageItemViewModel page)
    {
        switch (Mode)
        {
            case PageEditMode.Delete:
                page.IsDeleted = !page.IsDeleted;
                break;
            case PageEditMode.Split:
                if (!page.IsLast)
                {
                    page.CutAfter = !page.CutAfter;
                }

                break;
            case PageEditMode.Arrange:
                return; // arranged with the buttons and by dragging
            default:
                page.IsSelected = !page.IsSelected;
                break;
        }

        Notify();
    }

    [RelayCommand]
    private void TurnLeft(PageItemViewModel page)
    {
        page.Rotation = PlannedPage.Normalize(page.Rotation - 90);
        Notify();
    }

    [RelayCommand]
    private void TurnRight(PageItemViewModel page)
    {
        page.Rotation = PlannedPage.Normalize(page.Rotation + 90);
        Notify();
    }

    [RelayCommand]
    private void MoveLeft(PageItemViewModel page) => Move(page, Pages.IndexOf(page) - 1);

    [RelayCommand]
    private void MoveRight(PageItemViewModel page) => Move(page, Pages.IndexOf(page) + 1);

    [RelayCommand]
    private void Remove(PageItemViewModel page)
    {
        Pages.Remove(page);
        UpdateFlags();
        Notify();
    }

    [RelayCommand]
    private void ToggleCut(PageItemViewModel page)
    {
        if (!page.IsLast)
        {
            page.CutAfter = !page.CutAfter;
            Notify();
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var page in Pages)
        {
            if (Mode == PageEditMode.Delete)
            {
                page.IsDeleted = true;
            }
            else
            {
                page.IsSelected = true;
            }
        }

        Notify();
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var page in Pages)
        {
            page.IsSelected = false;
            page.IsDeleted = false;
        }

        Notify();
    }

    /// <summary>Turns the selected pages (all pages when none is selected) by 90° clockwise.</summary>
    [RelayCommand]
    private void TurnSelected()
    {
        var pages = Pages.Any(p => p.IsSelected) ? Pages.Where(p => p.IsSelected) : Pages;
        foreach (var page in pages)
        {
            page.Rotation = PlannedPage.Normalize(page.Rotation + 90);
        }

        Notify();
    }

    /// <summary>Back to the pages as they are in the file.</summary>
    [RelayCommand]
    private void Reset()
    {
        var ordered = Pages.OrderBy(p => p.File).ThenBy(p => p.Page).ToList();
        Pages.Clear();
        foreach (var page in ordered)
        {
            page.Rotation = 0;
            page.IsSelected = false;
            page.IsDeleted = false;
            page.CutAfter = false;
            Pages.Add(page);
        }

        UpdateFlags();
        Notify();
    }

    /// <summary>Drag and drop: <paramref name="page"/> goes where <paramref name="target"/> is.</summary>
    public void MoveTo(PageItemViewModel page, PageItemViewModel target)
    {
        if (Mode == PageEditMode.Arrange && page != target)
        {
            Move(page, Pages.IndexOf(target));
        }
    }

    private void Move(PageItemViewModel page, int to)
    {
        int from = Pages.IndexOf(page);
        if (from < 0 || to < 0 || to >= Pages.Count || from == to)
        {
            return;
        }

        Pages.Move(from, to);
        UpdateFlags();
        Notify();
    }

    private void UpdateFlags()
    {
        for (int i = 0; i < Pages.Count; i++)
        {
            Pages[i].IsLast = i == Pages.Count - 1;
            if (Pages[i].IsLast)
            {
                Pages[i].CutAfter = false;
            }
        }

        UpdateSummary();
    }

    private void Notify()
    {
        UpdateSummary();
        _syncing = true;
        try
        {
            Changed?.Invoke();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void UpdateSummary()
    {
        int total = Pages.Count;
        Summary = Mode switch
        {
            PageEditMode.Select => Loc.F("PageEditor_Selected", Pages.Count(p => p.IsSelected), total),
            PageEditMode.Delete => Loc.F("PageEditor_Deleted", Pages.Count(p => p.IsDeleted), total),
            PageEditMode.Rotate => Loc.F("PageEditor_Turned", Pages.Count(p => p.Rotation != 0), total),
            PageEditMode.Split => Loc.F("PageEditor_Files", Pages.Count(p => p.CutAfter) is int cuts && cuts == 0 ? total : cuts + 1),
            _ => Loc.F("PageEditor_Total", total),
        };
    }
}
