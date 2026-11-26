using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.App.Services;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Models;
using SimpleFences.Core.Weather;
using SimpleFences.Core.Widgets;

namespace SimpleFences.App.ViewModels;

/// <summary>What the widgets ask of the application (implemented by the widget coordinator).</summary>
public interface IWidgetActions
{
    void NoteEdited(NoteWidgetViewModel note);

    void AddReminder(string text, DateTimeOffset dueAt, ReminderRepeat repeat);

    void AddReminderWithCustomTime(string text);

    void CompleteReminder(string id);

    void DismissReminder(string id);

    /// <summary>Opens the file converter, optionally with files dropped on its widget.</summary>
    void OpenConverter(IReadOnlyList<string> files);
}

/// <summary>A one-click launcher for the file converter; files dropped on it open the converter with them.</summary>
public sealed partial class ConverterWidgetViewModel : WidgetViewModel
{
    private readonly IWidgetActions _actions;

    public ConverterWidgetViewModel(WidgetModel model, IWidgetActions actions)
        : base(model)
    {
        _actions = actions;
    }

    public void Drop(IReadOnlyList<string> files) => _actions.OpenConverter(files);

    [RelayCommand]
    private void Open() => _actions.OpenConverter([]);
}

/// <summary>Common look of a widget: the same colours and effects as the boxes.</summary>
public abstract partial class WidgetViewModel : ObservableObject
{
    private FrostedBackdrop? _frost;

    protected WidgetViewModel(WidgetModel model)
    {
        Model = model;
    }

    public WidgetModel Model { get; }

    public WidgetKind Kind => Model.Kind;

    public Brush Background { get; private set; } = Brushes.Transparent;

    public Brush BorderBrush { get; private set; } = Brushes.Transparent;

    public Thickness BorderThickness { get; private set; }

    public CornerRadius CornerRadius { get; private set; }

    public Brush TextBrush { get; private set; } = Brushes.White;

    public Brush SubtleTextBrush { get; private set; } = Brushes.Gray;

    public Brush HoverBrush { get; private set; } = Brushes.Transparent;

    public Brush AccentBrush { get; private set; } = Brushes.DodgerBlue;

    public Brush WarningBrush { get; private set; } = Brushes.OrangeRed;

    public ImageBrush? FrostBrush { get; private set; }

    public bool ShowFrost => FrostBrush is not null;

    public EffectiveGraphics Graphics { get; private set; } = GraphicsPolicy.Resolve(new GraphicsOptions(), SystemVisualState.Default);

    public virtual void ApplyStyle(BoxStyle style, Color accent, EffectiveGraphics graphics, FrostedBackdrop? frost)
    {
        Graphics = graphics;
        _frost = frost;
        var text = ThemeInfo.ParseColor(style.TextColor);
        double opacity = graphics.Surface == BoxSurface.Solid ? 1 : Math.Max(style.BackgroundOpacity, 1 / 255.0);
        Background = ThemeInfo.Brush(ThemeInfo.ParseColor(style.BackgroundColor, opacity));
        FrostBrush = graphics.Surface == BoxSurface.Frosted && frost is { IsAvailable: true } && UsesFrost
            ? new ImageBrush(frost.Image) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, Viewbox = new Rect(0, 0, 1, 1) }
            : null;
        BorderBrush = ThemeInfo.Brush(ThemeInfo.ParseColor(style.BorderColor, style.BorderOpacity));
        BorderThickness = new Thickness(style.BorderThickness);
        CornerRadius = new CornerRadius(style.CornerRadius);
        SetTextColors(text, accent);
        OnPropertyChanged(string.Empty);
    }

    public void UpdateFrost(PixelRect screenRect)
    {
        if (FrostBrush is not null && _frost is { IsAvailable: true } frost)
        {
            FrostBrush.Viewbox = frost.ViewboxFor(screenRect);
        }
    }

    /// <summary>Notes have their own paper colour, without the wallpaper behind.</summary>
    protected virtual bool UsesFrost => true;

    protected void SetBackground(Brush background) => Background = background;

    protected void SetTextColors(Color text, Color accent)
    {
        bool lightText = Luminance(text) > 0.5;
        TextBrush = ThemeInfo.Brush(text);
        SubtleTextBrush = ThemeInfo.Brush(text with { A = 0xB0 });
        HoverBrush = ThemeInfo.Brush(lightText ? Color.FromArgb(0x24, 255, 255, 255) : Color.FromArgb(0x16, 0, 0, 0));
        AccentBrush = ThemeInfo.Brush(lightText ? Mix(accent, Colors.White, 0.35) : accent);
        WarningBrush = ThemeInfo.Brush(lightText ? Color.FromRgb(0xFF, 0x9F, 0x80) : Color.FromRgb(0xC4, 0x2B, 0x1C));
    }

    protected static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}

