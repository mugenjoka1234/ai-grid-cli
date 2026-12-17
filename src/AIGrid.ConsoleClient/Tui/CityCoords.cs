using Newtonsoft.Json.Linq;

namespace AIGrid.ConsoleClient.Tui;

/// <summary>
/// City x/y positions for the terminal map, read straight from the data file's `maps`
/// collection — Core's Region model stays coordinate-free on purpose (coordinates are
/// presentation data).
/// </summary>
public static class CityCoords
{
    public static IReadOnlyDictionary<string, (int X, int Y)> LoadDefault() => ForMap("uscorridor");

    public static IReadOnlyDictionary<string, (int X, int Y)> ForMap(string mapId) =>
        Load(Path.Combine(AppContext.BaseDirectory, "game-data.json"), mapId);

    public static IReadOnlyDictionary<string, (int X, int Y)> Load(string jsonPath, string mapId = "uscorridor")
    {
        var root = JObject.Parse(File.ReadAllText(jsonPath));
        var cities = (JArray)root["maps"]![mapId]!["cities"]!;
        return cities.ToDictionary(
            c => (string)c["id"]!,
            c => ((int)c["x"]!, (int)c["y"]!));
    }
}

/// <summary>Curated display codes per map (Verifier finding: id[..3] can collide in
/// spirit — sea/sac/san/sal/sil). Only cities with an explicit "code" appear; the rest
/// fall back to id[..3] inside MapGrid.</summary>
public static class CityCodes
{
    public static IReadOnlyDictionary<string, string> ForMap(string mapId)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "game-data.json");
        var cities = (JArray)JObject.Parse(File.ReadAllText(path))["maps"]![mapId]!["cities"]!;
        return cities
            .Where(c => c["code"] != null)
            .ToDictionary(c => (string)c["id"]!, c => (string)c["code"]!);
    }
}
