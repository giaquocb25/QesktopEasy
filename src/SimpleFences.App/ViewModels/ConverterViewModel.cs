using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleFences.App.Localization;
using SimpleFences.App.Services.Conversion;
using SimpleFences.Core.Conversion;
using SimpleFences.Core.Diagnostics;

namespace SimpleFences.App.ViewModels;

public sealed class ToolItemViewModel(ConvertTool tool)
{
    public ConvertTool Tool { get; } = tool;

    public string Glyph => Tool.Glyph;

    public string Title { get; } = Loc.T("Tool_" + tool.Id);

    public string Description { get; } = Loc.T("ToolDesc_" + tool.Id);

    public string Extensions => string.Join(", ", Tool.Inputs.Take(6).Select(e => e.TrimStart('.').ToUpperInvariant()))
        + (Tool.Inputs.Count > 6 ? "…" : string.Empty);
}

public sealed class ToolGroupViewModel(string title, IReadOnlyList<ToolItemViewModel> tools)
{
    public string Title { get; } = title;

    public IReadOnlyList<ToolItemViewModel> Tools { get; } = tools;

    public string Header => $"{Title}  ·  {Tools.Count}";
}

public sealed class ConverterFileViewModel(string path)
{
    public string Path { get; } = path;

    public string Name { get; } = System.IO.Path.GetFileName(path);

    public string Folder { get; } = System.IO.Path.GetDirectoryName(path) ?? string.Empty;
}

public sealed record Choice<T>(T Value, string Label);

