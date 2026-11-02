using System.Collections.Generic;
using AIWars.Sim;
using UnityEngine;

namespace AIWars
{
    /// <summary>
    /// Mirrors the simulation with primitives: a checkerboard ground, cubes for buildings,
    /// shaped primitives for units, HP bars and short-lived attack lines. Placeholder art;
    /// swap the prefabs later without touching the sim.
    /// </summary>
    public class MapView : MonoBehaviour
    {
        public static readonly Color[] PlayerColors = { new Color(0.25f, 0.5f, 1f), new Color(1f, 0.35f, 0.3f) };

        private GameRunner _runner;
        private Transform _root;
        private readonly Dictionary<int, EntityView> _buildings = new Dictionary<int, EntityView>();
        private readonly Dictionary<int, EntityView> _units = new Dictionary<int, EntityView>();
        private readonly List<int> _removeScratch = new List<int>();
        private readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();
        private readonly List<AttackLine> _lines = new List<AttackLine>();
        private Shader _litShader;
        private Shader _unlitShader;

        private sealed class EntityView
        {
            public GameObject Root;
            public Transform Body;
            public Transform HpBar;
            public Renderer HpRenderer;
            public float BodyHeight;
        }

        private sealed class AttackLine
        {
            public LineRenderer Line;
            public float Expiry;
        }

        private void Awake()
        {
            _runner = GetComponent<GameRunner>();
            _litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _unlitShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            _runner.OnNewGame += Rebuild;
        }

        private void OnDestroy()
        {
            if (_runner != null) _runner.OnNewGame -= Rebuild;
        }

        public Material GetMaterial(Color color, bool unlit = false)
        {
            string key = (unlit ? "u" : "l") + ColorUtility.ToHtmlStringRGBA(color);
            if (_materials.TryGetValue(key, out var m)) return m;
            m = new Material(unlit ? _unlitShader : _litShader);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (!unlit && m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.2f);
            _materials[key] = m;
            return m;
        }

        private void Rebuild()
        {
            if (_root != null) Destroy(_root.gameObject);
            _buildings.Clear();
            _units.Clear();
            foreach (var l in _lines) if (l.Line != null) Destroy(l.Line.gameObject);
            _lines.Clear();

            _root = new GameObject("MapRoot").transform;
            BuildGround();
        }

        private void BuildGround()
        {
            var sim = _runner.Sim;
            int w = sim.Width, h = sim.Height;
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(_root, false);
            ground.transform.position = new Vector3(w * 0.5f, 0f, h * 0.5f);
            ground.transform.localScale = new Vector3(w / 10f, 1f, h / 10f);
            Destroy(ground.GetComponent<Collider>());

            // 16 px per cell with a 1 px darker grid line so cells read clearly from the fixed camera.
            const int px = 16;
            var tex = new Texture2D(w * px, h * px, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat };
            var a = new Color(0.30f, 0.46f, 0.26f);
            var b = new Color(0.36f, 0.53f, 0.30f);
            var line = new Color(0.22f, 0.34f, 0.19f);
            var pixels = new Color[w * px * h * px];
            for (int z = 0; z < h * px; z++)
                for (int x = 0; x < w * px; x++)
                {
                    int cx = x / px, cz = z / px;
                    bool edge = x % px == 0 || z % px == 0;
                    pixels[z * w * px + x] = edge ? line : (((cx + cz) & 1) == 0 ? a : b);
                }
            tex.SetPixels(pixels);
            tex.Apply();
            var mat = new Material(_litShader);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0f);
            ground.GetComponent<Renderer>().sharedMaterial = mat;

            // thin border so the map edge reads clearly
            var border = GameObject.CreatePrimitive(PrimitiveType.Cube);
            border.name = "Border";
            border.transform.SetParent(_root, false);
            border.transform.position = new Vector3(w * 0.5f, -0.06f, h * 0.5f);
            border.transform.localScale = new Vector3(w + 0.4f, 0.1f, h + 0.4f);
            Destroy(border.GetComponent<Collider>());
            border.GetComponent<Renderer>().sharedMaterial = GetMaterial(new Color(0.18f, 0.15f, 0.12f));
        }

