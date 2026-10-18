using System.IO;
using System.Windows.Threading;
using SimpleFences.App.Localization;
using SimpleFences.App.Views;
using SimpleFences.Core.Automation;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Shell;
using SimpleFences.Storage;

namespace SimpleFences.App.Services;

/// <summary>
/// Smart box suggestions: when a new item appears on the Desktop (download, save, installer shortcut), offers once
/// to put it into the box for its kind. Watches only the top level of the user's Desktop (no disk scan), decides
/// on this PC, never moves anything without a click, and stays silent while the user is busy (full-screen game or
/// video, presentation, Focus assist) or in Focus mode.
/// </summary>
public sealed class SuggestionService : IDisposable
{
    private static readonly TimeSpan NewItemAge = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan PlacedByAppMemory = TimeSpan.FromSeconds(30);

    private readonly AppServices _s;
    private readonly BoxCoordinator _boxes;
    private readonly Func<bool> _allowed;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _debounce;
    private readonly DocumentStore<SuggestionLog> _store;
    private readonly SuggestionLog _log;
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _placedByApp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<(string Path, string Key, string BoxId)> _queue = new();
    private FileSystemWatcher? _watcher;
    private SuggestionWindow? _window;

    /// <param name="allowed">False while suggestions must not appear (Focus mode, boxes hidden).</param>
    public SuggestionService(AppServices services, BoxCoordinator boxes, Func<bool> allowed, Dispatcher dispatcher)
    {
        _s = services;
        _boxes = boxes;
        _allowed = allowed;
        _dispatcher = dispatcher;
        _store = WidgetDataFiles.Suggestions(services.Environment.Paths);
        _log = _store.Load().Value;
        _debounce = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(2500) };
        _debounce.Tick += (_, _) => Flush();
        _boxes.ItemsPlaced += paths =>
        {
            foreach (string path in paths)
            {
                _placedByApp[path] = DateTime.UtcNow;
            }
        };
    }

    public int OfferedCount { get; private set; }

    /// <summary>Starts or stops watching, following the setting.</summary>
    public void Apply()
    {
        bool wanted = _s.Config.Settings.SmartSuggestions;
        if (wanted && _watcher is null)
        {
            string desktop = _s.Storage.DesktopPath;
            if (!Directory.Exists(desktop))
            {
                return;
            }

            _watcher = new FileSystemWatcher(desktop)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                InternalBufferSize = 16 * 1024,
            };
            _watcher.Created += (_, e) => Queue(e.FullPath);
            _watcher.Renamed += (_, e) => Queue(e.FullPath); // downloads: "x.pdf.crdownload" → "x.pdf"
            _watcher.EnableRaisingEvents = true;
            Log.Info("Smart suggestions: watching the Desktop.");
        }
        else if (!wanted && _watcher is not null)
        {
            _watcher.Dispose();
            _watcher = null;
            _window?.Close();
            Log.Info("Smart suggestions turned off.");
        }
    }

    public void Dispose()
    {
        _debounce.Stop();
        _watcher?.Dispose();
        _window?.Close();
    }

    private void Queue(string path) => _dispatcher.BeginInvoke(() =>
    {
        _pending.Add(path);
        _debounce.Stop();
        _debounce.Start(); // wait until the burst of file events is over
    });

    private void Flush()
    {
        _debounce.Stop();
        var paths = _pending.ToList();
        _pending.Clear();
        foreach (var expired in _placedByApp.Where(p => DateTime.UtcNow - p.Value > PlacedByAppMemory).Select(p => p.Key).ToList())
        {
            _placedByApp.Remove(expired);
        }

        foreach (string path in paths)
        {
            Consider(path);
        }

        ShowNext();
    }

    private void Consider(string path)
    {
        try
        {
            string name = Path.GetFileName(path);
            if (_placedByApp.ContainsKey(path) || ItemClassifier.IsIgnored(name) || !(File.Exists(path) || Directory.Exists(path)))
            {
                return;
            }

            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(_s.Storage.RootPath), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
            {
                return;
            }

            var created = File.GetCreationTimeUtc(path);
            if (DateTime.UtcNow - created > NewItemAge)
            {
                return; // an older item moved here (e.g. dragged out of a box): not "new"
            }

            bool isDirectory = (attributes & FileAttributes.Directory) != 0;
            var category = ItemClassifier.Classify(name, isDirectory, ShortcutTarget(path));
            if (CleanupPlanner.FindBox(_boxes.Targets(), category) is not { } box)
            {
                return; // no box for this kind of item: nothing to suggest
            }

            string key = SuggestionLog.Key(path, created);
            if (_log.WasOffered(key) || _queue.Any(q => q.Key == key))
            {
                return;
            }

            _queue.Enqueue((path, key, box.BoxId));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Warn($"Could not look at new Desktop item '{path}'.", ex);
        }
    }

    private void ShowNext()
    {
        if (_window is not null || _queue.Count == 0)
        {
            return;
        }

        if (!_allowed() || SystemInfo.IsUserBusy())
        {
            Log.Info($"Suggestions skipped: the user is busy or in Focus mode ({_queue.Count}).");
            _queue.Clear(); // not offered, not recorded: no pop-up during a game or a presentation
            return;
        }

        var (path, key, boxId) = _queue.Dequeue();
        if (_boxes.FindById(boxId) is not { } entry || !(File.Exists(path) || Directory.Exists(path)))
        {
            ShowNext();
            return;
        }

        _log.Add(key);
        SaveLog();
        OfferedCount++;
        string text = Loc.F("Suggestion_Text", Path.GetFileName(path), entry.Model.Name);
        if (_s.Environment.IsSandbox)
        {
            Log.Info($"Sandbox suggestion (not shown): {text}");
            ShowNext();
            return;
        }

        var window = new SuggestionWindow(text);
        window.Accepted += () =>
        {
            if (_boxes.FindById(boxId) is { } target && (File.Exists(path) || Directory.Exists(path)))
            {
                _boxes.AddSuggested(target, path);
            }
        };
        window.Closed += (_, _) =>
        {
            _window = null;
            _dispatcher.BeginInvoke(DispatcherPriority.Background, ShowNext);
        };
        _window = window;
        window.Show();
        Log.Info($"Suggestion shown for a new {Path.GetExtension(path)} item → box {boxId}.");
    }

    private void SaveLog()
    {
        try
        {
            _store.Save(_log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Suggestion record not saved.", ex);
        }
    }

    /// <summary>The program a .lnk starts, or the address of a .url (read from the file, never resolved).</summary>
    public static string? ShortcutTarget(string path)
    {
        string extension = Path.GetExtension(path);
        if (extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return ShortcutFactory.ReadTarget(path);
        }

        if (extension.Equals(".url", StringComparison.OrdinalIgnoreCase) && new FileInfo(path).Length < 64 * 1024)
        {
            return File.ReadLines(path).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))?[4..];
        }

        return null;
    }
}
