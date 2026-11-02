using System.Text;
using AIWars.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace AIWars.UI
{
    /// <summary>
    /// Developer HUD built entirely from code (no prefabs): player stats, build/train buttons,
    /// control toggles, speed, event log, and a panel showing the exact text observation an AI will get.
    /// Text is TextMeshPro (SDF) so it stays sharp at any canvas scale.
    /// </summary>
    public class DebugHud : MonoBehaviour
    {
        private GameRunner _runner;
        private PlacementInput _input;

        private TextMeshProUGUI _p1Text, _p2Text, _messageText, _eventsText, _snapshotText, _bannerText, _helpText, _mcpText;
        private GameObject _snapshotPanel;
        private Button _pauseBtn, _p1ModeBtn, _p2ModeBtn, _ctrlP1Btn, _ctrlP2Btn, _p1StyleBtn, _p2StyleBtn;
        private Button[] _buildBtns;
        private Button[] _trainBtns;
        private bool _showSnapshot;
        private float _snapshotRefresh;

        private static readonly Color PanelColor = new Color(0.05f, 0.06f, 0.08f, 0.82f);
        private static readonly Color ButtonColor = new Color(0.22f, 0.24f, 0.3f, 0.95f);
        private static readonly Color ButtonActive = new Color(0.25f, 0.55f, 0.35f, 0.95f);

        private const float BtnFont = 16f;
        private const float PanelFont = 16f;

        private void Awake()
        {
            _runner = GetComponent<GameRunner>();
            _input = GetComponent<PlacementInput>();
        }

        private void Start()
        {
            // GameRunner adds this component during its own Awake, before the first simulation exists.
            Build();
        }

        // ------------------------------------------------------------------ construction

        private void Build()
        {
            if (Object.FindFirstObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                es.transform.SetParent(transform, false);
            }

            var canvasGo = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;
            var root = canvasGo.transform;

            // full-screen invisible catcher (first child = behind every panel) forwarding map clicks/hover
            var catcherGo = new GameObject("MapCatcher", typeof(RectTransform), typeof(Image), typeof(MapPointerCatcher));
            catcherGo.transform.SetParent(root, false);
            var catcherRt = catcherGo.GetComponent<RectTransform>();
            catcherRt.anchorMin = Vector2.zero; catcherRt.anchorMax = Vector2.one;
            catcherRt.offsetMin = Vector2.zero; catcherRt.offsetMax = Vector2.zero;
            var catcherImg = catcherGo.GetComponent<Image>();
            catcherImg.color = new Color(0f, 0f, 0f, 0f);
            catcherImg.raycastTarget = true;
            var catcher = catcherGo.GetComponent<MapPointerCatcher>();
            catcher.Clicked += _input.OnMapClick;
            catcher.Moved += _input.OnPointerMoved;

            // player panels
            _p1Text = MakePanelText(root, "P1Panel", new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(8, -8), new Vector2(400, 112), PanelFont, TextAlignmentOptions.TopLeft);
            _p2Text = MakePanelText(root, "P2Panel", new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-8, -8), new Vector2(400, 112), PanelFont, TextAlignmentOptions.TopLeft);
            _helpText = MakePanelText(root, "Help", new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -8), new Vector2(470, 66), 13f, TextAlignmentOptions.Center);
            _helpText.text = "F farm  H house  B barracks  |  1 melee  2 archer  3 knight\nSpace pause  Esc cancel  |  WASD pan, scroll zoom\nClick a barracks to train there. Shift-click keeps placing.";

            // events (top-left, under the P1 panel, so the P1 base stays visible)
            _eventsText = MakePanelText(root, "Events", new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(8, -126), new Vector2(400, 118), 13f, TextAlignmentOptions.BottomLeft);

            // message line
            _messageText = MakePanelText(root, "Message", new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 96), new Vector2(700, 30), 16f, TextAlignmentOptions.Center);

            // MCP / agent status (bottom-right, above the bar)
            _mcpText = MakePanelText(root, "McpStatus", new Vector2(1, 0), new Vector2(1, 0), new Vector2(1, 0), new Vector2(-8, 96), new Vector2(430, 58), 12f, TextAlignmentOptions.TopLeft);

            // banner
            _bannerText = MakeText(root, "Banner", 56f, TextAlignmentOptions.Center);
            var br = _bannerText.rectTransform;
            br.anchorMin = br.anchorMax = new Vector2(0.5f, 0.6f);
            br.sizeDelta = new Vector2(900, 100);
            _bannerText.fontStyle = FontStyles.Bold;
            _bannerText.color = new Color(1f, 0.9f, 0.3f);
            _bannerText.outlineWidth = 0.25f;
            _bannerText.outlineColor = new Color32(0, 0, 0, 220);

            // snapshot panel (right, stretched vertically)
            _snapshotPanel = MakePanel(root, "SnapshotPanel");
            var sp = _snapshotPanel.GetComponent<RectTransform>();
            sp.anchorMin = new Vector2(1, 0);
            sp.anchorMax = new Vector2(1, 1);
            sp.pivot = new Vector2(1, 0.5f);
            sp.offsetMin = new Vector2(-560, 96);
            sp.offsetMax = new Vector2(-8, -128);
            _snapshotText = MakeText(_snapshotPanel.transform, "SnapshotText", 13f, TextAlignmentOptions.TopLeft);
            var st = _snapshotText.rectTransform;
            st.anchorMin = Vector2.zero; st.anchorMax = Vector2.one;
            st.offsetMin = new Vector2(8, 8); st.offsetMax = new Vector2(-8, -8);
            _snapshotText.textWrappingMode = TextWrappingModes.NoWrap;
            _snapshotText.overflowMode = TextOverflowModes.Truncate;
            _snapshotPanel.SetActive(false);

            // bottom bar
            var bar = MakePanel(root, "Bar");
            var barRt = bar.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0, 0);
            barRt.anchorMax = new Vector2(1, 0);
            barRt.pivot = new Vector2(0.5f, 0);
            barRt.anchoredPosition = Vector2.zero;
            barRt.sizeDelta = new Vector2(0, 90);
            var vl = bar.AddComponent<VerticalLayoutGroup>();
            vl.padding = new RectOffset(8, 8, 6, 6);
            vl.spacing = 6;
            vl.childForceExpandHeight = false;
            vl.childForceExpandWidth = false;
            vl.childControlHeight = true;
            vl.childControlWidth = true;

            var row1 = MakeRow(bar.transform, "Row1");
            MakeLabel(row1, "Control:", 64);
            _ctrlP1Btn = MakeButton(row1, "P1", 52, () => { _runner.ActivePlayer = 0; _input.CancelPlacement(); _input.ClearSelection(); });
            _ctrlP2Btn = MakeButton(row1, "P2", 52, () => { _runner.ActivePlayer = 1; _input.CancelPlacement(); _input.ClearSelection(); });
            MakeLabel(row1, "P1:", 40);
            _p1ModeBtn = MakeButton(row1, "Human", 78, () => ToggleMode(0));
            _p1StyleBtn = MakeButton(row1, "Balanced", 90, () => CycleStyle(0));
            MakeLabel(row1, "P2:", 40);
            _p2ModeBtn = MakeButton(row1, "Bot", 78, () => ToggleMode(1));
            _p2StyleBtn = MakeButton(row1, "Balanced", 90, () => CycleStyle(1));
            MakeLabel(row1, "Speed:", 60);
            _pauseBtn = MakeButton(row1, "Pause", 80, () => _runner.TogglePause());
            MakeButton(row1, "1x", 44, () => _runner.Speed = 1f);
            MakeButton(row1, "2x", 44, () => _runner.Speed = 2f);
            MakeButton(row1, "4x", 44, () => _runner.Speed = 4f);
            MakeLabel(row1, "", 12);
            MakeButton(row1, "Snapshot", 96, () => { _showSnapshot = !_showSnapshot; _snapshotPanel.SetActive(_showSnapshot); });
            MakeButton(row1, "Restart", 84, () => _runner.NewGame());

            var row2 = MakeRow(bar.transform, "Row2");
            MakeLabel(row2, "Build:", 64);
            var cfg = _runner.Config;
            _buildBtns = new[]
            {
                MakeButton(row2, $"Farm ({cfg.Farm.Cost})", 108, () => _input.BeginPlacement(BuildingType.Farm)),
                MakeButton(row2, $"House ({cfg.House.Cost})", 112, () => _input.BeginPlacement(BuildingType.House)),
                MakeButton(row2, $"Barracks ({cfg.Barracks.Cost})", 136, () => _input.BeginPlacement(BuildingType.Barracks)),
            };
            MakeLabel(row2, "Train:", 60);
            _trainBtns = new[]
            {
                MakeButton(row2, $"Melee ({cfg.Melee.Cost})", 108, () => _input.Train(UnitType.Melee)),
                MakeButton(row2, $"Archer ({cfg.Archer.Cost})", 112, () => _input.Train(UnitType.Archer)),
                MakeButton(row2, $"Knight ({cfg.Knight.Cost})", 120, () => _input.Train(UnitType.Knight)),
            };
            MakeLabel(row2, "", 12);
            MakeButton(row2, "Cancel", 80, () => { _input.CancelPlacement(); _input.ClearSelection(); });
        }

        private void ToggleMode(int player)
        {
            // P1 cycles Human -> Bot -> Agent; P2 toggles Human <-> Bot (agents always play P1)
            var cur = _runner.Control[player];
            ControlMode next;
            if (player == 0) next = cur == ControlMode.Human ? ControlMode.Bot : cur == ControlMode.Bot ? ControlMode.Agent : ControlMode.Human;
            else next = cur == ControlMode.Human ? ControlMode.Bot : ControlMode.Human;
            _runner.SetControl(player, next);
            _input.CancelPlacement();
        }

        private void CycleStyle(int player)
        {
            var next = (BotStyle)(((int)_runner.BotStyles[player] + 1) % 4);
            _runner.SetBotStyle(player, next);
        }

        private static string ModeLabel(ControlMode m) => m == ControlMode.Human ? "Human" : m == ControlMode.Bot ? "Bot" : "Agent";

        // ------------------------------------------------------------------ per-frame refresh

        private void Update()
        {
            var sim = _runner.Sim;
            if (sim == null || _p1Text == null) return;

            _p1Text.text = PlayerSummary(0);
            _p2Text.text = PlayerSummary(1);

            var sb = new StringBuilder();
            int start = Mathf.Max(0, sim.Events.Count - 7);
            for (int i = start; i < sim.Events.Count; i++) sb.AppendLine(sim.Events[i].ToString());
            _eventsText.text = sb.ToString();

            float age = Time.unscaledTime - _runner.LastMessageTime;
            _messageText.text = age < 6f ? _runner.LastMessage : "";
            _messageText.color = _runner.LastMessageOk ? Color.white : new Color(1f, 0.5f, 0.45f);
            if (_input.Pending != null && age >= 6f)
                _messageText.text = $"Placing {_input.Pending}: click a highlighted cell (Esc to cancel)";

            _bannerText.text = sim.IsOver ? (sim.Winner == 2 ? "DRAW" : $"{sim.Players[sim.Winner].Name} WINS") : (_runner.Paused ? "PAUSED" : "");

            SetLabel(_pauseBtn, _runner.Paused ? "Resume" : "Pause");
            SetActive(_pauseBtn, _runner.Paused);
            SetLabel(_p1ModeBtn, ModeLabel(_runner.Control[0]));
            SetLabel(_p2ModeBtn, ModeLabel(_runner.Control[1]));
            SetLabel(_p1StyleBtn, _runner.BotStyles[0].ToString());
            SetLabel(_p2StyleBtn, _runner.BotStyles[1].ToString());
            _p1StyleBtn.interactable = _runner.Control[0] == ControlMode.Bot;
            _p2StyleBtn.interactable = _runner.Control[1] == ControlMode.Bot;

            var mcp = _runner.Mcp;
            string agentLine = _runner.Mode == RunMode.Rounds
                ? $"agent {(string.IsNullOrEmpty(_runner.AgentName) ? "(waiting for start_game)" : _runner.AgentName)} | round {_runner.Round} | {_runner.Phase}"
                : "no agent game (P1 mode Agent, or an agent calls start_game)";
            _mcpText.text = (mcp != null ? $"MCP {mcp.Url}  req {mcp.RequestCount}{(string.IsNullOrEmpty(mcp.LastClient) ? "" : " | " + mcp.LastClient)}" : _runner.McpStatus)
                + "\n" + agentLine + $"\nrun {_runner.Recorder.RunId}";
            if (_runner.Mode == RunMode.Rounds && _runner.Phase == RoundPhase.WaitingForAgent && age >= 3f)
                _messageText.text = $"Round {_runner.Round}: waiting for the agent's command";
            SetActive(_ctrlP1Btn, _runner.ActivePlayer == 0);
            SetActive(_ctrlP2Btn, _runner.ActivePlayer == 1);

            bool humanActive = _runner.Control[_runner.ActivePlayer] == ControlMode.Human && !sim.IsOver;
            foreach (var b in _buildBtns) b.interactable = humanActive;
            foreach (var b in _trainBtns) b.interactable = humanActive;
            SetActive(_buildBtns[0], _input.Pending == BuildingType.Farm);
            SetActive(_buildBtns[1], _input.Pending == BuildingType.House);
            SetActive(_buildBtns[2], _input.Pending == BuildingType.Barracks);

            if (_showSnapshot)
            {
                _snapshotRefresh -= Time.unscaledDeltaTime;
                if (_snapshotRefresh <= 0f)
                {
                    _snapshotRefresh = 0.5f;
                    // <mspace> makes the default font monospaced so the ASCII map lines up
                    _snapshotText.text = "<mspace=0.6em>" + Snapshot.ToText(sim, _runner.ActivePlayer, includeMap: true, includeLegalCells: false) + "</mspace>";
                }
            }
        }

        private string PlayerSummary(int p)
        {
            var sim = _runner.Sim;
            var ps = sim.Players[p];
            var th = sim.TownHall(p);
            var sb = new StringBuilder();
            string mode = ModeLabel(_runner.Control[p]);
            if (_runner.Control[p] == ControlMode.Bot) mode += " " + _runner.BotStyles[p];
            if (_runner.Control[p] == ControlMode.Agent && !string.IsNullOrEmpty(_runner.AgentName)) mode += " " + _runner.AgentName;
            string active = _runner.ActivePlayer == p && _runner.Control[p] == ControlMode.Human ? "  <- you" : "";
            sb.Append($"<b>{ps.Name}</b> ({mode}){active}\n");
            sb.Append($"Gold {(int)ps.Gold}   +{sim.IncomePerSecond(p):0.#}/s   Pop {sim.PopulationUsed(p)}/{sim.PopulationCap(p)}\n");
            sb.Append($"Town hall {(th != null ? (int)th.Hp : 0)}/{sim.Config.TownHall.Hp:0}\n");
            sb.Append($"Farms {sim.CountBuildings(p, BuildingType.Farm, true)}  Houses {sim.CountBuildings(p, BuildingType.House, true)}  Barracks {sim.CountBuildings(p, BuildingType.Barracks, true)}\n");
            sb.Append($"Melee {sim.CountUnits(p, UnitType.Melee)}  Archers {sim.CountUnits(p, UnitType.Archer)}  Knights {sim.CountUnits(p, UnitType.Knight)}");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ UI helpers

        private static void SetActive(Button b, bool on)
        {
            b.GetComponent<Image>().color = on ? ButtonActive : ButtonColor;
        }

        private static void SetLabel(Button b, string label)
        {
            var t = b.GetComponentInChildren<TextMeshProUGUI>();
            if (t != null && t.text != label) t.text = label;
        }

        private GameObject MakePanel(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = PanelColor;
            return go;
        }

        private TextMeshProUGUI MakeText(Transform parent, string name, float size, TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.fontSize = size;
            t.alignment = alignment;
            t.color = Color.white;
            t.richText = true;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            return t;
        }

        private TextMeshProUGUI MakePanelText(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size, float fontSize, TextAlignmentOptions alignment)
        {
            var panel = MakePanel(parent, name);
            var rt = panel.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; rt.pivot = pivot;
            rt.anchoredPosition = pos; rt.sizeDelta = size;
            var t = MakeText(panel.transform, name + "Text", fontSize, alignment);
            var tr = t.rectTransform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(8, 6); tr.offsetMax = new Vector2(-8, -6);
            return t;
        }

        private Transform MakeRow(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var hl = go.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = 6;
            hl.childAlignment = TextAnchor.MiddleLeft;
            hl.childForceExpandWidth = false;
            hl.childForceExpandHeight = false;
            hl.childControlWidth = true;
            hl.childControlHeight = true;
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 34;
            return go.transform;
        }

        private void MakeLabel(Transform parent, string text, float width)
        {
            var t = MakeText(parent, "Label", BtnFont, TextAlignmentOptions.MidlineRight);
            t.text = text;
            var le = t.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.preferredHeight = 32;
        }

        private Button MakeButton(Transform parent, string label, float width, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = ButtonColor;
            var btn = go.GetComponent<Button>();
            var colors = btn.colors;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.5f);
            btn.colors = colors;
            btn.onClick.AddListener(onClick);
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.preferredHeight = 32;
            var t = MakeText(go.transform, "Text", BtnFont, TextAlignmentOptions.Center);
            t.text = label;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            var tr = t.rectTransform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(4, 2); tr.offsetMax = new Vector2(-4, -2);
            return btn;
        }
    }
}