public sealed partial class ClockWidgetViewModel : WidgetViewModel
{
    [ObservableProperty]
    private string _timeText = string.Empty;

    [ObservableProperty]
    private string _secondsText = string.Empty;

    [ObservableProperty]
    private string _dateText = string.Empty;

    public ClockWidgetViewModel(WidgetModel model)
        : base(model)
    {
        Update(DateTime.Now);
    }

    public bool ShowDate => Model.ShowDate;

    public bool ShowSeconds => Model.ShowSeconds && _secondsAllowed;

    private bool _secondsAllowed = true;

    /// <summary>False in Laptop mode: the clock then changes once a minute.</summary>
    public bool SecondsAllowed
    {
        get => _secondsAllowed;
        set
        {
            _secondsAllowed = value;
            OptionsChanged();
        }
    }

    /// <summary>Uses the time format chosen in Windows (24-hour or AM/PM).</summary>
    public void Update(DateTime now)
    {
        TimeText = now.ToString("t", CultureInfo.CurrentCulture);
        SecondsText = ShowSeconds ? now.ToString("ss", CultureInfo.InvariantCulture) : string.Empty;
        string date = now.ToString(Loc.T("Clock_DateFormat"), Loc.Culture);
        DateText = date.Length > 0 ? char.ToUpper(date[0], Loc.Culture) + date[1..] : date;
    }

    public void OptionsChanged()
    {
        Update(DateTime.Now);
        OnPropertyChanged(nameof(ShowDate));
        OnPropertyChanged(nameof(ShowSeconds));
    }
}

public sealed partial class WeatherWidgetViewModel : WidgetViewModel
{
    [ObservableProperty]
    private string _temperatureText = "–";

    [ObservableProperty]
    private string _conditionText = string.Empty;

    [ObservableProperty]
    private string _rangeText = string.Empty;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private WeatherCondition _condition;

    [ObservableProperty]
    private bool _isNight;

    public WeatherWidgetViewModel(WidgetModel model)
        : base(model)
    {
        _statusText = model.Place is null ? Loc.T("Weather_NoPlace") : Loc.T("Weather_Loading");
    }

    public string PlaceName => Model.Place?.Name ?? Loc.T("Weather_NoPlaceShort");

    public string Attribution => Loc.F("Weather_Attribution", MetForecast.Attribution);

    public void Update(WeatherStatus status)
    {
        OnPropertyChanged(nameof(PlaceName));
        if (Model.Place is null)
        {
            TemperatureText = "–";
            ConditionText = string.Empty;
            RangeText = string.Empty;
            StatusText = Loc.T("Weather_NoPlace");
            Condition = WeatherCondition.Unknown;
            return;
        }

        if (status.Now is { } now)
        {
            TemperatureText = Format(now.Temperature) + "°";
            ConditionText = Loc.T("Weather_" + now.Condition);
            Condition = now.Condition;
            IsNight = now.IsNight;
            RangeText = now.High is { } high && now.Low is { } low ? Loc.F("Weather_Range", Format(high) + "°", Format(low) + "°") : string.Empty;
        }

        StatusText = status switch
        {
            { Fetching: true, Now: null } => Loc.T("Weather_Loading"),
            { Failed: true, FetchedAt: { } at } => Loc.F("Weather_Offline", at.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)),
            { Failed: true } => Loc.T("Weather_Unavailable"),
            { FetchedAt: { } at } => Loc.F("Weather_Updated", at.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)),
            _ => Loc.T("Weather_Loading"),
        };
    }

    private string Format(double celsius) => Math.Round(MetForecast.Convert(celsius, Model.Unit)).ToString("0", CultureInfo.CurrentCulture);
}

public sealed partial class NoteWidgetViewModel : WidgetViewModel
{
    private readonly IWidgetActions _actions;
    private Color _accent;

    public NoteWidgetViewModel(WidgetModel model, NoteModel note, IWidgetActions actions)
        : base(model)
    {
        Note = note;
        _actions = actions;
    }

    public NoteModel Note { get; private set; }

    /// <summary>The small month calendar above the text (null when the note does not show one).</summary>
    public MonthCalendarViewModel? Calendar { get; private set; }

    public bool ShowCalendar => Calendar is not null;

    public void SetCalendar(MonthCalendarViewModel? calendar)
    {
        if (Calendar is not null)
        {
            Calendar.DayClicked -= InsertDay;
        }

        Calendar = calendar;
        if (calendar is not null)
        {
            calendar.DayClicked += InsertDay;
        }

        OnPropertyChanged(nameof(Calendar));
        OnPropertyChanged(nameof(ShowCalendar));
    }

