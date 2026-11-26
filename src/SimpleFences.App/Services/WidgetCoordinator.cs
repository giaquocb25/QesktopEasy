using System.Windows;
using System.Windows.Threading;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.App.Views;
using SimpleFences.Core.Calendar;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Models;
using SimpleFences.Core.Weather;
using SimpleFences.Core.Widgets;
using SimpleFences.Shell;
using SimpleFences.Shell.Interop;

namespace SimpleFences.App.Services;

public sealed record WidgetEntry(WidgetModel Model, WidgetViewModel ViewModel, WidgetWindow Window);

/// <summary>
/// Clock, weather, note and reminder widgets: their windows on the desktop layer, their data and their single
/// clock timer (next minute, or next second only when a clock shows seconds; stopped while widgets are hidden).
/// </summary>
public sealed class WidgetCoordinator : IWidgetActions, IWidgetWindowHost, IDisposable
{
    private const int CmdSeconds = NativeMenu.CustomIdBase + 1;
    private const int CmdDate = NativeMenu.CustomIdBase + 2;
    private const int CmdPlace = NativeMenu.CustomIdBase + 3;
    private const int CmdCelsius = NativeMenu.CustomIdBase + 4;
    private const int CmdFahrenheit = NativeMenu.CustomIdBase + 5;
    private const int CmdRefresh = NativeMenu.CustomIdBase + 6;
    private const int CmdNewReminder = NativeMenu.CustomIdBase + 7;
    private const int CmdRemove = NativeMenu.CustomIdBase + 8;
    private const int CmdNoteCalendar = NativeMenu.CustomIdBase + 9;
    private const int CmdCalendarToday = NativeMenu.CustomIdBase + 10;
    private const int CmdAnnouncements = NativeMenu.CustomIdBase + 11;
    private const int CmdDayNote = NativeMenu.CustomIdBase + 12;
    private const int CmdDayYearly = NativeMenu.CustomIdBase + 13;
    private const int CmdDayYearlyLunar = NativeMenu.CustomIdBase + 14;
    private const int CmdDayReminder = NativeMenu.CustomIdBase + 15;
    private const int CmdDayUnmark = NativeMenu.CustomIdBase + 16;
    private const int CmdFaithBase = NativeMenu.CustomIdBase + 200;
    private const int CmdMarkColorBase = NativeMenu.CustomIdBase + 300;
    private const int CmdColorBase = NativeMenu.CustomIdBase + 100;

    private readonly AppServices _s;
    private readonly WidgetDataService _data;
    private readonly WeatherService _weather;
    private readonly Func<IReadOnlyList<PixelRect>> _boxRects;
    private readonly List<WidgetEntry> _entries = [];
    private readonly DispatcherTimer _clockTimer;
    private EffectiveGraphics _graphics = GraphicsPolicy.Resolve(new GraphicsOptions(), SystemVisualState.Default);
    private FrostedBackdrop? _frost;
    private bool _visible = true;
    private bool _menuOpen;

    public WidgetCoordinator(AppServices services, WidgetDataService data, WeatherService weather, Func<IReadOnlyList<PixelRect>> boxRects)
    {
        _s = services;
        _data = data;
        _weather = weather;
        _boxRects = boxRects;
        _clockTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _clockTimer.Tick += (_, _) => TickClocks();
        _weather.Updated += OnWeatherUpdated;
        _data.RemindersChanged += UpdateReminderWidgets;
        _data.CalendarChanged += RefreshCalendars;
        _data.NotesReplaced += () =>
        {
            foreach (var entry in _entries.Where(e => e.ViewModel is NoteWidgetViewModel))
            {
                ((NoteWidgetViewModel)entry.ViewModel).Replace(_data.GetOrCreateNote(entry.Model.NoteId!));
            }
        };
    }

    /// <summary>Widgets were added or removed (the Settings page lists them).</summary>
    public event Action? Changed;

    /// <summary>The converter widget was clicked, or files were dropped on it.</summary>
    public event Action<IReadOnlyList<string>>? ConverterRequested;

    /// <summary>The calendar faith or announcement setting was changed from a widget menu.</summary>
    public event Action? CalendarSettingsChanged;

    public IReadOnlyList<WidgetEntry> Entries => _entries;

    private AppConfig Config => _s.Config;

