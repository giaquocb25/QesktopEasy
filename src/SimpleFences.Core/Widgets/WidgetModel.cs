using SimpleFences.Core.Geometry;

namespace SimpleFences.Core.Widgets;

public enum WidgetKind
{
    Clock,
    Weather,
    Note,
    Reminders,
    Calendar,
    Converter,
}

public enum TemperatureUnit
{
    Celsius,
    Fahrenheit,
}

/// <summary>A place for the weather widget. Only its rounded coordinates ever leave the PC.</summary>
public sealed record WeatherPlace(string Name, double Latitude, double Longitude)
{
    public bool IsValid() =>
        !string.IsNullOrWhiteSpace(Name) && Name.Length <= 80
        && Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180
        && !double.IsNaN(Latitude) && !double.IsNaN(Longitude);
}

/// <summary>A widget on the desktop layer (like a box, but showing information instead of files).</summary>
public sealed class WidgetModel
{
    public string Id { get; set; } = NewId();

    public WidgetKind Kind { get; set; }

    /// <summary>Position and size in physical pixels.</summary>
    public PixelRect Bounds { get; set; }

    /// <summary>Hidden in the current profile.</summary>
    public bool IsHidden { get; set; }

    /// <summary>Stays visible in Focus mode: notes, reminders and the clock.</summary>
    public static bool StaysInFocusMode(WidgetKind kind) => kind is WidgetKind.Note or WidgetKind.Reminders or WidgetKind.Clock or WidgetKind.Calendar;

    // ---- Clock ---------------------------------------------------------------------------
    public bool ShowSeconds { get; set; }

    public bool ShowDate { get; set; } = true;

    // ---- Note ----------------------------------------------------------------------------

    /// <summary>The note shown (notes.json); created with the widget.</summary>
    public string? NoteId { get; set; }

    /// <summary>A note can show a small month calendar above its text (clicking a day writes the date into the note).</summary>
    public bool ShowCalendar { get; set; }

    // ---- Weather -------------------------------------------------------------------------
    public WeatherPlace? Place { get; set; }

    public TemperatureUnit Unit { get; set; } = TemperatureUnit.Celsius;

    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    public WidgetModel Clone() => (WidgetModel)MemberwiseClone();

    /// <summary>Default size in DIPs (scaled to the monitor when the widget is created).</summary>
    public static (int Width, int Height) DefaultSize(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock => (260, 128),
        WidgetKind.Weather => (270, 160),
        WidgetKind.Note => (260, 230),
        WidgetKind.Calendar => (320, 380),
        WidgetKind.Converter => (200, 124),
        _ => (300, 300),
    };

    public static (int Width, int Height) MinimumSize(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock => (150, 70),
        WidgetKind.Weather => (180, 110),
        WidgetKind.Note => (150, 110),
        WidgetKind.Calendar => (250, 290),
        WidgetKind.Converter => (150, 90),
        _ => (220, 160),
    };
}
