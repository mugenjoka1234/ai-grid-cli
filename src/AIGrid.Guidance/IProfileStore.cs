using AIGrid.ConsoleClient.Guidance;

namespace AIGrid.Guidance
{

/// <summary>
/// Persistence seam for <see cref="PlayerProfile"/> (the coaching layer, the spec): the console
/// client persists to a file (`FileProfileStore`); graphical client persists to `platform preferences`
/// (`the graphical client store`). Wiring a caller onto one of these is a later phase.
/// </summary>
public interface IProfileStore
{
    PlayerProfile Load();
    void Save(PlayerProfile p);
}
}
