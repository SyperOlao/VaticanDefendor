using UnityEngine;
using UnityEngine.UI;
[RequireComponent(typeof(CanvasRenderer))]
public class SpecialReadyEdgeEffect : MaskableGraphic
{
    public bool bParticles = true;
    private bool bReady;
    private float Opacity;
    private Vector4 _edgeStrengths = Vector4.one;
    private bool _directional;

    public void SetDirectional(Vector4 Strengths)
    {
        _directional = true;
        _edgeStrengths = Strengths;
        SetReady(Strengths.sqrMagnitude > 0, 1);
    }

    public void SetReady(bool bValue, float Strength)
    {
        bReady = bValue;
        Opacity = Strength;
        enabled = bReady;
        if (bReady)
        {
            SetVerticesDirty();
        }
    }
    protected override void OnPopulateMesh(VertexHelper Vertices)
    {
        Vertices.Clear();
        if (!bReady)
        {
            return;
        }
        Rect Area = rectTransform.rect;
        float Width = Mathf.Min(Area.width * 0.14f, 52);
        float Alpha = Opacity * (0.82f + 0.18f * Mathf.Sin(Time.unscaledTime * 2.4f));
        Color Edge = new Color(1, 0.12f, 0.035f, Alpha);
        if (_directional)
        {
            Width *= 1.35f;
            Edge = new Color(1, 0.31f, 0.06f, Alpha);
        }
        Color Clear = new Color(Edge.r, Edge.g, Edge.b, 0);
        Strip(Vertices, new Vector2(Area.xMin, Area.yMin), new Vector2(Area.xMin, Area.yMax), new Vector2(Area.xMin + Width, Area.yMax), new Vector2(Area.xMin + Width, Area.yMin), WithStrength(Edge, _edgeStrengths.x), Clear);
        Strip(Vertices, new Vector2(Area.xMax, Area.yMax), new Vector2(Area.xMax, Area.yMin), new Vector2(Area.xMax - Width, Area.yMin), new Vector2(Area.xMax - Width, Area.yMax), WithStrength(Edge, _edgeStrengths.y), Clear);
        Strip(Vertices, new Vector2(Area.xMin, Area.yMax), new Vector2(Area.xMax, Area.yMax), new Vector2(Area.xMax, Area.yMax - Width), new Vector2(Area.xMin, Area.yMax - Width), WithStrength(Edge, _edgeStrengths.z), Clear);
        Strip(Vertices, new Vector2(Area.xMax, Area.yMin), new Vector2(Area.xMin, Area.yMin), new Vector2(Area.xMin, Area.yMin + Width), new Vector2(Area.xMax, Area.yMin + Width), WithStrength(Edge, _edgeStrengths.w), Clear);
        for (int Index = 0; bParticles && Index < 18; Index++)
        {
            float Progress = Mathf.Repeat(Time.unscaledTime * (0.07f + Index * 0.002f) + Index * 0.618f, 1);
            float Horizontal = Area.xMin + 5 + Mathf.Repeat(Index * 13.7f, Width * 0.55f);
            if (Index % 2 == 0)
            {
                Horizontal = Area.xMax - 5 - Mathf.Repeat(Index * 11.3f, Width * 0.55f);
            }
            Vector2 Center = new Vector2(Horizontal, Mathf.Lerp(Area.yMin, Area.yMax, Progress));
            Color Spark = new Color(1, 0.42f, 0.1f, Alpha * Mathf.Sin(Progress * Mathf.PI));
            int Start = Vertices.currentVertCount;
            Vertices.AddVert(Center + Vector2.up * 3, Spark, Vector2.zero);
            Vertices.AddVert(Center + Vector2.right * 1.3f, Spark, Vector2.zero);
            Vertices.AddVert(Center - Vector2.up * 3, Spark, Vector2.zero);
            Vertices.AddVert(Center - Vector2.right * 1.3f, Spark, Vector2.zero);
            Vertices.AddTriangle(Start, Start + 1, Start + 2);
            Vertices.AddTriangle(Start, Start + 2, Start + 3);
        }
    }
    private static Color WithStrength(Color Edge, float Strength)
    {
        Edge.a *= Strength;
        return Edge;
    }

    private void Strip(VertexHelper Vertices, Vector2 First, Vector2 Second, Vector2 Third, Vector2 Fourth, Color Edge, Color Clear)
    {
        int Start = Vertices.currentVertCount;
        Vertices.AddVert(First, Edge, Vector2.zero);
        Vertices.AddVert(Second, Edge, Vector2.zero);
        Vertices.AddVert(Third, Clear, Vector2.zero);
        Vertices.AddVert(Fourth, Clear, Vector2.zero);
        Vertices.AddTriangle(Start, Start + 1, Start + 2);
        Vertices.AddTriangle(Start, Start + 2, Start + 3);
    }
}
