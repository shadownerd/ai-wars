# AI Wars — Design & Build Plan

A tiny RTS where two players (eventually two LLM agents, e.g. ChatGPT Desktop vs Claude Desktop)
fight on a square grid map. Players only make **economic and placement decisions**; all fighting
is automatic. First milestone is a human-playable game. The AI/MCP layer comes after.

---

## 1. Core rules

### Map
- Square grid, default **16 × 16** cells. Town halls start in opposite corners.
- Buildings occupy exactly one cell and **block movement**. Walls of houses are a legitimate defence.
- Units move in continuous 2D space but path over the grid.

### Buildings (3 + town hall)
| Building   | Cost | Build time | HP   | Notes |
|------------|-----:|-----------:|-----:|-------|
| Town Hall  | —    | —          | 1500 | Provides base population. **Shoots** nearby enemies (range 5). Lose it = lose the game. |
| Farm       | 50   | 10 s       | 200  | Produces 2 gold / s on its own once complete. No workers. |
| House      | 60   | 10 s       | 250  | +4 population cap. Cheap wall piece. |
| Barracks   | 100  | 20 s       | 400  | Trains soldiers. Queue of up to 5. |

**Placement rule:** a new building needs an empty cell within **radius 2** (Chebyshev) of any
allied building, including ones still under construction. This makes expansion incremental and visible:
a forward barracks is a deliberate, attackable commitment.

### Units (3)
| Unit     | Cost | Train time | HP  | Dmg | Range | Speed | Pop | Trained at |
|----------|-----:|-----------:|----:|----:|------:|------:|----:|------------|
| Melee    | 40   | 10 s       | 60  | 8   | 1     | 1.5   | 1   | Barracks   |
| Archer   | 50   | 12 s       | 35  | 7   | 4     | 1.5   | 1   | Barracks   |
| Knight   | 120  | 25 s       | 150 | 14  | 1     | 1.2   | 2   | Barracks   |

Rock–paper–scissors damage bonus (×1.5): **Archer → Melee**, **Melee → Knight**, **Knight → Archer**.

### Economy
- Start: 1 town hall, 2 farms adjacent to it, **150 gold**.
- Every completed farm yields **2 gold / s**. Farms under construction yield nothing.
- Population cap = 6 (town hall) + 4 per house. Training is blocked at cap.

### Automatic combat
- Soldiers spawn next to their barracks and **march toward the nearest enemy building** (by path
  distance, through a flow field that treats all buildings as blockers).
- On the way they attack any enemy unit inside their attack range; melee units will also step
  toward an enemy unit within a short aggro radius.
- When an enemy building is in range they attack it. Because walls are buildings, walled-in bases
  get sieged, not bypassed.
- Town hall fires at the nearest enemy unit within range 5 (10 dmg / s).
- **Win:** the enemy town hall reaches 0 HP.

### Command set (the same for human, bot and AI)
| Command | Args | Effect |
|---------|------|--------|
| `build` | building, x, z | Start construction if legal and affordable. |
| `train` | unit, buildingId (optional) | Queue a unit at a barracks. If no id, picks the shortest queue. |
| `idle`  | — | Do nothing this round. |

All commands are plain data (`SimCommand`) so human UI, test bot, replay log and the MCP server
feed the simulation identically. An agent may issue any number of commands per round; they are applied in order.

---

## 2. Architecture

```
Assets/AIWars/Scripts
├── Sim/        Pure C#. No UnityEngine. Deterministic. Unit-testable.
│   ├── SimConfig.cs        All tunables (costs, HP, timers, grid size, seed)
│   ├── SimTypes.cs         Enums, ids, small structs
│   ├── SimCommand.cs       Command records + validation result
│   ├── Simulation.cs       State + Step(dt) + Apply(command)
│   ├── FlowField.cs        Multi-source Dijkstra over the grid, per player
│   ├── Snapshot.cs         Text observation per player (what the agent sees)
│   ├── CommandParser.cs    Agent text grammar -> SimCommand
│   └── SimpleBot.cs        Scripted opponent with personalities
├── Runtime/    Unity glue. Reads the sim, never writes it except via commands.
│   ├── GameBootstrap.cs    Creates everything at runtime (camera, light, ground, views, HUD)
│   ├── GameRunner.cs       Owns the Simulation and the clock (fixed step, speed, pause)
│   ├── MapView.cs          Spawns/updates building & unit visuals + HP bars
│   ├── PlacementInput.cs   Mouse → cell, legal-cell highlights
│   ├── GameRecorder.cs     Runs/ ledger, per-game jsonl, agent memory files
│   └── Net/McpServer.cs    MCP (Streamable HTTP) server + Net/AIWarsTools.cs tool handlers
└── UI/
    └── DebugHud.cs         uGUI built from code: resources, build/train buttons, snapshot panel
```

