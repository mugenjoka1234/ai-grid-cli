using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;
using AIGrid.Sim.Bots;

namespace AIGrid.ConsoleClient.Guidance
{

public sealed record CoachCard(string Id, string Text);

/// <summary>
/// The live coaching layer (the onboarding design): state-triggered, first-encounter,
/// once-then-silent cards rendered above the prompt the human is already blocked on.
/// Primer-class cards fire at Full only; situational cards at Full and Tips; Off is
/// silent. Callers persist the seen-set (PlayerProfile).
/// </summary>
public static class Coach
{
    private const int EndNearDistance = 3;

    public static IReadOnlyList<CoachCard> Cards(GameEngine engine, InputRequest pending,
        CoachLevel level, ISet<string> seen)
    {
        var cards = new List<CoachCard>();
        if (level == CoachLevel.Off)
            return cards;
        var state = engine.State;
        var player = state.GetPlayer(pending.PlayerId);
        var capacity = player.Facilities.Sum(f => f.RegionsServed);
        var cap = player.MaxFacilities;

        void FireOnce(string id, Func<string> text, bool condition = true)
        {
            if (condition && seen.Add(id))
                cards.Add(new CoachCard(id, text()));
        }

        if (level == CoachLevel.Full)
        {
            // Primer class: the first encounter with each decision surface.
            switch (pending.Kind)
            {
                case InputKind.NominateOrPass:
                    FireOnce("phase2-first", () => GuidanceTexts.Phase2First(engine)); break;
                case InputKind.BidOrPass:
                    FireOnce("bid-first", () => GuidanceTexts.BidFirst(engine)); break;
                case InputKind.BuyOrDone:
                    FireOnce("phase3-first", () => GuidanceTexts.Phase3First(engine)); break;
                case InputKind.ConnectOrDone:
                    FireOnce("phase4-first", () => GuidanceTexts.Phase4First(engine)); break;
                case InputKind.DeclareService:
                    FireOnce("serve-first", () => GuidanceTexts.ServeFirst(engine)); break;
                case InputKind.ScrapFacility:
                    FireOnce("scrap-first", () => GuidanceTexts.ScrapFirst(engine, cap)); break;
            }
            FireOnce("round2", () => GuidanceTexts.Round2(engine), state.Round == 2);
            FireOnce("coach-fade", () => GuidanceTexts.CoachFade(engine), state.Round == 3);
        }

        // Situational class (Full + Tips): new events and binding constraints.
        FireOnce("step2-begins", () => GuidanceTexts.Step2Begins(engine),
            state.Step >= GameStep.Step2);
        FireOnce("step3-begins", () => GuidanceTexts.Step3Begins(engine),
            state.Step == GameStep.Step3);
        var leader = state.Players.OrderByDescending(p => p.ConnectedRegionCount).First();
        var away = engine.Data.ForPlayers(state.Players.Count).EndTrigger
                   - leader.ConnectedRegionCount;
        FireOnce("end-near", () => GuidanceTexts.EndNear(engine, leader.Id, away),
            away is > 0 and <= EndNearDistance);
        FireOnce("scrap-warning", () => GuidanceTexts.ScrapWarning(engine, cap),
            pending.Kind is InputKind.NominateOrPass or InputKind.BidOrPass
            && player.Facilities.Count >= cap);
        FireOnce("bind-network", () => GuidanceTexts.BindNetwork(engine, capacity, player.ConnectedRegionCount),
            pending.Kind == InputKind.ConnectOrDone
            && capacity - player.ConnectedRegionCount >= 2);
        FireOnce("bind-capacity", () => GuidanceTexts.BindCapacity(engine, capacity, player.ConnectedRegionCount),
            pending.Kind is InputKind.NominateOrPass or InputKind.DeclareService
            && player.ConnectedRegionCount - capacity >= 2);
        var starved = player.Facilities.FirstOrDefault(f => f.Consumption > 0 && !f.CanActivate);
        FireOnce("fuel-starved", () => GuidanceTexts.FuelStarved(engine, starved!.Tier),
            pending.Kind == InputKind.BuyOrDone && starved != null);

        return cards;
    }

    /// <summary>The pull-based Hint (OD1: always available, never auto-plays, reasoning
    /// not shown): the strong bot's move for the current position, described.</summary>
    public static string Hint(GameEngine engine)
    {
        var move = new Sim.Bots.PlannerBot().ChooseMove(engine);
        return $"HINT · planner would: {MoveDescription.Of(move)}";
    }
}
}
