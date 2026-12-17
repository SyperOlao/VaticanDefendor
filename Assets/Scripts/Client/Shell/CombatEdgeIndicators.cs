#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace VaticanDefendor.Client.Shell
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class CombatEdgeIndicators : MaskableGraphic
    {
        private readonly List<(Vector2 Center, float Radius, Color Tint)> _particles = new();
        private int _enemyCount;
        private Rect _area;

        public void BeginFrame()
        {
            _particles.Clear();
            _enemyCount = 0;
            _area = rectTransform.rect;
        }

        public void AddEnemy(Vector3 Viewport)
        {
            if (Viewport.z > 0 && Viewport.x >= 0 && Viewport.x <= 1 && Viewport.y >= 0 && Viewport.y <= 1)
            {
                return;
            }
            AddParticle(Viewport, 40, new Color(1, 0.075f, 0.035f, 0.94f), 0);
            _enemyCount = _particles.Count;
        }

        public void AddStructure(Vector3 Viewport, float Opacity, float Age)
        {
            float Pulse = 0.5f + 0.5f * Mathf.Cos(Age * 8);
            AddParticle(Viewport, 51 + 9 * Pulse, new Color(1, 0.86f, 0.04f, Opacity * (0.72f + 0.28f * Pulse)), _enemyCount);
        }

        private void AddParticle(Vector3 Viewport, float Radius, Color Tint, int First)
        {
            Vector2 Direction = new Vector2(Viewport.x - 0.5f, Viewport.y - 0.5f);
            if (Viewport.z < 0)
            {
                Direction = -Direction;
            }
            float Scale = Mathf.Max(Mathf.Abs(Direction.x), Mathf.Abs(Direction.y));
            if (Scale < 0.0001f)
            {
                return;
            }
            Vector2 Center = _area.center + Vector2.Scale(Direction / Scale, _area.size * 0.5f + Vector2.one * 14);
            for (int Index = First; Index < _particles.Count; Index++)
            {
                var Existing = _particles[Index];
                if ((Existing.Center - Center).sqrMagnitude < 42 * 42)
                {
                    if (Tint.a > Existing.Tint.a)
                    {
                        _particles[Index] = (Center, Radius, Tint);
                    }
                    return;
                }
            }
            _particles.Add((Center, Radius, Tint));
        }

        public void EndFrame()
        {
            enabled = _particles.Count > 0;
            if (enabled)
            {
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper Vertices)
        {
            Vertices.Clear();
            for (int Index = _particles.Count - 1; Index >= 0; Index--)
            {
                var Particle = _particles[Index];
                DrawParticle(Vertices, Particle.Center, Particle.Radius, Particle.Tint);
            }
        }

        private void DrawParticle(VertexHelper Vertices, Vector2 Center, float Radius, Color Tint)
        {
            const int Segments = 12;
            const int Stride = Segments + 1;
            Vector2 Minimum = Vector2.Max(_area.min, Center - Vector2.one * Radius);
            Vector2 Maximum = Vector2.Min(_area.max, Center + Vector2.one * Radius);
            Vector2 Step = (Maximum - Minimum) / Segments;
            float Strength = Tint.a;
            for (int Row = 0; Row <= Segments; Row++)
            {
                for (int Column = 0; Column <= Segments; Column++)
                {
                    Vector2 Position = Minimum + new Vector2(Column * Step.x, Row * Step.y);
                    float Falloff = Mathf.Max(0, 1 - (Position - Center).sqrMagnitude / (Radius * Radius));
                    Tint.a = Strength * Falloff * Falloff * Falloff;
                    int Current = Vertices.currentVertCount;
                    Vertices.AddVert(Position, Tint, Vector2.zero);
                    if (Row > 0 && Column > 0)
                    {
                        Vertices.AddTriangle(Current - Stride - 1, Current - 1, Current);
                        Vertices.AddTriangle(Current - Stride - 1, Current, Current - Stride);
                    }
                }
            }
        }
    }
}
#endif
