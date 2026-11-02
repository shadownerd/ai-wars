using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AIWars.Sim;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AIWars
{
    /// <summary>
    /// Records every game to disk so runs can be analysed and compared later:
    ///   Runs/results.csv                       one row per finished game (the ledger)
    ///   Runs/&lt;run id&gt;/game.jsonl             one line per round: stats of both sides, commands, events, observation
    ///   Runs/&lt;run id&gt;/summary.json           outcome and totals
    ///   Runs/memory/&lt;agent&gt;.md                the agent's own notes (read_memory / write_memory)
    ///   Runs/memory/history/&lt;agent&gt;_&lt;time&gt;.md every version ever written, for the "how it evolved" story
    /// </summary>
    public sealed class GameRecorder
    {
        public static string RunsRoot
        {
            get
            {
                string root = Application.isEditor
                    ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Runs"))
                    : Path.Combine(Application.persistentDataPath, "Runs");
                Directory.CreateDirectory(root);
                return root;
            }
        }

        public bool IsRecording { get; private set; }
        public string RunId { get; private set; } = "";
        public string RunDir { get; private set; } = "";

        private readonly List<JObject> _roundCommands = new List<JObject>();
        private readonly List<string> _roundLogLines = new List<string>();
        private StreamWriter _gameWriter;
        private DateTime _startedUtc;
        private RunMode _mode;
        private string _agent = "";
        private string _p1Label = "";
        private string _p2Label = "";
        private BotStyle _botStyle;
        private int _seed;
        private float _roundSeconds;
        private int _eventsSeen;
        private int _agentCommands;
        private int _invalidAgentCommands;
        private string _lastSummaryPath = "";

        private static string Label(ControlMode mode, BotStyle style, string agent)
        {
            switch (mode)
            {
                case ControlMode.Bot: return "bot:" + style.ToString().ToLowerInvariant();
                case ControlMode.Agent: return "agent:" + (string.IsNullOrEmpty(agent) ? "unknown" : agent);
                default: return "human";
            }
        }

        public void BeginRun(Simulation sim, RunMode mode, ControlMode[] control, BotStyle[] styles, string agentName, int seed, float roundSeconds)
        {
            try
            {
                _startedUtc = DateTime.UtcNow;
                _mode = mode;
                _agent = agentName ?? "";
                _p1Label = Label(control[0], styles[0], agentName);
                _p2Label = Label(control[1], styles[1], agentName);
                _botStyle = control[1] == ControlMode.Bot ? styles[1] : styles[0];
                _seed = seed;
                _roundSeconds = roundSeconds;
                _eventsSeen = sim.Events.Count;
                _agentCommands = 0;
                _invalidAgentCommands = 0;
                _roundCommands.Clear();
                _roundLogLines.Clear();

                string safeAgent = Sanitize(string.IsNullOrEmpty(_agent) ? _p1Label.Replace(':', '-') : _agent);
                RunId = $"{_startedUtc:yyyyMMdd_HHmmss}_{safeAgent}_vs_{Sanitize(_p2Label.Replace(':', '-'))}";
                RunDir = Path.Combine(RunsRoot, RunId);
                Directory.CreateDirectory(RunDir);
                _gameWriter = new StreamWriter(Path.Combine(RunDir, "game.jsonl"), false, new UTF8Encoding(false)) { AutoFlush = true };

                var meta = new JObject
                {
                    ["type"] = "meta",
                    ["run_id"] = RunId,
                    ["started_utc"] = _startedUtc.ToString("o"),
                    ["mode"] = mode.ToString(),
                    ["p1"] = _p1Label,
                    ["p2"] = _p2Label,
                    ["agent"] = _agent,
                    ["bot_style"] = _botStyle.ToString(),
                    ["seed"] = seed,
                    ["round_seconds"] = roundSeconds,
                    ["grid"] = $"{sim.Width}x{sim.Height}",
                    ["config"] = JObject.FromObject(sim.Config),
                };
                _gameWriter.WriteLine(meta.ToString(Newtonsoft.Json.Formatting.None));
                IsRecording = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"AIWars recorder: could not begin run: {e.Message}");
                IsRecording = false;
            }
        }

        public void RecordCommand(CommandLogEntry e)
        {
            if (!IsRecording) return;
            var o = new JObject
            {
                ["t"] = Math.Round(e.Time, 1),
                ["player"] = e.Player + 1,
                ["cmd"] = e.Command.ToString(),
                ["ok"] = e.Result.Ok,
                ["msg"] = e.Result.Message,
            };
            if (!string.IsNullOrEmpty(e.RawText)) o["raw"] = e.RawText;
            _roundCommands.Add(o);
            if (e.Player == 0 && _p1Label.StartsWith("agent"))
            {
                _agentCommands++;
                if (!e.Result.Ok) _invalidAgentCommands++;
            }
        }

        public void EndRound(Simulation sim, int round, string observation)
        {
            if (!IsRecording) return;
            var events = new JArray();
            for (int i = Math.Max(0, Math.Min(_eventsSeen, sim.Events.Count)); i < sim.Events.Count; i++) events.Add(sim.Events[i].ToString());
            // Events list is capped; if it rolled over, _eventsSeen may exceed Count — handled by Min above.
            _eventsSeen = sim.Events.Count;

            var line = new JObject
            {
                ["type"] = "round",
                ["round"] = round,
                ["t"] = Math.Round(sim.Time, 1),
                ["p1"] = SideStats(sim, 0),
                ["p2"] = SideStats(sim, 1),
                ["cmds"] = new JArray(_roundCommands),
                ["events"] = events,
            };
            if (observation != null) line["obs"] = observation;
            _gameWriter.WriteLine(line.ToString(Newtonsoft.Json.Formatting.None));

            // compact human/agent-readable log line
            var cmds = new StringBuilder();
            foreach (var c in _roundCommands)
                if ((int)c["player"] == 1) cmds.Append(c["cmd"]).Append((bool)c["ok"] ? "" : " (FAILED: " + c["msg"] + ")").Append("; ");
            var p1 = (JObject)line["p1"]; var p2 = (JObject)line["p2"];
            _roundLogLines.Add($"R{round} t={sim.Time:0}s | you: gold {p1["gold"]} inc {p1["income"]}/s army {p1["army"]} th {p1["th_hp"]} farms {p1["farms"]} brk {p1["barracks"]} | bot: army {p2["army"]} th {p2["th_hp"]} farms {p2["farms"]} brk {p2["barracks"]} | you did: {(cmds.Length > 0 ? cmds.ToString() : "-")}");
            _roundCommands.Clear();
        }

        private static JObject SideStats(Simulation sim, int p)
        {
            var th = sim.TownHall(p);
            int army = sim.CountUnits(p, UnitType.Melee) + sim.CountUnits(p, UnitType.Archer) + sim.CountUnits(p, UnitType.Knight);
            return new JObject
            {
                ["gold"] = (int)sim.Players[p].Gold,
                ["income"] = Math.Round(sim.IncomePerSecond(p), 1),
                ["pop"] = sim.PopulationUsed(p),
                ["cap"] = sim.PopulationCap(p),
                ["th_hp"] = th != null ? (int)th.Hp : 0,
                ["farms"] = sim.CountBuildings(p, BuildingType.Farm),
                ["houses"] = sim.CountBuildings(p, BuildingType.House),
                ["barracks"] = sim.CountBuildings(p, BuildingType.Barracks),
                ["melee"] = sim.CountUnits(p, UnitType.Melee),
                ["archers"] = sim.CountUnits(p, UnitType.Archer),
                ["knights"] = sim.CountUnits(p, UnitType.Knight),
                ["army"] = army,
            };
        }

        public void EndRun(Simulation sim, int winner, int rounds, string outcome)
        {
            if (!IsRecording) return;
            IsRecording = false;
            if (outcome == "abandoned" && _roundLogLines.Count == 0 && sim.Time < 15f)
            {
                // Nothing happened (e.g. Play started and an agent immediately called start_game): leave no trace.
                try { _gameWriter?.Dispose(); _gameWriter = null; Directory.Delete(RunDir, true); } catch { }
                return;
            }
            try
            {
                var summary = new JObject
                {
                    ["run_id"] = RunId,
                    ["started_utc"] = _startedUtc.ToString("o"),
                    ["ended_utc"] = DateTime.UtcNow.ToString("o"),
                    ["mode"] = _mode.ToString(),
                    ["p1"] = _p1Label,
                    ["p2"] = _p2Label,
                    ["agent"] = _agent,
                    ["bot_style"] = _botStyle.ToString(),
                    ["seed"] = _seed,
                    ["outcome"] = outcome,
                    ["winner"] = winner,
                    ["game_time_s"] = Math.Round(sim.Time, 1),
                    ["win_time_s"] = outcome == "p1_win" ? Math.Round(sim.Time, 1) : (double?)null,
                    ["rounds"] = rounds,
                    ["agent_commands"] = _agentCommands,
                    ["invalid_agent_commands"] = _invalidAgentCommands,
                    ["p1_final"] = SideStats(sim, 0),
                    ["p2_final"] = SideStats(sim, 1),
                    ["round_log"] = new JArray(_roundLogLines),
                };
                _lastSummaryPath = Path.Combine(RunDir, "summary.json");
                File.WriteAllText(_lastSummaryPath, summary.ToString(Newtonsoft.Json.Formatting.Indented));
                _gameWriter.WriteLine(new JObject { ["type"] = "end", ["outcome"] = outcome, ["t"] = Math.Round(sim.Time, 1) }.ToString(Newtonsoft.Json.Formatting.None));
                _gameWriter.Dispose();
                _gameWriter = null;

                AppendLedger(summary, sim);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"AIWars recorder: could not end run: {e.Message}");
            }
        }

        public const string LedgerHeader = "run_id,started_utc,mode,p1,p2,agent,bot_style,seed,outcome,game_time_s,win_time_s,rounds,agent_commands,invalid_agent_commands,p1_farms,p1_barracks,p1_army,p1_th_hp,p2_farms,p2_barracks,p2_army,p2_th_hp";

        private void AppendLedger(JObject s, Simulation sim)
        {
            string path = Path.Combine(RunsRoot, "results.csv");
            bool fresh = !File.Exists(path);
            var p1 = (JObject)s["p1_final"]; var p2 = (JObject)s["p2_final"];
            string row = string.Join(",", new[]
            {
                s["run_id"].ToString(), s["started_utc"].ToString(), s["mode"].ToString(), s["p1"].ToString(), s["p2"].ToString(),
                Csv(s["agent"].ToString()), s["bot_style"].ToString(), s["seed"].ToString(), s["outcome"].ToString(),
                s["game_time_s"].ToString(), s["win_time_s"].Type == JTokenType.Null ? "" : s["win_time_s"].ToString(),
                s["rounds"].ToString(), s["agent_commands"].ToString(), s["invalid_agent_commands"].ToString(),
                p1["farms"].ToString(), p1["barracks"].ToString(), p1["army"].ToString(), p1["th_hp"].ToString(),
                p2["farms"].ToString(), p2["barracks"].ToString(), p2["army"].ToString(), p2["th_hp"].ToString(),
            });
            using (var w = new StreamWriter(path, true, new UTF8Encoding(false)))
            {
                if (fresh) w.WriteLine(LedgerHeader);
                w.WriteLine(row);
            }
        }

        /// <summary>Compact per-round log of the current (or last) game, for the get_game_log tool and post-mortems.</summary>
        public string GetRoundLogText()
        {
            if (_roundLogLines.Count == 0) return "(no rounds recorded yet)";
            var sb = new StringBuilder();
            sb.Append("GAME LOG ").Append(RunId).AppendLine();
            foreach (var l in _roundLogLines) sb.AppendLine(l);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ memory & ledger access (used by MCP tools)

        public static string MemoryPath(string agent) => Path.Combine(RunsRoot, "memory", Sanitize(agent) + ".md");

        public static string ReadMemory(string agent)
        {
            string p = MemoryPath(agent);
            return File.Exists(p) ? File.ReadAllText(p) : "";
        }

        public static void WriteMemory(string agent, string text)
        {
            string p = MemoryPath(agent);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p, text ?? "", new UTF8Encoding(false));
            string hist = Path.Combine(RunsRoot, "memory", "history");
            Directory.CreateDirectory(hist);
            File.WriteAllText(Path.Combine(hist, $"{Sanitize(agent)}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.md"), text ?? "", new UTF8Encoding(false));
        }

        public static int MemoryVersionCount(string agent)
        {
            string hist = Path.Combine(RunsRoot, "memory", "history");
            if (!Directory.Exists(hist)) return 0;
            return Directory.GetFiles(hist, Sanitize(agent) + "_*.md").Length;
        }

        /// <summary>Ledger rows (CSV text) filtered by agent name, newest last.</summary>
        public static string ReadResults(string agentFilter, int last)
        {
            string path = Path.Combine(RunsRoot, "results.csv");
            if (!File.Exists(path)) return "(no results yet)";
            var lines = File.ReadAllLines(path);
            if (lines.Length <= 1) return "(no results yet)";
            var rows = new List<string>();
            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                if (!string.IsNullOrEmpty(agentFilter))
                {
                    var cols = lines[i].Split(',');
                    if (cols.Length < 6 || !string.Equals(cols[5].Trim('"'), agentFilter, StringComparison.OrdinalIgnoreCase)) continue;
                }
                rows.Add(lines[i]);
            }
            if (rows.Count == 0) return "(no results for " + agentFilter + ")";
            int start = Math.Max(0, rows.Count - Math.Max(1, last));
            var sb = new StringBuilder();
            sb.AppendLine(lines[0]);
            for (int i = start; i < rows.Count; i++) sb.AppendLine(rows[i]);
            sb.Append("(").Append(rows.Count).Append(" games total").Append(string.IsNullOrEmpty(agentFilter) ? "" : " for " + agentFilter).Append(")");
            return sb.ToString();
        }

        private static string Csv(string s) => s.Contains(",") || s.Contains("\"") ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "unknown";
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : '-');
            return sb.ToString().Trim('-');
        }
    }
}
