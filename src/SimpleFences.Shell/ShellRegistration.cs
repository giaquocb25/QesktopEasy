using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace SimpleFences.Shell;

/// <summary>
/// "Start with Windows" through a per-user Task Scheduler task with a logon trigger. Explorer works through the
/// Run key one program at a time and only after a delay (measured: 11.5 s after Explorer started, behind other
/// startup apps); the task starts the app as soon as the user logs on. A task that runs as the current user,
/// without elevation, needs no administrator rights. <see cref="StartupRegistration"/> is the fallback.
/// </summary>
public static class StartupTask
{
    public const string DefaultTaskName = "QesktopEasy";

    private const int CreateOrUpdate = 6;
    private const int LogonInteractiveToken = 3;

    /// <summary>Task definition: logon of this user, no delay, normal priority, no time limit, one instance.</summary>
    public static string BuildXml(string exePath, string userId, string description)
    {
        string exe = SecurityElement.Escape(exePath);
        string user = SecurityElement.Escape(userId);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>{SecurityElement.Escape(description)}</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>"{exe}"</Command>
                  <Arguments>--autostart</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    public static string CurrentUserId() => WindowsIdentity.GetCurrent().Name;

    /// <summary>True when the task exists and starts <paramref name="exePath"/>.</summary>
    public static bool IsRegisteredFor(string exePath, string taskName = DefaultTaskName) =>
        Use(folder =>
        {
            try
            {
                dynamic task = folder.GetTask(taskName);
                try
                {
                    string xml = task.Xml;
                    return xml.Contains(SecurityElement.Escape(exePath), StringComparison.OrdinalIgnoreCase);
                }
                finally
                {
                    Marshal.FinalReleaseComObject(task);
                }
            }
            catch (Exception ex) when (IsNotFound(ex))
            {
                return false;
            }
        });

    public static void Register(string exePath, string description, string taskName = DefaultTaskName) =>
        Use(folder =>
        {
            dynamic task = folder.RegisterTask(taskName, BuildXml(exePath, CurrentUserId(), description), CreateOrUpdate, null, null, LogonInteractiveToken, null);
            Marshal.FinalReleaseComObject(task);
            return true;
        });

    /// <summary>Removes the task; true if it existed.</summary>
    public static bool Delete(string taskName = DefaultTaskName) =>
        Use(folder =>
        {
            try
            {
                folder.DeleteTask(taskName, 0);
                return true;
            }
            catch (Exception ex) when (IsNotFound(ex))
            {
                return false;
            }
        });

    /// <summary>"No such task": late-bound COM surfaces 0x80070002 as FileNotFoundException, not COMException.</summary>
    private static bool IsNotFound(Exception ex) => ex.HResult is unchecked((int)0x80070002) or unchecked((int)0x80070003);

    private static T Use<T>(Func<dynamic, T> action)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        dynamic service = Activator.CreateInstance(type)!;
        dynamic? folder = null;
        try
        {
            service.Connect();
            folder = service.GetFolder(@"\");
            return action(folder);
        }
        finally
        {
            if (folder is not null)
            {
                Marshal.FinalReleaseComObject(folder);
            }

            Marshal.FinalReleaseComObject(service);
        }
    }
}

/// <summary>Per-user "start with Windows" entry (HKCU Run key). No administrator rights needed.</summary>
public static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "QesktopEasy";

    public static string BuildCommand(string exePath) => $"\"{exePath}\" --autostart";

    public static bool IsEnabled(string exePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) is string value
            && value.Contains(exePath, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetEnabled(bool enabled, string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (enabled)
        {
            key.SetValue(ValueName, BuildCommand(exePath), RegistryValueKind.String);
        }
        else if (key.GetValue(ValueName) is not null)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}

/// <summary>
/// Static verb on the desktop background menu (HKCU\Software\Classes\DesktopBackground\Shell).
/// Registry-only: no shell extension DLL is loaded into Explorer. On Windows 11 it appears under
/// "Show more options".
/// </summary>
public static class DesktopMenuRegistration
{
    private const string KeyPath = @"Software\Classes\DesktopBackground\Shell\QesktopEasy.NewBox";

    public static string BuildCommand(string exePath) => $"\"{exePath}\" --new-box";

    public static bool IsRegistered(string exePath)
    {
        using var command = Registry.CurrentUser.OpenSubKey(KeyPath + @"\command", writable: false);
        return command?.GetValue(null) is string value && value.Contains(exePath, StringComparison.OrdinalIgnoreCase);
    }

    public static void Register(string exePath, string menuText)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
        key.SetValue("MUIVerb", menuText, RegistryValueKind.String);
        key.SetValue("Icon", $"\"{exePath}\",0", RegistryValueKind.String);
        using var command = key.CreateSubKey("command", writable: true);
        command.SetValue(null, BuildCommand(exePath), RegistryValueKind.String);
    }

    public static void Unregister() => Registry.CurrentUser.DeleteSubKeyTree(KeyPath, throwOnMissingSubKey: false);
}
