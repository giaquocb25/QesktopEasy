using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = Win32Const.MOD_ALT,
    Control = Win32Const.MOD_CONTROL,
    Shift = Win32Const.MOD_SHIFT,
    Windows = Win32Const.MOD_WIN,
}

/// <summary>System-wide hotkey through RegisterHotKey (no keyboard hook).</summary>
public sealed class GlobalHotkey : IDisposable
{
    private readonly MessageWindow _window;
    private readonly int _id;
    private bool _registered;

    public GlobalHotkey(MessageWindow window, int id)
    {
        _window = window;
        _id = id;
        _window.Message += OnMessage;
    }

    public event EventHandler? Pressed;

    public bool IsRegistered => _registered;

    /// <summary>Registers the combination; returns false (with the Win32 error) when another program owns it.</summary>
    public bool Register(HotkeyModifiers modifiers, uint virtualKey, out int error)
    {
        Unregister();
        error = 0;
        if (virtualKey == 0)
        {
            return false;
        }

        _registered = NativeMethods.RegisterHotKey(_window.Handle, _id, (uint)modifiers | Win32Const.MOD_NOREPEAT, virtualKey);
        if (!_registered)
        {
            error = Marshal.GetLastWin32Error();
        }

        return _registered;
    }

    public void Unregister()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_window.Handle, _id);
            _registered = false;
        }
    }

    public void Dispose()
    {
        Unregister();
        _window.Message -= OnMessage;
    }

    private IntPtr? OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Win32Const.WM_HOTKEY && wParam.ToInt32() == _id)
        {
            Pressed?.Invoke(this, EventArgs.Empty);
            return IntPtr.Zero;
        }

        return null;
    }
}
