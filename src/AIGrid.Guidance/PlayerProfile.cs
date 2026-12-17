using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace AIGrid.ConsoleClient.Guidance
{

public enum CoachLevel { Full, Tips, Off }

/// <summary>
/// Machine-local onboarding memory (ONBOARDING_GUIDANCE.md OD2): the coach's fade ladder
/// only works if it survives launches. Full for game 1 → Tips after one completed game →
/// Off after two; the wizard always allows overriding.
/// </summary>
public sealed class PlayerProfile
{
    public bool PrimerSeen { get; set; }
    public HashSet<string> SeenConcepts { get; set; } = new();
    public int GamesCompleted { get; set; }
    /// <summary>Explicit override chosen in the wizard/flags; null = follow the ladder.</summary>
    public string? CoachOverride { get; set; }

    [JsonIgnore]
    public CoachLevel DerivedLevel =>
        CoachOverride switch
        {
            "full" => CoachLevel.Full,
            "tips" => CoachLevel.Tips,
            "off" => CoachLevel.Off,
            _ => GamesCompleted switch { 0 => CoachLevel.Full, 1 => CoachLevel.Tips, _ => CoachLevel.Off },
        };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aigrid", "profile.json");

    public static PlayerProfile Load(string path)
    {
        if (!File.Exists(path))
            return new PlayerProfile();
        try
        {
            return JsonConvert.DeserializeObject<PlayerProfile>(File.ReadAllText(path))
                   ?? new PlayerProfile();
        }
        catch (JsonException)
        {
            return new PlayerProfile(); // a corrupt profile must never block a game
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonConvert.SerializeObject(this, Formatting.Indented));
    }
}
}
