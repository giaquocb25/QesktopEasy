using System.ComponentModel;
using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>Return a value to mark the message handled, or null to let other handlers / DefWindowProc see it.</summary>
public delegate IntPtr? WindowMessageHandler(int msg, IntPtr wParam, IntPtr lParam);

/// <summary>
/// Hidden top-level window owned by the UI thread. It receives tray callbacks, hotkeys and the
/// broadcast <c>TaskbarCreated</c> message (message-only windows do not get broadcasts), and owns popup menus.
/// Messages are dispatched by the UI thread's normal message loop.
/// </summary>
public sealed class MessageWindow : IDisposable
{
    private static int s_counter;

    private readonly WndProc _wndProc;
    private readonly string _className;
    private readonly IntPtr _instance;

    public MessageWindow(string name)
    {
        _wndProc = WindowProc;
        _instance = NativeMethods.GetModuleHandle(null);
        _className = $"SimpleFences.{name}.{Environment.ProcessId}.{Interlocked.Increment(ref s_counter)}";

        var wc = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = _instance,
            lpszClassName = _className,
        };
        if (NativeMethods.RegisterClassEx(ref wc) == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        Handle = NativeMethods.CreateWindowEx(
            (uint)Win32Const.WS_EX_TOOLWINDOW, _className, name, Win32Const.WS_POPUP,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
        if (Handle == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            NativeMethods.UnregisterClass(_className, _instance);
            throw new Win32Exception(error);
        }
    }

    public IntPtr Handle { get; private set; }

    public event WindowMessageHandler? Message;

    /// <summary>Temporary hook used while a shell context menu is open (IContextMenu2/3 message forwarding).</summary>
    internal WindowMessageHandler? MenuHook { get; set; }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(Handle);
            Handle = IntPtr.Zero;
            NativeMethods.UnregisterClass(_className, _instance);
        }
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (MenuHook?.Invoke(msg, wParam, lParam) is IntPtr hooked)
            {
                return hooked;
            }

            if (Message is { } handlers)
            {
                foreach (WindowMessageHandler handler in handlers.GetInvocationList())
                {
                    if (handler(msg, wParam, lParam) is IntPtr result)
                    {
                        return result;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // Exceptions must never cross back into native code.
            ShellLog.Warn($"Unhandled exception while processing window message 0x{msg:X4}.", ex);
        }

        return NativeMethods.DefWindowProc(hwnd, msg, wParam, lParam);
    }
}