    public IReadOnlyCollection<IntPtr> VisibleHandles() =>
        _entries.Where(e => e.Window.IsVisible && e.Window.Handle != IntPtr.Zero).Select(e => e.Window.Handle).ToList();

    public IReadOnlyList<PixelRect> VisibleRects() =>
        _entries.Where(e => e.Window.IsVisible).Select(e => e.Window.CurrentRect()).ToList();

    // ---- Lifetime -----------------------------------------------------------------------------

    public void LoadAll()
    {
        foreach (var model in Config.Widgets.Where(m => _entries.All(e => e.Model != m)).ToList())
        {
            AddEntry(model);
        }

        UpdateWeatherPlaces();
        UpdateReminderWidgets();
        if (_visible)
        {
            ShowAll();
        }

        ScheduleClock();
    }

    public void ReloadAll()
    {
        CloseAll();
        LoadAll();
        _s.Keeper?.Settle();
    }

    public void Dispose()
    {
        _clockTimer.Stop();
        CloseAll();
    }

    private void CloseAll()
    {
        foreach (var entry in _entries)
        {
            entry.Window.Close();
        }

        _entries.Clear();
    }

    /// <summary>Adds a widget in the first free spot (top right, not over boxes or other widgets).</summary>
    public WidgetEntry Add(WidgetKind kind)
    {
        var monitor = ScreenInfo.Primary();
        double scale = ScreenInfo.Scale(monitor.Dpi);
        var (w, h) = WidgetModel.DefaultSize(kind);
        var existing = _boxRects().Concat(VisibleRects()).ToList();
        var bounds = LayoutMath.FindFreeSpot(existing, ScreenInfo.ToPixelRect(monitor.WorkArea), ScreenInfo.ToPx(w, scale), ScreenInfo.ToPx(h, scale),
            ScreenInfo.ToPx(24, scale), ScreenInfo.ToPx(12, scale));
        var model = new WidgetModel { Kind = kind, Bounds = bounds };
        if (kind == WidgetKind.Note)
        {
            model.NoteId = WidgetModel.NewId();
        }

        if (kind == WidgetKind.Weather)
        {
            model.Place = Config.Settings.WeatherPlace;
            model.Unit = Config.Settings.TemperatureUnit;
        }

        Config.Widgets.Add(model);
        var entry = AddEntry(model);
        if (kind == WidgetKind.Weather)
        {
            UpdateWeatherPlaces();
        }

        if (kind == WidgetKind.Reminders)
        {
            UpdateReminderWidgets();
        }

        if (!Config.Settings.BoxesVisible)
        {
            Config.Settings.BoxesVisible = true; // a new widget must be seen: show boxes and widgets again
        }

        SetVisible(true);
        ScheduleClock();
        _s.Saver.Request();
        Log.Info($"Widget added: {kind} {model.Id} at {bounds}.");
        Changed?.Invoke();
        return entry;
    }

    /// <summary>Removes a widget; a note that still has text is only removed after the user agrees.</summary>
    public bool Remove(WidgetEntry entry, Window? owner = null)
    {
        if (entry.ViewModel is NoteWidgetViewModel { IsEmpty: false }
            && !MessageDialog.Confirm(Loc.T("Note_DeleteTitle"), Loc.T("Note_DeleteMessage"), Loc.T("Note_DeleteConfirm"), danger: true, owner: owner))
        {
            return false;
        }

        if (entry.Model.Kind == WidgetKind.Note && entry.Model.NoteId is { } noteId)
        {
            _data.DeleteNote(noteId);
        }

        entry.Window.Close();
        _entries.Remove(entry);
        Config.Widgets.Remove(entry.Model);
        UpdateWeatherPlaces();
        ScheduleClock();
        _s.Saver.Request();
        Log.Info($"Widget removed: {entry.Model.Kind} {entry.Model.Id}.");
        Changed?.Invoke();
        return true;
    }

