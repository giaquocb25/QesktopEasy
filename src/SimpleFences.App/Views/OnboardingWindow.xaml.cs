using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Models;

namespace SimpleFences.App.Views;

/// <summary>A starter box offered on the first run (empty; icons are dragged in afterwards).</summary>
public sealed partial class StarterBox : ObservableObject
{
    public StarterBox(string name, bool selected)
    {
        Name = name;
        _isSelected = selected;
    }

    public string Name { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>First-run choices. Every step can be skipped; whatever is shown is a sensible default.</summary>
public sealed partial class OnboardingViewModel : ObservableObject
{
    public const int StepCount = 5;

    /// <param name="recommended">Suggested level for this PC (marked in the list).</param>
    /// <param name="preset">Level selected at first: the suggestion on the first run, the current one when shown again.</param>
    /// <param name="hasBoxes">Boxes exist already (guide shown again): no starter box is pre-selected.</param>
    public OnboardingViewModel(
        GraphicsPreset recommended, GraphicsPreset preset, ThemePreference theme, bool startWithWindows, bool desktopMenu,
        bool hasBoxes, string toggleShortcut, string quickShortcut)
    {
        RecommendedPreset = recommended;
        _preset = preset;
        _theme = theme;
        _startWithWindows = startWithWindows;
        _desktopMenu = desktopMenu;
        HowKeys = Loc.F("Onboarding_HowKeys",
            string.IsNullOrEmpty(toggleShortcut) ? "—" : toggleShortcut,
            string.IsNullOrEmpty(quickShortcut) ? "—" : quickShortcut);
        StarterBoxes =
        [
            new(Loc.T("Onboarding_BoxApps"), !hasBoxes),
            new(Loc.T("Onboarding_BoxDocuments"), !hasBoxes),
            new(Loc.T("Onboarding_BoxWork"), false),
            new(Loc.T("Onboarding_BoxFolders"), false),
            new(Loc.T("Onboarding_BoxGames"), false),
        ];
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack), nameof(IsLastStep), nameof(StepText), nameof(NextText))]
    private int _step;

    [ObservableProperty]
    private GraphicsPreset _preset;

    [ObservableProperty]
    private ThemePreference _theme;

    [ObservableProperty]
    private bool _drawAfter;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _desktopMenu;

    public GraphicsPreset RecommendedPreset { get; }

    public IReadOnlyList<Option<string>> LanguageOptions { get; } =
        Loc.Languages.Select(l => new Option<string>(l.Code, l.NativeName)).ToList();

    public string Language
    {
        get => Loc.Culture.Name;
        set
        {
            if (value != Loc.Culture.Name)
            {
                LanguageRequested = value; // the window closes; the app re-opens it in the new language
                LanguageChangeRequested?.Invoke();
            }
        }
    }

    /// <summary>Set when the user picked another language on the first step.</summary>
    public string? LanguageRequested { get; private set; }

    public event Action? LanguageChangeRequested;

    public IReadOnlyList<StarterBox> StarterBoxes { get; }

    public string HowKeys { get; }

    public bool CanGoBack => Step > 0;

    public bool IsLastStep => Step == StepCount - 1;

    public string StepText => Loc.F("Onboarding_StepOf", Step + 1, StepCount);

    public string NextText => Loc.T(IsLastStep ? "Onboarding_Finish" : "Onboarding_Next");

    public string LowDescription => Loc.T("Graphics_LowDesc");

    public string MediumDescription => Loc.T("Graphics_MediumDesc");

    public string HighDescription => Loc.T("Graphics_HighDesc");

    public bool Finished { get; private set; }

    public event Action? Done;

    [RelayCommand]
    private void Next()
    {
        if (IsLastStep)
        {
            Finish();
        }
        else
        {
            Step++;
        }
    }

    [RelayCommand]
    private void Back()
    {
        if (Step > 0)
        {
            Step--;
        }
    }

    /// <summary>Skip: keep what is shown (the defaults) and finish right away.</summary>
    [RelayCommand]
    private void Skip() => Finish();

    [RelayCommand]
    private void UseRecommended() => Preset = RecommendedPreset;

    public GraphicsOptions GraphicsOptions() => new() { Preset = Preset };

    public IReadOnlyList<string> SelectedBoxNames() => StarterBoxes.Where(b => b.IsSelected).Select(b => b.Name).ToList();

    private void Finish()
    {
        Finished = true;
        Done?.Invoke();
    }
}

/// <summary>First-run guide: what the app does, graphics level, box colours, starter boxes, how to use it.</summary>
public partial class OnboardingWindow : Window
{
    public OnboardingWindow(OnboardingViewModel viewModel)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        DataContext = viewModel;
        ViewModel = viewModel;
        viewModel.Done += () => DialogResult = true;
        viewModel.LanguageChangeRequested += () => DialogResult = false;
    }

    public OnboardingViewModel ViewModel { get; }
}
