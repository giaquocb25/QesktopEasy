using System.Globalization;
using SimpleFences.Core.Geometry;

namespace SimpleFences.App.Infrastructure;

public enum StartupCommand
{
    /// <summary>Plain start. If already running, open Settings.</summary>
    None,

    /// <summary>Started by Windows at sign-in: start silently.</summary>
    Autostart,

    /// <summary>"Create a SimpleFences box here" from the desktop context menu.</summary>
    NewBox,
    Settings,
    Toggle,
    Draw,

    /// <summary>Opens the Quick Actions panel (e.g. from a pinned shortcut).</summary>
    QuickActions,

    /// <summary>Opens the file converter (Start menu shortcut, "Send to"); files after it are added.</summary>
    Converter,

    /// <summary>Asks the running instance to save and quit (scripts, uninstall).</summary>
    Exit,

    /// <summary>Removes the per-user registry entries (start with Windows, desktop menu) and exits. For uninstalling.</summary>
    Unregister,

    /// <summary>Internal: the elevated helper that changes Hidden/System of Public Desktop items, then exits.</summary>
    SetAttributes,

    /// <summary>Developer/documentation aid: render windows to PNG files and exit.</summary>
    RenderUi,

    /// <summary>Developer tool: measure CPU per redraw for each graphics preset, write the result and exit.</summary>
    BenchGraphics,

    /// <summary>Developer tool: screenshot + 3 s recording of an off-screen test window, then exit.</summary>
    TestCapture,

    /// <summary>Per-user install: copies the app to %LOCALAPPDATA%\Programs\Qesktop Easy, Start menu shortcut, Apps entry.</summary>
    Install,

    /// <summary>Restores the Desktop (box items back, hidden icons shown) and removes the installation; user data is kept unless chosen.</summary>
    Uninstall,
}

/// <param name="Quiet">Install/uninstall without questions (uninstall then keeps the user's data).</param>
/// <param name="NoLaunch">Install without starting the app afterwards.</param>
public sealed record CommandLineOptions(StartupCommand Command, PixelPoint? Point = null, string? Directory = null, string? Second = null, bool Quiet = false, bool NoLaunch = false, IReadOnlyList<string>? Files = null)
{
    public static CommandLineOptions Parse(IReadOnlyList<string> args, PixelPoint? cursor = null)
    {
        bool Has(string flag) => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--install":
                    return new(StartupCommand.Install, Quiet: Has("--quiet"), NoLaunch: Has("--no-launch"));
                case "--uninstall":
                    return new(StartupCommand.Uninstall, Quiet: Has("--quiet"));
                case "--autostart":
                    return new(StartupCommand.Autostart);
                case "--new-box":
                    return new(StartupCommand.NewBox, cursor);
                case "--settings":
                    return new(StartupCommand.Settings);
                case "--toggle":
                    return new(StartupCommand.Toggle);
                case "--draw":
                    return new(StartupCommand.Draw);
                case "--quick-actions":
                    return new(StartupCommand.QuickActions);
                case "--converter":
                    return new(StartupCommand.Converter, Files: args.Skip(i + 1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList());
                case "--exit":
                    return new(StartupCommand.Exit);
                case "--unregister":
                    return new(StartupCommand.Unregister);
                case "--set-attributes" when i + 2 < args.Count:
                    return new(StartupCommand.SetAttributes, Directory: args[i + 1], Second: args[i + 2]);
                case "--bench-graphics" when i + 1 < args.Count:
                    return new(StartupCommand.BenchGraphics, Directory: args[i + 1]);
                case "--test-capture" when i + 1 < args.Count:
                    return new(StartupCommand.TestCapture, Directory: args[i + 1]);
                case "--render-ui":
                    return new(StartupCommand.RenderUi, Directory: i + 1 < args.Count ? args[i + 1] : "ui-render", Second: i + 2 < args.Count ? args[i + 2] : null);
            }
        }

        return new(StartupCommand.None);
    }

    /// <summary>One-line message sent to the running instance over the named pipe.</summary>
    public string ToPipeMessage() => Command switch
    {
        StartupCommand.NewBox when Point is { } p => FormattableString.Invariant($"new-box {p.X} {p.Y}"),
        StartupCommand.NewBox => "new-box",
        StartupCommand.Settings => "settings",
        StartupCommand.Toggle => "toggle",
        StartupCommand.Draw => "draw",
        StartupCommand.QuickActions => "quick-actions",
        StartupCommand.Converter => "converter" + string.Concat((Files ?? []).Select(f => "\u001F" + f)),
        StartupCommand.Exit => "exit",
        StartupCommand.Autostart => "autostart",
        _ => "show",
    };

    public static CommandLineOptions FromPipeMessage(string message)
    {
        if (message.StartsWith("converter", StringComparison.Ordinal))
        {
            // Paths can contain spaces: they are separated by the unit separator character.
            return new(StartupCommand.Converter, Files: message.Split('\u001F').Skip(1).Where(p => p.Length > 0).ToList());
        }

        var parts = message.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return new(StartupCommand.None);
        }

        return parts[0] switch
        {
            "new-box" when parts.Length == 3
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
                && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) => new(StartupCommand.NewBox, new PixelPoint(x, y)),
            "new-box" => new(StartupCommand.NewBox),
            "settings" => new(StartupCommand.Settings),
            "toggle" => new(StartupCommand.Toggle),
            "draw" => new(StartupCommand.Draw),
            "quick-actions" => new(StartupCommand.QuickActions),
            "exit" => new(StartupCommand.Exit),
            "autostart" => new(StartupCommand.Autostart),
            _ => new(StartupCommand.None),
        };
    }
}