        private void LateUpdate()
        {
            if (_runner.Sim == null || _root == null) return;
            SyncBuildings();
            SyncUnits();
            SyncAttackLines();
        }

        // ------------------------------------------------------------------ buildings

        private void SyncBuildings()
        {
            var sim = _runner.Sim;
            foreach (var b in sim.Buildings)
            {
                if (!_buildings.TryGetValue(b.Id, out var v))
                {
                    v = CreateBuildingView(b);
                    _buildings[b.Id] = v;
                }
                float progress = Mathf.Clamp01(b.BuildProgress);
                float hgt = Mathf.Max(0.08f, v.BodyHeight * Mathf.Lerp(0.15f, 1f, progress));
                var s = v.Body.localScale;
                v.Body.localScale = new Vector3(s.x, hgt, s.z);
                v.Body.localPosition = new Vector3(0f, hgt * 0.5f, 0f);
                UpdateHpBar(v, b.Hp / b.MaxHp, v.BodyHeight + 0.35f, !b.IsComplete);
            }
            _removeScratch.Clear();
            foreach (var kv in _buildings) if (sim.GetBuilding(kv.Key) == null) _removeScratch.Add(kv.Key);
            foreach (var id in _removeScratch) { Destroy(_buildings[id].Root); _buildings.Remove(id); }
        }

        private EntityView CreateBuildingView(Building b)
        {
            var root = new GameObject($"{b.Type}_{b.Id}");
            root.transform.SetParent(_root, false);
            root.transform.position = new Vector3(b.CenterX, 0f, b.CenterZ);

            Color owner = PlayerColors[b.Owner];
            Color col;
            float width, height;
            switch (b.Type)
            {
                case BuildingType.TownHall: col = Color.Lerp(owner, Color.white, 0.1f); width = 0.92f; height = 1.3f; break;
                case BuildingType.Farm: col = Color.Lerp(owner, new Color(0.95f, 0.85f, 0.3f), 0.6f); width = 0.9f; height = 0.16f; break;
                case BuildingType.House: col = Color.Lerp(owner, new Color(0.8f, 0.7f, 0.55f), 0.45f); width = 0.72f; height = 0.6f; break;
                default: col = Color.Lerp(owner, new Color(0.35f, 0.35f, 0.4f), 0.35f); width = 0.86f; height = 0.95f; break;
            }

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localScale = new Vector3(width, height, width);
            Destroy(body.GetComponent<Collider>());
            body.GetComponent<Renderer>().sharedMaterial = GetMaterial(col);

            if (b.Type == BuildingType.TownHall)
            {
                var tower = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tower.name = "Tower";
                tower.transform.SetParent(root.transform, false);
                tower.transform.localScale = new Vector3(0.3f, 0.45f, 0.3f);
                tower.transform.localPosition = new Vector3(0f, height + 0.4f, 0f);
                Destroy(tower.GetComponent<Collider>());
                tower.GetComponent<Renderer>().sharedMaterial = GetMaterial(owner);
            }

            var view = new EntityView { Root = root, Body = body.transform, BodyHeight = height };
            CreateHpBar(view, b.Owner);
            return view;
        }

        // ------------------------------------------------------------------ units

        private void SyncUnits()
        {
            var sim = _runner.Sim;
            foreach (var u in sim.Units)
            {
                if (!_units.TryGetValue(u.Id, out var v))
                {
                    v = CreateUnitView(u);
                    _units[u.Id] = v;
                }
                v.Root.transform.position = new Vector3(u.X, 0f, u.Z);
                UpdateHpBar(v, u.Hp / u.MaxHp, v.BodyHeight + 0.25f, false);
            }
            _removeScratch.Clear();
            foreach (var kv in _units) if (sim.GetUnit(kv.Key) == null) _removeScratch.Add(kv.Key);
            foreach (var id in _removeScratch) { Destroy(_units[id].Root); _units.Remove(id); }
        }

