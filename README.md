# AI Wars

A tiny real-time strategy game in Unity that an AI agent can play. The game runs its own MCP server while in Play mode, so an agent such as Claude Code connects to it, reads the rules, and plays full matches against a scripted bot by calling tools.

I built it in November 2026 to see how well a language model can learn a small strategy game from its own notes.

## The game

Two players start in opposite corners of a 16 × 16 grid. Each side makes only **economic and placement decisions**: where to put farms, houses and barracks, and which soldiers to train. All fighting is automatic. Destroy the enemy town hall to win.

- **Three buildings:** farms make gold, houses raise the population cap and work as walls, barracks train soldiers.
- **Three units** in a rock-paper-scissors triangle: archers beat melee, melee beat knights, knights beat archers.
- **Soldiers march by themselves** toward the nearest enemy building through a flow field that treats buildings as blockers.

The full rules are in [Docs/DESIGN.md](Docs/DESIGN.md), and the short version the agent reads is in [Docs/RULES.md](Docs/RULES.md).

## How an agent plays

```
Agent (Claude Code, Claude Desktop, ...)
    │  MCP over HTTP, http://127.0.0.1:7811/mcp
    ▼
MCP server inside the Unity game
    ▼
Simulation: one round = 5 seconds of game time
```

The agent sees ten tools: `read_rules`, `get_status`, `start_game`, `wait_for_turn`, `submit_command`, `suggest_sites`, `get_game_log`, `read_memory`, `write_memory` and `get_results`.

Each call to `submit_command` applies the agent's commands, simulates one round and returns the next observation as text, so a game of 60 rounds is about 60 tool calls. Between games the agent writes notes with `write_memory` and reads them back at the start of the next game. Every game is recorded round by round for later analysis.

## Run it

1. Open the project in **Unity 6000.6.7f1** and press **Play**. The MCP server starts with Play mode.
2. Connect an agent:
   ```bash
   claude mcp add --transport http aiwars http://127.0.0.1:7811/mcp
   ```
3. Run `claude`, paste the contents of [Docs/AGENT_PROMPT.md](Docs/AGENT_PROMPT.md), and watch the Game view.

For unattended games, `Tools/train.sh 10 balanced 6` plays ten games in a row, and `python3 Tools/analyze_runs.py` summarises the results. You can also play by hand, or watch bot against bot. [Docs/RUNBOOK.md](Docs/RUNBOOK.md) has the details, other clients and troubleshooting.

## What is in the code

| Path | What it holds |
|---|---|
| [`Assets/AIWars/Scripts/Sim`](Assets/AIWars/Scripts/Sim) | The simulation as plain C# with no scene objects: rules, flow-field pathing, the command parser, the scripted bot and its personalities. It takes a seed, so games can be repeated |
| [`Assets/AIWars/Scripts/Runtime/Net`](Assets/AIWars/Scripts/Runtime/Net) | The MCP server and the tools it offers |
| [`Assets/AIWars/Scripts/Runtime`](Assets/AIWars/Scripts/Runtime) | The game runner, map view, camera, placement input and the run recorder |
| [`Tools`](Tools) | The batch training script and the run analysis script |

About 3,800 lines of C# in 20 files. It uses only Unity's own packages; there are no third-party assets.

## A first result

In one batch of 12 games against the balanced bot, the agent won 11. Its win times did not get faster across the batch (about 165 seconds on average in the first half, 179 in the second), so on this evidence the notes it kept did not make it better. That is one small batch, not a study.

## How it was built

I designed the game and the experiment, and reviewed and tested the result. The code and documents were written with Claude Code as a coding agent.

## Licence

© 2026 Sahan Randula. All rights reserved. The code is published for reading and review; it is not open source.

More of my work: [sahanrandula.com](https://sahanrandula.com/)
