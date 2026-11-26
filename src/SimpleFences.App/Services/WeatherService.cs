using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Windows.Threading;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Weather;
using SimpleFences.Core.Widgets;
using SimpleFences.Storage;

namespace SimpleFences.App.Services;

/// <summary>State of one place, for the widget's status line.</summary>
public sealed record WeatherStatus(WeatherNow? Now, DateTimeOffset? FetchedAt, bool Failed, bool Fetching);

/// <summary>
/// Forecasts from MET Norway for the places shown by weather widgets. Follows MET's terms: identifying
/// User-Agent, local cache, no request before the "Expires" time, If-Modified-Since, gzip, rounded coordinates,
/// random offset so requests do not all happen on the hour. Only the rounded coordinates of the chosen place
/// are sent. Nothing is requested while no weather widget exists.
/// </summary>
public sealed class WeatherService : IDisposable
{
    /// <summary>
    /// MET asks for the application name and a way to contact the developer (website or e-mail): the project's
    /// public GitHub page (issues there reach the developer).
    /// </summary>
    public const string ContactInfo = "https://github.com/" + UpdateService.Repository;

    private static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan FirstRetry = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxRetry = TimeSpan.FromHours(2);

    private readonly Dispatcher _dispatcher;
    private readonly DocumentStore<WeatherCacheFile> _cacheStore;
    private readonly WeatherCacheFile _cache;
    private readonly Dictionary<string, PlaceState> _places = new(StringComparer.Ordinal);
    private readonly Random _random = new();
    private HttpClient? _http;
    private bool _watchingNetwork;
    private bool _paused;
    private bool _disposed;

    public WeatherService(AppPaths paths, Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _cacheStore = WidgetDataFiles.WeatherCache(paths);
        _cache = _cacheStore.Load().Value;
    }

    /// <summary>Raised on the UI thread when a place has new data or a new status (argument: <see cref="Key"/>).</summary>
    public event Action<string>? Updated;

    /// <summary>Requests are made only for tracked places, and only while not paused.</summary>
    public int RequestCount { get; private set; }

    public static string Key(WeatherPlace place) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(place.Latitude, 2):0.##},{Math.Round(place.Longitude, 2):0.##}");

    /// <summary>The places currently shown; others are forgotten (their timers stop).</summary>
    public void SetPlaces(IEnumerable<WeatherPlace> places)
    {
        var wanted = places.GroupBy(Key).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var key in _places.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
        {
            _places[key].Timer.Stop();
            _places.Remove(key);
        }

        foreach (var (key, place) in wanted)
        {
            if (_places.ContainsKey(key))
            {
                continue;
            }

            var state = new PlaceState(place, new DispatcherTimer(DispatcherPriority.Background, _dispatcher));
            state.Timer.Tick += (_, _) =>
            {
                state.Timer.Stop();
                _ = FetchAsync(key);
            };
            _places[key] = state;
            ScheduleFromCache(key);
        }

        WatchNetwork(_places.Count > 0 && !_disposed);
    }

    /// <summary>
    /// "Back online" only matters while a weather widget is shown. Watching the network loads the socket and
    /// network-information code and keeps a wait running, so without weather widgets the app does not do it.
    /// </summary>
    private void WatchNetwork(bool watch)
    {
        if (watch == _watchingNetwork)
        {
            return;
        }

        _watchingNetwork = watch;
        if (watch)
        {
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
        }
        else
        {
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        }
    }

    /// <summary>Time between forecast requests for one place: 30 minutes, 90 in Laptop mode (never before MET's "Expires").</summary>
    private TimeSpan RefreshInterval => _slow ? MinInterval * 3 : MinInterval;

    private bool _slow;

    /// <summary>Laptop mode: fewer requests (90 minutes apart).</summary>
    public void SetSlowMode(bool slow)
    {
        if (_slow == slow)
        {
            return;
        }

        _slow = slow;
        foreach (var key in _places.Keys)
        {
            ScheduleFromCache(key);
        }
    }

