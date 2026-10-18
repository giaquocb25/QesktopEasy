using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.App.Views;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Updates;

namespace SimpleFences.App.Services;

public enum UpdateCheckResult
{
    UpToDate,
    Available,
    Failed,
    NotConfigured,
}

/// <summary>
/// Checks GitHub Releases for a new version every 2 weeks (only the release information is downloaded). A new version is
/// announced with a notification; nothing is downloaded or installed until the user clicks "Update now". The package
/// is accepted only when its SHA-256 matches the release's SHA256SUMS.txt, then the new version installs itself over
/// this one (same per-user installer, user data kept).
/// </summary>
public sealed class UpdateService : IDisposable
{
    /// <summary>"owner/repository" on GitHub whose Releases are the update server. Empty = update check turned off.</summary>
    public const string Repository = "giaquocb25/QesktopEasy";

    private const string TempPrefix = "QesktopEasy-update-";
    private const long MaxPackageBytes = 600L * 1024 * 1024;

    private readonly AppServices _s;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _firstCheck;
    private HttpClient? _http;
    private DateTimeOffset _notBefore = DateTimeOffset.MinValue;
    private bool _checking;
    private UpdateWindow? _window;

    public UpdateService(AppServices s, Dispatcher dispatcher)
    {
        _s = s;
        // Cheap: once every 6 hours the app only looks at a date; the network is used every 14 days.
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromHours(6) };
        _timer.Tick += (_, _) => CheckIfDue();
        _firstCheck = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(Random.Shared.Next(90, 240)) };
        _firstCheck.Tick += (_, _) =>
        {
            _firstCheck.Stop(); // not during startup: a few minutes later
            CheckIfDue();
        };
    }

    public event Action? StateChanged;

    public static Version Current => typeof(UpdateService).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    public static bool IsConfigured => UpdateCheck.IsValidRepository(Repository);

    /// <summary>A newer release found by the last check (null when up to date or not checked).</summary>
    public ReleaseInfo? Available { get; private set; }

    public void Start()
    {
        CleanOldDownloads();
        if (IsConfigured)
        {
            _timer.Start();
            _firstCheck.Start();
        }
    }

    /// <summary>After resume from sleep: the 2-week check may have become due.</summary>
    public void Resumed() => CheckIfDue();

    public string StatusText()
    {
        if (!IsConfigured)
        {
            return Loc.T("Update_NotConfigured");
        }

        if (Available is { } release)
        {
            return Loc.F("Update_StatusAvailable", UpdateCheck.Format(release.Version));
        }

        return _s.Config.Settings.LastUpdateCheck is { } last
            ? Loc.F("Update_StatusLast", UpdateCheck.Format(Current), last.LocalDateTime)
            : Loc.F("Update_StatusNever", UpdateCheck.Format(Current));
    }

    private void CheckIfDue()
    {
        var settings = _s.Config.Settings;
        if (!IsConfigured || !settings.CheckForUpdates || _checking || DateTimeOffset.Now < _notBefore
            || !UpdateCheck.IsDue(settings.LastUpdateCheck, DateTimeOffset.Now))
        {
            return;
        }

        _ = CheckAsync(manual: false);
    }

    /// <summary>Asks GitHub for the latest release. A manual check also offers a version the user skipped earlier.</summary>
    public async Task<UpdateCheckResult> CheckAsync(bool manual)
    {
        if (!IsConfigured)
        {
            return UpdateCheckResult.NotConfigured;
        }

        if (_checking)
        {
            return UpdateCheckResult.Failed;
        }

        _checking = true;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, UpdateCheck.LatestReleaseApiUrl(Repository));
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await Http().SendAsync(request, cts.Token);
            var settings = _s.Config.Settings;
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                // No release published yet: nothing to offer.
                settings.LastUpdateCheck = DateTimeOffset.Now;
                _s.Saver.Request();
                Available = null;
                Log.Info("Update check: no release published yet.");
                return UpdateCheckResult.UpToDate;
            }

            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync(cts.Token);
            var release = UpdateCheck.ParseRelease(json);
            settings.LastUpdateCheck = DateTimeOffset.Now;
            _s.Saver.Request();
            if (release is null || release.Version <= Current)
            {
                Available = null;
                Log.Info($"Update check: up to date ({UpdateCheck.Format(Current)}).");
                return UpdateCheckResult.UpToDate;
            }

            bool offer = UpdateCheck.ShouldOffer(release, Current, manual ? null : settings.SkippedUpdateVersion);
            Available = offer ? release : null;
            Log.Info($"Update check: {UpdateCheck.Format(release.Version)} available{(offer ? string.Empty : " (skipped by the user)")}.");
            if (offer && !manual)
            {
                _s.Tray?.ShowNotification(Loc.T("Update_NotificationTitle"), Loc.F("Update_NotificationText", UpdateCheck.Format(release.Version)),
                    onClick: () => ShowWindow(null));
            }

            return offer ? UpdateCheckResult.Available : UpdateCheckResult.UpToDate;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _notBefore = DateTimeOffset.Now + UpdateCheck.RetryAfterFailure; // offline or GitHub unavailable: try tomorrow
            Log.Warn("Update check failed.", ex);
            return UpdateCheckResult.Failed;
        }
        finally
        {
            _checking = false;
            StateChanged?.Invoke();
        }
    }

    /// <summary>The window with the release notes and Update / Skip / Later.</summary>
    public void ShowWindow(Window? owner)
    {
        if (Available is not { } release)
        {
            return;
        }

        if (_window is { IsVisible: true } open)
        {
            open.Activate();
            return;
        }

        bool canInstall = Setup.IsInstalled && UpdateCheck.PickPackage(release, IsFrameworkDependent) is not null
            && release.Assets.Any(a => a.Name == UpdateCheck.ChecksumsAssetName);
        var window = new UpdateWindow(release, Current, canInstall) { Owner = owner };
        window.InstallRequested = (progress, token) => DownloadAndInstallAsync(release, progress, token);
        window.SkipRequested += () =>
        {
            _s.Config.Settings.SkippedUpdateVersion = UpdateCheck.Format(release.Version);
            _s.Saver.Request();
            Available = null;
            StateChanged?.Invoke();
        };
        window.OpenPageRequested += () => OpenReleasePage(release);
        window.Closed += (_, _) => _window = null;
        _window = window;
        window.Show();
        window.Activate(); // asked for by the user (notification, tray or Settings)
    }

    private static bool IsFrameworkDependent => File.Exists(Path.Combine(AppContext.BaseDirectory, "QesktopEasy.dll"));

    /// <summary>Downloads, verifies and starts the new version's installer. Returns an error message, or null when started.</summary>
    private async Task<string?> DownloadAndInstallAsync(ReleaseInfo release, IProgress<double> progress, CancellationToken token)
    {
        var package = UpdateCheck.PickPackage(release, IsFrameworkDependent);
        var sums = release.Assets.FirstOrDefault(a => a.Name == UpdateCheck.ChecksumsAssetName);
        if (package is null || sums is null
            || !UpdateCheck.IsTrustedDownload(package.DownloadUrl, Repository) || !UpdateCheck.IsTrustedDownload(sums.DownloadUrl, Repository)
            || package.Size > MaxPackageBytes)
        {
            return Loc.T("Update_NoPackage");
        }

        string folder = Path.Combine(Path.GetTempPath(), $"{TempPrefix}{UpdateCheck.Format(release.Version)}-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            string checksums = await Http().GetStringAsync(sums.DownloadUrl, cts.Token);
            if (UpdateCheck.ExpectedHash(checksums, package.Name) is not { } expected)
            {
                return Loc.T("Update_NoPackage");
            }

            string zip = Path.Combine(folder, package.Name);
            string actual = await DownloadAsync(package, zip, progress, token);
            if (actual != expected)
            {
                Log.Warn($"Update package rejected: SHA-256 {actual} does not match {expected}.");
                return Loc.T("Update_BadChecksum");
            }

            string extracted = Path.Combine(folder, "package");
            ZipFile.ExtractToDirectory(zip, extracted); // throws on entries that would land outside the folder
            string? exe = Directory.EnumerateFiles(extracted, "QesktopEasy.exe", SearchOption.AllDirectories)
                .FirstOrDefault(f => File.Exists(Path.Combine(Path.GetDirectoryName(f)!, Setup.ManifestName)));
            if (exe is null)
            {
                return Loc.T("Update_NoPackage");
            }

            Log.Info($"Update {UpdateCheck.Format(release.Version)} verified (SHA-256 {actual}); starting its installer.");
            // The new version installs itself: it asks this copy to quit, replaces the program files and starts again.
            Process.Start(new ProcessStartInfo(exe, "--install --quiet") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
            return null;
        }
        catch (OperationCanceledException)
        {
            return Loc.T("Update_Cancelled");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException
            or System.ComponentModel.Win32Exception)
        {
            Log.Warn("Update download failed.", ex);
            return Loc.F("Update_Failed", ex.Message);
        }
    }

    private async Task<string> DownloadAsync(ReleaseAsset asset, string path, IProgress<double> progress, CancellationToken token)
    {
        using var response = await Http().GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? asset.Size;
        if (total > MaxPackageBytes)
        {
            throw new IOException("The update package is too large.");
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var source = await response.Content.ReadAsStreamAsync(token);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var buffer = new byte[1 << 16];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, token)) > 0)
        {
            done += read;
            if (done > MaxPackageBytes)
            {
                throw new IOException("The update package is too large.");
            }

            hash.AppendData(buffer, 0, read);
            await file.WriteAsync(buffer.AsMemory(0, read), token);
            if (total > 0)
            {
                progress.Report(Math.Min(1.0, done / (double)total));
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void OpenReleasePage(ReleaseInfo release)
    {
        string page = UpdateCheck.IsTrustedPage(release.PageUrl, Repository) ? release.PageUrl : $"https://github.com/{Repository}/releases/latest";
        try
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Warn("Cannot open the release page.", ex);
        }
    }

    /// <summary>Downloads of earlier updates (the installer cannot delete the folder it runs from).</summary>
    private static void CleanOldDownloads()
    {
        try
        {
            foreach (string dir in Directory.EnumerateDirectories(Path.GetTempPath(), TempPrefix + "*"))
            {
                if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddHours(-1))
                {
                    Directory.Delete(dir, recursive: true); // our own temporary folder
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Old update downloads could not be removed.", ex);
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
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan }; // each call has its own cancellation
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"QesktopEasy/{UpdateCheck.Format(Current)}");
        return _http;
    }

    public void Dispose()
    {
        _timer.Stop();
        _firstCheck.Stop();
        _window?.Close();
        _http?.Dispose();
    }
}
