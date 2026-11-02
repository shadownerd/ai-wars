using UnityEngine;
using UnityEngine.InputSystem;

namespace AIWars
{
    /// <summary>Fixed angled camera over the map with WASD/arrow pan and scroll zoom.</summary>
    public class CameraRig : MonoBehaviour
    {
        public float PanSpeed = 10f;
        public float ZoomSpeed = 2f;
        public float MinHeight = 6f;
        public float MaxHeight = 30f;

        private GameRunner _runner;
        private Camera _cam;
        private Vector3 _lookTarget;
        private float _height;
        private float _tilt = 58f; // degrees from horizontal

        private void Awake()
        {
            _runner = GetComponent<GameRunner>();
            _runner.OnNewGame += Reset;
        }

        private void OnDestroy()
        {
            if (_runner != null) _runner.OnNewGame -= Reset;
        }

        private void Reset()
        {
            _cam = Camera.main;
            if (_cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                _cam = go.AddComponent<Camera>();
            }
            _cam.fieldOfView = 45f;
            _cam.nearClipPlane = 0.1f;
            _cam.farClipPlane = 200f;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.08f, 0.09f, 0.11f);

            var sim = _runner.Sim;
            _lookTarget = new Vector3(sim.Width * 0.5f, 0f, sim.Height * 0.5f - 1f);
            _height = Mathf.Max(sim.Width, sim.Height) * 1.2f;
            Apply();

            if (Object.FindFirstObjectByType<Light>() == null)
            {
                var lightGo = new GameObject("Directional Light");
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }
        }

        private void Update()
        {
            if (_cam == null) return;
            var kb = Keyboard.current;
            if (kb != null)
            {
                Vector3 move = Vector3.zero;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.z += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.z -= 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
                if (move != Vector3.zero)
                {
                    _lookTarget += move.normalized * PanSpeed * Time.unscaledDeltaTime * (_height / 15f);
                    var sim = _runner.Sim;
                    _lookTarget.x = Mathf.Clamp(_lookTarget.x, -2f, sim.Width + 2f);
                    _lookTarget.z = Mathf.Clamp(_lookTarget.z, -4f, sim.Height + 2f);
                    Apply();
                }
            }
            var mouse = Mouse.current;
            if (mouse != null)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f && !PlacementInput.PointerOverUI())
                {
                    _height = Mathf.Clamp(_height - Mathf.Sign(scroll) * ZoomSpeed, MinHeight, MaxHeight);
                    Apply();
                }
            }
        }

        private void Apply()
        {
            float rad = _tilt * Mathf.Deg2Rad;
            float back = _height / Mathf.Tan(rad);
            _cam.transform.position = _lookTarget + new Vector3(0f, _height, -back);
            _cam.transform.rotation = Quaternion.Euler(_tilt, 0f, 0f);
        }
    }
}
