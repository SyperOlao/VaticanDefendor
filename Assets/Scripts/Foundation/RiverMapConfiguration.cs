using System;
using System.Collections.Generic;

namespace VaticanDefendor
{
    [Serializable]
    public sealed class RiverMapConfiguration
    {
        public const float InfiniteDepositClearingRadiusMeters = 2.4f;

        public string Identifier;
        public int Seed;
        public float WidthMeters;
        public int SampleCount;
        public float[] Heights;
        public float ChurchHorizontal;
        public float ChurchVertical;
        public float WaterLevel;
        public float WadingDepth;
        public float MaximumWalkSlope;
        public float MaximumFoundationSlope;
        public float MaximumFoundationRelief;
        public float TreeHealth;
        public int TreeWoodYield = 10;
        public float RockHealth = 60;
        public int RockStoneYield = 10;
        public RiverMapPlacement[] Trees;
        public RiverMapPlacement[] Rocks;
        public RiverMapPoint[] Entries;
        public RiverMapResource[] Resources;

        [NonSerialized] private int _boundarySeed;
        [NonSerialized] private int _quarterTurns;
        [NonSerialized] private float _horizontalDisplacement;
        [NonSerialized] private float _verticalDisplacement;
        [NonSerialized] private float _riverBend;

        public bool IsGenerated => _boundarySeed != 0;

        public RiverMapConfiguration Generate(int seed)
        {
            if (seed <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(seed));
            }
            for (float strength = 1; strength >= 0; strength -= 0.5f)
            {
                RiverMapConfiguration map = Generate(seed, strength);
                if (map.ConnectsLandmarks())
                {
                    return map;
                }
            }
            throw new InvalidOperationException($"River template {Identifier} cannot support circle seed {seed}.");
        }

        private RiverMapConfiguration Generate(int seed, float strength)
        {
            var map = (RiverMapConfiguration)MemberwiseClone();
            uint random = (uint)seed;
            map.Identifier = Identifier + ".circle-v1." + seed.ToString(System.Globalization.CultureInfo.InvariantCulture);
            map.Seed = seed;
            map._boundarySeed = Seed;
            map._quarterTurns = (int)(Next(ref random) * 4);
            map._horizontalDisplacement = (Next(ref random) * 2 - 1) * 3 * strength;
            map._verticalDisplacement = (Next(ref random) * 2 - 1) * 3 * strength;
            map._riverBend = (Next(ref random) * 2 - 1) * 2 * strength;
            map.Heights = new float[Heights.Length];
            float spacing = WidthMeters / (SampleCount - 1);
            float halfWidth = WidthMeters * 0.5f;
            for (int row = 0; row < SampleCount; row++)
            {
                for (int column = 0; column < SampleCount; column++)
                {
                    RiverMapPoint source = map.ToSource(column * spacing - halfWidth, row * spacing - halfWidth);
                    map.Heights[row * SampleCount + column] = Height(source.Horizontal, source.Vertical);
                }
            }

            RiverMapPoint church = map.FromSource(ChurchHorizontal, ChurchVertical);
            map.ChurchHorizontal = church.Horizontal;
            map.ChurchVertical = church.Vertical;
            map.Entries = Array.ConvertAll(Entries, entry => map.FromSource(entry.Horizontal, entry.Vertical));
            map.Resources = Array.ConvertAll(Resources, resource =>
            {
                RiverMapPoint position = map.FromSource(resource.Horizontal, resource.Vertical);
                resource.Horizontal = position.Horizontal;
                resource.Vertical = position.Vertical;
                return resource;
            });
            map.Trees = map.TransformPlacements(Trees, ref random);
            map.Rocks = map.TransformPlacements(Rocks, ref random);
            map.Validate();
            return map;
        }

        private RiverMapPlacement[] TransformPlacements(RiverMapPlacement[] source, ref uint random)
        {
            var placements = new RiverMapPlacement[source.Length];
            for (int index = 0; index < source.Length; index++)
            {
                RiverMapPlacement placement = source[index];
                RiverMapPoint position = FromSource(placement.Horizontal, placement.Vertical);
                placement.Horizontal = position.Horizontal;
                placement.Vertical = position.Vertical;
                placement.Rotation = Next(ref random) * (2 * MathF.PI);
                placements[index] = placement;
            }
            return placements;
        }

