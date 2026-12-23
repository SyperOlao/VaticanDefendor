#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace VaticanDefendor.Client.Accounts
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class ShopEdgeFade : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            for (int i = 0; i <= 8; i++)
            {
                float t = i / 8f;
                Color tint = color;
                tint.a *= Mathf.SmoothStep(0, 1, t);
                float y = Mathf.Lerp(rect.yMin, rect.yMax, t);
                int start = mesh.currentVertCount;
                mesh.AddVert(new Vector2(rect.xMin, y), tint, Vector2.zero);
                mesh.AddVert(new Vector2(rect.xMax, y), tint, Vector2.zero);
                if (i > 0)
                {
                    mesh.AddTriangle(start - 2, start, start + 1);
                    mesh.AddTriangle(start - 2, start + 1, start - 1);
                }
            }
        }
    }
}
#endif
