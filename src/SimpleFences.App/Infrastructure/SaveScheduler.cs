using System.IO;
using System.Windows.Threading;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.App.Infrastructure;

/// <summary>Debounced, crash-safe saving of the configuration (UI thread).</summary>
public sealed class SaveScheduler
{
    private readonly ConfigStore _store;
    private readonly Func<AppConfig> _config;
    private readonly DispatcherTimer _timer;
    private bool _warnedReadOnly;

    public SaveScheduler(ConfigStore store, Func<AppConfig> config)
    {
        _store = store;
        _config = config;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) };
        _timer.Tick += (_, _) => Flush();
    }

    public bool IsPending => _timer.IsEnabled;

    public event Action<Exception>? SaveFailed;

    public void Request()
    {
        _timer.Stop();
        _timer.Start();
    }

    public void Flush()
    {
        _timer.Stop();
        if (_store.IsReadOnly)
        {
            if (!_warnedReadOnly)
            {
                _warnedReadOnly = true;
                Log.Warn("Configuration is from a newer version; changes are not saved.");
            }

            return;
        }

        try
        {
            _store.Save(_config());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving the configuration failed.", ex);
            SaveFailed?.Invoke(ex);
        }
    }
}
