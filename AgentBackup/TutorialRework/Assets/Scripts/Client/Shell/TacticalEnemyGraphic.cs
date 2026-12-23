#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace VaticanDefendor.Client.Shell
{
    public sealed class TacticalEnemyGraphic : MaskableGraphic
    {
        private static readonly Color32 Outline = new(45, 13, 16, 255);
        private static readonly Color32 EnemyColor = new(255, 72, 78, 255);
        private static readonly Vector2[] Directions =
        {
            new(1, 0), new(0.7071f, 0.7071f), new(0, 1), new(-0.7071f, 0.7071f),
            new(-1, 0), new(-0.7071f, -0.7071f), new(0, -1), new(0.7071f, -0.7071f)
        };
        private readonly List<Vector2> _markers = new();

        public void Render(Camera Map, TacticalMapExploration Exploration, IReadOnlyList<Vector3> Positions)
        {
            bool bHadMarkers = _markers.Count > 0;
            _markers.Clear();
            foreach (Vector3 Position in Positions)
            {
                if (!Exploration.IsExplored(Position))
                {
                    continue;
                }
                Vector3 Viewport = Map.WorldToViewportPoint(Position);
                if (Viewport.z > 0 && Viewport.x >= 0 && Viewport.x <= 1 && Viewport.y >= 0 && Viewport.y <= 1)
                {
                    _markers.Add(Viewport);
                }
            }
            if (bHadMarkers || _markers.Count > 0)
            {
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper Vertices)
        {
            Vertices.Clear();
            Rect Bounds = rectTransform.rect;
            foreach (Vector2 Marker in _markers)
            {
                Vector2 Center = Bounds.min + Vector2.Scale(Marker, Bounds.size);
                Dot(Vertices, Center, 5f, Outline);
                Dot(Vertices, Center, 3.5f, EnemyColor);
            }
        }

        private static void Dot(VertexHelper Vertices, Vector2 Center, float Radius, Color32 Tint)
        {
            int Start = Vertices.currentVertCount;
            Vertices.AddVert(Center, Tint, Vector2.zero);
            foreach (Vector2 Direction in Directions)
            {
                Vertices.AddVert(Center + Direction * Radius, Tint, Vector2.zero);
            }
            for (int Index = 0; Index < Directions.Length; Index++)
            {
                Vertices.AddTriangle(Start, Start + 1 + Index, Start + 1 + (Index + 1) % Directions.Length);
            }
        }
    }
}
#endif