    /// <summary>Paused while widgets are hidden (hidden boxes and widgets).</summary>
    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }

        _paused = paused;
        foreach (var key in _places.Keys)
        {
            if (paused)
            {
                _places[key].Timer.Stop();
            }
            else
            {
                ScheduleFromCache(key);
            }
        }
    }

    public WeatherStatus Status(WeatherPlace place)
    {
        string key = Key(place);
        var entry = _cache.Entries.FirstOrDefault(e => e.Key == key);
        WeatherNow? now = null;
        if (entry is not null)
        {
            try
            {
                now = MetForecast.Parse(entry.Body, DateTimeOffset.Now);
            }
            catch (FormatException ex)
            {
                Log.Warn($"Cached forecast for {key} unreadable.", ex);
            }
        }

        _places.TryGetValue(key, out var state);
        return new WeatherStatus(now, entry?.FetchedAt, state?.Failures > 0, state?.Fetching == true);
    }

    /// <summary>"Update now": asks MET only if the cached forecast has expired (their terms); otherwise just redraws.</summary>
    public void RefreshNow(WeatherPlace place)
    {
        string key = Key(place);
        var entry = _cache.Entries.FirstOrDefault(e => e.Key == key);
        if (entry?.Expires is { } expires && expires > DateTimeOffset.Now)
        {
            Updated?.Invoke(key);
            return;
        }

        if (_places.TryGetValue(key, out var state))
        {
            state.Failures = 0;
            state.Timer.Stop();
            _ = FetchAsync(key);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        WatchNetwork(false);
        foreach (var state in _places.Values)
        {
            state.Timer.Stop();
        }

        _http?.Dispose();
    }

    private void ScheduleFromCache(string key)
    {
        if (_paused || !_places.TryGetValue(key, out var state))
        {
            return;
        }

        var entry = _cache.Entries.FirstOrDefault(e => e.Key == key);
        var now = DateTimeOffset.Now;
        if (entry is null)
        {
            Schedule(state, TimeSpan.Zero, maxOffsetSeconds: 5); // nothing to show yet: ask (almost) right away
            return;
        }

        Schedule(state, Later(entry.Expires ?? now, entry.FetchedAt + RefreshInterval) - now);
    }

    private void Schedule(PlaceState state, TimeSpan wait, int maxOffsetSeconds = 300)
    {
        state.Timer.Stop();
        if (_paused || _disposed)
        {
            return;
        }

        // A random offset spreads the regular refreshes (MET asks not to fetch "on the hour").
        var offset = TimeSpan.FromSeconds(_random.Next(1, Math.Max(2, maxOffsetSeconds)));
        state.Timer.Interval = (wait < TimeSpan.Zero ? TimeSpan.Zero : wait) + offset;
        state.Timer.Start();
    }

    private async Task FetchAsync(string key)
    {
        if (_paused || _disposed || !_places.TryGetValue(key, out var state) || state.Fetching)
        {
            return;
        }

        state.Fetching = true;
        Updated?.Invoke(key);
        var entry = _cache.Entries.FirstOrDefault(e => e.Key == key);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, MetForecast.RequestUri(state.Place));
            if (entry?.LastModified is { } lastModified && DateTimeOffset.TryParse(lastModified, CultureInfo.InvariantCulture, DateTimeStyles.None, out var since))
            {
                request.Headers.IfModifiedSince = since;
            }

            RequestCount++;
            using var response = await Http().SendAsync(request, HttpCompletionOption.ResponseContentRead);
            var now = DateTimeOffset.Now;
            if (response.StatusCode == HttpStatusCode.NotModified && entry is not null)
            {
                entry.Expires = response.Content.Headers.Expires ?? now + MinInterval;
                entry.FetchedAt = now;
            }
            else if (response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.NonAuthoritativeInformation)
                {
                    Log.Warn("MET Norway reports this API version as deprecated (HTTP 203).");
                }

                string body = await response.Content.ReadAsStringAsync();
                MetForecast.Parse(body, now); // only cache what can be read
                entry ??= AddEntry(key);
                entry.Body = body;
                entry.LastModified = response.Content.Headers.LastModified?.ToString("R", CultureInfo.InvariantCulture);
                entry.Expires = response.Content.Headers.Expires ?? now + MinInterval;
                entry.FetchedAt = now;
            }
            else
            {
                throw new HttpRequestException($"HTTP {(int)response.StatusCode}", null, response.StatusCode);
            }

            state.Failures = 0;
            SaveCache();
            Log.Info($"Weather updated for {key}; next after {entry!.Expires?.ToLocalTime():HH:mm}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or IOException)
        {
            state.Failures++;
            Log.Warn($"Weather request for {key} failed ({state.Failures}x): {ex.Message}");
        }
        finally
        {
            state.Fetching = false;
        }

        if (_disposed || !_places.ContainsKey(key))
        {
            return;
        }

        if (state.Failures > 0)
        {
            var retry = TimeSpan.FromTicks(Math.Min(MaxRetry.Ticks, FirstRetry.Ticks * (1L << Math.Min(state.Failures - 1, 6))));
            Schedule(state, retry);
        }
        else
        {
            ScheduleFromCache(key);
        }

        Updated?.Invoke(key);
    }

    private WeatherCacheEntry AddEntry(string key)
    {
        var entry = new WeatherCacheEntry { Key = key };
        _cache.Entries.Add(entry);
        return entry;
    }

    private void SaveCache()
    {
        // Keep only places still in use (plus a few recent ones), so the file stays small.
        _cache.Entries = _cache.Entries.OrderByDescending(e => _places.ContainsKey(e.Key)).ThenByDescending(e => e.FetchedAt).Take(8).ToList();
        try
        {
            _cacheStore.Save(_cache);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Weather cache not saved.", ex);
        }
    }

    private HttpClient Http()
    {
        if (_http is not null)
        {
            return _http;
        }

        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        string version = typeof(WeatherService).Assembly.GetName().Version?.ToString(3) ?? "1.0";
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(ContactInfo.Length > 0 ? $"QesktopEasy/{version} ({ContactInfo})" : $"QesktopEasy/{version}");
        return _http;
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (!e.IsAvailable)
        {
            return;
        }

        _dispatcher.BeginInvoke(() =>
        {
            foreach (var state in _places.Values.Where(s => s.Failures > 0))
            {
                Schedule(state, TimeSpan.FromSeconds(10)); // back online: try again soon (still with the random offset)
            }
        });
    }

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private sealed class PlaceState(WeatherPlace place, DispatcherTimer timer)
    {
        public WeatherPlace Place { get; } = place;

        public DispatcherTimer Timer { get; } = timer;

        public int Failures { get; set; }

        public bool Fetching { get; set; }
    }
}
