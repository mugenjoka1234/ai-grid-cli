using AIGrid.ConsoleClient.Guidance;
using AIGrid.Guidance;

namespace AIGrid.ConsoleClient;

/// <summary>
/// The console client's <see cref="IProfileStore"/>: profile lives at
/// <see cref="PlayerProfile.DefaultPath"/> (the coaching layer, the spec). Wiring a caller onto
/// this is a later phase.
/// </summary>
public sealed class FileProfileStore : IProfileStore
{
    public PlayerProfile Load() => PlayerProfile.Load(PlayerProfile.DefaultPath);

    public void Save(PlayerProfile p) => p.Save(PlayerProfile.DefaultPath);
}
