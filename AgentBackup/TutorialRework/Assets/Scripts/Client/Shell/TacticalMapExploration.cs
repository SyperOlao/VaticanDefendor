#if !UNITY_SERVER || UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.UI;

namespace VaticanDefendor.Client.Shell
{
    public sealed class TacticalMapExploration : RawImage
    {
        private const int Resolution = 128;
        private readonly bool[] _explored = new bool[Resolution * Resolution];
        private static readonly Color32[] Mist = CreateMist();
        private readonly Color32[] _coverage = new Color32[Resolution * Resolution];
        private Texture2D _fog;
        private string _runId;
        private float _mapWidth;
        private Vector2Int _lastCell;
        private bool _hasLastCell;

        public void Render(Camera Map, string RunId, float MapWidth, Vector3 HeroPosition, float RevealRadius)
        {
            if (_fog == null)
            {
                _fog = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false, false)
                {
                    name = "Tactical Map Exploration",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                texture = _fog;
            }

            bool bChanged = _runId != RunId || _mapWidth != MapWidth;
            if (bChanged)
            {
                _runId = RunId;
                _mapWidth = MapWidth;
                _hasLastCell = false;
                Array.Clear(_explored, 0, _explored.Length);
                Array.Copy(Mist, _coverage, Mist.Length);
            }
            if (RevealRadius > 0 && Reveal(HeroPosition, RevealRadius))
            {
                bChanged = true;
            }
            if (bChanged)
            {
                _fog.SetPixels32(_coverage);
                _fog.Apply(false);
            }

            Vector3 Minimum = Map.ViewportToWorldPoint(Vector3.zero);
            Vector3 Maximum = Map.ViewportToWorldPoint(new Vector3(1, 1, 0));
            uvRect = new Rect(Minimum.x / MapWidth + 0.5f, Minimum.z / MapWidth + 0.5f,
                (Maximum.x - Minimum.x) / MapWidth, (Maximum.z - Minimum.z) / MapWidth);
        }

        public bool IsExplored(Vector3 Position)
        {
            if (_fog == null)
            {
                return false;
            }
            Vector2Int Cell = ToCell(Position);
            return (uint)Cell.x < Resolution && (uint)Cell.y < Resolution &&
                _explored[Cell.x + Cell.y * Resolution];
        }

        private static Color32[] CreateMist()
        {
            var mist = new Color32[Resolution * Resolution];
            for (int i = 0; i < mist.Length; i++)
            {
                float u = (i % Resolution) / (float)Resolution;
                float v = (i / Resolution) / (float)Resolution;
                float warp = Mathf.PerlinNoise(u * 5 + 13, v * 5);
                float cloud = Mathf.PerlinNoise(u * 4 + warp, v * 6 + warp + 9);
                float wisp = Mathf.PerlinNoise(u * 12 + warp * 3, v * 16 + cloud * 3);
                float edge = Mathf.Max(Mathf.Abs(u - 0.5f), Mathf.Abs(v - 0.5f)) * 2;
                float light = Mathf.SmoothStep(0, 1, cloud * 0.65f + wisp * 0.35f) * (1 - 0.6f * edge * edge);
                mist[i] = Color.Lerp(new Color32(22, 30, 24, 255), new Color32(82, 94, 69, 255), light);
            }
            return mist;
        }

        private bool Reveal(Vector3 Position, float Radius)
        {
            Vector2Int Cell = ToCell(Position);
            if (_hasLastCell && Cell == _lastCell)
            {
                return false;
            }
            _lastCell = Cell;
            _hasLastCell = true;

            float RadiusInCells = Radius * Resolution / _mapWidth;
            float RadiusSquared = RadiusInCells * RadiusInCells;
            int Extent = Mathf.CeilToInt(RadiusInCells);
            int Left = Mathf.Max(0, Cell.x - Extent);
            int Right = Mathf.Min(Resolution - 1, Cell.x + Extent);
            int Bottom = Mathf.Max(0, Cell.y - Extent);
            int Top = Mathf.Min(Resolution - 1, Cell.y + Extent);
            bool bChanged = false;
            for (int Row = Bottom; Row <= Top; Row++)
            {
                int Vertical = Row - Cell.y;
                for (int Column = Left; Column <= Right; Column++)
                {
                    int Horizontal = Column - Cell.x;
                    int Index = Row * Resolution + Column;
                    int distanceSquared = Horizontal * Horizontal + Vertical * Vertical;
                    if (distanceSquared > RadiusSquared || _coverage[Index].a == 0)
                    {
                        continue;
                    }
                    // Feather only inside the explored circle. Marker visibility is independent of the mist.
                    _explored[Index] = true;
                    float depth = RadiusInCells - Mathf.Sqrt(distanceSquared);
                    float feather = Mathf.Min(RadiusInCells * 0.42f, 2 + Mist[Index].g * 0.04f);
                    byte alpha = (byte)Mathf.RoundToInt(230 * (1 - Mathf.SmoothStep(0, 1, depth / feather)));
                    if (alpha < _coverage[Index].a)
                    {
                        _coverage[Index].a = alpha;
                        bChanged = true;
                    }
                }
            }
            return bChanged;
        }

        private Vector2Int ToCell(Vector3 Position)
        {
            return new Vector2Int(
                Mathf.FloorToInt((Position.x / _mapWidth + 0.5f) * Resolution),
                Mathf.FloorToInt((Position.z / _mapWidth + 0.5f) * Resolution));
        }

        protected override void OnDestroy()
        {
            if (_fog != null)
            {
                Destroy(_fog);
            }
            base.OnDestroy();
        }
    }
}
#endif
