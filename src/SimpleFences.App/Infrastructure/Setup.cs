using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using SimpleFences.App.Localization;
using SimpleFences.App.Services;
using SimpleFences.App.Views;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Install;
using SimpleFences.Core.Models;
using SimpleFences.Shell;
using SimpleFences.Storage;

namespace SimpleFences.App.Infrastructure;

/// <summary>Outcome of putting the Desktop back the way it was before Qesktop Easy.</summary>
internal sealed record DesktopRestoreReport(int Restored, int Failed, bool HadData)
{
    public static DesktopRestoreReport Nothing { get; } = new(0, 0, false);
}

/// <summary>
/// Per-user install and uninstall (<c>QesktopEasy.exe --install</c> / <c>--uninstall</c>): no administrator rights,
/// nothing outside the user's profile and HKCU. Uninstalling first puts the Desktop back (box items moved back, hidden
/// icons shown again) and never deletes the user's files; Qesktop Easy's own data is deleted only when asked.
/// </summary>
internal static class Setup
{
    public const string ManifestName = "app-files.txt";

    public static InstallLayout Layout() => AppEnvironment.SandboxRoot() is { } sandbox
        ? InstallLayout.ForSandbox(Path.GetFullPath(sandbox))
        : InstallLayout.ForUser(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs));

    public static string Version => typeof(Setup).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>The running copy is the installed one.</summary>
    public static bool IsInstalled => Layout().IsInstalledCopy(Environment.ProcessPath);

    /// <summary>Questions and messages in the language the user chose in Qesktop Easy (Vietnamese when there is no data yet).</summary>
    public static void UseConfiguredLanguage()
    {
        try
        {
            var env = AppEnvironment.Detect();
            if (File.Exists(env.Paths.ConfigFile))
            {
                Loc.SetLanguage(new ConfigStore(env.Paths).Load().Config.Settings.Language);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Default language.
        }
    }

    // ---- Install -------------------------------------------------------------------------

    public static int Install(CommandLineOptions options)
    {
        var layout = Layout();
        string source = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        bool inPlace = InstallLayout.SamePath(source, layout.InstallDirectory);
        IReadOnlyList<string>? files = inPlace ? [] : ReadManifest(source);
        if (files is null)
        {
            Tell(options, Loc.T("Setup_NotPackaged"));
            return 3;
        }

        if (!options.Quiet && MessageDialog.Ask(Loc.T("Setup_InstallTitle"), Loc.F("Setup_InstallMessage", layout.InstallDirectory),
                Loc.T("Setup_InstallButton"), Loc.T("Common_Cancel")) != true)
        {
            return 1;
        }

        try
        {
            long bytes = 0;
            if (!inPlace)
            {
                StopRunningInstance(); // an older version may be running from the program folder
                foreach (string relative in files)
                {
                    string from = Path.Combine(source, relative), to = Path.Combine(layout.InstallDirectory, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(from, to, overwrite: true); // only the app's own files (from the manifest)
                    bytes += new FileInfo(to).Length;
                }

                File.Copy(Path.Combine(source, ManifestName), Path.Combine(layout.InstallDirectory, ManifestName), overwrite: true);
            }
            else
            {
                bytes = Directory.EnumerateFiles(layout.InstallDirectory, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(layout.StartMenuShortcut)!);
            ShortcutFactory.Create(layout.StartMenuShortcut, layout.ExePath, description: Loc.T("Setup_ShortcutDescription"));
            WriteUninstallEntry(layout, bytes / 1024);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or SecurityException)
        {
            Tell(options, Loc.F("Setup_InstallFailed", ex.Message));
            return 2;
        }

        if (!options.NoLaunch)
        {
            Process.Start(new ProcessStartInfo(layout.ExePath) { UseShellExecute = true, WorkingDirectory = layout.InstallDirectory });
        }
        else
        {
            Tell(options, Loc.F("Setup_Installed", layout.InstallDirectory));
        }

        return 0;
    }

    /// <summary>The published file list; null for a build that was not packaged for release.</summary>
    private static IReadOnlyList<string>? ReadManifest(string directory)
    {
        string manifest = Path.Combine(directory, ManifestName);
        if (!File.Exists(manifest))
        {
            return null;
        }

        var lines = File.ReadAllLines(manifest).Where(l => l.Trim().Length > 0).Select(l => Path.Combine(directory, l.Trim()));
        var files = InstallLayout.FilesToCopy(directory, lines);
        return files.Any(f => string.Equals(f, InstallLayout.ExeName, StringComparison.OrdinalIgnoreCase))
            && files.All(f => File.Exists(Path.Combine(directory, f))) ? files : null;
    }

    private static void WriteUninstallEntry(InstallLayout layout, long sizeKb)
    {
        using var key = Registry.CurrentUser.CreateSubKey(layout.UninstallKeyPath, writable: true);
        foreach (var (name, value) in layout.UninstallValues(Version, sizeKb, DateTime.Today))
        {
            key.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
        }
    }

    // ---- Uninstall -----------------------------------------------------------------------

    public static int Uninstall(CommandLineOptions options)
    {
        var layout = Layout();
        var env = AppEnvironment.Detect();
        bool hasData = File.Exists(env.Paths.ConfigFile) || File.Exists(env.Paths.ConfigFile + ".bak");
        bool moveItemsBack = true, deleteData = false;
        if (!options.Quiet)
        {
            var window = new UninstallWindow(Directory.Exists(env.Paths.DataDirectory) ? env.Paths.DataDirectory : null);
            if (window.ShowDialog() != true)
            {
                return 1;
            }

            moveItemsBack = window.MoveItemsBack;
            deleteData = window.DeleteData;
        }

        try
        {
            StopRunningInstance();
        }
        catch (IOException)
        {
            Tell(options, Loc.T("Setup_StillRunning"));
            return 2;
        }

        var report = hasData ? RestoreDesktop(env, moveItemsBack) : DesktopRestoreReport.Nothing;
        if (!env.IsSandbox)
        {
            Unregister(); // start with Windows, Desktop menu entry (a sandbox never registered them)
        }

        RemoveShortcut(layout);
        RemoveUninstallEntry(layout);

        bool dataDeleted = false;
        if (deleteData && report.Failed == 0 && Directory.Exists(env.Paths.DataDirectory))
        {
            try
            {
                Directory.Delete(env.Paths.DataDirectory, recursive: true); // the user chose this; kept otherwise
                dataDeleted = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Some file is open: the data stays.
            }
        }

        bool folderRemoved = ScheduleProgramFolderRemoval(layout);
        string summary = Loc.F("Setup_UninstalledText", report.Restored)
            + (report.Failed > 0 ? "\n\n" + Loc.F("Setup_RestoreFailed", report.Failed, env.DesktopPath) : string.Empty)
            + "\n\n" + (dataDeleted ? Loc.T("Setup_DataDeleted") : Directory.Exists(env.Paths.DataDirectory) ? Loc.F("Setup_DataKept", env.Paths.DataDirectory) : string.Empty)
            + (folderRemoved || !layout.IsInstalledCopy(Environment.ProcessPath) ? string.Empty : "\n\n" + Loc.F("Setup_FolderKept", layout.InstallDirectory));
        Tell(options, summary.Trim(), Loc.T("Setup_UninstalledTitle"));
        return report.Failed == 0 ? 0 : 4;
    }

    /// <summary>
    /// Box items go back onto the Desktop (name clashes get " (2)", nothing is overwritten) and every icon Qesktop Easy
    /// hid is shown again. Empty box folders are removed; anything that could not be moved stays where it is.
    /// </summary>
    internal static DesktopRestoreReport RestoreDesktop(AppEnvironment env, bool moveItemsBack)
    {
        var store = new ConfigStore(env.Paths);
        var config = store.Load().Config;
        var storage = new BoxStorage(env.DesktopPath, config.Settings.StorageFolderName, env.PublicDesktopPath);
        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, InstallLayout.ExeName);
        var elevated = new ElevatedAttributeEditor(exe, env.Paths.DataDirectory, disabled: env.IsSandbox);
        var transfers = new FileTransferService(storage, new ShellShortcutWriter(), new MoveJournal(env.Paths.MovesLog), SystemInfo.NotifyItemChanged, elevated);

        int restored = 0, failed = 0;
        if (moveItemsBack)
        {
            var folders = config.Boxes.Select(storage.GetBoxFolder).Where(Directory.Exists)
                .Concat(storage.FindOrphanFolders(config.Boxes))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            (restored, failed) = Run(transfers, transfers.PlanRestoreToDesktop(folders, config.HiddenItems), config);
        }

        // Hidden icons whose reference is not in a box folder (or when items stay in the box folders) are shown too.
        if (config.HiddenItems.Count > 0)
        {
            var (shown, notShown) = Run(transfers, transfers.PlanShowAllHidden(config.HiddenItems.ToList()), config);
            restored += shown;
            failed += notShown;
        }

        store.Save(config);
        if (config.Settings.QuickAccessPinnedPath is { } pinned && !env.IsSandbox)
        {
            QuickAccess.Unpin(pinned);
        }

        if (moveItemsBack && failed == 0)
        {
            foreach (var box in config.Boxes)
            {
                storage.TryRemoveEmptyFolder(box);
            }

            RemoveStorageRootIfEmpty(storage);
        }

        return new DesktopRestoreReport(restored, failed, true);
    }

    private static (int Done, int Failed) Run(FileTransferService transfers, TransferPlan plan, AppConfig config)
    {
        if (plan.IsEmpty)
        {
            return (0, 0);
        }

        var result = transfers.Execute(plan);
        foreach (var outcome in result.Outcomes.Where(o => o.Status == TransferStatus.Done && o.Operation.Kind == TransferKind.UnhideOriginal))
        {
            config.HiddenItems.RemoveAll(h => InstallLayout.SamePath(h.ReferencePath, outcome.Operation.Source));
        }

        return (result.Succeeded, result.Failed);
    }

    /// <summary>The storage folder goes only when nothing but its marker and read-me file is left.</summary>
    private static void RemoveStorageRootIfEmpty(BoxStorage storage)
    {
        if (!Directory.Exists(storage.RootPath))
        {
            return;
        }

        var entries = Directory.EnumerateFileSystemEntries(storage.RootPath).ToList();
        if (!entries.All(e => File.Exists(e) && Path.GetFileName(e) is BoxStorage.MarkerFileName or BoxStorage.ReadmeFileName))
        {
            return;
        }

        try
        {
            foreach (string file in entries)
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }

            var root = new DirectoryInfo(storage.RootPath);
            root.Attributes = FileAttributes.Directory;
            root.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left on the Desktop (hidden, empty): harmless.
        }
    }

    private static void Unregister()
    {
        try
        {
            StartupTask.Delete();
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        {
            // Task Scheduler unavailable: nothing registered there.
        }

        StartupRegistration.SetEnabled(false, Environment.ProcessPath ?? string.Empty);
        DesktopMenuRegistration.Unregister();
    }

    private static void RemoveShortcut(InstallLayout layout)
    {
        try
        {
            if (File.Exists(layout.StartMenuShortcut))
            {
                File.Delete(layout.StartMenuShortcut);
            }

            // The sandbox's own Start menu folder (tests) goes when empty.
            if (AppEnvironment.SandboxRequested && Path.GetDirectoryName(layout.StartMenuShortcut) is { } folder
                && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A shortcut left behind only points to a removed program.
        }
    }

    private static void RemoveUninstallEntry(InstallLayout layout)
    {
        Registry.CurrentUser.DeleteSubKeyTree(layout.UninstallKeyPath, throwOnMissingSubKey: false);
        const string sandboxRoot = @"Software\QesktopEasy.Sandbox";
        if (layout.UninstallKeyPath.StartsWith(sandboxRoot + @"\", StringComparison.OrdinalIgnoreCase))
        {
            Registry.CurrentUser.DeleteSubKeyTree(sandboxRoot, throwOnMissingSubKey: false); // test key, nothing else lives there
        }
    }

    /// <summary>
    /// The installed program folder is deleted a few seconds after this process exits (a running exe cannot delete
    /// itself), and only when every file in it is one the installer put there.
    /// </summary>
    private static bool ScheduleProgramFolderRemoval(InstallLayout layout)
    {
        string folder = layout.InstallDirectory;
        if (!layout.IsInstalledCopy(Environment.ProcessPath) || !layout.IsOwnProgramFolder(folder, File.Exists)
            || ReadManifest(folder) is not { } listed)
        {
            return false;
        }

        var own = new HashSet<string>(listed.Append(ManifestName), StringComparer.OrdinalIgnoreCase);
        var present = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f));
        if (present.Any(f => !own.Contains(f)))
        {
            return false; // something else was put there: keep the folder
        }

        // Two attempts (the exe may still be closing). Paths go through the Unicode command line, not a script file.
        string quoted = $"\"{folder}\"";
        var start = new ProcessStartInfo("cmd.exe", $"/d /c ping -n 4 127.0.0.1 >nul & rd /s /q {quoted} & ping -n 6 127.0.0.1 >nul & rd /s /q {quoted}")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        };
        Process.Start(start);
        return true;
    }

    // ---- Helpers ---------------------------------------------------------------------------

    /// <summary>Asks the running Qesktop Easy to save and quit, and waits up to 15 seconds.</summary>
    private static void StopRunningInstance()
    {
        string id = AppEnvironment.SandboxRequested ? App.Id + ".Sandbox" : App.Id;
        if (!IsRunning(id))
        {
            return;
        }

        SingleInstance.TrySend(SingleInstance.PipeNameFor(id), new CommandLineOptions(StartupCommand.Exit).ToPipeMessage(), TimeSpan.FromSeconds(3));
        var clock = Stopwatch.StartNew();
        while (IsRunning(id) && clock.Elapsed < TimeSpan.FromSeconds(15))
        {
            Thread.Sleep(200);
        }

        if (IsRunning(id))
        {
            throw new IOException("Qesktop Easy is still running.");
        }
    }

    private static bool IsRunning(string id)
    {
        try
        {
            if (Mutex.TryOpenExisting($"Local\\{id}", out var mutex))
            {
                mutex.Dispose();
                return true;
            }

            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true; // exists, owned by the running app
        }
    }

    private static void Tell(CommandLineOptions options, string message, string? title = null)
    {
        if (!options.Quiet)
        {
            MessageDialog.Info(title ?? Loc.T("Setup_InstallTitle"), message);
        }
    }
}
