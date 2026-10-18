using System.Runtime.ExceptionServices;
using SimpleFences.Core.FileOps;

namespace SimpleFences.Tests;

/// <summary>A unique temporary directory removed after the test.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SimpleFences.Tests", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.GetFullPath(System.IO.Path.Combine([Path, .. parts]));

    public string File(string relative, string content = "x")
    {
        string full = Combine(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, content);
        return full;
    }

    public string Dir(string relative) => Directory.CreateDirectory(Combine(relative)).FullName;

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
            {
                System.IO.File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Writes a plain text file instead of a real .lnk so Core tests do not need COM.</summary>
internal sealed class FakeShortcutWriter : IShortcutWriter
{
    public List<(string Shortcut, string Target)> Created { get; } = [];

    public void CreateShortcut(string shortcutPath, string targetPath)
    {
        System.IO.File.WriteAllText(shortcutPath, "shortcut->" + targetPath);
        Created.Add((shortcutPath, targetPath));
    }
}

internal sealed class MemoryJournal : IMoveJournal
{
    public List<MoveRecord> Records { get; } = [];

    public void Record(MoveRecord record) => Records.Add(record);
}

/// <summary>Runs code on a dedicated STA thread (shell COM objects are apartment-threaded).</summary>
internal static class Sta
{
    public static T Run<T>(Func<T> func)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = func();
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
        return result;
    }

    public static void Run(Action action) => Run(() =>
    {
        action();
        return 0;
    });
}
