# AI Grid — CLI

A multiplayer economic strategy game about building AI infrastructure, playable entirely in the terminal. Bid on data-center facilities, secure electricity, water, chips, and bandwidth, expand across a map of hub cities, and serve more inference demand than your rivals.

This started from a simple want: play a board game with friends with live voice/video chat built in — the way shooters do voice, but for board games. The CLI is the playable core of that idea, built first so the rules, bots, and balance could be proven before graphics. A mobile/web version with the social layer is in build separately and is not part of this repo.

## Play

Download a release binary for Windows, macOS, or Linux from [Releases](../../releases), or build from source with the .NET 8 SDK:

```bash
dotnet run --project src/AIGrid.ConsoleClient
```

No arguments starts an interactive setup (humans, bot count and difficulty, guidance level, map). Or specify seats directly:

```bash
dotnet run --project src/AIGrid.ConsoleClient -- human,planner          # you + the strong bot
dotnet run --project src/AIGrid.ConsoleClient -- human,human,greedy     # hot-seat pair + easy bot
dotnet run --project src/AIGrid.ConsoleClient -- planner,planner --seed 42   # all-bot spectator game
dotnet run --project src/AIGrid.ConsoleClient -- --tutorial             # guided first game
dotnet run --project src/AIGrid.ConsoleClient -- --resume               # continue the auto-saved game
```

Maps: US Datacenter Corridor, EU Sovereign Cloud, APAC Grid, Global Backbone (`--map uscorridor|eucloud|apacgrid|backbone`). `--plain` gives a line-mode interface suitable for pipes and agents. `--help` lists everything.

## The technical problems this solves

A board game looks simple until you have to make it deterministic, testable, and playable by bots. The interesting work here:

- **Deterministic rules engine.** The whole game is a phase state machine (`AIGrid.Core`) with a seeded RNG. A game is fully described by seed + seats + move list, so any game replays exactly — that's how `--resume` works (append-only move log, replay on load) and how bugs get reproduced.
- **State hashing for verification.** Canonical state hashing lets tests, the simulator, and future networked play agree on whether two clients see the same game, independent of dictionary ordering or runtime.
- **Legal-move generation as a shared contract.** Bots, the coaching layer, and the UI all consume the same candidate-move generation, so a hint, a bot decision, and a human prompt can never disagree about what's legal.
- **Bots at four strengths.** Random, greedy, heuristic, and a planner that searches ahead — the planner is the default opponent and the balance-testing workhorse.
- **Simulation-driven balance.** `AIGrid.Sim` runs headless batches of bot-vs-bot games and reports outcomes, so tuning changes are measured across hundreds of games instead of argued from one playthrough. All numeric balance lives in `data/game-data.json`, not in code — zero magic numbers in the engine.
- **Conservation invariants.** Resource markets track tokens across market, pool, and facilities with the invariant that the total never changes; violations throw instead of silently corrupting a game.
- **One narration layer, every surface.** Rule explanations and event narration are generated once (`AIGrid.Narration`, `AIGrid.Guidance`) and rendered by the TUI, the plain line-mode, and the coach — so the game explains itself identically everywhere.
- **Terminal as a real UI.** A full-screen TUI (Spectre.Console) with a rendered map, semantic color/glyph tokens with ASCII fallbacks, alternate-screen handling, and terminal restoration on every exit path including Ctrl-C and crashes. The same engine also runs in plain line-mode for pipes and agent drivers.

## Layout

| Project | What it is |
|---|---|
| `src/AIGrid.Core` | Rules engine, model, data loading. No UI, no I/O. |
| `src/AIGrid.Bots` | Four bot policies + legal-move candidates. |
| `src/AIGrid.Narration` | Shared event/rule narration text. |
| `src/AIGrid.Guidance` | Coaching, rules digest, player profile. |
| `src/AIGrid.Sim` | Headless batch simulator for balance work. |
| `src/AIGrid.ConsoleClient` | The playable terminal client (TUI + line mode). |
| `data/game-data.json` | All balance numbers and maps. |

Built largely with AI agents, with the engine/simulator loop used to verify their work.

## Inspiration

AI Grid is an original AI-infrastructure-themed game inspired by classic economic board games, including Power Grid. It does not use or reproduce any artwork, text, maps, or other assets from those games.

## License

PolyForm Noncommercial License 1.0.0 — for noncommercial and research use. See [LICENSE](LICENSE).
