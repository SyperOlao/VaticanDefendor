#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace VaticanDefendor.Client.Accounts
{
    [RequireComponent(typeof(Camera))]
    public sealed class AbbeyDusk : MonoBehaviour
    {
        private static readonly int Clock = Shader.PropertyToID("_Clock");
        private static readonly int Touch = Shader.PropertyToID("_Touch");

        [SerializeField] private Transform _scenery;
        [SerializeField] private MeshRenderer _firelight;
        [SerializeField, Min(0.01f)] private float _sparkDuration = 1.6f;
        [SerializeField] private Vector3 _focus = new Vector3(-0.72f, -1.69f, 0);
        [SerializeField] private float _dragDegrees = 5;

        private Renderer[] _surfaces;
        private MaterialPropertyBlock _properties;
        private readonly Queue<(MeshRenderer Renderer, Vector3 Position, float Start)> _sparks = new();
        private readonly Stack<MeshRenderer> _idleSparks = new();
        private MaterialPropertyBlock _sparkProperties;
        private Vector3 _initialPosition;
        private Quaternion _initialRotation;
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
            _sparkProperties = new MaterialPropertyBlock();
        }

        private void OnDisable()
        {
            while (_sparks.Count > 0)
            {
                ReleaseSpark();
            }
        }

        private void ReleaseSpark()
        {
            MeshRenderer renderer = _sparks.Dequeue().Renderer;
            renderer.enabled = false;
            _idleSparks.Push(renderer);
        }

        public void Stir(Vector2 viewport)
        {
            Ray ray = ViewCamera.ViewportPointToRay(viewport);
            MeshRenderer renderer = _idleSparks.Count > 0
                ? _idleSparks.Pop()
                : Instantiate(_firelight, _firelight.transform.parent);
            renderer.enabled = true;
            _sparks.Enqueue((renderer, ray.GetPoint(21), _time));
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

            _properties.SetFloat(Clock, _time);
            foreach (Renderer surface in _surfaces)
            {
                surface.SetPropertyBlock(_properties);
            }

            while (_sparks.Count > 0 && _time - _sparks.Peek().Start >= _sparkDuration)
            {
                ReleaseSpark();
            }
            foreach (var spark in _sparks)
            {
                Vector4 touch = spark.Position;
                touch.w = (_time - spark.Start) / _sparkDuration;
                _sparkProperties.SetVector(Touch, touch);
                spark.Renderer.SetPropertyBlock(_sparkProperties);
            }
        }
    }
}
#endif
