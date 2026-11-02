using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AIWars.Sim;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AIWars.Net
{
    /// <summary>The MCP tool surface an agent uses to play one game against the bot and to learn between games.</summary>
    public static class AIWarsTools
    {
        public static void AIWarsToolsRegister(this McpServer s, GameRunner r)
        {
            s.Instructions =
                "AI Wars: a tiny RTS. You are P1 and play against a scripted bot. Flow: read_rules -> read_memory -> get_results -> " +
                "start_game -> repeat submit_command (any number of commands per round, one per line; it returns the next state) until GAME OVER -> " +
                "get_game_log -> write_memory with what you learned. Your score is the game time it takes you to destroy the bot's town hall (lower is better).";

            s.RegisterTool("read_rules", "Full rules of AI Wars (buildings, units, costs, placement rule, combat, command grammar). Read once per session.",
                McpServer.EmptySchema(), (a, ct) => Task.FromResult(ToolResult.Ok(RulesText(r))));

            s.RegisterTool("get_status", "Current server/game status: mode, phase, round, game time, agent name, bot style, speed.",
                McpServer.EmptySchema(), (a, ct) => Task.FromResult(ToolResult.Ok(StatusText(r))));

            s.RegisterTool("start_game",
                "Start a new game: you (P1) versus the bot (P2). Returns the round-0 observation. Call once per game.",
                Schema(
                    ("agent_name", "string", "Your stable identity across games, e.g. 'claude-1'. Memory and results are keyed by it.", true),
                    ("bot_style", "string", "balanced | rusher | boomer | turtle | random (default balanced)", false),
                    ("seed", "integer", "Random seed for bot jitter (default: random).", false),
                    ("speed", "number", "Playback speed of the simulation between rounds, 0.25-16 (default 1 = real time, nice to watch; use 4-8 for fast training).", false)),
                (a, ct) =>
                {
                    string name = a.Value<string>("agent_name") ?? "agent";
                    string styleStr = (a.Value<string>("bot_style") ?? "balanced").Trim().ToLowerInvariant();
                    BotStyle style;
                    if (styleStr == "random") style = (BotStyle)UnityEngine.Random.Range(0, 4);
                    else if (!Enum.TryParse(styleStr, true, out style)) return Task.FromResult(ToolResult.Error("unknown bot_style; use balanced, rusher, boomer, turtle or random"));
                    int seed = a["seed"]?.Type == JTokenType.Integer ? a.Value<int>("seed") : UnityEngine.Random.Range(1, 1_000_000);
                    float speed = a["speed"] != null && a["speed"].Type != JTokenType.Null ? a.Value<float>("speed") : 1f;
                    r.StartAgentGame(name, style, seed, speed);
                    return Task.FromResult(ToolResult.Ok($"Game started. run_id {r.Recorder.RunId}. bot {style}, seed {seed}, speed {r.Speed}x.\n\n" + r.BuildObservation()));
                });

            s.RegisterTool("wait_for_turn",
                "Wait until it is your turn (or the game is over) and return the current observation. Use after start_game if needed, or after a timeout.",
                McpServer.EmptySchema(), (a, ct) => WaitForRound(r, ct, ""));

            s.RegisterTool("submit_command",
                "Submit ALL your commands for this round, one per line (or separated by ';'), e.g. \"build barracks 4 3\\nbuild farm 2 2\\ntrain archer\". " +
                "They are applied in order, each checked on its own (gold is deducted as you go). The round is then simulated and the NEXT observation is returned. " +
                "A rule-breaking command (no gold, illegal cell, pop cap) is reported and skipped; the round still proceeds. If nothing parses, the round stays open. Use 'idle' to do nothing.",
                Schema(("commands", "string", "One or more commands, one per line. Grammar: " + CommandParser.Grammar, false),
                       ("command", "string", "Alias of 'commands' (kept for compatibility).", false)),
                (a, ct) =>
                {
                    string raw = a.Value<string>("commands") ?? a.Value<string>("command") ?? "";
                    var cmds = new List<SimCommand>();
                    var raws = new List<string>();
                    var parseErrors = new List<string>();
                    foreach (var part in raw.Split(new[] { '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string line = part.Trim();
                        if (line.Length == 0) continue;
                        if (CommandParser.TryParse(line, out var cmd, out var err)) { cmds.Add(cmd); raws.Add(line); }
                        else parseErrors.Add($"'{line}': {err}");
                    }
                    if (cmds.Count == 0)
                        return Task.FromResult(ToolResult.Error("no valid command found. " + string.Join(" | ", parseErrors) + " The round is still open; submit again."));
                    var results = new List<CommandResult>();
                    if (!r.SubmitAgentCommands(cmds, raws, results, out var reason))
                        return Task.FromResult(ToolResult.Error(reason));
                    var ack = new StringBuilder();
                    ack.Append("Round ").Append(r.Round).Append(" commands:").AppendLine();
                    for (int i = 0; i < results.Count; i++)
                        ack.Append("  ").Append(cmds[i]).Append(" -> ").Append(results[i].Ok ? "OK: " : "REJECTED: ").Append(results[i].Message).AppendLine();
                    if (cmds.Count > results.Count) ack.Append("  (").Append(cmds.Count - results.Count).Append(" more ignored: per-round limit ").Append(r.MaxCommandsPerRound).Append(")").AppendLine();
                    foreach (var pe in parseErrors) ack.Append("  skipped (syntax): ").Append(pe).AppendLine();
                    ack.AppendLine();
                    return WaitForRound(r, ct, ack.ToString());
                });

            s.RegisterTool("suggest_sites",
                "List legal build cells for you right now, annotated with distance to your town hall and to the enemy town hall (front/mid/rear).",
                Schema(("building", "string", "farm | house | barracks (affects nothing but the cost check note)", false)),
                (a, ct) => Task.FromResult(ToolResult.Ok(SuggestSites(r))));

            s.RegisterTool("get_game_log",
                "Round-by-round log of the current or last game (your economy/army vs the bot's, and what you did each round). Use it for your post-mortem.",
                McpServer.EmptySchema(), (a, ct) => Task.FromResult(ToolResult.Ok(r.Recorder.GetRoundLogText())));

            s.RegisterTool("read_memory",
                "Read your notes from previous games (markdown you wrote with write_memory). Empty on the first game.",
                Schema(("agent_name", "string", "Defaults to the current game's agent_name.", false)),
                (a, ct) =>
                {
                    string name = a.Value<string>("agent_name") ?? r.AgentName;
                    if (string.IsNullOrEmpty(name)) return Task.FromResult(ToolResult.Error("no agent_name known yet; pass agent_name or call start_game first"));
                    string m = GameRecorder.ReadMemory(name);
                    int versions = GameRecorder.MemoryVersionCount(name);
                    return Task.FromResult(ToolResult.Ok(string.IsNullOrEmpty(m) ? $"(no memory yet for {name})" : $"MEMORY for {name} (version {versions}):\n{m}"));
                });

            s.RegisterTool("write_memory",
                "Overwrite your notes for future games. Write the whole document (strategy that worked, what failed, build orders with timings, per-bot-style advice). Every version is archived.",
                Schema(("text", "string", "The complete markdown memory document.", true), ("agent_name", "string", "Defaults to the current game's agent_name.", false)),
                (a, ct) =>
                {
                    string name = a.Value<string>("agent_name") ?? r.AgentName;
                    if (string.IsNullOrEmpty(name)) return Task.FromResult(ToolResult.Error("no agent_name known yet; pass agent_name or call start_game first"));
                    string text = a.Value<string>("text") ?? "";
                    GameRecorder.WriteMemory(name, text);
                    return Task.FromResult(ToolResult.Ok($"memory saved for {name} ({text.Length} chars, version {GameRecorder.MemoryVersionCount(name)}) at {GameRecorder.MemoryPath(name)}"));
                });

            s.RegisterTool("get_results",
                "The results ledger (CSV): outcome and win time of previous games, so you can see whether you are improving.",
                Schema(("agent_name", "string", "Filter by agent (default: current agent; pass '*' for everyone).", false), ("last", "integer", "How many most recent rows (default 20).", false)),
                (a, ct) =>
                {
                    string name = a.Value<string>("agent_name") ?? r.AgentName;
                    if (name == "*") name = null;
                    int last = a["last"]?.Type == JTokenType.Integer ? a.Value<int>("last") : 20;
                    return Task.FromResult(ToolResult.Ok(GameRecorder.ReadResults(name, last)));
                });
        }

        // ------------------------------------------------------------------ helpers

        private static JObject Schema(params (string name, string type, string desc, bool required)[] props)
        {
            var p = new JObject();
            var req = new JArray();
            foreach (var (name, type, desc, required) in props)
            {
                p[name] = new JObject { ["type"] = type, ["description"] = desc };
                if (required) req.Add(name);
            }
            var o = new JObject { ["type"] = "object", ["properties"] = p, ["additionalProperties"] = false };
            if (req.Count > 0) o["required"] = req;
            return o;
        }

        private static Task<ToolResult> WaitForRound(GameRunner r, CancellationToken ct, string prefix)
        {
            if (r.Mode != RunMode.Rounds) return Task.FromResult(ToolResult.Error("no agent game is running; call start_game"));
            if (r.Phase == RoundPhase.WaitingForAgent || r.Phase == RoundPhase.GameOver)
                return Task.FromResult(ToolResult.Ok(prefix + ObservationOrSummary(r)));

            var tcs = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Action handler = null;
            handler = () =>
            {
                r.OnRoundReady -= handler;
                tcs.TrySetResult(ToolResult.Ok(prefix + ObservationOrSummary(r)));
            };
            r.OnRoundReady += handler;
            ct.Register(() => { r.OnRoundReady -= handler; tcs.TrySetResult(ToolResult.Error("server stopping")); });
            return tcs.Task;
        }

        private static string ObservationOrSummary(GameRunner r)
        {
            if (r.Phase != RoundPhase.GameOver) return r.BuildObservation();
            var sim = r.Sim;
            string outcome = sim.Winner == 2 ? "DRAW" : sim.Winner == 0 ? "YOU WON" : "YOU LOST";
            var sb = new StringBuilder();
            sb.Append("GAME OVER: ").Append(outcome).Append(" at ").Append(sim.Time.ToString("0")).Append("s game time, round ").Append(r.Round).AppendLine();
            sb.Append("run_id ").Append(r.Recorder.RunId).Append(" | bot ").Append(r.BotStyles[1]).AppendLine();
            sb.AppendLine("Now: call get_game_log, reflect on what decided the game, then write_memory with an improved plan. Then start_game to play again.");
            sb.AppendLine();
            sb.Append(Snapshot.ToText(sim, 0, includeMap: true, includeLegalCells: false));
            return sb.ToString();
        }

        private static string StatusText(GameRunner r)
        {
            var sb = new StringBuilder();
            sb.Append("mode ").Append(r.Mode).Append(" | phase ").Append(r.Phase).Append(" | round ").Append(r.Round)
              .Append(" | game time ").Append(r.Sim.Time.ToString("0")).Append("s | speed ").Append(r.Speed).Append("x")
              .Append(r.Paused ? " | PAUSED" : "").AppendLine();
            sb.Append("agent ").Append(string.IsNullOrEmpty(r.AgentName) ? "(none)" : r.AgentName)
              .Append(" | P1 ").Append(r.Control[0]).Append(" | P2 ").Append(r.Control[1]).Append(" (").Append(r.BotStyles[1]).Append(")")
              .Append(" | run_id ").Append(r.Recorder.RunId).AppendLine();
            if (r.Sim.IsOver) sb.Append("game over: ").Append(r.Sim.Winner == 2 ? "draw" : r.Sim.Players[r.Sim.Winner].Name + " won").AppendLine();
            return sb.ToString();
        }

        private static string SuggestSites(GameRunner r)
        {
            var sim = r.Sim;
            var cells = sim.LegalBuildCells(0);
            var th = sim.TownHall(0);
            var eth = sim.TownHall(1);
            if (th == null || eth == null) return "(no town halls)";
            var list = new List<(Cell c, float dHome, float dEnemy)>();
            foreach (var c in cells) list.Add((c, Dist(c, th.Cell), Dist(c, eth.Cell)));
            list.Sort((x, y) => x.dEnemy.CompareTo(y.dEnemy));
            var sb = new StringBuilder();
            sb.Append("LEGAL CELLS (").Append(list.Count).Append(") sorted front -> rear. dHome = distance to your town hall, dEnemy = to the enemy town hall.").AppendLine();
            int n = list.Count;
            for (int i = 0; i < n && i < 48; i++)
            {
                string label = i < n / 3 ? "front" : i < 2 * n / 3 ? "mid" : "rear";
                sb.Append("  ").Append(list[i].c).Append(" dHome ").Append(list[i].dHome.ToString("0.0")).Append(" dEnemy ").Append(list[i].dEnemy.ToString("0.0")).Append(' ').Append(label).AppendLine();
            }
            sb.Append("gold ").Append((int)sim.Players[0].Gold).Append(" | farm ").Append(sim.Config.Farm.Cost).Append(" house ").Append(sim.Config.House.Cost).Append(" barracks ").Append(sim.Config.Barracks.Cost);
            return sb.ToString();
        }

        private static float Dist(Cell a, Cell b)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Rules generated from the live config (always in sync with tuning) plus Docs/RULES.md strategy notes if present.</summary>
        public static string RulesText(GameRunner r)
        {
            var c = r.Sim.Config;
            var sb = new StringBuilder();
            sb.AppendLine("# AI WARS RULES");
            sb.AppendLine();
            sb.AppendLine($"Map: {c.Width}x{c.Height} grid. x grows right, z grows up. You are P1 with your town hall at {r.Sim.TownHall(0)?.Cell}; the bot's town hall is at {r.Sim.TownHall(1)?.Cell}.");
            sb.AppendLine("Win: destroy the enemy town hall. Lose: yours is destroyed. Your score is the game time at which you win (lower is better).");
            sb.AppendLine($"Time: the game advances in rounds of {r.RoundSeconds:0.#} seconds of game time. Each round you submit as many commands as you like (one per line); they are applied in order at the start of the round. The bot acts continuously inside those seconds.");
            sb.AppendLine();
            sb.AppendLine("## Economy");
            sb.AppendLine($"- Start: town hall + 2 farms + {c.StartGold:0} gold. Every COMPLETED farm yields {c.FarmIncomePerSecond:0.#} gold/s. Nothing else makes gold.");
            sb.AppendLine($"- Population cap: {c.TownHall.PopProvided} from the town hall + {c.House.PopProvided} per completed house. Units in training count.");
            sb.AppendLine();
            sb.AppendLine("## Buildings (cost gold, take time, occupy one cell, BLOCK movement)");
            sb.AppendLine($"| building | cost | build time | hp | notes |");
            sb.AppendLine($"| farm | {c.Farm.Cost} | {c.Farm.BuildTime:0}s | {c.Farm.Hp:0} | +{c.FarmIncomePerSecond:0.#} gold/s |");
            sb.AppendLine($"| house | {c.House.Cost} | {c.House.BuildTime:0}s | {c.House.Hp:0} | +{c.House.PopProvided} pop; cheap wall |");
            sb.AppendLine($"| barracks | {c.Barracks.Cost} | {c.Barracks.BuildTime:0}s | {c.Barracks.Hp:0} | trains units, queue up to {c.MaxQueue}, one at a time |");
            sb.AppendLine($"| town hall | - | - | {c.TownHall.Hp:0} | shoots the nearest enemy unit in range {c.TownHall.Range:0} for {c.TownHall.Damage:0} dmg every {c.TownHall.AttackCooldown:0.#}s |");
            sb.AppendLine($"- PLACEMENT RULE: a new building needs an EMPTY cell within distance {c.BuildRadius} (Chebyshev, i.e. a {2 * c.BuildRadius + 1}x{2 * c.BuildRadius + 1} square) of any of your buildings, including ones under construction. The observation lists LEGAL BUILD CELLS; suggest_sites annotates them.");
            sb.AppendLine("- Buildings start at 10% hp and reach full hp when construction completes. A building under construction is a fragile target.");
            sb.AppendLine();
            sb.AppendLine("## Units (trained at a barracks; all fighting is automatic)");
            sb.AppendLine("| unit | cost | train time | hp | dmg | range | speed | pop |");
            foreach (var u in new[] { UnitType.Melee, UnitType.Archer, UnitType.Knight })
            {
                var s = c.GetUnit(u);
                sb.AppendLine($"| {u.ToString().ToLowerInvariant()} | {s.Cost} | {s.TrainTime:0}s | {s.Hp:0} | {s.Damage:0} | {s.Range:0} | {s.Speed:0.0} cells/s | {s.Pop} |");
            }
            sb.AppendLine($"- Counters (x{c.RpsBonus:0.0} damage): archer beats melee, melee beats knight, knight beats archer.");
            sb.AppendLine("- A trained unit spawns next to its barracks and MARCHES toward the nearest enemy building by path, attacking enemy units in range on the way, then the building. You never control units.");
            sb.AppendLine("- Because buildings block movement, walls of houses force enemies to chew through them; forward buildings are attacked first.");
            sb.AppendLine();
            sb.AppendLine("## Commands (any number per round, one per line)");
            sb.AppendLine("- build <farm|house|barracks> <x> <z>      e.g. build farm 3 4");
            sb.AppendLine("- train <melee|archer|knight> [barracksId]   e.g. train archer   /  train knight 17  (default: shortest queue)");
            sb.AppendLine("- idle");
            sb.AppendLine("- Commands are checked one by one in order; gold and population are deducted as they succeed. A command that breaks a rule (not enough gold, occupied/illegal cell, pop cap, queue full) is rejected and skipped; the others still apply.");
            sb.AppendLine("- Example round: build barracks 4 3 / build farm 2 2 / train archer (three lines in one submit_command).");
            sb.AppendLine();
            sb.AppendLine("## Observation");
            sb.AppendLine("Each round you get: your gold/income/pop, your buildings (with queues), your units, the enemy's buildings and units with positions, the legal build cells, an ASCII map (UPPER = yours, lower = enemy; T town hall, F farm, H house, B barracks, * your soldiers, x enemy soldiers) and recent events.");
            sb.AppendLine();
            sb.AppendLine("## Learning loop");
            sb.AppendLine("read_memory and get_results before playing; after GAME OVER call get_game_log, then write_memory with a complete, improved plan (build order with round numbers, army composition per bot style, mistakes to avoid).");

            try
            {
                string extra = Path.Combine(Application.dataPath, "..", "Docs", "RULES.md");
                if (Application.isEditor && File.Exists(extra))
                {
                    sb.AppendLine();
                    sb.AppendLine("## Additional notes (Docs/RULES.md)");
                    sb.AppendLine(File.ReadAllText(extra));
                }
            }
            catch { }
            return sb.ToString();
        }
    }
}