    /// <summary>Clicking a day in the note's calendar starts a line for that day at the end of the note.</summary>
    private void InsertDay(CalendarDayViewModel day)
    {
        string line = MonthCalendarViewModel.NoteLine(day, Calendar?.ShowLunar == true);
        string text = Note.Text;
        if (text.Contains(line, StringComparison.Ordinal))
        {
            return;
        }

        Text = text.Length == 0 || text.EndsWith('\n') ? text + line : text + "\r\n" + line;
    }

    public string Text
    {
        get => Note.Text;
        set
        {
            string text = value.Length > NoteModel.MaxLength ? value[..NoteModel.MaxLength] : value;
            if (text == Note.Text)
            {
                return;
            }

            Note.Text = text;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsEmpty));
            _actions.NoteEdited(this);
        }
    }

    public bool IsEmpty => Note.Text.Length == 0;

    public string Placeholder => Loc.T("Note_Placeholder");

    protected override bool UsesFrost => false;

    public override void ApplyStyle(BoxStyle style, Color accent, EffectiveGraphics graphics, FrostedBackdrop? frost)
    {
        _accent = accent;
        base.ApplyStyle(style, accent, graphics, frost);
        ApplyNoteColor();
    }

    public void Replace(NoteModel note)
    {
        Note = note;
        ApplyNoteColor();
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(IsEmpty));
    }

    public void ApplyNoteColor()
    {
        var paper = ThemeInfo.ParseColor(NoteModel.ColorValue(Note.Color), Graphics.Surface == BoxSurface.Solid ? 1 : 0.96);
        SetBackground(ThemeInfo.Brush(paper));
        SetTextColors(Luminance(paper) > 0.5 ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF2, 0xF2, 0xF2), _accent);
        OnPropertyChanged(string.Empty);
    }
}

public sealed class ReminderItemViewModel
{
    public ReminderItemViewModel(ReminderModel reminder)
    {
        Id = reminder.Id;
        Text = reminder.Text;
        IsMissed = reminder.MissedAt is not null;
        var when = (reminder.MissedAt?.AddMinutes(reminder.LeadMinutes) ?? reminder.EventAt).ToLocalTime();
        string time = when.ToString("t", CultureInfo.CurrentCulture);
        string day = when.Date == DateTime.Today ? Loc.T("Reminder_Today")
            : when.Date == DateTime.Today.AddDays(1) ? Loc.T("Reminder_Tomorrow")
            : when.ToString("dd/MM", CultureInfo.InvariantCulture);
        WhenText = IsMissed ? Loc.F("Reminder_MissedAt", time, day) : $"{time} · {day}";
        if (reminder.Repeat != ReminderRepeat.None)
        {
            WhenText += " · " + Loc.T("Repeat_" + reminder.Repeat);
        }

        if (reminder.LeadMinutes > 0 && !IsMissed)
        {
            WhenText += " · 🔔 " + Views.ReminderEditorWindow.LeadLabel(reminder.LeadMinutes);
        }
    }

    public string Id { get; }

    public string Text { get; }

    public string WhenText { get; }

    public bool IsMissed { get; }
}

public sealed partial class RemindersWidgetViewModel : WidgetViewModel
{
    private readonly IWidgetActions _actions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd))]
    private string _newText = string.Empty;

    public RemindersWidgetViewModel(WidgetModel model, IWidgetActions actions)
        : base(model)
    {
        _actions = actions;
    }

    public ObservableCollection<ReminderItemViewModel> Items { get; } = [];

    public bool CanAdd => !string.IsNullOrWhiteSpace(NewText);

    public bool IsEmpty => Items.Count == 0;

    public string Placeholder => Loc.T("Reminder_Placeholder");

    public void Update(IEnumerable<ReminderModel> reminders)
    {
        Items.Clear();
        foreach (var reminder in ReminderSchedule.ForDisplay(reminders))
        {
            Items.Add(new ReminderItemViewModel(reminder));
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>"15m", "1h", "evening", "tomorrow" or "custom".</summary>
    [RelayCommand]
    private void Add(string choice)
    {
        string text = NewText.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (text.Length > ReminderModel.MaxTextLength)
        {
            text = text[..ReminderModel.MaxTextLength];
        }

        if (choice == "custom")
        {
            _actions.AddReminderWithCustomTime(text);
        }
        else
        {
            _actions.AddReminder(text, ReminderSchedule.QuickTime(choice, DateTimeOffset.Now), ReminderRepeat.None);
        }

        NewText = string.Empty;
    }

    [RelayCommand]
    private void Complete(string id) => _actions.CompleteReminder(id);

    [RelayCommand]
    private void Dismiss(string id) => _actions.DismissReminder(id);
}
