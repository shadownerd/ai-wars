using System.Collections.Generic;
using AIWars.Sim;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace AIWars
{
    /// <summary>
    /// Mouse → grid cell. Handles building placement mode (with legal-cell highlights),
    /// building selection, and hotkeys. All actions go through GameRunner.Issue.
    /// </summary>
    public class PlacementInput : MonoBehaviour
    {
        public BuildingType? Pending { get; private set; }
        public int SelectedBuildingId { get; private set; } = -1;
        public Cell? HoverCell { get; private set; }

        private GameRunner _runner;
        private MapView _view;
        private readonly List<GameObject> _highlights = new List<GameObject>();
        private GameObject _hoverQuad;
        private GameObject _selectQuad;
        private Transform _hlRoot;
        private Vector2? _pointerPos;      // last pointer position reported by the HUD's map catcher
        private bool _pointerFromCatcher;

        private void Awake()
        {
            _runner = GetComponent<GameRunner>();
            _view = GetComponent<MapView>();
            _runner.OnNewGame += OnNewGame;
        }

        private void OnDestroy()
        {
            if (_runner != null) _runner.OnNewGame -= OnNewGame;
        }

        private void OnNewGame()
        {
            Pending = null;
            SelectedBuildingId = -1;
            foreach (var h in _highlights) if (h != null) Destroy(h);
            _highlights.Clear();
            if (_hlRoot != null) Destroy(_hlRoot.gameObject);
            _hlRoot = new GameObject("Highlights").transform;
            _hoverQuad = MakeQuad(Color.white, 0.03f);
            _selectQuad = MakeQuad(new Color(1f, 1f, 1f), 0.025f);
            _hoverQuad.SetActive(false);
            _selectQuad.SetActive(false);
        }

        public static bool PointerOverUI()
        {
            var es = EventSystem.current;
            return es != null && es.IsPointerOverGameObject();
        }

        public void BeginPlacement(BuildingType type)
        {
            Pending = type;
            _runner.SetMessage($"Placing {type}: click a highlighted cell (Shift-click to keep placing, Esc to cancel)", true);
        }

        public void CancelPlacement()
        {
            if (Pending != null) _runner.SetMessage("Placement cancelled", true);
            Pending = null;
        }

        public void ClearSelection() => SelectedBuildingId = -1;

        /// <summary>Called by the HUD's full-screen catcher whenever the pointer moves over the map (null = left the map).</summary>
        public void OnPointerMoved(Vector2? screenPos)
        {
            _pointerPos = screenPos;
            _pointerFromCatcher = true;
        }

        /// <summary>Called by the HUD's full-screen catcher for clicks that no HUD panel consumed.</summary>
        public void OnMapClick(Vector2 screenPos, UnityEngine.EventSystems.PointerEventData.InputButton button)
        {
            if (_runner.Sim == null) return;
            var cell = CellAt(screenPos);

            if (button == UnityEngine.EventSystems.PointerEventData.InputButton.Right)
            {
                CancelPlacement();
                SelectedBuildingId = -1;
                return;
            }
            if (button != UnityEngine.EventSystems.PointerEventData.InputButton.Left) return;

            if (Pending != null)
            {
                if (cell == null) return;
                var type = Pending.Value;
                var res = _runner.Issue(_runner.ActivePlayer, SimCommand.Build(type, cell.Value.X, cell.Value.Z));
                bool keep = Keyboard.current != null && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
                if (res.Ok && !keep) Pending = null;
                return;
            }

            if (cell != null)
            {
                var b = _runner.Sim.BuildingAt(cell.Value.X, cell.Value.Z);
                if (b != null)
                {
                    SelectedBuildingId = b.Id;
                    string info = $"Selected #{b.Id} {b.Type} ({_runner.Sim.Players[b.Owner].Name}) hp {(int)b.Hp}/{(int)b.MaxHp}";
                    if (b.Queue.Count > 0) info += $" queue {b.Queue.Count}";
                    if (!b.IsComplete) info += $" building {b.BuildRemaining:0}s";
                    _runner.SetMessage(info, true);
                }
                else SelectedBuildingId = -1;
            }
        }

        private void Update()
        {
            if (_runner.Sim == null) return;
            HandleHotkeys();
            UpdateHover();
            UpdateHighlights();
        }

        private void HandleHotkeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.escapeKey.wasPressedThisFrame) { CancelPlacement(); SelectedBuildingId = -1; }
            if (kb.spaceKey.wasPressedThisFrame) _runner.TogglePause();
            if (_runner.Control[_runner.ActivePlayer] != ControlMode.Human) return;
            if (kb.fKey.wasPressedThisFrame) BeginPlacement(BuildingType.Farm);
            if (kb.hKey.wasPressedThisFrame) BeginPlacement(BuildingType.House);
            if (kb.bKey.wasPressedThisFrame) BeginPlacement(BuildingType.Barracks);
            if (kb.digit1Key.wasPressedThisFrame) Train(UnitType.Melee);
            if (kb.digit2Key.wasPressedThisFrame) Train(UnitType.Archer);
            if (kb.digit3Key.wasPressedThisFrame) Train(UnitType.Knight);
        }

        public void Train(UnitType type)
        {
            int target = -1;
            if (SelectedBuildingId >= 0)
            {
                var b = _runner.Sim.GetBuilding(SelectedBuildingId);
                if (b != null && b.Owner == _runner.ActivePlayer && b.Type == BuildingType.Barracks) target = b.Id;
            }
            _runner.Issue(_runner.ActivePlayer, SimCommand.Train(type, target));
        }

        private void UpdateHover()
        {
            Vector2? pos = _pointerPos;
            if (!_pointerFromCatcher && Mouse.current != null) pos = Mouse.current.position.ReadValue();
            HoverCell = pos.HasValue ? CellAt(pos.Value) : null;
        }

        /// <summary>Screen position → grid cell via a ray against the y = 0 plane. Null when off the map.</summary>
        public Cell? CellAt(Vector2 screenPos)
        {
            var cam = Camera.main;
            if (cam == null) return null;
            var ray = cam.ScreenPointToRay(screenPos);
            if (Mathf.Abs(ray.direction.y) < 1e-5f) return null;
            float t = -ray.origin.y / ray.direction.y;
            if (t < 0f) return null;
            var p = ray.origin + ray.direction * t;
            int x = Mathf.FloorToInt(p.x), z = Mathf.FloorToInt(p.z);
            return _runner.Sim.InBounds(x, z) ? new Cell(x, z) : (Cell?)null;
        }

        private void UpdateHighlights()
        {
            var sim = _runner.Sim;
            int used = 0;
            if (Pending != null)
            {
                var cells = sim.LegalBuildCells(_runner.ActivePlayer);
                bool affordable = sim.Players[_runner.ActivePlayer].Gold >= sim.Config.GetBuilding(Pending.Value).Cost;
                var col = affordable ? new Color(0.3f, 0.9f, 0.4f) : new Color(0.9f, 0.6f, 0.2f);
                foreach (var c in cells)
                {
                    var q = GetHighlight(used++);
                    q.transform.position = new Vector3(c.X + 0.5f, 0.015f, c.Z + 0.5f);
                    q.GetComponent<Renderer>().sharedMaterial = _view.GetMaterial(col, unlit: true);
                    q.SetActive(true);
                }
            }
            for (int i = used; i < _highlights.Count; i++) if (_highlights[i].activeSelf) _highlights[i].SetActive(false);

            bool showHover = HoverCell != null && (_pointerFromCatcher || !PointerOverUI());
            _hoverQuad.SetActive(showHover);
            if (showHover)
            {
                var c = HoverCell.Value;
                _hoverQuad.transform.position = new Vector3(c.X + 0.5f, 0.03f, c.Z + 0.5f);
                Color col = Pending == null ? new Color(1f, 1f, 1f, 1f)
                    : (sim.IsLegalBuildCell(_runner.ActivePlayer, c) ? Color.white : new Color(1f, 0.25f, 0.25f));
                _hoverQuad.GetComponent<Renderer>().sharedMaterial = _view.GetMaterial(col, unlit: true);
            }

            var sel = SelectedBuildingId >= 0 ? sim.GetBuilding(SelectedBuildingId) : null;
            if (sel == null) SelectedBuildingId = -1;
            _selectQuad.SetActive(sel != null);
            if (sel != null)
            {
                _selectQuad.transform.position = new Vector3(sel.CenterX, 0.025f, sel.CenterZ);
                _selectQuad.transform.localScale = new Vector3(1.05f, 1.05f, 1f);
                _selectQuad.GetComponent<Renderer>().sharedMaterial = _view.GetMaterial(new Color(1f, 0.9f, 0.3f), unlit: true);
            }
        }

        private GameObject GetHighlight(int i)
        {
            while (_highlights.Count <= i) _highlights.Add(MakeQuad(Color.green, 0.015f));
            return _highlights[i];
        }

        private GameObject MakeQuad(Color color, float y)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "Highlight";
            q.transform.SetParent(_hlRoot, false);
            q.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            q.transform.localScale = new Vector3(0.9f, 0.9f, 1f);
            q.transform.position = new Vector3(0f, y, 0f);
            Destroy(q.GetComponent<Collider>());
            var r = q.GetComponent<Renderer>();
            r.sharedMaterial = _view.GetMaterial(color, unlit: true);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return q;
        }
    }
}
