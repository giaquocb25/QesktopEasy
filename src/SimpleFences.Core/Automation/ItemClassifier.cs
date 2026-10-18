using SimpleFences.Core.Weather;

namespace SimpleFences.Core.Automation;

/// <summary>What an item on the Desktop is mostly used for. Decided on the PC from its name only (no AI service).</summary>
public enum ItemCategory
{
    Work,
    Office,
    Development,
    Gaming,
    Communication,
    Utilities,
    Other,
}

/// <summary>
/// Local, rule-based classification of Desktop items: file extension, and for shortcuts the program they start.
/// Deliberately simple and predictable; anything unclear is <see cref="ItemCategory.Other"/>.
/// </summary>
public static class ItemClassifier
{
    private static readonly Dictionary<string, ItemCategory> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Office documents
        [".doc"] = ItemCategory.Office, [".docx"] = ItemCategory.Office, [".odt"] = ItemCategory.Office, [".rtf"] = ItemCategory.Office,
        [".xls"] = ItemCategory.Office, [".xlsx"] = ItemCategory.Office, [".xlsm"] = ItemCategory.Office, [".ods"] = ItemCategory.Office, [".csv"] = ItemCategory.Office,
        [".ppt"] = ItemCategory.Office, [".pptx"] = ItemCategory.Office, [".odp"] = ItemCategory.Office, [".pdf"] = ItemCategory.Office,
        [".txt"] = ItemCategory.Office, [".md"] = ItemCategory.Office, [".one"] = ItemCategory.Office, [".xps"] = ItemCategory.Office,

        // Development
        [".cs"] = ItemCategory.Development, [".csproj"] = ItemCategory.Development, [".sln"] = ItemCategory.Development, [".slnx"] = ItemCategory.Development,
        [".py"] = ItemCategory.Development, [".ipynb"] = ItemCategory.Development, [".js"] = ItemCategory.Development, [".ts"] = ItemCategory.Development,
        [".java"] = ItemCategory.Development, [".cpp"] = ItemCategory.Development, [".c"] = ItemCategory.Development, [".h"] = ItemCategory.Development,
        [".go"] = ItemCategory.Development, [".rs"] = ItemCategory.Development, [".php"] = ItemCategory.Development, [".sql"] = ItemCategory.Development,
        [".json"] = ItemCategory.Development, [".xml"] = ItemCategory.Development, [".yaml"] = ItemCategory.Development, [".yml"] = ItemCategory.Development,
        [".ps1"] = ItemCategory.Development, [".sh"] = ItemCategory.Development, [".bat"] = ItemCategory.Development, [".cmd"] = ItemCategory.Development,
        [".code-workspace"] = ItemCategory.Development,

