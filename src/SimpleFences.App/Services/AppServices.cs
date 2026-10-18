using System.IO;
using System.Windows.Media;
using SimpleFences.App.Infrastructure;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Models;
using SimpleFences.Shell;
using SimpleFences.Storage;

namespace SimpleFences.App.Services;

/// <summary>Where the app keeps data and which Desktop it manages (real, or a sandbox for testing).</summary>
public sealed class AppEnvironment
{
    /// <summary>
    /// Developer/test mode: point data and the "Desktop" at a private folder and never touch the registry,
    /// so the app can be exercised without changing the real Desktop.
    /// </summary>
    public const string SandboxVariable = "QESKTOP_SANDBOX";


    private AppEnvironment(AppPaths paths, string desktopPath, string? publicDesktopPath, bool isSandbox)
    {
        Paths = paths;
        DesktopPath = desktopPath;
        PublicDesktopPath = publicDesktopPath;
        IsSandbox = isSandbox;
    }

    public AppPaths Paths { get; }

    public string DesktopPath { get; }

    public string? PublicDesktopPath { get; }

    public bool IsSandbox { get; }

    /// <summary>A sandbox run must never touch the real instance, data or registry.</summary>
    public static bool SandboxRequested => SandboxRoot() is not null;

    /// <summary>Data in &lt;root&gt;\data, Desktop in &lt;root&gt;\Desktop, no Public Desktop.</summary>
    internal static AppEnvironment ForSandbox(string sandboxRoot)
    {
        string root = Path.GetFullPath(sandboxRoot);
        string desktop = Directory.CreateDirectory(Path.Combine(root, "Desktop")).FullName;
        return new AppEnvironment(new AppPaths(Path.Combine(root, "data")), desktop, null, isSandbox: true);
    }

    /// <summary>The sandbox folder of a test run, or null for a normal run.</summary>
    public static string? SandboxRoot()
    {
        string? sandbox = Environment.GetEnvironmentVariable(SandboxVariable);
        return string.IsNullOrWhiteSpace(sandbox) ? null : sandbox;
    }

    public static AppEnvironment Detect()
    {
        string? sandbox = SandboxRoot();
        if (sandbox is not null)
        {
            return ForSandbox(sandbox);
        }

        return new AppEnvironment(
            AppPaths.Default(),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            isSandbox: false);
    }
}

/// <summary>Shared services for the running application (composition root output).</summary>
public sealed class AppServices
{
    public required AppEnvironment Environment { get; init; }

    public required ConfigStore Store { get; init; }

    public required AppConfig Config { get; init; }

    public required BoxStorage Storage { get; init; }

    public required FileTransferService Transfers { get; init; }

    public required IMoveJournal Journal { get; init; }

    /// <summary>One-UAC-prompt attribute changes for Public Desktop items.</summary>
    public required IElevatedAttributeEditor Elevated { get; init; }

    public required SnapshotStore Snapshots { get; init; }

    public required SaveScheduler Saver { get; init; }

    public required IconCache Icons { get; init; }

    public required MessageWindow Messages { get; init; }

    public required string ExePath { get; init; }

    public DesktopLayerKeeper? Keeper { get; set; }

    public TrayIcon? Tray { get; set; }

    public Color Accent { get; set; }

    public bool IsPublicDesktopItem(string path) =>
        Environment.PublicDesktopPath is { } p
        && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(p), StringComparison.OrdinalIgnoreCase);
}