    private WidgetEntry AddEntry(WidgetModel model)
    {
        WidgetViewModel vm = model.Kind switch
        {
            WidgetKind.Clock => new ClockWidgetViewModel(model) { SecondsAllowed = !_laptop },
            WidgetKind.Weather => new WeatherWidgetViewModel(model),
            WidgetKind.Note => new NoteWidgetViewModel(model, _data.GetOrCreateNote(model.NoteId ??= WidgetModel.NewId()), this),
            WidgetKind.Calendar => new CalendarWidgetViewModel(model, () => _data.Calendar, () => Config.Settings.CalendarFaith),
            WidgetKind.Converter => new ConverterWidgetViewModel(model, this),
            _ => new RemindersWidgetViewModel(model, this),
        };
        if (vm is NoteWidgetViewModel noteVm && model.ShowCalendar)
        {
            noteVm.SetCalendar(NewNoteCalendar());
        }

        var window = new WidgetWindow(vm, this, _graphics);
        window.Initialize();
        var entry = new WidgetEntry(model, vm, window);
        _entries.Add(entry);
        vm.ApplyStyle(Config.DefaultStyle, _s.Accent, _graphics, _frost);
        Position(entry);
        if (vm is WeatherWidgetViewModel weather && model.Place is { } place)
        {
            weather.Update(_weather.Status(place));
        }

        return entry;
    }

    // ---- Visibility, style, position -------------------------------------------------------------

    /// <summary>Widgets follow "hide all boxes" (and Focus mode); hidden widgets cost nothing (no clock, no weather).</summary>
    public void SetVisible(bool visible)
    {
        _visible = visible;
        if (visible)
        {
            ShowAll();
        }
        else
        {
            foreach (var entry in _entries)
            {
                entry.Window.Hide();
            }
        }

        _weather.SetPaused(!visible);
        ScheduleClock();
    }

    private void ShowAll()
    {
        foreach (var entry in _entries)
        {
            bool show = !entry.Model.IsHidden && (!_focus || WidgetModel.StaysInFocusMode(entry.Model.Kind));
            if (show && !entry.Window.IsVisible)
            {
                entry.Window.Show();
            }
            else if (!show && entry.Window.IsVisible)
            {
                entry.Window.Hide();
            }
        }

        _s.Keeper?.Settle();
    }

    private bool _focus;
    private bool _laptop;

    /// <summary>Focus mode: only notes, reminders and clocks stay on the Desktop.</summary>
    public void SetFocus(bool focus)
    {
        _focus = focus;
        if (_visible)
        {
            ShowAll();
        }
    }

    /// <summary>Laptop mode: clocks update once a minute (no seconds).</summary>
    public void SetLaptopMode(bool laptop)
    {
        _laptop = laptop;
        foreach (var clock in _entries.Select(e => e.ViewModel).OfType<ClockWidgetViewModel>())
        {
            clock.SecondsAllowed = !laptop;
        }

        ScheduleClock();
    }

    public void SetHidden(WidgetEntry entry, bool hidden)
    {
        entry.Model.IsHidden = hidden;
        if (_visible)
        {
            ShowAll();
        }

        _s.Saver.Request();
    }

    public void ApplyGraphics(EffectiveGraphics graphics, FrostedBackdrop? frost)
    {
        bool newWindows = _entries.Count > 0 && graphics.Layered != _graphics.Layered;
        _graphics = graphics;
        _frost = frost;
        if (newWindows)
        {
            ReloadAll();
        }
        else
        {
            ApplyAllStyles();
        }
    }

    public void ApplyAllStyles()
    {
        foreach (var entry in _entries)
        {
            entry.ViewModel.ApplyStyle(Config.DefaultStyle, _s.Accent, _graphics, _frost);
            entry.ViewModel.UpdateFrost(entry.Window.CurrentRect());
            if (entry.ViewModel is ClockWidgetViewModel clock)
            {
                clock.Update(DateTime.Now); // language or Windows time format may have changed
            }
            else if (entry.ViewModel is WeatherWidgetViewModel weather && entry.Model.Place is { } place)
            {
                weather.Update(_weather.Status(place));
            }
        }

        UpdateReminderWidgets();
    }

    public void RepositionAll()
    {
        foreach (var entry in _entries.Where(e => !e.Window.IsInteracting))
        {
            Position(entry);
        }
    }

    private void Position(WidgetEntry entry)
    {
        var display = LayoutMath.EnsureVisible(entry.Model.Bounds, ScreenInfo.WorkAreas(), (int)(32 * entry.Window.Scale), (int)(48 * entry.Window.Scale));
        entry.Window.ApplyBounds(display);
    }

    // ---- Clock ------------------------------------------------------------------------------------

