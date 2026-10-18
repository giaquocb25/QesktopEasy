using System.IO;
using System.Text;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.FileOps;
using SimpleFences.Shell;

namespace SimpleFences.App.Services;

/// <summary>
/// Runs <c>QesktopEasy.exe --set-attributes &lt;request&gt; &lt;result&gt;</c> elevated (one UAC prompt per call).
/// The elevated process only changes Hidden/System on items directly in the Public Desktop
/// (<see cref="ProtectedAttributes"/>), then exits.
/// </summary>
public sealed class ElevatedAttributeEditor : IElevatedAttributeEditor
{
    private readonly string _exePath;
    private readonly string _workDirectory;
    private readonly bool _disabled;

    public ElevatedAttributeEditor(string exePath, string dataDirectory, bool disabled)
    {
        _exePath = exePath;
        _workDirectory = Path.Combine(dataDirectory, "elevation");
        _disabled = disabled;
    }

    public IReadOnlySet<string> Apply(IReadOnlyList<AttributeChange> changes)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (changes.Count == 0)
        {
            return result;
        }

        if (_disabled)
        {
            Log.Info($"Sandbox: {changes.Count} Public Desktop attribute change(s) not applied (no elevation in sandbox).");
            return result;
        }

        Directory.CreateDirectory(_workDirectory);
        string id = Guid.NewGuid().ToString("N");
        string request = Path.Combine(_workDirectory, $"req-{id}.txt");
        string response = Path.Combine(_workDirectory, $"res-{id}.txt");
        try
        {
            File.WriteAllText(request, ProtectedAttributes.Serialize(changes), new UTF8Encoding(false));
            int? exit = ShellLauncher.RunElevatedAndWait(_exePath, $"--set-attributes \"{request}\" \"{response}\"", TimeSpan.FromMinutes(2));
            if (exit is null || !File.Exists(response))
            {
                Log.Info("Administrator approval was not given; Public Desktop items were not changed.");
                return result;
            }

            foreach (string line in File.ReadAllLines(response, Encoding.UTF8))
            {
                if (line.Length > 0)
                {
                    result.Add(line);
                }
            }

            Log.Info($"Elevated attribute change: {result.Count}/{changes.Count} applied.");
            return result;
        }
        finally
        {
            TryDelete(request);
            TryDelete(response);
        }
    }

    /// <summary>The elevated side: called from App startup when started with --set-attributes.</summary>
    public static int RunHelper(string request, string response)
    {
        try
        {
            var changes = ProtectedAttributes.Parse(File.ReadAllText(request, Encoding.UTF8));
            string publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            var applied = ProtectedAttributes.Apply(changes, publicDesktop);
            File.WriteAllLines(response, applied, new UTF8Encoding(false));
            foreach (string path in applied)
            {
                SystemInfo.NotifyItemChanged(path);
            }

            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not delete '{path}'.", ex);
        }
    }
}
