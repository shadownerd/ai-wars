using System;
using System.Collections.Generic;
using AIWars.Sim;
using UnityEngine;

namespace AIWars
{
    public enum ControlMode { Human = 0, Bot = 1 }

    public struct CommandLogEntry
    {
        public float Time;
        public int Player;
        public SimCommand Command;
        public CommandResult Result;
    }

    /// <summary>
    /// Owns the Simulation and the clock. In human play the sim runs in real time at a fixed step.
    /// Later, an AI "round" driver will advance N steps and then wait for both agents' commands;
    /// the sim itself never changes.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class GameRunner : MonoBehaviour
    {
        public static GameRunner Instance { get; private set; }

        [Header("Setup")]
        public SimConfigAsset ConfigAsset;
        public int Seed = 0;
        public ControlMode[] Control = { ControlMode.Human, ControlMode.Bot };
        [Tooltip("Seconds between bot decisions (sim time).")]
        public float BotInterval = 1.0f;

        [Header("Clock")]
        public float Speed = 1f;
        public bool Paused;

        [Header("Human")]
        [Tooltip("Which player the mouse/keyboard currently commands.")]
        public int ActivePlayer = 0;

        public Simulation Sim { get; private set; }
        public SimConfig Config => Sim.Config;
        public readonly List<CommandLogEntry> CommandLog = new List<CommandLogEntry>();
        public readonly List<AttackEvent> FrameAttackEvents = new List<AttackEvent>();

        public string LastMessage { get; private set; } = "";
        public bool LastMessageOk { get; private set; } = true;
        public float LastMessageTime { get; private set; } = -100f;

        public event Action OnNewGame;

        private SimpleBot[] _bots;
        private float[] _botTimers;
        private float _accumulator;

        private void Awake()
        {
            Instance = this;
            Application.runInBackground = true; // keep the sim ticking while the editor/window is unfocused
            if (ConfigAsset == null) ConfigAsset = Resources.Load<SimConfigAsset>("AIWarsConfig");
            if (GetComponent<MapView>() == null) gameObject.AddComponent<MapView>();
            if (GetComponent<CameraRig>() == null) gameObject.AddComponent<CameraRig>();
            if (GetComponent<PlacementInput>() == null) gameObject.AddComponent<PlacementInput>();
            if (GetComponent<AIWars.UI.DebugHud>() == null) gameObject.AddComponent<AIWars.UI.DebugHud>();
            NewGame();
        }

        public void NewGame()
        {
            var cfg = ConfigAsset != null ? ConfigAsset.Config : new SimConfig();
            Sim = new Simulation(cfg, Seed);
            _bots = new[] { new SimpleBot(0, Seed), new SimpleBot(1, Seed) };
            _botTimers = new[] { 0.5f, 1.0f };
            _accumulator = 0f;
            CommandLog.Clear();
            FrameAttackEvents.Clear();
            SetMessage("New game. P1 bottom-left, P2 top-right.", true);
            OnNewGame?.Invoke();
        }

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
            FrameAttackEvents.Clear();
            if (Paused || Sim.IsOver) return;

            float step = Sim.Config.StepSeconds;
            _accumulator += Time.deltaTime * Mathf.Max(0f, Speed);
            int guard = 0;
            while (_accumulator >= step && guard++ < 100)
            {
                Sim.Step(step);
                FrameAttackEvents.AddRange(Sim.AttackEvents);
                _accumulator -= step;
                StepBots(step);
                if (Sim.IsOver) break;
            }
        }

        private void StepBots(float dt)
        {
            for (int p = 0; p < 2; p++)
            {
                if (Control[p] != ControlMode.Bot) continue;
                _botTimers[p] -= dt;
                if (_botTimers[p] > 0f) continue;
                _botTimers[p] = BotInterval;
                var cmd = _bots[p].Decide(Sim);
                if (cmd.Type != CommandType.Idle) Issue(p, cmd, silent: true);
            }
        }

        /// <summary>Single entry point for every command, whoever issues it.</summary>
        public CommandResult Issue(int player, SimCommand cmd, bool silent = false)
        {
            var result = Sim.Apply(player, cmd);
            CommandLog.Add(new CommandLogEntry { Time = Sim.Time, Player = player, Command = cmd, Result = result });
            if (!silent) SetMessage($"{Sim.Players[player].Name}: {cmd} -> {result.Message}", result.Ok);
            return result;
        }

        public void SetMessage(string msg, bool ok)
        {
            LastMessage = msg;
            LastMessageOk = ok;
            LastMessageTime = Time.unscaledTime;
        }

        public void SetControl(int player, ControlMode mode)
        {
            Control[player] = mode;
            if (mode == ControlMode.Human) ActivePlayer = player;
        }

        public void TogglePause() => Paused = !Paused;
    }
}
