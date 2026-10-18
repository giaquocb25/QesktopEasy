using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>Notification-area icon via Shell_NotifyIcon (NOTIFYICON_VERSION_4). Re-adds itself when Explorer restarts.</summary>
public sealed class TrayIcon : IDisposable
{
    private const uint IconId = 1;
    private const int CallbackMessage = Win32Const.WM_APP + 1;
    private const uint MsgfltAllow = 1;

    private readonly MessageWindow _window;
    private readonly int _taskbarCreatedMessage;
    private IntPtr _icon;
    private string _tooltip;
    private bool _added;
    private Action? _notificationClick;

    public TrayIcon(MessageWindow window, IntPtr icon, string tooltip)
    {
        _window = window;
        _icon = icon;
        _tooltip = tooltip;
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        // Allow the broadcast through UIPI if SimpleFences ever runs elevated.
        ChangeWindowMessageFilterEx(window.Handle, (uint)_taskbarCreatedMessage, MsgfltAllow, IntPtr.Zero);
        _window.Message += OnMessage;
        Add();
    }

    public event EventHandler? Click;

    public event EventHandler<POINT>? ContextMenuRequested;

    /// <summary>Raised after Explorer restarted (the taskbar was re-created).</summary>
    public event EventHandler? TaskbarRecreated;

    public bool IsVisible => _added;

    public void SetTooltip(string tooltip)
    {
        _tooltip = tooltip;
        if (_added)
        {
            var data = CreateData(Win32Const.NIF_TIP | Win32Const.NIF_SHOWTIP);
            NativeMethods.Shell_NotifyIcon(Win32Const.NIM_MODIFY, ref data);
        }
    }

    public void SetIcon(IntPtr icon)
    {
        _icon = icon;
        if (_added)
        {
            var data = CreateData(Win32Const.NIF_ICON);
            NativeMethods.Shell_NotifyIcon(Win32Const.NIM_MODIFY, ref data);
        }
    }

    /// <summary>When set (test runs), notifications are handed here instead of being shown on screen.</summary>
    public Action<string, string>? NotificationSink { get; set; }

    /// <summary>
    /// Shows a Windows notification. <paramref name="onClick"/> runs when the user clicks it (for example "open the
    /// saved screenshot"); a newer notification replaces the pending action.
    /// </summary>
    public void ShowNotification(string title, string text, bool warning = false, Action? onClick = null)
    {
        _notificationClick = onClick;
        if (NotificationSink is { } sink)
        {
            sink(title, text);
            return;
        }

        if (!_added)
        {
            return;
        }

        var data = CreateData(Win32Const.NIF_INFO);
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(text, 255);
        data.dwInfoFlags = warning ? Win32Const.NIIF_WARNING : Win32Const.NIIF_INFO;
        NativeMethods.Shell_NotifyIcon(Win32Const.NIM_MODIFY, ref data);
    }

    public void Dispose()
    {
        _window.Message -= OnMessage;
        if (_added)
        {
            var data = CreateData(0);
            NativeMethods.Shell_NotifyIcon(Win32Const.NIM_DELETE, ref data);
            _added = false;
        }
    }

    public bool IsAdded => _added;

    /// <summary>Adds the icon if an earlier attempt failed (started before the taskbar existed).</summary>
    public bool EnsureAdded() => _added || Add(quiet: true);

    private bool Add(bool quiet = false)
    {
        var data = CreateData(Win32Const.NIF_MESSAGE | Win32Const.NIF_ICON | Win32Const.NIF_TIP | Win32Const.NIF_SHOWTIP);
        _added = NativeMethods.Shell_NotifyIcon(Win32Const.NIM_ADD, ref data);
        if (_added)
        {
            data.uVersion = Win32Const.NOTIFYICON_VERSION_4;
            NativeMethods.Shell_NotifyIcon(Win32Const.NIM_SETVERSION, ref data);
        }
        else if (!quiet)
        {
            ShellLog.Warn("Shell_NotifyIcon(NIM_ADD) failed; the taskbar may not be ready yet.");
        }

        return _added;
    }

    private IntPtr? OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
        {
            // After an Explorer restart the old icon is gone; delete first anyway so a spurious
            // broadcast does not leave a duplicate or make NIM_ADD fail.
            var stale = CreateData(0);
            NativeMethods.Shell_NotifyIcon(Win32Const.NIM_DELETE, ref stale);
            _added = false;
            Add();
            TaskbarRecreated?.Invoke(this, EventArgs.Empty);
            return null; // other listeners may care as well
        }

        if (msg != CallbackMessage)
        {
            return null;
        }

        int notification = (int)(lParam.ToInt64() & 0xFFFF);
        switch (notification)
        {
            case Win32Const.NIN_SELECT:
            case Win32Const.NIN_KEYSELECT:
                Click?.Invoke(this, EventArgs.Empty);
                break;

            case Win32Const.NIN_BALLOONUSERCLICK:
                var action = _notificationClick;
                _notificationClick = null;
                action?.Invoke();
                break;

            case Win32Const.NIN_BALLOONTIMEOUT:
                _notificationClick = null;
                break;

            case Win32Const.WM_CONTEXTMENU:
                // Version 4: wParam carries the anchor point in screen coordinates.
                long w = wParam.ToInt64();
                var point = new POINT((short)(w & 0xFFFF), (short)((w >> 16) & 0xFFFF));
                ContextMenuRequested?.Invoke(this, point);
                break;
        }

        return IntPtr.Zero;
    }

    private NOTIFYICONDATA CreateData(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = IconId,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = Truncate(_tooltip, 127),
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr changeFilterStruct);
}

/// <summary>Loads .ico files at an exact pixel size (for crisp tray icons at any DPI).</summary>
public static class IconLoader
{
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x0010;

    public static IntPtr LoadFromFile(string path, int sizePx) =>
        File.Exists(path) ? NativeMethods.LoadImageFromFile(IntPtr.Zero, path, ImageIcon, sizePx, sizePx, LrLoadFromFile) : IntPtr.Zero;

    /// <summary>The icon embedded in an executable (fallback when the .ico file is not next to it).</summary>
    public static IntPtr LoadFromExecutable(string exePath, bool small)
    {
        IntPtr[] large = new IntPtr[1], smallIcons = new IntPtr[1];
        if (ExtractIconEx(exePath, 0, large, smallIcons, 1) == 0)
        {
            return IntPtr.Zero;
        }

        Destroy(small ? large[0] : smallIcons[0]);
        return small ? smallIcons[0] : large[0];
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint count);

    public static void Destroy(IntPtr icon)
    {
        if (icon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(icon);
        }
    }

    /// <summary>Recommended tray icon size in pixels for the primary monitor DPI.</summary>
    public static int TrayIconSize()
    {
        uint dpi = 96;
        try
        {
            var monitors = DisplayMonitors.GetAll();
            dpi = monitors.FirstOrDefault(m => m.IsPrimary)?.Dpi ?? 96;
        }
        catch (Exception ex)
        {
            ShellLog.Warn("Could not read monitor DPI.", ex);
        }

        return (int)Math.Round(16 * dpi / 96.0);
    }
}
