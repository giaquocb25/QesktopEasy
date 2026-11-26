using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using SimpleFences.Core.Calendar;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Widgets;
using SimpleFences.Storage;

namespace SimpleFences.App.Services;

/// <summary>
/// Notes and reminders, kept in memory and saved shortly after each change (atomic write, previous version
/// kept as .bak). A damaged file is set aside, never overwritten.
/// </summary>
public sealed class WidgetDataService : IDisposable
{
    private readonly DocumentStore<NotesDocument> _notesStore;
    private readonly DocumentStore<RemindersDocument> _remindersStore;
    private readonly DocumentStore<CalendarDocument> _calendarStore;
    private readonly DispatcherTimer _saveTimer;
    private bool _notesDirty;
    private bool _remindersDirty;
    private bool _calendarDirty;

    public WidgetDataService(AppPaths paths, Dispatcher dispatcher)
    {
        _notesStore = WidgetDataFiles.Notes(paths);
        _remindersStore = WidgetDataFiles.Reminders(paths);
        _calendarStore = WidgetDataFiles.Calendar(paths);

        var notes = _notesStore.Load();
        Notes = notes.Value;
        LogFixes("notes", Notes.Normalize());
        var reminders = _remindersStore.Load();
        Reminders = reminders.Value;
        LogFixes("reminders", Reminders.Normalize());
        var calendar = _calendarStore.Load();
        Calendar = calendar.Value;
        LogFixes("calendar", Calendar.Normalize());
        Recovered = notes.Recovered || reminders.Recovered || calendar.Recovered;
        if (Recovered)
        {
            Log.Warn("A notes/reminders file could not be read; it was set aside and the backup was used.");
        }

        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(800) };
        _saveTimer.Tick += (_, _) => Flush();
    }

    public NotesDocument Notes { get; private set; }

    public RemindersDocument Reminders { get; private set; }

    /// <summary>Days marked on the calendar.</summary>
    public CalendarDocument Calendar { get; private set; }

    /// <summary>Calendar marks were added, changed or replaced.</summary>
    public event Action? CalendarChanged;

    /// <summary>Call after changing <see cref="Calendar"/>.</summary>
    public void CalendarEdited(bool notify = true)
    {
        _calendarDirty = true;
        ScheduleSave();
        if (notify)
        {
            CalendarChanged?.Invoke();
        }
    }

    /// <summary>A file was damaged at startup and its backup was used (the user is told once).</summary>
    public bool Recovered { get; }

    /// <summary>Reminders were added, removed, fired or replaced.</summary>
    public event Action? RemindersChanged;

    /// <summary>Notes were replaced (import).</summary>
    public event Action? NotesReplaced;

    public NoteModel GetOrCreateNote(string id)
    {
        if (Notes.Notes.FirstOrDefault(n => n.Id == id) is { } note)
        {
            return note;
        }

        note = new NoteModel { Id = id };
        Notes.Notes.Add(note);
        NoteChanged(note);
        return note;
    }

    public void NoteChanged(NoteModel note)
    {
        note.UpdatedAt = DateTimeOffset.Now;
        _notesDirty = true;
        ScheduleSave();
    }

    public void DeleteNote(string id)
    {
        if (Notes.Notes.RemoveAll(n => n.Id == id) > 0)
        {
            _notesDirty = true;
            ScheduleSave();
        }
    }

    /// <summary>Call after changing <see cref="Reminders"/>.</summary>
    public void RemindersEdited()
    {
        _remindersDirty = true;
        ScheduleSave();
        RemindersChanged?.Invoke();
    }

    public void Flush()
    {
        _saveTimer.Stop();
        if (_notesDirty)
        {
            _notesDirty = !TrySave(() => _notesStore.Save(Notes), "notes");
        }

        if (_remindersDirty)
        {
            _remindersDirty = !TrySave(() => _remindersStore.Save(Reminders), "reminders");
        }

        if (_calendarDirty)
        {
            _calendarDirty = !TrySave(() => _calendarStore.Save(Calendar), "calendar");
        }
    }

    /// <summary>Parts of a backup package.</summary>
    public Dictionary<string, string> ExportParts() => new(StringComparer.Ordinal)
    {
        [WidgetDataFiles.NotesEntry] = _notesStore.Serialize(Notes),
        [WidgetDataFiles.RemindersEntry] = _remindersStore.Serialize(Reminders),
        [WidgetDataFiles.CalendarEntry] = _calendarStore.Serialize(Calendar),
    };

    /// <summary>Replaces notes/reminders with the ones from a backup (the current files stay as .bak).</summary>
    /// <returns>Number of documents replaced.</returns>
    public int ImportParts(IReadOnlyDictionary<string, string> parts)
    {
        int replaced = 0;
        try
        {
            if (parts.TryGetValue(WidgetDataFiles.NotesEntry, out string? notes))
            {
                var document = _notesStore.Deserialize(notes);
                document.Normalize();
                Notes = document;
                _notesDirty = true;
                replaced++;
                NotesReplaced?.Invoke();
            }

            if (parts.TryGetValue(WidgetDataFiles.RemindersEntry, out string? reminders))
            {
                var document = _remindersStore.Deserialize(reminders);
                document.Normalize();
                Reminders = document;
                _remindersDirty = true;
                replaced++;
                RemindersChanged?.Invoke();
            }

            if (parts.TryGetValue(WidgetDataFiles.CalendarEntry, out string? calendar))
            {
                var document = _calendarStore.Deserialize(calendar);
                document.Normalize();
                Calendar = document;
                _calendarDirty = true;
                replaced++;
                CalendarChanged?.Invoke();
            }
        }
        catch (JsonException ex)
        {
            Log.Warn("Notes/reminders in the backup could not be read; kept the current ones.", ex);
        }

        Flush();
        return replaced;
    }

    public void Dispose() => Flush();

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private static bool TrySave(Action save, string what)
    {
        try
        {
            save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not save {what}; will retry on the next change.", ex);
            return false;
        }
    }

    private static void LogFixes(string what, IReadOnlyList<string> fixes)
    {
        if (fixes.Count > 0)
        {
            Log.Warn($"{what} repaired: {string.Join(", ", fixes)}.");
        }
    }
}
