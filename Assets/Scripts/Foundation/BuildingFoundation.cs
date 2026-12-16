using System;
using System.Numerics;

namespace VaticanDefendor
{
    public readonly struct BuildingFoundation : IEquatable<BuildingFoundation>
    {
        public readonly Vector2 Center;
        public readonly Vector2 HalfExtents;
        public readonly float Rotation;
        public readonly float Height;
        public readonly Vector2 BoundsExtents;
        private readonly float _cosine;
        private readonly float _sine;

        public BuildingFoundation(float Horizontal, float Vertical, float HalfWidth, float HalfLength, float Rotation, float Height)
        {
            Center = new Vector2(Horizontal, Vertical);
            HalfExtents = new Vector2(HalfWidth, HalfLength);
            this.Rotation = Rotation;
            this.Height = Height;
            _cosine = MathF.Cos(Rotation);
            _sine = MathF.Sin(Rotation);
            BoundsExtents = new Vector2(HalfWidth * MathF.Abs(_cosine) + HalfLength * MathF.Abs(_sine),
                HalfWidth * MathF.Abs(_sine) + HalfLength * MathF.Abs(_cosine));
        }

        private Vector2 Local(float Horizontal, float Vertical)
        {
            float OffsetHorizontal = Horizontal - Center.X;
            float OffsetVertical = Vertical - Center.Y;
            return new Vector2(OffsetHorizontal * _cosine - OffsetVertical * _sine,
                OffsetHorizontal * _sine + OffsetVertical * _cosine);
        }

        public bool Contains(float Horizontal, float Vertical)
        {
            Vector2 Point = Local(Horizontal, Vertical);
            return MathF.Abs(Point.X) <= HalfExtents.X && MathF.Abs(Point.Y) <= HalfExtents.Y;
        }

        public float PlaneDistance(Vector3 Point, int Plane)
        {
            Vector2 Position = Local(Point.X, Point.Z);
            return Plane switch
            {
                0 => HalfExtents.X - Position.X,
                1 => HalfExtents.X + Position.X,
                2 => HalfExtents.Y - Position.Y,
                _ => HalfExtents.Y + Position.Y
            };
        }

        public int Split(ReadOnlySpan<Vector3> Polygon, int Plane, Span<Vector3> Inside,
            Span<Vector3> Outside, out int OutsideCount)
        {
            int InsideCount = 0;
            OutsideCount = 0;
            Vector3 Previous = Polygon[^1];
            float PreviousDistance = PlaneDistance(Previous, Plane);
            foreach (Vector3 Current in Polygon)
            {
                float CurrentDistance = PlaneDistance(Current, Plane);
                if (PreviousDistance * CurrentDistance < 0)
                {
                    Vector3 Intersection = Vector3.Lerp(Previous, Current, PreviousDistance / (PreviousDistance - CurrentDistance));
                    Inside[InsideCount++] = Intersection;
                    Outside[OutsideCount++] = Intersection;
                }
                if (CurrentDistance >= 0)
                {
                    Inside[InsideCount++] = Current;
                }
                if (CurrentDistance <= 0)
                {
                    Outside[OutsideCount++] = Current;
                }
                Previous = Current;
                PreviousDistance = CurrentDistance;
            }
            return InsideCount;
        }

        public bool Equals(BuildingFoundation Other)
        {
            return Center == Other.Center && HalfExtents == Other.HalfExtents && Rotation == Other.Rotation && Height == Other.Height;
        }
    }
}
