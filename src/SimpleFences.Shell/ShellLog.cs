namespace SimpleFences.Shell;

/// <summary>
/// Diagnostic sink for the Shell layer. The app wires this to its file logger; the Shell layer
/// never throws across native callbacks and reports problems here instead.
/// </summary>
public static class ShellLog
{
    public static Action<string, Exception?>? Sink { get; set; }

    internal static void Warn(string message, Exception? ex = null)
    {
        try
        {
            Sink?.Invoke(message, ex);
        }
        catch
        {
            // Logging must never take the process down.
        }
    }
}
