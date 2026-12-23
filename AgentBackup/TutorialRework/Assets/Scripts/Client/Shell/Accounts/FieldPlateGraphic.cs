#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace VaticanDefendor.Client.Accounts
{
    public sealed class FieldPlateGraphic : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect r = rectTransform.rect;
            if (r.width < 12 || r.height < 12)
            {
                return;
            }
            Color32 brass = CombatHudRelief.Brass;
            Color32 edge = new(165, 119, 76, 255);
            Color32 leather = new(43, 26, 28, 255);
            Border(mesh, r, 8, leather);
            Border(mesh, Inset(r, 1), 3, edge);
            Border(mesh, Inset(r, 6), 2, brass);
            // Corner straps and a small compass point at each cardinal direction.
            for (int i = 0; i < 4; i++)
            {
                Vector2 x = i == 0 ? Vector2.right : i == 1 ? Vector2.down : i == 2 ? Vector2.left : Vector2.up;
                Vector2 y = new(x.y, -x.x);
                Vector2 start = r.center - (x + y) * (r.width * 0.5f);
                Vector2 mid = start + x * (r.width * 0.5f);
                Quad(mesh, start, start + x * 32, start + x * 24 + y * 5, start + y * 5, brass);
                Quad(mesh, start, start + y * 32, start + y * 24 + x * 5, start + x * 5, brass);
                Quad(mesh, start, start + x * 21, start + (x + y) * 11, start + y * 21, edge);
                Diamond(mesh, start + (x + y) * 7, 4, leather);
                Diamond(mesh, start + (x + y) * 7, 2, brass);
                Quad(mesh, mid - x * 10 + y * 3, mid, mid + x * 10 + y * 3, mid + y * 14, leather);
                Quad(mesh, mid - x * 6 + y * 4, mid + y, mid + x * 6 + y * 4, mid + y * 11, brass);
            }
        }

        private static Rect Inset(Rect r, float d) => new(r.x + d, r.y + d, r.width - 2 * d, r.height - 2 * d);

        private static void Border(VertexHelper mesh, Rect r, float w, Color32 tint)
        {
            Box(mesh, r.x, r.y, r.width, w, tint);
            Box(mesh, r.x, r.yMax - w, r.width, w, tint);
            Box(mesh, r.x, r.y + w, w, r.height - 2 * w, tint);
            Box(mesh, r.xMax - w, r.y + w, w, r.height - 2 * w, tint);
        }

        private static void Diamond(VertexHelper mesh, Vector2 c, float r, Color32 tint) =>
            Quad(mesh, c + Vector2.left * r, c + Vector2.up * r, c + Vector2.right * r, c + Vector2.down * r, tint);

        private static void Box(VertexHelper mesh, float x, float y, float w, float h, Color32 tint) =>
            Quad(mesh, new(x, y), new(x, y + h), new(x + w, y + h), new(x + w, y), tint);

        private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 tint)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }
    }
}
#endif
