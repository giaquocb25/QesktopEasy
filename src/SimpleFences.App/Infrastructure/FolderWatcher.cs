using System.IO;
using System.Windows.Threading;
using SimpleFences.Core.Diagnostics;

namespace SimpleFences.App.Infrastructure;

/// <summary>
/// Watches the box storage root (no polling) and reports which box folders changed, debounced,
/// on the UI thread. Changes made by Explorer, other programs or SimpleFences itself all arrive here.
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    private const int DebounceMs = 250;
    private readonly string _root;
    private readonly Dispatcher _dispatcher;
    private readonly Timer _debounce;
    private readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private FileSystemWatcher? _watcher;
    private bool _everything;
    private bool _disposed;

    public FolderWatcher(string root, Dispatcher dispatcher)
    {
        _root = root;
        _dispatcher = dispatcher;
        _debounce = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        Start();
    }

    /// <summary>Folder names (direct children of the root) whose content changed.</summary>
    public event Action<IReadOnlyCollection<string>>? FoldersChanged;

    /// <summary>The watcher lost events or restarted: refresh everything.</summary>
    public event Action? EverythingChanged;

    public void Dispose()
    {
        _disposed = true;
        _debounce.Dispose();
        _watcher?.Dispose();
        _watcher = null;
    }

    private void Start()
    {
        try
        {
            Directory.CreateDirectory(_root);
            var watcher = new FileSystemWatcher(_root)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Attributes,
            };
            watcher.Created += OnChanged;
            watcher.Deleted += OnChanged;
            watcher.Changed += OnChanged;
            watcher.Renamed += OnRenamed;
            watcher.Error += OnError;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Log.Error($"Cannot watch '{_root}'. Box contents will only refresh when SimpleFences changes them.", ex);
        }
    }

    private void OnChanged(object sender, FileSystemEventArgs e) => Mark(e.FullPath);

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        Mark(e.OldFullPath);
        Mark(e.FullPath);
    }

    private void OnError(object sender, ErrorEventArgs e)
    {
        Log.Warn("File watcher overflow or failure; refreshing all boxes.", e.GetException());
        lock (_gate)
        {
            _everything = true;
        }

        if (!Directory.Exists(_root) && !_disposed)
        {
            // The storage root was removed from outside; recreate it and the watcher.
            _dispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                {
                    return;
                }

                _watcher?.Dispose();
                Start();
            });
        }

        _debounce.Change(DebounceMs, Timeout.Infinite);
    }

    private void Mark(string fullPath)
    {
        string relative = Path.GetRelativePath(_root, fullPath);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            return;
        }

        string first = relative.Split(Path.DirectorySeparatorChar, 2)[0];
        lock (_gate)
        {
            _dirty.Add(first);
        }

        _debounce.Change(DebounceMs, Timeout.Infinite);
    }

    private void Flush()
    {
        string[] folders;
        bool everything;
        lock (_gate)
        {
            folders = _dirty.ToArray();
            everything = _everything;
            _dirty.Clear();
            _everything = false;
        }

        if (_disposed)
        {
            return;
        }

        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (everything)
            {
                EverythingChanged?.Invoke();
            }
            else if (folders.Length > 0)
            {
                FoldersChanged?.Invoke(folders);
            }
        });
    }
}