        private EntityView CreateUnitView(Unit u)
        {
            var root = new GameObject($"{u.Type}_{u.Id}");
            root.transform.SetParent(_root, false);
            Color owner = PlayerColors[u.Owner];
            GameObject body;
            float height;
            Color col;
            switch (u.Type)
            {
                case UnitType.Melee:
                    body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    body.transform.localScale = new Vector3(0.3f, 0.3f, 0.3f);
                    height = 0.6f;
                    col = owner;
                    break;
                case UnitType.Archer:
                    body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    body.transform.localScale = new Vector3(0.26f, 0.32f, 0.26f);
                    height = 0.64f;
                    col = Color.Lerp(owner, new Color(1f, 0.95f, 0.4f), 0.4f);
                    break;
                default:
                    body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    body.transform.localScale = new Vector3(0.45f, 0.5f, 0.45f);
                    height = 0.5f;
                    col = Color.Lerp(owner, Color.black, 0.3f);
                    break;
            }
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, height * 0.5f, 0f);
            Destroy(body.GetComponent<Collider>());
            body.GetComponent<Renderer>().sharedMaterial = GetMaterial(col);

            var view = new EntityView { Root = root, Body = body.transform, BodyHeight = height };
            CreateHpBar(view, u.Owner);
            return view;
        }

        // ------------------------------------------------------------------ hp bars & attacks

        private void CreateHpBar(EntityView v, int owner)
        {
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = "Hp";
            bar.transform.SetParent(v.Root.transform, false);
            Destroy(bar.GetComponent<Collider>());
            v.HpBar = bar.transform;
            v.HpRenderer = bar.GetComponent<Renderer>();
            v.HpRenderer.sharedMaterial = GetMaterial(Color.green, unlit: true);
            bar.SetActive(false);
        }

        private void UpdateHpBar(EntityView v, float frac, float y, bool constructing)
        {
            bool show = frac < 0.999f || constructing;
            if (v.HpBar.gameObject.activeSelf != show) v.HpBar.gameObject.SetActive(show);
            if (!show) return;
            frac = Mathf.Clamp01(frac);
            v.HpBar.localScale = new Vector3(0.8f * frac, 0.07f, 0.07f);
            v.HpBar.localPosition = new Vector3(-0.4f * (1f - frac), y, 0f);
            Color c = constructing ? new Color(0.4f, 0.7f, 1f) : Color.Lerp(Color.red, Color.green, frac);
            v.HpRenderer.sharedMaterial = GetMaterial(c, unlit: true);
        }

        private void SyncAttackLines()
        {
            float now = Time.time;
            foreach (var e in _runner.FrameAttackEvents)
            {
                var line = GetFreeLine();
                line.Expiry = now + (e.Ranged ? 0.18f : 0.1f);
                var lr = line.Line;
                lr.startWidth = e.Ranged ? 0.04f : 0.08f;
                lr.endWidth = e.Ranged ? 0.02f : 0.08f;
                lr.sharedMaterial = GetMaterial(Color.Lerp(PlayerColors[e.AttackerOwner], Color.white, 0.4f), unlit: true);
                lr.SetPosition(0, new Vector3(e.FromX, 0.55f, e.FromZ));
                lr.SetPosition(1, new Vector3(e.ToX, 0.45f, e.ToZ));
                lr.gameObject.SetActive(true);
            }
            foreach (var l in _lines)
                if (l.Line.gameObject.activeSelf && l.Expiry <= now) l.Line.gameObject.SetActive(false);
        }

        private AttackLine GetFreeLine()
        {
            foreach (var l in _lines) if (!l.Line.gameObject.activeSelf) return l;
            var go = new GameObject("AttackLine");
            go.transform.SetParent(_root, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            var line = new AttackLine { Line = lr };
            _lines.Add(line);
            return line;
        }
    }
}
