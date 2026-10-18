using System.IO;
using System.Text;
using System.Windows;

namespace SimpleFences.Poc;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Console.OutputEncoding = Encoding.UTF8;

        bool interactive = e.Args.Contains("--interactive", StringComparer.OrdinalIgnoreCase);
        string outDir = Path.GetFullPath(e.Args.SkipWhile(a => a != "--out").Skip(1).FirstOrDefault() ?? "poc-output");

        int failures;
        try
        {
            failures = await new PocRunner(outDir, interactive).RunAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine("PoC crashed: " + ex);
            failures = 100;
        }

        Shutdown(failures);
    }
}
