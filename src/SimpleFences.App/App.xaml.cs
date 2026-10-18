using System.Windows;
using System.Windows.Threading;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.App.Services;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Geometry;
using SimpleFences.Shell;

namespace SimpleFences.App;

public partial class App : Application
{
    /// <summary>ASCII identifier of the app (executable, data folder, single-instance mutex and pipe).</summary>
    public const string Id = "QesktopEasy";

    private SingleInstance? _instance;
    private AppController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Loc.SetLanguage(Core.Models.GlobalSettings.SupportedLanguages[0]);

        // Captured first: for "Create box here" the cursor is still where the user right-clicked.
        var cursor = DesktopLayer.GetCursorPosition();
        var options = CommandLineOptions.Parse(e.Args, new PixelPoint(cursor.X, cursor.Y));

        if (options.Command == StartupCommand.BenchGraphics)
        {
            _ = BenchAndExitAsync(options.Directory!);
            return;
        }

        if (options.Command == StartupCommand.TestCapture)
        {
            _ = TestCaptureAndExitAsync(options.Directory!);
            return;
        }

        if (options.Command == StartupCommand.RenderUi)
        {
            if (options.Second is { } language)
            {
                Loc.SetLanguage(language);
            }

            _ = RenderAndExitAsync(options.Directory!);
            return;
        }

        if (options.Command == StartupCommand.SetAttributes)
        {
            // Elevated helper (started by ElevatedAttributeEditor after a UAC approval): no UI, no single
            // instance, only Hidden/System changes inside the Public Desktop.
            Shutdown(ElevatedAttributeEditor.RunHelper(options.Directory!, options.Second!));
            return;
        }

        if (options.Command is StartupCommand.Install or StartupCommand.Uninstall)
        {
            // Setup runs before the single-instance check: it asks a running copy to quit itself.
            Setup.UseConfiguredLanguage();
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(options.Command == StartupCommand.Install ? Setup.Install(options) : Setup.Uninstall(options));
            return;
        }

        if (options.Command == StartupCommand.Unregister)
        {
            // Uninstall helper: only removes the app's own HKCU entries. Boxes and files are untouched.
            try
            {
                StartupTask.Delete();
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or System.IO.IOException or UnauthorizedAccessException)
            {
                // Task Scheduler unavailable: nothing registered there.
            }

            StartupRegistration.SetEnabled(false, Environment.ProcessPath ?? string.Empty);
            DesktopMenuRegistration.Unregister();
            Shutdown(0);
            return;
        }

        bool sandbox = AppEnvironment.SandboxRequested;
        _instance = new SingleInstance(sandbox ? Id + ".Sandbox" : Id);
        if (options.Command == StartupCommand.Exit && _instance.IsFirstInstance)
        {
            // Nothing is running; nothing to stop.
            _instance.Dispose();
            _instance = null;
            Shutdown(0);
            return;
        }

        if (!_instance.IsFirstInstance)
        {
            // This launch was started by the user (or Explorer on their behalf), so it may hand its
            // foreground right to the running instance, which may need to show a window or rename box.
            DesktopLayer.AllowOtherProcessToTakeForeground();
            SingleInstance.TrySend(_instance.PipeName, options.ToPipeMessage(), TimeSpan.FromSeconds(2));
            _instance.Dispose();
            _instance = null;
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error("Unhandled exception (terminating).", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };

        _controller = new AppController(Dispatcher);
        try
        {
            _controller.Start(options);
        }
        catch (Exception ex)
        {
            Log.Error("Startup failed.", ex);
            MessageBox.Show(Loc.T("Startup_Failed"), Loc.T("App_Name"), MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var controller = _controller;
        _instance.StartServer(message => Dispatcher.BeginInvoke(() => controller.HandleCommand(CommandLineOptions.FromPipeMessage(message))));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _controller?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Error while shutting down.", ex);
        }

        _instance?.Dispose();
        base.OnExit(e);
    }

    private async Task BenchAndExitAsync(string outputFile)
    {
        int code = 0;
        try
        {
            await GraphicsBenchmark.RunAsync(outputFile);
        }
        catch (Exception ex)
        {
            System.IO.File.WriteAllText(outputFile + ".error.txt", ex.ToString());
            code = 1;
        }

        Shutdown(code);
    }

    private async Task TestCaptureAndExitAsync(string directory)
    {
        int code = 0;
        try
        {
            await CaptureSelfTest.RunAsync(directory);
        }
        catch (Exception ex)
        {
            System.IO.Directory.CreateDirectory(directory);
            System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "capture-test.error.txt"), ex.ToString());
            code = 1;
        }

        Shutdown(code);
    }

    private async Task RenderAndExitAsync(string directory)
    {
        int code = 0;
        try
        {
            await UiRenderer.RunAsync(directory);
        }
        catch (Exception ex)
        {
            // WinExe has no console: leave the error next to the images.
            System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "render-error.txt"), ex.ToString());
            code = 1;
        }

        Shutdown(code);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // A desktop utility must not disappear because of one failed action. Log it and keep running.
        Log.Error("Unhandled UI exception.", e.Exception);
        e.Handled = true;
    }
}