    private void ScheduleClock()
    {
        _clockTimer.Stop();
        var clocks = _entries.Where(e => e.ViewModel is ClockWidgetViewModel).ToList();
        if (!_visible || clocks.Count == 0)
        {
            return;
        }

        var now = DateTime.Now;
        bool seconds = !_laptop && clocks.Any(c => c.Model.ShowSeconds);
        var next = seconds ? now.AddTicks(TimeSpan.TicksPerSecond - now.Ticks % TimeSpan.TicksPerSecond) : new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddMinutes(1);
        _clockTimer.Interval = next - now + TimeSpan.FromMilliseconds(15);
        _clockTimer.Start();
    }

    private void TickClocks()
    {
        var now = DateTime.Now;
        foreach (var clock in _entries.Select(e => e.ViewModel).OfType<ClockWidgetViewModel>())
        {
            clock.Update(now);
        }

        if (now.Minute == 0 && now.Second < 2)
        {
            // Hourly: the weather widget moves to the next forecast hour from the cached data (no request).
            foreach (var entry in _entries.Where(e => e.ViewModel is WeatherWidgetViewModel && e.Model.Place is not null))
            {
                ((WeatherWidgetViewModel)entry.ViewModel).Update(_weather.Status(entry.Model.Place!));
            }
        }

        ScheduleClock();
    }

    /// <summary>Clock changed by Windows (time zone, sync) or after sleep.</summary>
    public void TimeChanged()
    {
        TickClocks();
        UpdateReminderWidgets();
    }

    // ---- Weather ------------------------------------------------------------------------------------

    private void UpdateWeatherPlaces() =>
        _weather.SetPlaces(_entries.Where(e => e.Model.Kind == WidgetKind.Weather && e.Model.Place is not null).Select(e => e.Model.Place!));

    private void OnWeatherUpdated(string key)
    {
        foreach (var entry in _entries.Where(e => e.Model.Place is { } p && WeatherService.Key(p) == key))
        {
            ((WeatherWidgetViewModel)entry.ViewModel).Update(_weather.Status(entry.Model.Place!));
        }
    }

    /// <summary>Settings: the default place/unit changed; applied to every weather widget.</summary>
    public void ApplyWeatherSettings()
    {
        foreach (var entry in _entries.Where(e => e.Model.Kind == WidgetKind.Weather))
        {
            entry.Model.Place = Config.Settings.WeatherPlace;
            entry.Model.Unit = Config.Settings.TemperatureUnit;
        }

        UpdateWeatherPlaces();
        foreach (var entry in _entries.Where(e => e.ViewModel is WeatherWidgetViewModel))
        {
            ((WeatherWidgetViewModel)entry.ViewModel).Update(entry.Model.Place is { } place ? _weather.Status(place) : new WeatherStatus(null, null, false, false));
        }

        _s.Saver.Request();
    }

    // ---- Calendar -----------------------------------------------------------------------------------------

    private MonthCalendarViewModel NewNoteCalendar() =>
        new(() => _data.Calendar, () => Config.Settings.CalendarFaith) { ShowDetails = false };

    /// <summary>Marks, faith or the date changed: every calendar (widget or inside a note) is redrawn.</summary>
    public void RefreshCalendars()
    {
        foreach (var vm in _entries.Select(e => e.ViewModel))
        {
            if (vm is CalendarWidgetViewModel calendar)
            {
                calendar.Calendar.Refresh();
            }
            else if (vm is NoteWidgetViewModel { Calendar: { } noteCalendar })
            {
                noteCalendar.Refresh();
            }
        }
    }

    public void ShowDayMenu(WidgetViewModel widget, CalendarDayViewModel day, POINT screenPoint)
    {
        if (_menuOpen)
        {
            return;
        }

        var date = day.Date;
        var calendar = _data.Calendar;
        var own = calendar.Marks.FirstOrDefault(m => m.Date == DayMark.Key(date));
        var shown = calendar.MarksFor(date).FirstOrDefault();
        bool lunar = Holidays.ShowsLunar(Config.Settings.CalendarFaith);
        string header = date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)
            + (lunar ? "  ·  " + Loc.F("Calendar_LunarShort", day.Info.Lunar.Day, day.Info.Lunar.Month) : string.Empty);
        var items = new List<MenuEntry>
        {
            MenuEntry.Item(CmdDayNote - 100, header, enabled: false),
            MenuEntry.Separator,
            MenuEntry.Submenu(Loc.T("Calendar_Mark"), DayMark.Palette
                .Select((p, i) => MenuEntry.Item(CmdMarkColorBase + i, Loc.T("MarkColor_" + p.Name), isChecked: shown?.Color == p.Name)).ToList()),
            MenuEntry.Item(CmdDayNote, Loc.T(shown is null ? "Calendar_AddNote" : "Calendar_EditNote")),
            MenuEntry.Item(CmdDayYearly, Loc.T("Calendar_Yearly"), enabled: own is not null, isChecked: own?.Yearly == true),
        };
        if (lunar)
        {
            items.Add(MenuEntry.Item(CmdDayYearlyLunar, Loc.T("Calendar_YearlyLunar"), enabled: own is not null, isChecked: own?.YearlyLunar == true));
        }

