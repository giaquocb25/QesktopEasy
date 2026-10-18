using System.Globalization;
using System.Resources;
using System.Windows;
using System.Windows.Markup;

namespace SimpleFences.App.Localization;

/// <summary>A UI language: its code and its name written in that language.</summary>
public sealed record UiLanguage(string Code, string NativeName);

/// <summary>
/// UI strings from Strings.resx (Vietnamese, the neutral language) and Strings.&lt;code&gt;.resx (other
/// languages). Adding a language means adding a resx with the same keys and an entry in <see cref="Languages"/>.
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Resources = new("SimpleFences.App.Localization.Strings", typeof(Loc).Assembly);

    /// <summary>Same order as <see cref="Core.Models.GlobalSettings.SupportedLanguages"/>; the first is the default.</summary>
    public static IReadOnlyList<UiLanguage> Languages { get; } =
    [
        new("vi", "Tiếng Việt"),
        new("en", "English"),
    ];

    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("vi");

    public static string T(string key) => Resources.GetString(key, Culture) ?? $"[{key}]";

    public static string F(string key, params object?[] args) => string.Format(Culture, T(key), args);

    /// <summary>
    /// Switches the UI language. Strings read after this call use it; windows that show text from XAML are
    /// re-created by the caller. Text inside shared templates comes from dynamic resources updated here.
    /// </summary>
    public static void SetLanguage(string code)
    {
        if (!Languages.Any(l => l.Code == code))
        {
            code = Languages[0].Code;
        }

        Culture = CultureInfo.GetCultureInfo(code);
        if (Application.Current is { } app)
        {
            app.Resources["SF.Text.ToggleOn"] = T("Toggle_On");
            app.Resources["SF.Text.ToggleOff"] = T("Toggle_Off");
        }
    }
}

/// <summary>XAML usage: <c>Text="{l:Tr Settings_Title}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key)
    {
        Key = key;
    }

    [ConstructorArgument("key")]
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Key);
}
