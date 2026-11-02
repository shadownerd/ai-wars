using System;
using System.Collections.Generic;
using AIWars.Net;
using AIWars.Sim;
using UnityEngine;

namespace AIWars
{
    public enum ControlMode { Human = 0, Bot = 1, Agent = 2 }
    public enum RunMode { RealTime = 0, Rounds = 1 }
    public enum RoundPhase { Idle = 0, WaitingForAgent = 1, Simulating = 2, GameOver = 3 }

    public struct CommandLogEntry
    {
        public float Time;
        public int Round;
        public int Player;
        public SimCommand Command;
        public CommandResult Result;
        public string RawText;
    }

    /// <summary>
    /// Owns the Simulation and the clock.
    /// RealTime mode: the sim runs continuously (human and/or bot play).
    /// Rounds mode (any side is an Agent): the sim advances RoundSeconds, pauses, waits for the agent's
    /// one command, applies it and continues. The bot keeps acting inside simulated time as usual.
    /// Every game, whatever the mode, is recorded by GameRecorder.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class GameRunner : MonoBehaviour
    {
        public static GameRunner Instance { get; private set; }

        [Header("Setup")]
        public SimConfigAsset ConfigAsset;
        public int Seed = 0;
        public ControlMode[] Control = { ControlMode.Human, ControlMode.Bot };
        public BotStyle[] BotStyles = { BotStyle.Balanced, BotStyle.Balanced };

        [Header("Rounds / agent play")]
        [Tooltip("Simulated seconds per agent round.")]
        public float RoundSeconds = 5f;
        [Tooltip("Upper bound on commands an agent may submit in one round (0 = unlimited).")]
        public int MaxCommandsPerRound = 0;

        [Header("MCP")]
        public bool AutoStartMcp = true;
        public int McpPort = 7811;

        [Header("Clock")]
        public float Speed = 1f;
        public bool Paused;

        [Header("Human")]
        [Tooltip("Which player the mouse/keyboard currently commands.")]
        public int ActivePlayer = 0;

        public Simulation Sim { get; private set; }
        public SimConfig Config => Sim.Config;
        public RunMode Mode { get; private set; } = RunMode.RealTime;
        public RoundPhase Phase { get; private set; } = RoundPhase.Idle;
        public int Round { get; private set; }
        public string AgentName { get; private set; } = "";
        public GameRecorder Recorder { get; private set; }
        public McpServer Mcp { get; private set; }
        public string McpStatus { get; private set; } = "MCP off";

        public readonly List<CommandLogEntry> CommandLog = new List<CommandLogEntry>();
        public readonly List<AttackEvent> FrameAttackEvents = new List<AttackEvent>();

        public string LastMessage { get; private set; } = "";
        public bool LastMessageOk { get; private set; } = true;
        public float LastMessageTime { get; private set; } = -100f;

        public event Action OnNewGame;
        /// <summary>Rounds mode: fired on the main thread when a round finished simulating (phase is WaitingForAgent or GameOver).</summary>
        public event Action OnRoundReady;
        public event Action OnGameOver;

        private SimpleBot[] _bots;
        private float[] _botTimers;
        private float _accumulator;
        private float _roundRemaining;
        private float _sinceRoundRecord;
        private bool _gameOverHandled;

        // ------------------------------------------------------------------ lifecycle

        private void Awake()
        {
            Instance = this;
            Application.runInBackground = true; // keep the sim ticking while the editor/window is unfocused
            if (ConfigAsset == null) ConfigAsset = Resources.Load<SimConfigAsset>("AIWarsConfig");
            Recorder = new GameRecorder();
            if (GetComponent<MapView>() == null) gameObject.AddComponent<MapView>();
            if (GetComponent<CameraRig>() == null) gameObject.AddComponent<CameraRig>();
            if (GetComponent<PlacementInput>() == null) gameObject.AddComponent<PlacementInput>();
            if (GetComponent<AIWars.UI.DebugHud>() == null) gameObject.AddComponent<AIWars.UI.DebugHud>();
            NewGame();
            if (AutoStartMcp) StartMcp();
        }

        private void OnDestroy()
        {
            if (Recorder != null && Recorder.IsRecording) Recorder.EndRun(Sim, -1, Round, "abandoned");
            StopMcp();
            if (Instance == this) Instance = null;
        }

        private void OnApplicationQuit()
        {
            if (Recorder != null && Recorder.IsRecording) Recorder.EndRun(Sim, -1, Round, "abandoned");
            StopMcp();
        }

        public void StartMcp()
        {
            if (Mcp != null) return;
            try
            {
                Mcp = new McpServer(McpPort);
                Mcp.AIWarsToolsRegister(this);
                Mcp.Start();
                McpStatus = $"MCP {Mcp.Url}";
                Debug.Log($"AIWars MCP server listening on {Mcp.Url}");
            }
            catch (Exception e)
            {
                McpStatus = $"MCP failed: {e.Message}";
                Debug.LogWarning($"AIWars MCP server failed to start on port {McpPort}: {e.Message}");
                Mcp = null;
            }
        }

        public void StopMcp()
        {
            if (Mcp == null) return;
            Mcp.Dispose();
            Mcp = null;
            McpStatus = "MCP off";
        }

        // ------------------------------------------------------------------ game setup

        /// <summary>Starts a fresh game with the current Control/BotStyles/Seed settings.</summary>
        public void NewGame()
        {
            if (Recorder.IsRecording) Recorder.EndRun(Sim, -1, Round, "abandoned");

            var cfg = ConfigAsset != null ? ConfigAsset.Config : new SimConfig();
            Sim = new Simulation(cfg, Seed);
            _bots = new[] { new SimpleBot(0, BotStyles[0], Seed), new SimpleBot(1, BotStyles[1], Seed) };
            _botTimers = new[] { 0.5f, 1.0f };
            _accumulator = 0f;
            _roundRemaining = 0f;
            _sinceRoundRecord = 0f;
            _gameOverHandled = false;
            Round = 0;
            CommandLog.Clear();
            FrameAttackEvents.Clear();

            bool anyAgent = Control[0] == ControlMode.Agent || Control[1] == ControlMode.Agent;
            Mode = anyAgent ? RunMode.Rounds : RunMode.RealTime;
            Phase = anyAgent ? RoundPhase.WaitingForAgent : RoundPhase.Idle;
            if (!anyAgent) AgentName = "";

            Recorder.BeginRun(Sim, Mode, Control, BotStyles, AgentName, Seed, RoundSeconds);
            SetMessage(anyAgent ? $"Agent game: waiting for {(string.IsNullOrEmpty(AgentName) ? "an agent" : AgentName)} (round 0)" : "New game. P1 bottom-left, P2 top-right.", true);
            OnNewGame?.Invoke();
            if (anyAgent) OnRoundReady?.Invoke();
        }

        /// <summary>Called by the MCP start_game tool. Agent is always P1, the bot P2.</summary>
        public void StartAgentGame(string agentName, BotStyle botStyle, int seed, float speed)
        {
            AgentName = string.IsNullOrWhiteSpace(agentName) ? "agent" : agentName.Trim();
            Control[0] = ControlMode.Agent;
            Control[1] = ControlMode.Bot;
            BotStyles[1] = botStyle;
            Seed = seed;
            Speed = Mathf.Clamp(speed, 0.25f, 16f);
            Paused = false;
            ActivePlayer = 1; // the human can only poke at P2 controls (disabled while bot) — keeps the agent side clean
            NewGame();
        }

        public void SetControl(int player, ControlMode mode)
        {
            Control[player] = mode;
            if (mode == ControlMode.Human) ActivePlayer = player;
            // switching to/from Agent changes the clock model; restart so the recorder and phases are consistent
            bool anyAgent = Control[0] == ControlMode.Agent || Control[1] == ControlMode.Agent;
            if (anyAgent != (Mode == RunMode.Rounds)) NewGame();
        }

        public void SetBotStyle(int player, BotStyle style)
        {
            BotStyles[player] = style;
            if (_bots != null) _bots[player] = new SimpleBot(player, style, Seed);
        }

        public void TogglePause() => Paused = !Paused;

        // ------------------------------------------------------------------ commands

        /// <summary>Single entry point for every command, whoever issues it.</summary>
        public CommandResult Issue(int player, SimCommand cmd, bool silent = false, string rawText = null)
        {
            var result = Sim.Apply(player, cmd);
            var entry = new CommandLogEntry { Time = Sim.Time, Round = Round, Player = player, Command = cmd, Result = result, RawText = rawText };
            CommandLog.Add(entry);
            Recorder.RecordCommand(entry);
            if (!silent) SetMessage($"{Sim.Players[player].Name}: {cmd} -> {result.Message}", result.Ok);
            return result;
        }

        /// <summary>
        /// Rounds mode: apply the agent's commands for this round (in order, each validated on its own)
        /// and start simulating the next RoundSeconds. Returns false (with a reason) when nothing can be accepted right now.
        /// </summary>
        public bool SubmitAgentCommands(IList<SimCommand> cmds, IList<string> rawTexts, List<CommandResult> results, out string reason)
        {
            reason = null;
            if (Mode != RunMode.Rounds) { reason = "no agent game running (call start_game)"; return false; }
            if (Phase == RoundPhase.GameOver) { reason = "game is over"; return false; }
            if (Phase != RoundPhase.WaitingForAgent) { reason = "round is still simulating; call wait_for_turn"; return false; }

            int n = cmds.Count;
            if (MaxCommandsPerRound > 0 && n > MaxCommandsPerRound) n = MaxCommandsPerRound;
            for (int i = 0; i < n; i++)
                results.Add(Issue(0, cmds[i], silent: i < n - 1, rawText: rawTexts != null && i < rawTexts.Count ? rawTexts[i] : null));

            Phase = RoundPhase.Simulating;
            _roundRemaining = RoundSeconds;
            return true;
        }

        public void SetMessage(string msg, bool ok)
        {
            LastMessage = msg;
            LastMessageOk = ok;
            LastMessageTime = Time.unscaledTime;
        }

        // ------------------------------------------------------------------ clock

        private void Update()
        {
            if (Sim == null)
            {
                // A script recompile during Play mode reloads the domain and wipes runtime state.
                // Rebuild the whole runtime object instead of limping on with null references.
                Destroy(gameObject);
                new GameObject("AIWars").AddComponent<GameRunner>();
                return;
            }

            Mcp?.PumpMainThread();
            FrameAttackEvents.Clear();

            if (Sim.IsOver)
            {
                HandleGameOver();
                return;
            }
            if (Paused) return;

            float step = Sim.Config.StepSeconds;
            if (Mode == RunMode.Rounds)
            {
                if (Phase != RoundPhase.Simulating) return;
                _accumulator += Time.deltaTime * Mathf.Max(0f, Speed);
                int guard = 0;
                while (_accumulator >= step && _roundRemaining > 0f && guard++ < 200)
                {
                    StepOnce(step);
                    _accumulator -= step;
                    _roundRemaining -= step;
                    if (Sim.IsOver) break;
                }
                if (Sim.IsOver)
                {
                    HandleGameOver();
                }
                else if (_roundRemaining <= 0f)
                {
                    Round++;
                    Phase = RoundPhase.WaitingForAgent;
                    Recorder.EndRound(Sim, Round, BuildObservation());
                    OnRoundReady?.Invoke();
                }
            }
            else
            {
                _accumulator += Time.deltaTime * Mathf.Max(0f, Speed);
                int guard = 0;
                while (_accumulator >= step && guard++ < 200)
                {
                    StepOnce(step);
                    _accumulator -= step;
                    _sinceRoundRecord += step;
                    if (_sinceRoundRecord >= RoundSeconds - 1e-4f)
                    {
                        _sinceRoundRecord = 0f;
                        Round++;
                        Recorder.EndRound(Sim, Round, null);
                    }
                    if (Sim.IsOver) break;
                }
                if (Sim.IsOver) HandleGameOver();
            }
        }

        private void StepOnce(float step)
        {
            Sim.Step(step);
            FrameAttackEvents.AddRange(Sim.AttackEvents);
            StepBots(step);
        }

        private void StepBots(float dt)
        {
            for (int p = 0; p < 2; p++)
            {
                if (Control[p] != ControlMode.Bot) continue;
                _botTimers[p] -= dt;
                if (_botTimers[p] > 0f) continue;
                _botTimers[p] = _bots[p].NextInterval();
                var cmd = _bots[p].Decide(Sim);
                if (cmd.Type != CommandType.Idle) Issue(p, cmd, silent: true);
            }
        }

        private void HandleGameOver()
        {
            if (_gameOverHandled) return;
            _gameOverHandled = true;
            Phase = RoundPhase.GameOver;
            if (Mode == RunMode.Rounds) Recorder.EndRound(Sim, Round + 1, BuildObservation());
            Recorder.EndRun(Sim, Sim.Winner, Round, Sim.Winner == 2 ? "draw" : (Sim.Winner == 0 ? "p1_win" : "p2_win"));
            SetMessage(Sim.Winner == 2 ? "Draw!" : $"{Sim.Players[Sim.Winner].Name} wins at {Sim.Time:0}s", true);
            OnGameOver?.Invoke();
            if (Mode == RunMode.Rounds) OnRoundReady?.Invoke();
        }

        // ------------------------------------------------------------------ observation

        /// <summary>The text an agent receives for the current state (always from P1's point of view).</summary>
        public string BuildObservation()
        {
            var sb = new System.Text.StringBuilder(4096);
            sb.Append("ROUND ").Append(Round).Append(" | phase ").Append(Phase)
              .Append(" | you are P1 | opponent: bot (").Append(BotStyles[1]).Append(")")
              .Append(" | round length ").Append(RoundSeconds.ToString("0.#")).Append("s of game time").AppendLine();
            sb.Append(Snapshot.ToText(Sim, 0, includeMap: true, includeLegalCells: true));
            if (Phase == RoundPhase.WaitingForAgent)
                sb.AppendLine("Submit your commands for this round with submit_command (as many as you want, one per line; they run in order). Grammar: " + CommandParser.Grammar);
            return sb.ToString();
        }
    }
}