        private static float Next(ref uint state)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (state >> 8) * (1f / 16777216);
        }

        private RiverMapPoint FromSource(float horizontal, float vertical)
        {
            float halfWidth = WidthMeters * 0.5f;
            for (int turn = 0; turn < _quarterTurns; turn++)
            {
                (horizontal, vertical) = (-vertical, horizontal);
            }
            float horizontalDisplacement = _horizontalDisplacement +
                _riverBend * MathF.Sin(vertical * (2 * MathF.PI / WidthMeters));
            return new RiverMapPoint
            {
                Horizontal = horizontal + horizontalDisplacement * (1 - horizontal * horizontal / (halfWidth * halfWidth)),
                Vertical = vertical + _verticalDisplacement * (1 - vertical * vertical / (halfWidth * halfWidth))
            };
        }

        private RiverMapPoint ToSource(float horizontal, float vertical)
        {
            float halfWidth = WidthMeters * 0.5f;
            vertical = UndoDisplacement(vertical, _verticalDisplacement, halfWidth);
            float horizontalDisplacement = _horizontalDisplacement +
                _riverBend * MathF.Sin(vertical * (2 * MathF.PI / WidthMeters));
            horizontal = UndoDisplacement(horizontal, horizontalDisplacement, halfWidth);
            for (int turn = 0; turn < _quarterTurns; turn++)
            {
                (horizontal, vertical) = (vertical, -horizontal);
            }
            return new RiverMapPoint { Horizontal = horizontal, Vertical = vertical };
        }

        private static float UndoDisplacement(float position, float displacement, float halfWidth)
        {
            float offset = position - displacement;
            return 2 * offset / (1 + MathF.Sqrt(1 - 4 * displacement * offset / (halfWidth * halfWidth)));
        }

        public void Validate()
        {
            if (string.IsNullOrEmpty(Identifier) || WidthMeters != 96 || SampleCount < 3 ||
                Heights == null || Heights.Length != SampleCount * SampleCount ||
                Trees == null || Rocks == null || Entries == null || Entries.Length != 4 || Resources == null || Resources.Length != 4 ||
                TreeHealth <= 0 || TreeWoodYield <= 0 || RockHealth <= 0 || RockStoneYield <= 0 || WadingDepth <= 0 || MaximumWalkSlope <= 0 ||
                MaximumFoundationSlope <= 0 || MaximumFoundationRelief <= 0)
            {
                throw new InvalidOperationException("River map configuration is invalid.");
            }
            foreach (float Height in Heights)
            {
                if (!float.IsFinite(Height))
                {
                    throw new InvalidOperationException("River map contains a non-finite height.");
                }
            }
        }

        public bool Contains(float Horizontal, float Vertical, float Margin = 0)
        {
            int seed = Seed;
            if (IsGenerated)
            {
                RiverMapPoint source = ToSource(Horizontal, Vertical);
                Horizontal = source.Horizontal;
                Vertical = source.Vertical;
                seed = _boundarySeed;
                Margin *= 1.25f;
            }
            double Angle = Math.Atan2(Vertical, Horizontal);
            double Radius = (22.1 + Math.Sin(Angle * 3 + seed * 0.19) + 0.65 * Math.Cos(Angle * 5 - seed * 0.11)) * WidthMeters / 48;
            return Horizontal * Horizontal + Vertical * Vertical <= (Radius - Margin) * (Radius - Margin);
        }

        public float Height(float Horizontal, float Vertical)
        {
            float Column = Math.Clamp((Horizontal / WidthMeters + 0.5f) * (SampleCount - 1), 0, SampleCount - 1.0001f);
            float Row = Math.Clamp((Vertical / WidthMeters + 0.5f) * (SampleCount - 1), 0, SampleCount - 1.0001f);
            int ColumnIndex = (int)Column;
            int RowIndex = (int)Row;
            float HorizontalFraction = Column - ColumnIndex;
            float VerticalFraction = Row - RowIndex;
            int Index = RowIndex * SampleCount + ColumnIndex;
            if (HorizontalFraction + VerticalFraction <= 1)
            {
                return Heights[Index] + HorizontalFraction * (Heights[Index + 1] - Heights[Index]) +
                    VerticalFraction * (Heights[Index + SampleCount] - Heights[Index]);
            }
            return Heights[Index + SampleCount + 1] + (1 - HorizontalFraction) *
                (Heights[Index + SampleCount] - Heights[Index + SampleCount + 1]) +
                (1 - VerticalFraction) * (Heights[Index + 1] - Heights[Index + SampleCount + 1]);
        }

        public float Slope(float Horizontal, float Vertical)
        {
            const float Offset = 0.2f;
            float HorizontalGradient = (Height(Horizontal + Offset, Vertical) - Height(Horizontal - Offset, Vertical)) / (Offset * 2);
            float VerticalGradient = (Height(Horizontal, Vertical + Offset) - Height(Horizontal, Vertical - Offset)) / (Offset * 2);
            return (float)(Math.Atan(Math.Sqrt(HorizontalGradient * HorizontalGradient + VerticalGradient * VerticalGradient)) * 180 / Math.PI);
        }

        public bool CanWalk(float Horizontal, float Vertical, float Margin = 0)
        {
            return Contains(Horizontal, Vertical, Margin) && Height(Horizontal, Vertical) >= WaterLevel - WadingDepth &&
                Slope(Horizontal, Vertical) <= MaximumWalkSlope;
        }

        public bool CanTraverseCell(float horizontal, float vertical, float cellSize)
        {
            float corner = cellSize * 0.5f;
            return CanWalk(horizontal, vertical, 0.55f) &&
                CanWalk(horizontal - corner, vertical - corner) &&
                CanWalk(horizontal + corner, vertical - corner) &&
                CanWalk(horizontal - corner, vertical + corner) &&
                CanWalk(horizontal + corner, vertical + corner);
        }

        private bool ConnectsLandmarks()
        {
            const int gridWidth = 129;
            float cellSize = WidthMeters / (gridWidth - 1);
            if (!CanSupport(ChurchHorizontal, ChurchVertical, 2, 0))
            {
                return false;
            }
            var destinations = new HashSet<int>();
            foreach (RiverMapPoint entry in Entries)
            {
                destinations.Add(Cell(entry.Horizontal, entry.Vertical));
            }
            foreach (RiverMapResource resource in Resources)
            {
                destinations.Add(Cell(resource.Horizontal, resource.Vertical));
            }
            int church = Cell(ChurchHorizontal, ChurchVertical);
            var visited = new bool[gridWidth * gridWidth];
            var frontier = new Queue<int>();
            Visit(church % gridWidth, church / gridWidth);
            while (destinations.Count > 0 && frontier.TryDequeue(out int current))
            {
                destinations.Remove(current);
                int column = current % gridWidth;
                int row = current / gridWidth;
                Visit(column + 1, row);
                Visit(column - 1, row);
                Visit(column, row + 1);
                Visit(column, row - 1);
            }
            return destinations.Count == 0;

            int Cell(float horizontal, float vertical)
            {
                return (int)MathF.Round(horizontal / cellSize) + gridWidth / 2 +
                    ((int)MathF.Round(vertical / cellSize) + gridWidth / 2) * gridWidth;
            }

            void Visit(int column, int row)
            {
                if ((uint)column >= gridWidth || (uint)row >= gridWidth)
                {
                    return;
                }
                int index = column + row * gridWidth;
                if (visited[index])
                {
                    return;
                }
                visited[index] = true;
                if (CanTraverseCell((column - gridWidth / 2) * cellSize, (row - gridWidth / 2) * cellSize, cellSize))
                {
                    frontier.Enqueue(index);
                }
            }
        }

        public bool CanSupport(float Horizontal, float Vertical, float HalfExtent, float Rotation)
        {
            return CanSupport(Horizontal, Vertical, HalfExtent, HalfExtent, Rotation);
        }

        public bool CanSupport(float Horizontal, float Vertical, float HalfWidth, float HalfLength, float Rotation)
        {
            float MinimumHeight = float.MaxValue;
            float MaximumHeight = float.MinValue;
            float Cosine = (float)Math.Cos(Rotation);
            float Sine = (float)Math.Sin(Rotation);
            int HorizontalSteps = Math.Max(2, (int)Math.Ceiling(HalfWidth * 2 / 0.4f));
            int VerticalSteps = Math.Max(2, (int)Math.Ceiling(HalfLength * 2 / 0.4f));
            for (int Row = 0; Row <= VerticalSteps; Row++)
            {
                for (int Column = 0; Column <= HorizontalSteps; Column++)
                {
                    float LocalHorizontal = HalfWidth * (Column * 2f / HorizontalSteps - 1);
                    float LocalVertical = HalfLength * (Row * 2f / VerticalSteps - 1);
                    float WorldHorizontal = Horizontal + LocalHorizontal * Cosine + LocalVertical * Sine;
                    float WorldVertical = Vertical - LocalHorizontal * Sine + LocalVertical * Cosine;
                    float SampleHeight = Height(WorldHorizontal, WorldVertical);
                    if (!Contains(WorldHorizontal, WorldVertical) || SampleHeight < WaterLevel + 0.2f ||
                        Slope(WorldHorizontal, WorldVertical) > MaximumFoundationSlope)
                    {
                        return false;
                    }
                    MinimumHeight = Math.Min(MinimumHeight, SampleHeight);
                    MaximumHeight = Math.Max(MaximumHeight, SampleHeight);
                }
            }
            float EntryClearance = Math.Max(HalfWidth, HalfLength) * 1.42f + 2;
            foreach (RiverMapPoint Entry in Entries)
            {
                float DifferenceHorizontal = Math.Abs(Horizontal - Entry.Horizontal);
                float DifferenceVertical = Math.Abs(Vertical - Entry.Vertical);
                if (DifferenceHorizontal < EntryClearance && DifferenceVertical < EntryClearance)
                {
                    return false;
                }
            }
            return MaximumHeight - MinimumHeight <= MaximumFoundationRelief;
        }
    }

    [Serializable]
    public struct RiverMapPlacement
    {
        public float Horizontal;
        public float Vertical;
        public float Radius;
        public float Scale;
        public float Rotation;
    }

    [Serializable]
    public struct RiverMapResource
    {
        public ResourceKind Kind;
        public float Horizontal;
        public float Vertical;
    }

    [Serializable]
    public struct RiverMapPoint
    {
        public float Horizontal;
        public float Vertical;
    }
}
