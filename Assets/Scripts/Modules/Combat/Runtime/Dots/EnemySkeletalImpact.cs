using Unity.Mathematics;
using Unity.Transforms;
using VaticanDefendor.Navigation;

namespace VaticanDefendor.Combat
{
    internal static class EnemySkeletalImpact
    {
        private const float Gravity = 16f;
        private const float PelvisHeight = 0.85f;
        private const float TorsoLength = 0.48f;
        private const float PelvisRadius = 0.40f;
        private const float ChestRadius = 0.28f;

        public static void Launch(ref CombatImpactState Impact, float3 Ground, float2 Direction, float Strength, float Height)
        {
            if (Impact.SkeletalFlight == 0)
            {
                Impact.PelvisPosition = Ground + math.up() * PelvisHeight;
                Impact.ChestPosition = Impact.PelvisPosition + math.up() * TorsoLength;
                Impact.PelvisVelocity = float3.zero;
                Impact.ChestVelocity = float3.zero;
            }
            float2 Horizontal = math.normalizesafe(Direction) * math.min(Strength * 4f, 18f);
            float Upward = math.sqrt(2 * Gravity * math.clamp(Height, 0.12f, 2f));
            Impact.ChestVelocity += new float3(Horizontal.x, Upward, Horizontal.y);
            Impact.PelvisVelocity += new float3(Horizontal.x * 0.55f, Upward, Horizontal.y * 0.55f);
            Impact.ChestVelocity = math.clamp(Impact.ChestVelocity, -18f, 18f);
            Impact.PelvisVelocity = math.clamp(Impact.PelvisVelocity, -18f, 18f);
            Impact.SkeletalFlight = 1;
            Impact.PushRemaining = 0;
        }

        public static void Simulate(ref CombatImpactState Impact, ref LocalTransform Target, NavigationFlowSystem Navigation, float Delta)
        {
            RiverMapConfiguration Map = Navigation?.Map;
            float FallbackFloor = Target.Position.y;
            int Steps = math.max(1, (int)math.ceil(Delta * 120f));
            float Step = Delta / Steps;
            for (int Index = 0; Index < Steps; Index++)
            {
                float3 PreviousPelvis = Impact.PelvisPosition;
                float3 PreviousChest = Impact.ChestPosition;
                Impact.PelvisVelocity.y -= Gravity * Step;
                Impact.ChestVelocity.y -= Gravity * Step;
                Impact.PelvisPosition += Impact.PelvisVelocity * Step;
                Impact.ChestPosition += Impact.ChestVelocity * Step;

                float3 Torso = Impact.ChestPosition - Impact.PelvisPosition;
                float Length = math.length(Torso);
                float3 Correction = math.normalizesafe(Torso, math.up()) * ((Length - TorsoLength) * 0.5f);
                Impact.PelvisPosition += Correction;
                Impact.ChestPosition -= Correction;

                bool bPelvisOnGround = ResolveContact(ref Impact.PelvisPosition, PreviousPelvis, PelvisRadius, Navigation, Map, FallbackFloor);
                ResolveContact(ref Impact.ChestPosition, PreviousChest, ChestRadius, Navigation, Map, FallbackFloor);
                Impact.PelvisVelocity = (Impact.PelvisPosition - PreviousPelvis) / Step;
                Impact.ChestVelocity = (Impact.ChestPosition - PreviousChest) / Step;
                if (bPelvisOnGround)
                {
                    Impact.StopMotion();
                    break;
                }
            }

            float2 Feet = Impact.PelvisPosition.xz;
            Target.Position = new float3(Feet.x, Floor(Map, Feet, FallbackFloor), Feet.y);
        }

        private static bool ResolveContact(ref float3 Position, float3 Previous, float Radius,
            NavigationFlowSystem Navigation, RiverMapConfiguration Map, float FallbackFloor)
        {
            if (Navigation != null && !Navigation.IsWalkable(Position.xz))
            {
                Position.xz = Previous.xz;
            }
            float MinimumHeight = Floor(Map, Position.xz, FallbackFloor) + Radius;
            if (Position.y > MinimumHeight)
            {
                return false;
            }
            Position.y = MinimumHeight;
            return true;
        }

        private static float Floor(RiverMapConfiguration Map, float2 Horizontal, float FallbackFloor)
        {
            if (Map != null)
            {
                return Map.Height(Horizontal.x, Horizontal.y);
            }
            return FallbackFloor;
        }
    }
}
