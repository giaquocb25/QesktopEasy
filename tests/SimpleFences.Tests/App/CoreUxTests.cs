using SimpleFences.App.Infrastructure;
using SimpleFences.App.ViewModels;
using SimpleFences.App.Views;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Models;

namespace SimpleFences.Tests.App;

public sealed class SettingsNavigationTests
{
    [Fact]
    public void BasicAndAdvancedPages_CoverEveryPageOnce()
    {
        var all = SettingsNavigation.Basic.Concat(SettingsNavigation.Advanced).ToList();

        Assert.Equal(Enum.GetValues<SettingsPage>().Order(), all.Order());
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(SettingsPage.Appearance, SettingsNavigation.Basic[0]);
    }

    [Fact]
    public void AdvancedPage_FallsBackToTheFirstPage_WhileAdvancedPagesAreHidden()
    {
        Assert.Equal(SettingsPage.Appearance, SettingsNavigation.Visible(SettingsPage.Diagnostics, showAdvanced: false));
        Assert.Equal(SettingsPage.Diagnostics, SettingsNavigation.Visible(SettingsPage.Diagnostics, showAdvanced: true));
        Assert.Equal(SettingsPage.Backup, SettingsNavigation.Visible(SettingsPage.Backup, showAdvanced: false));
    }

    [Theory]
    [InlineData("toggle-boxes", "ToggleBoxes")]
    [InlineData("quick-actions", "QuickActions")]
    [InlineData("single", "Single")]
    public void ShortcutResourceKey(string action, string expected)
    {
        Assert.Equal(expected, ShortcutRowViewModel.Key(action));
    }

    [Fact]
    public void QuickActionsCommand_RoundTripsThroughThePipe()
    {
        var options = CommandLineOptions.Parse(["--quick-actions"]);

        Assert.Equal(StartupCommand.QuickActions, options.Command);
        Assert.Equal(StartupCommand.QuickActions, CommandLineOptions.FromPipeMessage(options.ToPipeMessage()).Command);
    }

    [Fact]
    public void ConverterCommand_CarriesFilesWithSpacesThroughThePipe()
    {
        var options = CommandLineOptions.Parse(["--converter", @"C:\My Files\a b.pdf", @"D:\x.png"]);
        var received = CommandLineOptions.FromPipeMessage(options.ToPipeMessage());

        Assert.Equal(StartupCommand.Converter, received.Command);
        Assert.Equal([@"C:\My Files\a b.pdf", @"D:\x.png"], received.Files);
        Assert.Empty(CommandLineOptions.FromPipeMessage(CommandLineOptions.Parse(["--converter"]).ToPipeMessage()).Files!);
    }
}

public sealed class OnboardingTests
{
    private static OnboardingViewModel Create(bool hasBoxes = false) =>
        new(GraphicsPreset.Low, GraphicsPreset.Medium, ThemePreference.Dark, true, false, hasBoxes, "Ctrl+Alt+D", string.Empty);

    [Fact]
    public void FirstRun_PreselectsTwoStarterBoxes_ShownAgain_PreselectsNone()
    {
        Assert.Equal(2, Create().SelectedBoxNames().Count);
        Assert.Empty(Create(hasBoxes: true).SelectedBoxNames());
    }

    [Fact]
    public void StartsWithTheGivenChoices()
    {
        var vm = Create();

        Assert.Equal(GraphicsPreset.Medium, vm.Preset);
        Assert.Equal(GraphicsPreset.Low, vm.RecommendedPreset);
        Assert.True(vm.StartWithWindows);
        Assert.False(vm.DesktopMenu);
        Assert.Contains("Ctrl+Alt+D", vm.HowKeys);
        Assert.Contains("—", vm.HowKeys); // the Quick Actions shortcut is off
    }

    [Fact]
    public void NextBackAndFinish()
    {
        var vm = Create();
        int done = 0;
        vm.Done += () => done++;

        Assert.False(vm.CanGoBack);
        vm.NextCommand.Execute(null);
        Assert.Equal(1, vm.Step);
        Assert.True(vm.CanGoBack);
        vm.BackCommand.Execute(null);
        Assert.Equal(0, vm.Step);

        for (int i = 0; i < OnboardingViewModel.StepCount - 1; i++)
        {
            vm.NextCommand.Execute(null);
        }

        Assert.True(vm.IsLastStep);
        Assert.False(vm.Finished);
        vm.NextCommand.Execute(null);
        Assert.True(vm.Finished);
        Assert.Equal(1, done);
    }

    [Fact]
    public void Skip_FinishesRightAway_WithTheDefaultsShown()
    {
        var vm = Create();

        vm.SkipCommand.Execute(null);

        Assert.True(vm.Finished);
        Assert.Equal(GraphicsPreset.Medium, vm.GraphicsOptions().Preset);
        Assert.Equal(2, vm.SelectedBoxNames().Count);
    }

    [Fact]
    public void UseRecommended_SelectsTheSuggestedLevel()
    {
        var vm = Create();

        vm.UseRecommendedCommand.Execute(null);

        Assert.Equal(GraphicsPreset.Low, vm.Preset);
    }

    [Fact]
    public void PickingAnotherLanguage_AsksForTheGuideAgain()
    {
        var vm = Create();
        string current = SimpleFences.App.Localization.Loc.Culture.Name;
        string other = SimpleFences.App.Localization.Loc.Languages.First(l => l.Code != current).Code;
        int asked = 0;
        vm.LanguageChangeRequested += () => asked++;

        vm.Language = current; // unchanged: nothing happens
        vm.Language = other;

        Assert.Equal(1, asked);
        Assert.Equal(other, vm.LanguageRequested);
    }
}
