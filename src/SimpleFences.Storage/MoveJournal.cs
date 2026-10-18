using System.Text;
using System.Text.Json;
using SimpleFences.Core.FileOps;

namespace SimpleFences.Storage;

/// <summary>JSON Lines audit trail of file operations (moves.log), rotated at ~2 MB (one previous file kept).</summary>
public sealed class MoveJournal : IMoveJournal
{
    private const long MaxBytes = 2_000_000;
    private readonly string _path;
    private readonly object _gate = new();

    public MoveJournal(string path)
    {
        _path = path;
    }

    public void Record(MoveRecord record)
    {
        string line = JsonSerializer.Serialize(record, CompactJson.Default.MoveRecord) + Environment.NewLine;
        lock (_gate)
        {
            var info = new FileInfo(_path);
            if (info.Exists && info.Length > MaxBytes)
            {
                File.Move(_path, _path + ".1", overwrite: true);
            }

            File.AppendAllText(_path, line, Encoding.UTF8);
        }
    }
}

[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
[System.Text.Json.Serialization.JsonSerializable(typeof(MoveRecord))]
internal sealed partial class CompactJson : System.Text.Json.Serialization.JsonSerializerContext
{
}
