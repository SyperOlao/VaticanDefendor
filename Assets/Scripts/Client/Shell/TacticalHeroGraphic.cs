#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace VaticanDefendor.Client.Shell
{
    public sealed class TacticalHeroGraphic : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper Vertices)
        {
            Vertices.Clear();
            Diamond(Vertices, 10, new Color32(16, 25, 24, 255));
            Diamond(Vertices, 8, new Color32(245, 249, 220, 255));
            Diamond(Vertices, 5, new Color32(99, 175, 111, 255));
        }

        private static void Diamond(VertexHelper Vertices, float Radius, Color32 Tint)
        {
            int Start = Vertices.currentVertCount;
            Vertices.AddVert(Vector2.down * Radius, Tint, Vector2.zero);
            Vertices.AddVert(Vector2.right * Radius, Tint, Vector2.zero);
            Vertices.AddVert(Vector2.up * Radius, Tint, Vector2.zero);
            Vertices.AddVert(Vector2.left * Radius, Tint, Vector2.zero);
            Vertices.AddTriangle(Start, Start + 1, Start + 2);
            Vertices.AddTriangle(Start, Start + 2, Start + 3);
        }
    }

    public sealed class TacticalQuestGraphic : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper Vertices)
        {
            Vertices.Clear();
            Ring(Vertices, 15f, 19f, new Color32(62, 32, 14, 255));
            Ring(Vertices, 12f, 17f, new Color32(255, 220, 120, 255));
            Diamond(Vertices, 9f, new Color32(62, 32, 14, 255));
            Diamond(Vertices, 6.5f, new Color32(255, 244, 196, 255));
        }

        private static void Diamond(VertexHelper Vertices, float Radius, Color32 Tint)
        {
            int Start = Vertices.currentVertCount;
            Vertices.AddVert(Vector2.down * Radius, Tint, Vector2.zero);
            Vertices.AddVert(Vector2.right * Radius, Tint, Vector2.zero);
            Vertices.AddVert(Vector2.up * Radius, Tint, Vector2.zero);
            Vertices.AddVert(Vector2.left * Radius, Tint, Vector2.zero);
            Vertices.AddTriangle(Start, Start + 1, Start + 2);
            Vertices.AddTriangle(Start, Start + 2, Start + 3);
        }

        private static void Ring(VertexHelper Vertices, float Inner, float Outer, Color32 Tint)
        {
            const int Sides = 22;
            int Start = Vertices.currentVertCount;
            for (int Index = 0; Index <= Sides; Index++)
            {
                float Angle = Index * Mathf.PI * 2f / Sides;
                Vector2 Direction = new Vector2(Mathf.Sin(Angle), Mathf.Cos(Angle));
                Vertices.AddVert(Direction * Inner, Tint, Vector2.zero);
                Vertices.AddVert(Direction * Outer, Tint, Vector2.zero);
                if (Index == 0)
                {
                    continue;
                }
                int Previous = Start + (Index - 1) * 2;
                Vertices.AddTriangle(Previous, Previous + 1, Previous + 3);
                Vertices.AddTriangle(Previous, Previous + 3, Previous + 2);
            }
        }
    }
}
#endif
