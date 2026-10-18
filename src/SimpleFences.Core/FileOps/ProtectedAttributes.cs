using SimpleFences.Core.Diagnostics;

namespace SimpleFences.Core.FileOps;

/// <summary>
/// The work done by the elevated helper process (<c>QesktopEasy.exe --set-attributes</c>). Deliberately
/// narrow: it only sets or clears Hidden/System on items that sit directly in one allowed folder
/// (the Public Desktop), so the elevated app can do nothing else.
/// </summary>
public static class ProtectedAttributes
{
    /// <returns>Full paths whose attributes now match the request.</returns>
    public static IReadOnlyList<string> Apply(IEnumerable<AttributeChange> changes, string allowedFolder)
    {
        string folder = PathUtil.Normalize(allowedFolder);
        var changed = new List<string>();
        foreach (var change in changes)
        {
            string path;
            try
            {
                path = PathUtil.Normalize(change.Path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (!PathUtil.AreEqual(Path.GetDirectoryName(path), folder) || (!File.Exists(path) && !Directory.Exists(path)))
            {
                Log.Warn($"Elevated attribute change refused for '{change.Path}' (not directly in '{folder}').");
                continue;
            }

            try
            {
                var before = File.GetAttributes(path);
                if (before.HasFlag(FileAttributes.ReparsePoint))
                {
                    // A link could point outside the allowed folder; never follow it while elevated.
                    Log.Warn($"Elevated attribute change refused for reparse point '{path}'.");
                    continue;
                }

                var after = change.Hidden ? before | FileAttributes.Hidden : before & ~FileAttributes.Hidden;
                if (change.System is bool system)
                {
                    after = system ? after | FileAttributes.System : after & ~FileAttributes.System;
                }

                if (after != before)
                {
                    File.SetAttributes(path, after);
                }

                changed.Add(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Elevated attribute change failed for '{path}'.", ex);
            }
        }

        return changed;
    }

    /// <summary>Request file format: one change per line, "H|S|path" with H = 1/0 and S = 1/0/- (unchanged).</summary>
    public static string Serialize(IEnumerable<AttributeChange> changes) =>
        string.Join('\n', changes.Select(c => $"{(c.Hidden ? '1' : '0')}|{(c.System is null ? '-' : c.System.Value ? '1' : '0')}|{c.Path}"));

    public static IReadOnlyList<AttributeChange> Parse(string text)
    {
        var result = new List<AttributeChange>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('|', 3);
            if (parts.Length != 3 || parts[0] is not ("0" or "1") || parts[1] is not ("0" or "1" or "-") || parts[2].Length == 0)
            {
                continue;
            }

            bool? system = parts[1] == "-" ? null : parts[1] == "1";
            result.Add(new AttributeChange(parts[2], parts[0] == "1", system));
        }

        return result;
    }
}