        // Work tools (remote work, VPN)
        [".rdp"] = ItemCategory.Work, [".ica"] = ItemCategory.Work, [".ovpn"] = ItemCategory.Work,
    };

    /// <summary>Program file names (without extension) → category, for shortcuts and executables.</summary>
    private static readonly (string Program, ItemCategory Category)[] Programs =
    [
        ("winword", ItemCategory.Office), ("excel", ItemCategory.Office), ("powerpnt", ItemCategory.Office), ("onenote", ItemCategory.Office),
        ("acrord32", ItemCategory.Office), ("acrobat", ItemCategory.Office), ("foxitpdfreader", ItemCategory.Office), ("soffice", ItemCategory.Office),
        ("wps", ItemCategory.Office), ("et", ItemCategory.Office), ("wpp", ItemCategory.Office), ("notepad++", ItemCategory.Office),

        ("code", ItemCategory.Development), ("devenv", ItemCategory.Development), ("rider64", ItemCategory.Development), ("idea64", ItemCategory.Development),
        ("pycharm64", ItemCategory.Development), ("webstorm64", ItemCategory.Development), ("studio64", ItemCategory.Development), ("cursor", ItemCategory.Development),
        ("git-bash", ItemCategory.Development), ("githubdesktop", ItemCategory.Development), ("sourcetree", ItemCategory.Development), ("wt", ItemCategory.Development),
        ("postman", ItemCategory.Development), ("docker desktop", ItemCategory.Development), ("ssms", ItemCategory.Development), ("dbeaver", ItemCategory.Development),

        ("steam", ItemCategory.Gaming), ("epicgameslauncher", ItemCategory.Gaming), ("battle.net", ItemCategory.Gaming), ("riotclientservices", ItemCategory.Gaming),
        ("leagueclient", ItemCategory.Gaming), ("valorant", ItemCategory.Gaming), ("eadesktop", ItemCategory.Gaming), ("origin", ItemCategory.Gaming),
        ("ubisoftconnect", ItemCategory.Gaming), ("upc", ItemCategory.Gaming), ("galaxyclient", ItemCategory.Gaming), ("garena", ItemCategory.Gaming),
        ("minecraftlauncher", ItemCategory.Gaming), ("xboxapp", ItemCategory.Gaming), ("playnite.desktopapp", ItemCategory.Gaming),

        ("zalo", ItemCategory.Communication), ("telegram", ItemCategory.Communication), ("discord", ItemCategory.Communication), ("slack", ItemCategory.Communication),
        ("teams", ItemCategory.Communication), ("ms-teams", ItemCategory.Communication), ("zoom", ItemCategory.Communication), ("skype", ItemCategory.Communication),
        ("whatsapp", ItemCategory.Communication), ("messenger", ItemCategory.Communication), ("outlook", ItemCategory.Communication), ("thunderbird", ItemCategory.Communication),
        ("viber", ItemCategory.Communication), ("signal", ItemCategory.Communication), ("line", ItemCategory.Communication),

        ("anydesk", ItemCategory.Work), ("teamviewer", ItemCategory.Work), ("ultraviewer_desktop", ItemCategory.Work), ("mstsc", ItemCategory.Work),
        ("forticlient", ItemCategory.Work), ("openvpn-gui", ItemCategory.Work), ("misa", ItemCategory.Work),

        ("chrome", ItemCategory.Utilities), ("msedge", ItemCategory.Utilities), ("firefox", ItemCategory.Utilities), ("brave", ItemCategory.Utilities),
        ("opera", ItemCategory.Utilities), ("browser", ItemCategory.Utilities), ("explorer", ItemCategory.Utilities), ("calc", ItemCategory.Utilities),
        ("notepad", ItemCategory.Utilities), ("mspaint", ItemCategory.Utilities), ("snippingtool", ItemCategory.Utilities), ("7zfm", ItemCategory.Utilities),
        ("winrar", ItemCategory.Utilities), ("vlc", ItemCategory.Utilities), ("spotify", ItemCategory.Utilities), ("obs64", ItemCategory.Utilities),
        ("unikey", ItemCategory.Utilities), ("evkey", ItemCategory.Utilities), ("ccleaner64", ItemCategory.Utilities),
    ];

    /// <summary>Words in a box name that tell its purpose (accents ignored).</summary>
    private static readonly (string Word, ItemCategory Category)[] BoxNameWords =
    [
        ("cong viec", ItemCategory.Work), ("work", ItemCategory.Work), ("du an", ItemCategory.Work), ("project", ItemCategory.Work),
        ("tai lieu", ItemCategory.Office), ("van ban", ItemCategory.Office), ("document", ItemCategory.Office), ("office", ItemCategory.Office), ("hoc tap", ItemCategory.Office),
        ("lap trinh", ItemCategory.Development), ("code", ItemCategory.Development), ("dev", ItemCategory.Development),
        ("tro choi", ItemCategory.Gaming), ("game", ItemCategory.Gaming),
        ("lien lac", ItemCategory.Communication), ("chat", ItemCategory.Communication), ("nhan tin", ItemCategory.Communication), ("communication", ItemCategory.Communication),
        ("ung dung", ItemCategory.Utilities), ("tien ich", ItemCategory.Utilities), ("app", ItemCategory.Utilities), ("tool", ItemCategory.Utilities), ("cong cu", ItemCategory.Utilities),
    ];

    /// <param name="shortcutTarget">For a .lnk, the program it starts (if known); for a .url, its address.</param>
    public static ItemCategory Classify(string fileName, bool isDirectory, string? shortcutTarget = null)
    {
        if (isDirectory)
        {
            return ItemCategory.Other;
        }

        string extension = Path.GetExtension(fileName);
        if (extension.Equals(".url", StringComparison.OrdinalIgnoreCase))
        {
            string address = shortcutTarget ?? string.Empty;
            if (address.StartsWith("steam:", StringComparison.OrdinalIgnoreCase) || address.StartsWith("com.epicgames.launcher:", StringComparison.OrdinalIgnoreCase)
                || address.StartsWith("uplay:", StringComparison.OrdinalIgnoreCase) || address.StartsWith("battlenet:", StringComparison.OrdinalIgnoreCase))
            {
                return ItemCategory.Gaming;
            }

            return ByProgramName(Path.GetFileNameWithoutExtension(fileName)) ?? ItemCategory.Utilities;
        }

        if (extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            string? target = extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ? fileName : shortcutTarget;
            if (!string.IsNullOrEmpty(target))
            {
                if (Extensions.TryGetValue(Path.GetExtension(target), out var documentCategory))
                {
                    return documentCategory; // a shortcut to a document
                }

                if (ByProgramName(Path.GetFileNameWithoutExtension(target)) is { } program)
                {
                    return program;
                }

                if (LooksLikeGameFolder(target))
                {
                    return ItemCategory.Gaming;
                }
            }

            // The shortcut's own name ("Zalo.lnk", "Steam.lnk") when the target is unknown or generic.
            return ByProgramName(Path.GetFileNameWithoutExtension(fileName)) ?? ItemCategory.Utilities;
        }

        return Extensions.TryGetValue(extension, out var category) ? category : ItemCategory.Other;
    }

    /// <summary>The category a box is for, from its name ("Tài liệu" → Office), when the user did not set one.</summary>
    public static ItemCategory? FromBoxName(string? name)
    {
        string normalized = " " + WeatherPlaces.Normalize(name ?? string.Empty) + " ";
        foreach (var (word, category) in BoxNameWords)
        {
            if (normalized.Contains(" " + word + " ", StringComparison.Ordinal) || normalized.Contains(" " + word + "s ", StringComparison.Ordinal))
            {
                return category;
            }
        }

        return null;
    }

    /// <summary>Temporary, partial or system files that are never suggested or cleaned up.</summary>
    public static bool IsIgnored(string fileName) =>
        fileName.StartsWith("~$", StringComparison.Ordinal) || fileName.StartsWith('.')
        || fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || fileName.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(fileName).ToLowerInvariant() is ".tmp" or ".crdownload" or ".part" or ".partial" or ".download" or ".opdownload";

    private static ItemCategory? ByProgramName(string name)
    {
        string n = name.Trim().ToLowerInvariant();
        foreach (var (program, category) in Programs)
        {
            if (n == program || n.Replace(" ", string.Empty) == program.Replace(" ", string.Empty))
            {
                return category;
            }
        }

        // Friendly shortcut names: "Microsoft Word", "Google Chrome", "Zalo PC".
        string words = " " + WeatherPlaces.Normalize(name) + " ";
        if (words.Contains(" word ") || words.Contains(" excel ") || words.Contains(" powerpoint ") || words.Contains(" acrobat "))
        {
            return ItemCategory.Office;
        }

        if (words.Contains(" visual studio ") || words.Contains(" vs code ") || words.Contains(" github ") || words.Contains(" terminal "))
        {
            return ItemCategory.Development;
        }

        if (words.Contains(" steam ") || words.Contains(" epic games ") || words.Contains(" riot ") || words.Contains(" league of legends ") || words.Contains(" garena "))
        {
            return ItemCategory.Gaming;
        }

        if (words.Contains(" zalo ") || words.Contains(" telegram ") || words.Contains(" discord ") || words.Contains(" zoom ") || words.Contains(" teams ") || words.Contains(" messenger "))
        {
            return ItemCategory.Communication;
        }

        if (words.Contains(" chrome ") || words.Contains(" edge ") || words.Contains(" firefox ") || words.Contains(" coc coc "))
        {
            return ItemCategory.Utilities;
        }

        return null;
    }

    private static bool LooksLikeGameFolder(string path)
    {
        string p = path.Replace('/', '\\').ToLowerInvariant();
        return p.Contains("\\steamapps\\") || p.Contains("\\epic games\\") || p.Contains("\\riot games\\") || p.Contains("\\garena\\") || p.Contains("\\xboxgames\\");
    }
}
