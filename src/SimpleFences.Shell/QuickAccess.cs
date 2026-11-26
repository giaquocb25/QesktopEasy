using System.Runtime.InteropServices;

namespace SimpleFences.Shell;

/// <summary>
/// Pins a folder to (or unpins it from) Quick Access / Home, through the documented Shell verbs "pintohome" and
/// "unpinfromhome". Quick Access is listed in the navigation pane of Explorer and of every Open/Save dialog, so
/// files kept in boxes can be picked when uploading to a web page or opening them in any program, even though the
/// storage folder itself is hidden on the Desktop. Runs on its own STA thread (Shell calls can take a moment).
/// </summary>
public static class QuickAccess
{
    private const string QuickAccessFolder = "shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}";

    public static Task<bool> PinAsync(string folder) => RunSta(() => SetPinned(folder, pin: true));

    public static Task<bool> UnpinAsync(string folder) => RunSta(() => SetPinned(folder, pin: false));

    /// <summary>Synchronous unpin, for uninstall.</summary>
    public static bool Unpin(string folder) => RunSta(() => SetPinned(folder, pin: false)).GetAwaiter().GetResult();

    private static bool SetPinned(string folder, bool pin)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }

        object? shell = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null)
            {
                return false;
            }

            shell = Activator.CreateInstance(type);
            dynamic sh = shell!;
            bool pinned = IsPinned(sh, folder);
            if (pinned == pin)
            {
                return true;
            }

            if (pin)
            {
                dynamic? ns = sh.Namespace(folder);
                ns?.Self.InvokeVerb("pintohome");
                return true;
            }

            dynamic? qa = sh.Namespace(QuickAccessFolder);
            if (qa is null)
            {
                return false;
            }

            foreach (dynamic item in qa.Items())
            {
                if (SamePath((string)item.Path, folder))
                {
                    item.InvokeVerb("unpinfromhome");
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or UnauthorizedAccessException)
        {
            ShellLog.Warn($"Quick Access {(pin ? "pin" : "unpin")} failed.", ex);
            return false;
        }
        finally
        {
            if (shell is not null && Marshal.IsComObject(shell))
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    private static bool IsPinned(dynamic sh, string folder)
    {
        dynamic? qa = sh.Namespace(QuickAccessFolder);
        if (qa is null)
        {
            return false;
        }

        foreach (dynamic item in qa.Items())
        {
            string? path = item.Path as string;
            if (path is not null && SamePath(path, folder))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    private static Task<bool> RunSta(Func<bool> work)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(work());
            }
            catch (Exception ex)
            {
                ShellLog.Warn("Quick Access call failed.", ex);
                tcs.SetResult(false);
            }
        })
        {
            IsBackground = true,
            Name = "QuickAccess",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }
}
