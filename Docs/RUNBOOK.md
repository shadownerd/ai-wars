# Runbook: agent vs bot

## 1. Start the game
Open the project in Unity and press **Play**. The MCP server starts with Play mode and stops when you leave it.
Endpoint: `http://127.0.0.1:7811/mcp` (port is on the `AIWars` object's GameRunner; HUD bottom-right shows it).
Sanity check in a browser or terminal: `curl http://127.0.0.1:7811/` lists the tools.

## 2. Connect an agent
**Claude Code** (recommended first client, no permission prompts in a loop):
```bash
claude mcp add --transport http aiwars http://127.0.0.1:7811/mcp
```
Then in any folder run `claude`, paste the contents of `Docs/AGENT_PROMPT.md`, and watch the Game view.
Unattended loop (N games): `Tools/train.sh 10 balanced 6` (uses `Tools/mcp.json`, verified with Claude Code 2.1.x). Env knobs: `MODEL=sonnet`, `BUDGET=2.50` (USD cap per game, API billing only), `SEEDS="1 2 3"` (rotated per game). Run it from a terminal while Unity stays in Play mode; stop with Ctrl-C between games.

**Claude Desktop**: Settings → Developer → Edit Config, add
```json
{ "mcpServers": { "aiwars": { "command": "npx", "args": ["-y", "mcp-remote", "http://127.0.0.1:7811/mcp"] } } }
```
(`mcp-remote` bridges Desktop's stdio to the local HTTP server.) Restart Desktop, then paste the prompt.

**ChatGPT Desktop** needs a public HTTPS URL: `ngrok http 7811` and add `https://<id>.ngrok.app/mcp` as a connector (developer mode). Not tested yet.

## 3. Tools the agent sees
`read_rules`, `get_status`, `start_game`, `wait_for_turn`, `submit_command`, `suggest_sites`, `get_game_log`, `read_memory`, `write_memory`, `get_results`.
`submit_command` takes any number of commands (one per line), applies them in order, simulates one round (5 s game time at the chosen speed) and returns the next observation, so a game of 60 rounds is ~60 tool calls.

## 4. Where the data goes (for analysis / the video)
```
Runs/results.csv                 ledger: one row per game (agent, bot style, outcome, win_time_s, rounds, ...)
Runs/<run_id>/game.jsonl         per round: both sides' stats, commands, events, the full observation text
Runs/<run_id>/summary.json       outcome + compact round log
Runs/memory/<agent>.md           the agent's current notes
Runs/memory/history/*.md         every version of the notes, timestamped
```
Human and bot-vs-bot games are recorded too (agent column empty), so you have baselines.

Summarise and chart: `python3 Tools/analyze_runs.py` → prints tables and writes `Runs/analysis.md` (and PNG charts if matplotlib is installed).

## 5. Knobs
- GameRunner (inspector or `AIWars > Add Game Runner To Scene`): `RoundSeconds`, `MaxCommandsPerRound` (0 = unlimited), `McpPort`.
- `start_game` args: `bot_style` (balanced/rusher/boomer/turtle/random), `speed` (1 to watch, 4-8 to train), `seed`.
- HUD: P1 mode cycles Human → Bot → Agent; the style button next to a Bot picks its personality.

## 6. Troubleshooting
- "MCP failed: ... port": something else is on 7811; change `McpPort` and the client URL.
- Agent gets `timeout`: the game is paused or Unity is not in Play mode. Unpause / press Play; the agent should call `get_status` then `wait_for_turn`.
- Recompiling scripts while in Play mode restarts the game (domain reload); the agent will see a new round 0 after `start_game`.
