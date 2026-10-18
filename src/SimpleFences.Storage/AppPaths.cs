namespace SimpleFences.Storage;

/// <summary>Local data locations (%LOCALAPPDATA%\QesktopEasy unless QESKTOP_DATA_DIR overrides it).</summary>
public sealed class AppPaths
{
    public const string DataDirectoryVariable = "QESKTOP_DATA_DIR";

    public const string FolderName = "QesktopEasy";

    public AppPaths(string dataDirectory)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
    }

    public string DataDirectory { get; }

    public string ConfigFile => Path.Combine(DataDirectory, "config.json");

    /// <summary>Previous config, kept by File.Replace on every save.</summary>
    public string BackupFile => Path.Combine(DataDirectory, "config.json.bak");

    /// <summary>Copy of the last config that loaded successfully at startup.</summary>
    public string LastGoodFile => Path.Combine(DataDirectory, "config.lastgood.json");

    public string SnapshotsDirectory => Path.Combine(DataDirectory, "snapshots");

    public string LogsDirectory => Path.Combine(DataDirectory, "logs");

    public string MovesLog => Path.Combine(DataDirectory, "moves.log");

    public static AppPaths Default()
    {
        string? overridePath = Environment.GetEnvironmentVariable(DataDirectoryVariable);
        return new AppPaths(!string.IsNullOrWhiteSpace(overridePath)
            ? overridePath
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName));
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(SnapshotsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