        items.Add(MenuEntry.Separator);
        items.Add(MenuEntry.Item(CmdDayReminder, Loc.T("Calendar_AddReminder")));
        if (shown is not null)
        {
            items.Add(MenuEntry.Item(CmdDayUnmark, Loc.T("Calendar_Unmark")));
        }

        _menuOpen = true;
        int cmd;
        try
        {
            cmd = NativeMenu.Show(_s.Messages, items, screenPoint);
        }
        finally
        {
            _menuOpen = false;
        }

        switch (cmd)
        {
            case >= CmdMarkColorBase when cmd - CmdMarkColorBase < DayMark.Palette.Count:
                if (shown is not null && own is null)
                {
                    shown.Color = DayMark.Palette[cmd - CmdMarkColorBase].Name; // recolour the yearly mark it comes from
                }
                else
                {
                    calendar.SetMark(date, DayMark.Palette[cmd - CmdMarkColorBase].Name);
                }

                break;
            case CmdDayNote:
                string? note = TextInputDialog.Ask(Loc.T("Calendar_NoteTitle"), header, (shown ?? own)?.Note ?? string.Empty, DayMark.MaxNoteLength);
                if (note is null)
                {
                    return;
                }

                if (shown is not null && own is null)
                {
                    shown.Note = note;
                }
                else
                {
                    calendar.SetMark(date, own?.Color ?? DayMark.Palette[0].Name, note);
                }

                break;
            case CmdDayYearly when own is not null:
                own.Yearly = !own.Yearly;
                own.YearlyLunar = false;
                break;
            case CmdDayYearlyLunar when own is not null:
                own.YearlyLunar = !own.YearlyLunar;
                own.Yearly = false;
                break;
            case CmdDayReminder:
                AddReminderOn(date, shown?.Note ?? string.Empty);
                return;
            case CmdDayUnmark:
                calendar.RemoveMarks(date);
                break;
            default:
                return;
        }

