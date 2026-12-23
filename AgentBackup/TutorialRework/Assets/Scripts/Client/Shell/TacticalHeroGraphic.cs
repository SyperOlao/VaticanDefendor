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
}
#endif
