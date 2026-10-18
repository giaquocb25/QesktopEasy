using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleFences.Shell;

namespace SimpleFences.App.Infrastructure;

/// <summary>
/// LRU cache of frozen icon bitmaps keyed by path, timestamp and pixel size. UI-thread only.
/// Icons are produced on the shell icon thread, so the UI never waits for icon handlers.
/// </summary>
public sealed class IconCache : IDisposable
{
    private const int Capacity = 600;
    private readonly ShellIconProvider _provider = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Entry> _lru = new();
    private BitmapSource? _linkOverlay;
    private bool _linkOverlayRequested;

    public event Action? LinkOverlayReady;

    public BitmapSource? LinkOverlay => _linkOverlay;

    public async Task<(ImageSource? Image, string? DisplayName)> GetAsync(string path, DateTime lastWriteUtc, int sizePx, bool thumbnails)
    {
        string key = $"{path}|{lastWriteUtc.Ticks}|{sizePx}|{(thumbnails ? 1 : 0)}";
        if (_map.TryGetValue(key, out var node))
        {
            _lru.Remove(node);
            _lru.AddFirst(node);
            return (node.Value.Image, node.Value.DisplayName);
        }

        var visual = await _provider.GetAsync(path, sizePx, thumbnails);
        if (visual is null)
        {
            return (null, null);
        }

        var image = visual.Icon is { } px ? ToBitmap(px) : null;
        if (!_map.ContainsKey(key))
        {
            var added = _lru.AddFirst(new Entry(key, image, visual.DisplayName));
            _map[key] = added;
            while (_map.Count > Capacity && _lru.Last is { } last)
            {
                _map.Remove(last.Value.Key);
                _lru.RemoveLast();
            }
        }

        return (image, visual.DisplayName);
    }

    /// <summary>Starts loading the shortcut arrow once; <see cref="LinkOverlayReady"/> fires when it is available.</summary>
    public async void EnsureLinkOverlay()
    {
        if (_linkOverlayRequested)
        {
            return;
        }

        _linkOverlayRequested = true;
        var visual = await _provider.GetLinkOverlayAsync();
        if (visual?.Icon is { } px)
        {
            _linkOverlay = ToBitmap(px);
            LinkOverlayReady?.Invoke();
        }
    }

    public void Clear()
    {
        _map.Clear();
        _lru.Clear();
    }

    public void Dispose()
    {
        Clear();
        _provider.Dispose();
    }

    public static BitmapSource ToBitmap(IconPixels px)
    {
        var bitmap = BitmapSource.Create(px.Width, px.Height, 96, 96, PixelFormats.Pbgra32, null, px.Bgra, px.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private sealed record Entry(string Key, ImageSource? Image, string? DisplayName);
}
