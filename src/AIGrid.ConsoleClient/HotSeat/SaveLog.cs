using AIGrid.Core.Engine;
using AIGrid.Core.Model;
using Newtonsoft.Json.Linq;

namespace AIGrid.ConsoleClient.HotSeat;

/// <summary>
/// Crash-only persistence (CLI best-practices audit #2): line 1 is a JSON header
/// (seed + seats), every line after is one move. Appended synchronously on every move, so
/// the log is complete at any instant; a finished game deletes it. (seed, seats, moves)
/// is already the engine's deterministic replay format — restoring is just re-submitting.
/// </summary>
public sealed class SaveLog
{
    private readonly string _path;

    private SaveLog(string path) => _path = path;

    public static SaveLog Start(string path, ulong seed, IReadOnlyList<string> seats,
        string mapId = "uscorridor")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, new JObject
        {
            ["seed"] = seed,
            ["seats"] = new JArray(seats),
            ["map"] = mapId,
        }.ToString(Newtonsoft.Json.Formatting.None) + "\n");
        return new SaveLog(path);
    }

    /// <summary>Reattach to an existing log after --resume: appends continue, nothing truncates.</summary>
    public static SaveLog Open(string path) => new(path);

    public void Append(Move move) => File.AppendAllText(_path, MoveCodec.Write(move) + "\n");

    /// <summary>Finished games leave no stale resume bait.</summary>
    public void Complete() => File.Delete(_path);

    public static (ulong Seed, IReadOnlyList<string> Seats, string MapId, IReadOnlyList<Move> Moves)
        Load(string path)
    {
        var lines = File.ReadAllLines(path).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var header = JObject.Parse(lines[0]);
        return ((ulong)header["seed"]!,
            ((JArray)header["seats"]!).Select(s => (string)s!).ToList(),
            (string?)header["map"] ?? "uscorridor", // older logs
            lines.Skip(1).Select(MoveCodec.Parse).ToList());
    }
}
