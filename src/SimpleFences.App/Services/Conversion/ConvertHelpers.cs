using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace SimpleFences.App.Services.Conversion;

/// <summary>Microsoft Office through its documented automation objects, started hidden and always closed.</summary>
internal static class Office
{
    public static bool Available(string progId) => Type.GetTypeFromProgID(progId) is not null;

    /// <summary>Runs on the calling STA thread. Quits the application only if this call started it.</summary>
    public static void Run(string progId, Action<dynamic> work)
    {
        var type = Type.GetTypeFromProgID(progId) ?? throw new COMException(progId + " is not installed.");
        object app = Activator.CreateInstance(type)!;
        try
        {
            dynamic d = app;
            try
            {
                if (progId != "PowerPoint.Application")
                {
                    d.Visible = false; // PowerPoint refuses to be hidden; it opens files without a window instead
                }
            }
            catch (COMException)
            {
            }

            work(d);
        }
        finally
        {
            try
            {
                ((dynamic)app).Quit();
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
            }

            Marshal.FinalReleaseComObject(app);
        }
    }
}

/// <summary>LibreOffice (free) as the fallback for Office documents.</summary>
internal static class LibreOffice
{
    public static string? Find()
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            string path = Path.Combine(root, "LibreOffice", "program", "soffice.exe");
            if (File.Exists(path))
            {
                return path;
            }
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\LibreOffice\UNO\InstallPath");
            if (key?.GetValue(null) is string dir && File.Exists(Path.Combine(dir, "soffice.exe")))
            {
                return Path.Combine(dir, "soffice.exe");
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
        }

        return null;
    }

    /// <summary>Converts into a private temporary folder, then moves the PDF to <paramref name="output"/> (free name).</summary>
    public static void ConvertToPdf(string soffice, string input, string output)
    {
        string temp = Path.Combine(Path.GetTempPath(), "QesktopEasy-convert-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            var start = new ProcessStartInfo(soffice)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (string arg in new[] { "--headless", "--norestore", "--convert-to", "pdf", "--outdir", temp, input })
            {
                start.ArgumentList.Add(arg);
            }

            using var process = Process.Start(start) ?? throw new ConvertException(Localization.Loc.T("Convert_NeedOffice"));
            if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
            {
                process.Kill(entireProcessTree: true);
                throw new ConvertException(Localization.Loc.T("Convert_Timeout"));
            }

            string produced = Path.Combine(temp, Path.GetFileNameWithoutExtension(input) + ".pdf");
            if (!File.Exists(produced))
            {
                throw new ConvertException(Localization.Loc.T("Convert_OfficeFailed"));
            }

            File.Move(produced, output);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
