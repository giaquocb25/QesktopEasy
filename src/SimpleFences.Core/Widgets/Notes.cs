namespace SimpleFences.Core.Widgets;

/// <summary>A sticky note. The text belongs to the user: it is only removed when the user deletes the note.</summary>
public sealed class NoteModel
{
    public const int MaxLength = 20_000;

    /// <summary>Colours offered for notes (name → background); text colour follows the brightness.</summary>
    public static readonly IReadOnlyList<(string Name, string Color)> Palette =
    [
        ("yellow", "#FFF4B8"),
        ("green", "#D8F5D0"),
        ("blue", "#D6E9FF"),
        ("pink", "#FFD9E6"),
        ("purple", "#E7DCFF"),
        ("dark", "#2B2D33"),
    ];

    public string Id { get; set; } = WidgetModel.NewId();

    public string Text { get; set; } = string.Empty;

    /// <summary>A palette name (see <see cref="Palette"/>).</summary>
    public string Color { get; set; } = "yellow";

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public NoteModel Clone() => (NoteModel)MemberwiseClone();

    public static string ColorValue(string name) =>
        Palette.FirstOrDefault(p => p.Name == name).Color ?? Palette[0].Color;
}

/// <summary>Contents of notes.json.</summary>
public sealed class NotesDocument
{
    public int SchemaVersion { get; set; } = 1;

    public List<NoteModel> Notes { get; set; } = [];

    /// <summary>Repairs what a hand-edited or damaged file could contain. Returns what was fixed.</summary>
    public IReadOnlyList<string> Normalize()
    {
        var fixes = new List<string>();
        Notes ??= [];
        int before = Notes.Count;
        Notes = Notes.Where(n => n is not null).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var note in Notes)
        {
            if (string.IsNullOrWhiteSpace(note.Id) || !seen.Add(note.Id))
            {
                note.Id = WidgetModel.NewId();
                seen.Add(note.Id);
                fixes.Add("note id");
            }

            note.Text ??= string.Empty;
            if (note.Text.Length > NoteModel.MaxLength)
            {
                note.Text = note.Text[..NoteModel.MaxLength];
                fixes.Add("note too long");
            }

            if (NoteModel.Palette.All(p => p.Name != note.Color))
            {
                note.Color = NoteModel.Palette[0].Name;
                fixes.Add("note colour");
            }
        }

        if (Notes.Count != before)
        {
            fixes.Add("empty note entries");
        }

        return fixes;
    }
}
