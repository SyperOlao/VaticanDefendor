#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;

namespace VaticanDefendor.Client.Accounts
{
    [RequireComponent(typeof(Camera))]
    public sealed class AbbeyDusk : MonoBehaviour
    {
        private static readonly int Clock = Shader.PropertyToID("_Clock");
        private static readonly int Breeze = Shader.PropertyToID("_Breeze");
        private static readonly int Touch = Shader.PropertyToID("_Touch");

        [SerializeField] private Transform _scenery;
        [SerializeField] private Vector3 _focus = new Vector3(-0.72f, -1.69f, 0);
        [SerializeField] private float _dragDegrees = 5;
        [SerializeField, Min(0.1f)] private float _windDuration = 1.8f;

        private Renderer[] _surfaces;
        private MaterialPropertyBlock _properties;
        private Vector3 _initialPosition;
        private Quaternion _initialRotation;
        private Vector4 _touch = new Vector4(0, 0, 0, -10);
        private float _time;
        private Vector2 _orbit;
        private Vector2 _targetOrbit;

        public Camera ViewCamera { get; private set; }

        private void Awake()
        {
            ViewCamera = GetComponent<Camera>();
            _initialPosition = transform.localPosition;
            _initialRotation = transform.localRotation;
            _surfaces = _scenery.GetComponentsInChildren<Renderer>();
            _properties = new MaterialPropertyBlock();
        }

        public void Stir(Vector2 viewport)
        {
            Ray ray = ViewCamera.ViewportPointToRay(viewport);
            Vector3 point = ray.GetPoint(21);
            _touch = new Vector4(point.x, point.y, point.z, _time);
        }

        public void Pan(Vector2 delta)
        {
            _targetOrbit = Vector2.ClampMagnitude(delta * 2, 1);
        }

        private void LateUpdate()
        {
            Animate(Mathf.Min(Time.unscaledDeltaTime, 0.05f));
        }

        private void Animate(float dt)
        {
            _time += dt;
            _orbit = Vector2.Lerp(_orbit, _targetOrbit, 1 - Mathf.Exp(-dt * 5));
            float yaw = 0.48f * Mathf.Sin(_time * 0.32f) + _orbit.x * _dragDegrees;
            float pitch = 0.13f * Mathf.Sin(_time * 0.56f) - _orbit.y * _dragDegrees * 0.45f;
            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0);
            transform.localPosition = _focus + rotation * (_initialPosition - _focus);
            transform.localRotation = rotation * _initialRotation;

            float age = Mathf.Clamp01((_time - _touch.w) / _windDuration);
            float gust = Mathf.Sin(age * Mathf.PI) * (1 - age);
            _properties.SetFloat(Clock, _time);
            _properties.SetFloat(Breeze, gust);
            _properties.SetVector(Touch, _touch);
            foreach (Renderer surface in _surfaces)
            {
                surface.SetPropertyBlock(_properties);
            }
        }
    }
}
#endif