Key principles that make the AI layer a drop-in later:
1. **Sim is pure C#** and steps at a fixed rate (10 Hz). Rendering interpolates nothing fancy; it
   just mirrors state every frame.
2. **Clock is separate.** Real-time for humans. For AI play the runner advances one round of
   steps, then waits for the agent's commands (lockstep) — same sim, no hacks.
3. **Snapshot is the observation.** The HUD's text panel shows exactly what the AI will see, so the
   observation is validated while playing by hand.
4. **Both commands apply at the same instant** at the start of a round, so neither side gets a
   timing advantage.

---

## 3. Milestones

- [x] M0 — Design agreed.
- [x] **M1 — Playable prototype.** Sim, 3D debug scene, HUD, test bot. Verified: bot-vs-bot match runs to a win, click-to-place and train work.
- [x] M2 — Agent layer, hosted INSIDE Unity (no Node bridge): rounds mode (sim pauses for the agent's
      commands each 5 s round; any number per round, applied in order), an MCP server over Streamable HTTP that lives and dies with Play mode,
      tools `read_rules`, `get_status`, `start_game`, `wait_for_turn`, `submit_command`, `suggest_sites`,
      `get_game_log`, `read_memory`, `write_memory`, `get_results`. Every game recorded to `Runs/`.
      Bot personalities (balanced, rusher, boomer, turtle). See `Docs/RUNBOOK.md`.
- [ ] M3 — Agent vs bot training runs with Claude Code (`Tools/train.sh`), analysis (`Tools/analyze_runs.py`),
      harder bot levels once the agent wins reliably.
- [ ] M4 — Second agent (ChatGPT via HTTPS tunnel) and agent-vs-agent lockstep with timeouts.

---

## 4. Open tuning questions (decide by playing)
- Is radius-2 adjacency too tight / too loose for a 16×16 map?
- Does the town hall attack make early rushes useless, or is it still worth a knight rush?
- Farm income vs unit cost pacing: a game should last roughly 5–10 minutes.

---

## 5. How to play the prototype (M1)

1. Open `Assets/Scenes/SampleScene.unity` and press Play. `GameBootstrap` creates everything at runtime; no scene setup needed.
2. Default: **P1 = you (bottom-left, blue)**, **P2 = bot (top-right, red)**. Toggle with the `P1:`/`P2:` buttons; `Control:` picks which side your mouse commands.
3. Build: press **F / H / B** (or the buttons), then click a green cell. Shift-click keeps placing. Esc / right-click cancels.
4. Train: **1 melee, 2 archer, 3 knight** (or the buttons). Click a barracks first to train there; otherwise the shortest queue is used.
5. **Space** pauses, `1x/2x/4x` sets speed, **Snapshot** shows the exact text observation an AI agent will receive for the controlled side.
6. WASD / arrows pan, scroll zooms.

Tuning: `AIWars > Create Config Asset` makes `Assets/AIWars/Resources/AIWarsConfig.asset`; every cost, HP, timer and the grid size live there and are picked up on the next Play.

## 6. Notes from the first playtests
- Buildings start at 10% HP and grow to full over construction time, so a forward barracks is fragile while it goes up (intended).
- Soldiers spawn on the free cell next to their barracks that is closest (by path) to the enemy.
- Map clicks are routed through the HUD's full-screen `MapPointerCatcher` (UI event path) rather than polling `Mouse.current`; this keeps real and simulated input identical.
- The test bot (`SimpleBot`) is intentionally weak; it exists to apply pressure, not to be fair.
