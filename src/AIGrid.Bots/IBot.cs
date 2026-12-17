using AIGrid.Core.Engine;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// A move policy: given the engine (whose PendingInput names this bot's player and the
    /// input kind wanted), produce one legal move. Bots never mutate state — the engine
    /// validates and applies. An engine throw on a bot's move is a bug in one of the two.
    /// </summary>
    public interface IBot
    {
        /// <summary>Stable type name ("random"/"greedy"/"heuristic") used in metrics and configs.</summary>
        string Kind { get; }

        Move ChooseMove(GameEngine engine);
    }
}