        _data.CalendarEdited();
    }

    /// <summary>A reminder for a day picked on the calendar (the user chooses the time and how early to be reminded).</summary>
    public void AddReminderOn(DateOnly date, string text)
    {
        var editor = new ReminderEditorWindow(text, date.ToDateTime(TimeOnly.MinValue), Config.Settings.DefaultReminderLeadMinutes);
        if (editor.ShowDialog() == true)
        {
            AddReminder(editor.ResultText, editor.ResultTime, editor.ResultRepeat, editor.ResultLead);
        }
    }

    public void OpenConverter(IReadOnlyList<string> files) => ConverterRequested?.Invoke(files);

    // ---- Notes and reminders (IWidgetActions) ---------------------------------------------------------

    public void NoteEdited(NoteWidgetViewModel note) => _data.NoteChanged(note.Note);

    public void AddReminder(string text, DateTimeOffset dueAt, ReminderRepeat repeat) => AddReminder(text, dueAt, repeat, 0);

    public void AddReminder(string text, DateTimeOffset dueAt, ReminderRepeat repeat, int leadMinutes)
    {
        _data.Reminders.Reminders.Add(new ReminderModel
        {
            Text = text,
            DueAt = dueAt,
            Repeat = repeat,
            LeadMinutes = leadMinutes,
            MonthDay = repeat == ReminderRepeat.Monthly ? dueAt.AddMinutes(leadMinutes).ToLocalTime().Day : 0,
        });
        _data.RemindersEdited();
        Log.Info($"Reminder added for {dueAt:yyyy-MM-dd HH:mm} ({repeat}, {leadMinutes} min early).");
    }

    public void AddReminderWithCustomTime(string text)
    {
        var editor = new ReminderEditorWindow(text, null, Config.Settings.DefaultReminderLeadMinutes);
        if (editor.ShowDialog() == true)
        {
            AddReminder(editor.ResultText, editor.ResultTime, editor.ResultRepeat, editor.ResultLead);
        }
    }

    public void CompleteReminder(string id)
    {
        if (_data.Reminders.Reminders.FirstOrDefault(r => r.Id == id) is { } reminder)
        {
            if (reminder.Repeat == ReminderRepeat.None)
            {
                _data.Reminders.Reminders.Remove(reminder);
            }
            else
            {
                reminder.DueAt = ReminderSchedule.NextDue(reminder); // done for this time: skip to the next one
            }

            _data.RemindersEdited();
        }
    }

    public void DismissReminder(string id)
    {
        ReminderSchedule.Dismiss(_data.Reminders.Reminders, id);
        _data.RemindersEdited();
    }

    private void UpdateReminderWidgets()
    {
        foreach (var vm in _entries.Select(e => e.ViewModel).OfType<RemindersWidgetViewModel>())
        {
            vm.Update(_data.Reminders.Reminders);
        }
    }

    // ---- Window host ------------------------------------------------------------------------------------

    public SnapContext GetSnapContext(WidgetViewModel widget, double scale)
    {
        var settings = Config.Settings;
        var options = new SnapOptions(
            settings.SnapToGrid, ScreenInfo.ToPx(settings.GridSize, scale),
            settings.SnapToEdges, ScreenInfo.ToPx(settings.SnapDistance, scale),
            ScreenInfo.ToPx(8, scale));
        var others = _boxRects().Concat(_entries.Where(e => e.ViewModel != widget && e.Window.IsVisible).Select(e => e.Window.CurrentRect())).ToList();
        var (minW, minH) = WidgetModel.MinimumSize(widget.Kind);
        return new SnapContext(options, others, ScreenInfo.WorkAreas(), ScreenInfo.ToPx(minW, scale), ScreenInfo.ToPx(minH, scale));
    }

    public void WidgetMoved(WidgetViewModel widget, PixelRect rect) => Store(widget, rect);

    public void WidgetResized(WidgetViewModel widget, PixelRect rect) => Store(widget, rect);

    public void ShowWidgetMenu(WidgetViewModel widget, POINT screenPoint)
    {
        if (_menuOpen || _entries.FirstOrDefault(e => e.ViewModel == widget) is not { } entry)
        {
            return;
        }

        var model = entry.Model;
        var items = new List<MenuEntry>();
        switch (model.Kind)
        {
            case WidgetKind.Clock:
                items.Add(MenuEntry.Item(CmdSeconds, Loc.T("Widget_ShowSeconds"), isChecked: model.ShowSeconds));
                items.Add(MenuEntry.Item(CmdDate, Loc.T("Widget_ShowDate"), isChecked: model.ShowDate));
                break;
            case WidgetKind.Weather:
                items.Add(MenuEntry.Item(CmdPlace, Loc.T("Widget_ChangePlace")));
                items.Add(MenuEntry.Item(CmdCelsius, "°C", isChecked: model.Unit == TemperatureUnit.Celsius));
                items.Add(MenuEntry.Item(CmdFahrenheit, "°F", isChecked: model.Unit == TemperatureUnit.Fahrenheit));
                items.Add(MenuEntry.Item(CmdRefresh, Loc.T("Widget_RefreshWeather"), enabled: model.Place is not null));
                break;
            case WidgetKind.Note when widget is NoteWidgetViewModel note:
                items.Add(MenuEntry.Submenu(Loc.T("Widget_NoteColor"), NoteModel.Palette
                    .Select((p, i) => MenuEntry.Item(CmdColorBase + i, Loc.T("NoteColor_" + p.Name), isChecked: note.Note.Color == p.Name)).ToList()));
                items.Add(MenuEntry.Item(CmdNoteCalendar, Loc.T("Widget_NoteCalendar"), isChecked: model.ShowCalendar));
                break;
            case WidgetKind.Calendar:
                items.Add(MenuEntry.Item(CmdCalendarToday, Loc.T("Calendar_Today")));
                items.Add(MenuEntry.Item(CmdNewReminder, Loc.T("Widget_NewReminder")));
                items.Add(MenuEntry.Submenu(Loc.T("Calendar_FaithMenu"), Enum.GetValues<Faith>()
                    .Select(f => MenuEntry.Item(CmdFaithBase + (int)f, Loc.T("Calendar_Faith_" + f), isChecked: Config.Settings.CalendarFaith == f)).ToList()));
                items.Add(MenuEntry.Item(CmdAnnouncements, Loc.T("Calendar_Announcements"), isChecked: Config.Settings.CalendarAnnouncements));
                break;
            case WidgetKind.Converter:
                items.Add(MenuEntry.Item(CmdCalendarToday, Loc.T("Converter_Open")));
                break;
            case WidgetKind.Reminders:
                items.Add(MenuEntry.Item(CmdNewReminder, Loc.T("Widget_NewReminder")));
                break;
        }

        items.Add(MenuEntry.Separator);
        items.Add(MenuEntry.Item(CmdRemove, Loc.T("Widget_Remove")));

        _menuOpen = true;
        int cmd;
        try
        {
            cmd = NativeMenu.Show(_s.Messages, items, screenPoint);
        }
        finally
        {
            _menuOpen = false;
        }

        switch (cmd)
        {
            case CmdSeconds:
                model.ShowSeconds = !model.ShowSeconds;
                ((ClockWidgetViewModel)widget).OptionsChanged();
                ScheduleClock();
                break;
            case CmdDate:
                model.ShowDate = !model.ShowDate;
                ((ClockWidgetViewModel)widget).OptionsChanged();
                break;
            case CmdPlace:
                var picker = new PlacePickerWindow(model.Place);
                if (picker.ShowDialog() == true && picker.Result is { } place)
                {
                    model.Place = place;
                    UpdateWeatherPlaces();
                    ((WeatherWidgetViewModel)widget).Update(_weather.Status(place));
                }

                break;
            case CmdCelsius or CmdFahrenheit:
                model.Unit = cmd == CmdCelsius ? TemperatureUnit.Celsius : TemperatureUnit.Fahrenheit;
                ((WeatherWidgetViewModel)widget).Update(model.Place is { } p ? _weather.Status(p) : new WeatherStatus(null, null, false, false));
                break;
            case CmdRefresh when model.Place is { } refreshPlace:
                _weather.RefreshNow(refreshPlace);
                break;
            case CmdNewReminder when widget is CalendarWidgetViewModel newCal:
                AddReminderOn(newCal.Calendar.SelectedDate, string.Empty);
                break;
            case CmdNewReminder:
                AddReminderWithCustomTime(string.Empty);
                break;
            case CmdNoteCalendar when widget is NoteWidgetViewModel noteWithCalendar:
                model.ShowCalendar = !model.ShowCalendar;
                noteWithCalendar.SetCalendar(model.ShowCalendar ? NewNoteCalendar() : null);
                break;
            case CmdCalendarToday when widget is CalendarWidgetViewModel todayCal:
                todayCal.Calendar.TodayCommand.Execute(null);
                return;
            case CmdCalendarToday when widget is ConverterWidgetViewModel:
                OpenConverter([]);
                return;
            case >= CmdFaithBase and < CmdFaithBase + 20 when Enum.IsDefined((Faith)(cmd - CmdFaithBase)):
                Config.Settings.CalendarFaith = (Faith)(cmd - CmdFaithBase);
                RefreshCalendars();
                CalendarSettingsChanged?.Invoke();
                break;
            case CmdAnnouncements:
                Config.Settings.CalendarAnnouncements = !Config.Settings.CalendarAnnouncements;
                CalendarSettingsChanged?.Invoke();
                break;
            case CmdRemove:
                Remove(entry);
                return;
            case >= CmdColorBase when cmd - CmdColorBase < NoteModel.Palette.Count && widget is NoteWidgetViewModel note:
                note.Note.Color = NoteModel.Palette[cmd - CmdColorBase].Name;
                note.ApplyNoteColor();
                _data.NoteChanged(note.Note);
                break;
            default:
                return;
        }

        _s.Saver.Request();
    }

    private void Store(WidgetViewModel widget, PixelRect rect)
    {
        if (_entries.FirstOrDefault(e => e.ViewModel == widget) is { } entry)
        {
            entry.Model.Bounds = rect;
            _s.Saver.Request();
        }
    }
}
