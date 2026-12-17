using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace VaticanDefendor.Construction
{
    public struct WallSectionSegment
    {
        public int StructureId;
        public float2 Position;
        public float RotationRadians;
        public float HalfExtent;
        public int Level;
        public float Length;
    }

    public static class WallSection
    {
        public static List<WallSectionSegment> Find(List<WallSectionSegment> Walls, int StructureId)
        {
            WallSectionSegment Selected = Walls.Find(Segment => Segment.StructureId == StructureId);
            float2 Direction = new float2(math.sin(Selected.RotationRadians), math.cos(Selected.RotationRadians));
            float2 Perpendicular = new float2(Direction.y, -Direction.x);
            var Aligned = new List<WallSectionSegment>();
            foreach (WallSectionSegment Segment in Walls)
            {
                float2 SegmentDirection = new float2(math.sin(Segment.RotationRadians), math.cos(Segment.RotationRadians));
                if (math.abs(math.dot(Direction, SegmentDirection)) >= 0.9999f &&
                    math.abs(math.dot(Segment.Position - Selected.Position, Perpendicular)) <= 0.03f)
                {
                    Aligned.Add(Segment);
                }
            }
            Aligned.Sort((First, Second) =>
            {
                int Order = math.dot(First.Position, Direction).CompareTo(math.dot(Second.Position, Direction));
                if (Order != 0)
                {
                    return Order;
                }
                return First.StructureId.CompareTo(Second.StructureId);
            });
            int FirstIndex = Aligned.FindIndex(Segment => Segment.StructureId == StructureId);
            int LastIndex = FirstIndex;
            while (FirstIndex > 0 && math.dot(Aligned[FirstIndex].Position - Aligned[FirstIndex - 1].Position, Direction) <=
                Aligned[FirstIndex].HalfExtent + Aligned[FirstIndex - 1].HalfExtent + 0.03f)
            {
                FirstIndex--;
            }
            while (LastIndex + 1 < Aligned.Count && math.dot(Aligned[LastIndex + 1].Position - Aligned[LastIndex].Position, Direction) <=
                Aligned[LastIndex].HalfExtent + Aligned[LastIndex + 1].HalfExtent + 0.03f)
            {
                LastIndex++;
            }
            var Result = new List<WallSectionSegment>();
            for (int Index = FirstIndex; Index <= LastIndex; Index++)
            {
                WallSectionSegment Segment = Aligned[Index];
                float Center = math.dot(Segment.Position, Direction);
                float Start = Center - Segment.HalfExtent;
                float End = Center + Segment.HalfExtent;
                if (Index > FirstIndex)
                {
                    Start = math.max(Start, (Center + math.dot(Aligned[Index - 1].Position, Direction)) * 0.5f);
                }
                if (Index < LastIndex)
                {
                    End = math.min(End, (Center + math.dot(Aligned[Index + 1].Position, Direction)) * 0.5f);
                }
                Segment.Length = math.max(0, End - Start);
                Result.Add(Segment);
            }
            return Result;
        }

        public static int MinimumLevel(List<WallSectionSegment> Section)
        {
            int Level = int.MaxValue;
            foreach (WallSectionSegment Segment in Section)
            {
                Level = math.min(Level, Segment.Level);
            }
            return Level;
        }

        public static ResourceAmounts Cost(ResourceAmounts UnitCost, float Length, float UnitLength)
        {
            double Units = (double)Length / UnitLength;
            return new ResourceAmounts(
                checked((long)Math.Ceiling(UnitCost.Wood * Units - 0.00001)),
                checked((long)Math.Ceiling(UnitCost.Stone * Units - 0.00001)),
                checked((long)Math.Ceiling(UnitCost.Iron * Units - 0.00001)));
        }

        public static int UpgradeLevel(List<WallSectionSegment> Section, int MaximumLevel)
        {
            int Level = 0;
            foreach (WallSectionSegment Segment in Section)
            {
                Level = math.max(Level, Segment.Level);
            }
            return math.min(Level + 1, MaximumLevel);
        }
    }
}
