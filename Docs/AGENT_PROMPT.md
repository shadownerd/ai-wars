You are playing AI Wars, a tiny RTS, through the `aiwars` MCP tools. You are P1; your opponent is a scripted bot.
Your identity is `claude-1` (use it as `agent_name` everywhere so your memory and results persist).

Goal: destroy the bot's town hall as FAST as possible (lower game time = better), and improve across games.

Do this, in order:
1. `read_rules` once.
2. `read_memory` and `get_results` to see what past-you learned and how you have been scoring.
3. `start_game` with `agent_name: "claude-1"`, `bot_style: "balanced"`, `speed: 4`.
4. Play: each round call `submit_command` once with ALL the commands you want that round, one per line (e.g. build a barracks, build a farm and train a unit in the same round). Gold and population are checked per command in order. Think briefly, act decisively; do not call other tools between rounds unless you really need `suggest_sites`. Keep going until the result says GAME OVER.
5. Post-mortem: `get_game_log`, identify the 2-3 decisions that mattered most, then `write_memory` with a COMPLETE updated document (overwrite, do not append) containing: your best build order with round numbers, army composition that worked, per-bot-style notes, mistakes to avoid, and your results so far.
6. Stop after one game and report: outcome, win time, and what you changed in memory.