/// <summary>
/// The file converter: a searchable grid of tools by category; dropping files suggests the tools that fit them.
/// Picking a tool shows its files, its few options and one button. Inputs are never changed; outputs go next to them.
/// </summary>
public sealed partial class ConverterViewModel : ObservableObject
{
    private readonly List<ToolItemViewModel> _all = ConvertTools.All.Select(t => new ToolItemViewModel(t)).ToList();
    private CancellationTokenSource? _cancel;
    private bool _editorQueued;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private ToolCategory? _category;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHome), nameof(ShowPages), nameof(ShowAngle), nameof(ShowText), nameof(ShowPassword),
        nameof(ShowImageFormat), nameof(ShowQuality), nameof(ShowDpi), nameof(ShowMaxSize), nameof(PagesHint), nameof(OrderMatters), nameof(FilesHint),
        nameof(ShowFileOrder), nameof(CanPreview), nameof(PreviewHint))]
    private ToolItemViewModel? _selectedTool;

    /// <summary>Thumbnails of the pages to pick, turn, move or cut (organize tools, PDF to images, images to PDF).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditor), nameof(ShowPages), nameof(ShowAngle), nameof(ShowFileOrder), nameof(CanPreview), nameof(ShowFileList))]
    private PageEditorViewModel? _pageEditor;

    /// <summary>Why the page editor is not shown (too many pages, password…); page numbers are typed instead.</summary>
    [ObservableProperty]
    private string _editorNote = string.Empty;

    /// <summary>The result being looked at before saving: <see cref="OutputPreviewViewModel"/> or <see cref="RecognizedPreviewViewModel"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewing), nameof(IsEditing))]
    [NotifyCanExecuteChangedFor(nameof(SavePreviewCommand), nameof(RunCommand), nameof(ShowPreviewCommand))]
    private object? _preview;

    [ObservableProperty]
    private string _pages = string.Empty;

    partial void OnPagesChanged(string value) => PageEditor?.ApplyPagesText(value);

    [ObservableProperty]
    private int _angle = 90;

    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _imageFormat = "jpg";

    [ObservableProperty]
    private int _quality = 80;

    [ObservableProperty]
    private int _dpi = 150;

    [ObservableProperty]
    private int _maxSize = 1600;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputText))]
    private string? _outputFolder;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(ShowPreviewCommand), nameof(SavePreviewCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private string _error = string.Empty;

    [ObservableProperty]
    private string _resultNote = string.Empty;

    public ConverterViewModel()
    {
        Files.CollectionChanged += (_, _) =>
        {
            RunCommand.NotifyCanExecuteChanged();
            ShowPreviewCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(HasFiles));
            QueueEditor();
        };
        Refresh();
        PreviewStaging.CleanupOld();
    }

    public IReadOnlyList<Choice<ToolCategory?>> Categories { get; } =
        [new(null, Loc.F("Converter_All", ConvertTools.All.Count)), .. Enum.GetValues<ToolCategory>()
            .Select(c => new Choice<ToolCategory?>(c, Loc.T("ToolCategory_" + c) + " " + ConvertTools.All.Count(t => t.Category == c)))];

    public ObservableCollection<ToolGroupViewModel> Groups { get; } = [];

    /// <summary>Tools for the files dropped on the home page (or on the Desktop widget).</summary>
    public ObservableCollection<ToolItemViewModel> Suggested { get; } = [];

    public ObservableCollection<ConverterFileViewModel> Files { get; } = [];

    public ObservableCollection<string> Outputs { get; } = [];

    public IReadOnlyList<string> DroppedFiles { get; private set; } = [];

    public bool HasSuggestions => Suggested.Count > 0;

    public string SuggestedTitle => Loc.F("Converter_Suggested", DroppedFiles.Count);

    public bool NothingFits => DroppedFiles.Count > 0 && Suggested.Count == 0;

    public bool IsHome => SelectedTool is null;

    public bool IsIdle => !IsBusy;

    public bool HasFiles => Files.Count > 0;

    public bool HasOutputs => Outputs.Count > 0;

    public bool OrderMatters => SelectedTool?.Tool.Combines == true;

    /// <summary>Up/down arrows on the file list (the page editor orders pages itself).</summary>
    public bool ShowFileOrder => OrderMatters && PageEditor is null;

    public bool HasEditor => PageEditor is not null;

    /// <summary>One file with a page editor: the editor replaces the file list.</summary>
    public bool ShowFileList => PageEditor is null || Files.Count > 1;

    public bool IsPreviewing => Preview is not null;

    public bool IsEditing => Preview is null;

    /// <summary>Tools whose page editor already shows the result do not need a preview step.</summary>
    public bool CanPreview => SelectedTool is { } tool && !(PageEditor is not null && tool.Tool.Id is "merge" or "split" or "extract" or "delete" or "reorder" or "rotate" or "img2pdf");

    public string PreviewHint => SelectedTool is { } tool && ConvertEngine.Recognizes(tool.Tool) ? Loc.T("Preview_RecognizedHint") : Loc.T("Preview_OutputHint");

    public string FilesHint => SelectedTool is null ? string.Empty : Loc.F("Converter_FilesHint", SelectedTool.Extensions);

    /// <summary>The page box stays next to the editor where it mirrors the selection; it is replaced by it otherwise.</summary>
    public bool ShowPages => Has(ToolOptions.Pages) && (PageEditor is null || PageEditor.Mode is PageEditMode.Select or PageEditMode.Delete);

    public string PagesHint => SelectedTool?.Tool.Id switch
    {
        "split" => Loc.T("Converter_PagesSplitHint"),
        "reorder" => Loc.T("Converter_PagesOrderHint"),
        "delete" => Loc.T("Converter_PagesDeleteHint"),
        _ when Has(ToolOptions.PagesRequired) => Loc.T("Converter_PagesRequiredHint"),
        _ => Loc.T("Converter_PagesHint"),
    };

    public bool ShowAngle => Has(ToolOptions.Angle) && PageEditor is null;

    public bool ShowText => Has(ToolOptions.Text);

    public bool ShowPassword => Has(ToolOptions.Password);

    public bool ShowImageFormat => Has(ToolOptions.ImageFormat);

    public bool ShowQuality => Has(ToolOptions.Quality);

    public bool ShowDpi => Has(ToolOptions.Dpi);

    public bool ShowMaxSize => Has(ToolOptions.MaxSize);

    public IReadOnlyList<Choice<int>> Angles { get; } =
        [new(90, Loc.T("Converter_Rotate90")), new(180, Loc.T("Converter_Rotate180")), new(270, Loc.T("Converter_Rotate270"))];

    public IReadOnlyList<Choice<string>> ImageFormats { get; } =
        [new("jpg", "JPG"), new("png", "PNG"), new("bmp", "BMP"), new("tiff", "TIFF"), new("gif", "GIF")];

    public IReadOnlyList<Choice<int>> DpiChoices { get; } =
        [new(72, Loc.T("Converter_DpiScreen")), new(150, Loc.T("Converter_DpiNormal")), new(300, Loc.T("Converter_DpiPrint"))];

    public IReadOnlyList<Choice<int>> SizeChoices { get; } =
        [new(800, "800 px"), new(1280, "1280 px"), new(1600, "1600 px"), new(1920, "1920 px (Full HD)"), new(2560, "2560 px"), new(3840, "3840 px (4K)")];

    public string OutputText => OutputFolder is null ? Loc.T("Converter_OutputNextTo") : OutputFolder;

    /// <summary>Asks the view for files (open dialog); returns the chosen paths.</summary>
    public Func<ToolItemViewModel, IReadOnlyList<string>>? PickFiles { get; set; }

    /// <summary>Asks the view for an output folder.</summary>
    public Func<string?>? PickFolder { get; set; }

    /// <summary>Files dropped on the window or passed by the Desktop widget.</summary>
    public void AcceptFiles(IReadOnlyList<string> paths)
    {
        var files = paths.Where(File.Exists).ToList();
        if (files.Count == 0)
        {
            return;
        }

        if (SelectedTool is { } tool)
        {
            DiscardPreview(); // the preview was made from the files as they were
            AddFiles(files.Where(tool.Tool.Accepts).ToList());
            int rejected = files.Count(f => !tool.Tool.Accepts(f));
            Error = rejected > 0 ? Loc.F("Converter_Rejected", rejected, tool.Extensions) : string.Empty;
            return;
        }

        DroppedFiles = files;
        Suggested.Clear();
        foreach (var t in ConvertTools.For(files))
        {
            Suggested.Add(_all.First(a => a.Tool == t));
        }

        OnPropertyChanged(nameof(DroppedFiles));
        OnPropertyChanged(nameof(HasSuggestions));
        OnPropertyChanged(nameof(SuggestedTitle));
        OnPropertyChanged(nameof(NothingFits));
    }

    partial void OnSearchTextChanged(string value) => Refresh();

    partial void OnCategoryChanged(ToolCategory? value) => Refresh();

    [RelayCommand]
    private void SetCategory(Choice<ToolCategory?> choice) => Category = choice.Value;

    [RelayCommand]
    private void Open(ToolItemViewModel tool)
    {
        DiscardPreview();
        PageEditor?.Cancel();
        PageEditor = null;
        EditorNote = string.Empty;
        SelectedTool = tool;
        Files.Clear();
        Outputs.Clear();
        OnPropertyChanged(nameof(HasOutputs));
        Error = string.Empty;
        Status = string.Empty;
        ResultNote = string.Empty;
        Pages = string.Empty;
        Password = string.Empty;
        AddFiles(DroppedFiles.Where(tool.Tool.Accepts).ToList());
        if (Files.Count == 0 && PickFiles is { } pick)
        {
            AddFiles(pick(tool));
        }
    }

    [RelayCommand]
    private void Back()
    {
        _cancel?.Cancel();
        if (IsPreviewing)
        {
            DiscardPreview(); // Back from a preview returns to the tool
            return;
        }

        PageEditor?.Cancel();
        PageEditor = null;
        SelectedTool = null;
    }

    [RelayCommand]
    private void Browse()
    {
        if (SelectedTool is { } tool && PickFiles is { } pick)
        {
            AddFiles(pick(tool));
        }
    }

    [RelayCommand]
    private void Remove(ConverterFileViewModel file) => Files.Remove(file);

    [RelayCommand]
    private void MoveUp(ConverterFileViewModel file)
    {
        int i = Files.IndexOf(file);
        if (i > 0)
        {
            Files.Move(i, i - 1);
        }
    }

    [RelayCommand]
    private void MoveDown(ConverterFileViewModel file)
    {
        int i = Files.IndexOf(file);
        if (i >= 0 && i < Files.Count - 1)
        {
            Files.Move(i, i + 1);
        }
    }

    [RelayCommand]
    private void ChooseFolder()
    {
        if (PickFolder?.Invoke() is { } folder)
        {
            OutputFolder = folder;
        }
    }

    [RelayCommand]
    private void ResetFolder() => OutputFolder = null;

    private bool CanRun() => !IsBusy && Files.Count > 0 && Preview is null;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task Run() => Execute(preview: false);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ShowPreview() => Execute(preview: true);

    /// <summary>
    /// Runs the tool. A preview writes into a private folder (or, for text recognition, only reads) and shows the
    /// result; nothing appears next to the files until "Save" is pressed.
    /// </summary>
    private async Task Execute(bool preview)
    {
        if (SelectedTool is not { } tool)
        {
            return;
        }

        if (PageEditor is { } editor)
        {
            if (editor.IsLoading)
            {
                Error = Loc.T("PageEditor_StillLoading");
                return;
            }

            if (editor.Problem() is { } problem)
            {
                Error = problem;
                return;
            }
        }
        else if (tool.Tool.Has(ToolOptions.PagesRequired) && string.IsNullOrWhiteSpace(Pages))
        {
            Error = Loc.T("Converter_NeedPages");
            return;
        }

        Error = string.Empty;
        ResultNote = string.Empty;
        Outputs.Clear();
        OnPropertyChanged(nameof(HasOutputs));
        IsBusy = true;
        Status = Loc.T(preview ? "Preview_Working" : "Converter_Working");
        _cancel = new CancellationTokenSource();
        PreviewStaging? staging = preview && !ConvertEngine.Recognizes(tool.Tool) ? new PreviewStaging() : null;
        var options = Options(tool) with { Staging = staging };
        var progress = new Progress<string>(s => Status = Loc.F("Converter_WorkingOn", s));
        try
        {
            if (preview && staging is null)
            {
                var files = new List<RecognizedFile>();
                foreach (var file in Files.ToList())
                {
                    files.Add(await Task.Run(() => Recognition.RecognizeAsync(file.Path, options, progress, _cancel.Token)));
                }

                if (files.All(f => f.IsEmpty))
                {
                    throw new ConvertException(Loc.T(tool.Tool.Id == "pdf2txt" ? "Convert_NoTextUseOcr" : "Convert_OcrNothing"));
                }

                Preview = new RecognizedPreviewViewModel(tool.Tool, files);
                Status = string.Empty;
                return;
            }

            var result = await ConvertEngine.RunAsync(tool.Tool, Files.Select(f => f.Path).ToList(), options, progress, _cancel.Token);
            if (staging is not null)
            {
                Preview = new OutputPreviewViewModel(staging, result, tool.Tool.Id == "protect" ? Password : null);
                staging = null; // owned by the preview now
                Status = string.Empty;
                return;
            }

            ShowDone(tool, result.Outputs, result.Note);
        }
        catch (OperationCanceledException)
        {
            Status = Loc.T("Converter_Cancelled");
        }
        catch (ConvertException ex)
        {
            Status = string.Empty;
            Error = ex.Message;
        }
        catch (FormatException)
        {
            Status = string.Empty;
            Error = Loc.T("Converter_BadPages");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = string.Empty;
            Error = Loc.T("Converter_FileError");
            Log.Warn($"Converter {tool.Tool.Id}: file error.", ex);
        }
        catch (Exception ex)
        {
            Status = string.Empty;
            Error = Loc.T("Converter_Failed");
            Log.Error($"Converter {tool.Tool.Id} failed.", ex);
        }
        finally
        {
            staging?.Dispose();
            IsBusy = false;
            OnPropertyChanged(nameof(HasOutputs));
        }
    }

    private bool CanSavePreview() => Preview is not null && !IsBusy;

    /// <summary>Keeps what the preview shows: moves the files into place, or writes the corrected text.</summary>
    [RelayCommand(CanExecute = nameof(CanSavePreview))]
    private async Task SavePreview()
    {
        if (SelectedTool is not { } tool || Preview is null)
        {
            return;
        }

        IsBusy = true;
        Error = string.Empty;
        try
        {
            switch (Preview)
            {
                case OutputPreviewViewModel output:
                    var moved = await Task.Run(() => output.Staging.Commit(output.Result.Outputs));
                    output.Staging.Dispose();
                    Preview = null;
                    ShowDone(tool, moved, output.Result.Note);
                    break;
                case RecognizedPreviewViewModel recognized:
                    var options = Options(tool);
                    var outputs = new List<string>();
                    var notes = new List<string>();
                    foreach (var file in recognized.Files)
                    {
                        var edit = recognized.Edit(file);
                        var result = await Task.Run(() => ConvertEngine.SaveRecognized(tool.Tool, file.File, options, edit));
                        outputs.AddRange(result.Outputs);
                        if (result.Note is { } n)
                        {
                            notes.AddRange(n.Split('\n').Where(x => !notes.Contains(x)));
                        }
                    }

                    Preview = null;
                    ShowDone(tool, outputs, notes.Count > 0 ? string.Join("\n", notes) : null);
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = Loc.T("Converter_FileError");
            Log.Warn($"Converter {tool.Tool.Id}: saving the preview failed.", ex);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasOutputs));
        }
    }

    /// <summary>Throws the preview away (its private folder is deleted); back to the tool.</summary>
    [RelayCommand]
    private void DiscardPreview()
    {
        if (Preview is OutputPreviewViewModel output)
        {
            output.Staging.Dispose();
        }

        Preview = null;
    }

    /// <summary>The window is closing: nothing of a preview is left behind.</summary>
    public void Close()
    {
        _cancel?.Cancel();
        PageEditor?.Cancel();
        DiscardPreview();
    }

    private void ShowDone(ToolItemViewModel tool, IReadOnlyList<string> outputs, string? note)
    {
        foreach (string output in outputs)
        {
            Outputs.Add(output);
        }

        Status = Loc.F("Converter_Done", outputs.Count);
        ResultNote = note ?? string.Empty;
        Log.Info($"Converter: {tool.Tool.Id} on {Files.Count} file(s) → {outputs.Count} file(s).");
    }

    private ConvertOptions Options(ToolItemViewModel tool)
    {
        var options = new ConvertOptions
        {
            Pages = Pages,
            Angle = Angle,
            Text = Text,
            Password = Password,
            ImageFormat = ImageFormat,
            Quality = Quality,
            Dpi = Dpi,
            MaxSize = MaxSize,
            OutputFolder = OutputFolder,
        };
        if (PageEditor is { } editor)
        {
            options = PageEditorViewModel.ModeFor(tool.Tool.Id) == PageEditMode.Select && tool.Tool.Id != "extract"
                ? options with { Pages = editor.PagesText } // PDF to images: the selected pages (none = all)
                : options with { Plan = editor.Plan() };
        }

        return options;
    }

    /// <summary>Files changed: the page editor is rebuilt once the batch of changes is done.</summary>
    private void QueueEditor()
    {
        if (_editorQueued)
        {
            return;
        }

        _editorQueued = true;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(RefreshEditor), System.Windows.Threading.DispatcherPriority.Background);
    }

    private async void RefreshEditor()
    {
        _editorQueued = false;
        PageEditor?.Cancel();
        var tool = SelectedTool?.Tool;
        bool many = tool?.Id is "merge" or "img2pdf";
        if (tool is null || PageEditorViewModel.ModeFor(tool.Id) is null || Files.Count == 0 || (!many && Files.Count != 1))
        {
            PageEditor = null;
            return;
        }

        var editor = new PageEditorViewModel(tool);
        editor.Changed += () =>
        {
            if (PageEditor == editor && ShowPages)
            {
                Pages = editor.PagesText;
            }
        };
        PageEditor = editor;
        EditorNote = string.Empty;
        try
        {
            bool ok = await editor.LoadAsync(Files.Select(f => f.Path).ToList(), string.IsNullOrEmpty(Password) ? null : Password);
            if (PageEditor != editor)
            {
                return;
            }

            if (!ok)
            {
                EditorNote = editor.Error;
                PageEditor = null;
            }
            else
            {
                editor.ApplyPagesText(Pages);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Page editor could not load the pages.", ex);
            if (PageEditor == editor)
            {
                PageEditor = null;
            }
        }
    }

    [RelayCommand]
    private void Cancel() => _cancel?.Cancel();

    [RelayCommand]
    private static void OpenOutput(string path) => Shell.ShellLauncher.Open(path);

    [RelayCommand]
    private void ShowInFolder()
    {
        if (Outputs.FirstOrDefault() is { } first)
        {
            Shell.ShellLauncher.ShowInExplorer(first);
        }
    }

    private bool Has(ToolOptions option) => SelectedTool?.Tool.Has(option) == true;

    private void AddFiles(IReadOnlyList<string> paths)
    {
        foreach (string path in paths)
        {
            if (Files.All(f => !string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                Files.Add(new ConverterFileViewModel(path));
            }
        }
    }

    private void Refresh()
    {
        string search = SearchText.Trim();
        var tools = _all.Where(t => (Category is null || t.Tool.Category == Category)
            && (search.Length == 0 || Matches(t, search))).ToList();
        Groups.Clear();
        foreach (var group in tools.GroupBy(t => t.Tool.Category))
        {
            Groups.Add(new ToolGroupViewModel(Loc.T("ToolCategory_" + group.Key), group.ToList()));
        }
    }

    /// <summary>Search ignores accents: "gop" finds "Gộp PDF".</summary>
    private static bool Matches(ToolItemViewModel tool, string search) =>
        Fold(tool.Title).Contains(Fold(search), StringComparison.OrdinalIgnoreCase)
        || Fold(tool.Description).Contains(Fold(search), StringComparison.OrdinalIgnoreCase)
        || tool.Tool.Inputs.Any(e => e.TrimStart('.').Equals(search.TrimStart('.'), StringComparison.OrdinalIgnoreCase));

    private static string Fold(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c is 'đ' ? 'd' : c is 'Đ' ? 'D' : c);
            }
        }

        return sb.ToString();
    }
}
