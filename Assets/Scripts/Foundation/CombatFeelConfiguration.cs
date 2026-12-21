using System;

namespace VaticanDefendor
{
    [Serializable]
    public sealed class CombatFeelConfiguration
    {
        public const float EnemyCorpseLifetime = 10f;
        public const float EnemyCorpseDissolveDuration = 1f;
        public const float ShieldBearerTowerDamageMultiplier = 0.5f;

        public float HeroDamageMultiplier = 1f;
        public float CannonSpeed = 14;
        public float CannonBlastRadius = 2.3f;
        public float CannonPush = 3.2f;
        public float CannonDamageMultiplier = 2;
        public float CannonIntervalMultiplier = 2.6f;
        public float ArcherIntervalMultiplier = 0.65f;
        public float ShieldHalfAngleDegrees = 65;
        public float AutoPush = 1.2f;
        public float AutoPushDuration = 0.2f;
        public float AutoRecoilDuration = 0.3f;
        public float AutoForwardSpeed = 0.35f;
        public float DashPush = 6.2f;
        public float DashPushDuration = 0.45f;
        public float DashDamageVariation = 0.15f;
        public float PlayerHitPush = 0.7f;
        public float PlayerHitDuration = 0.18f;
        public float InterruptRecovery = 0.5f;
        public float HitFlashDuration = 0.18f;
        public float CorpseDuration = 0.5f;
        public float SwingDuration = 0.3f;
        public float SpecialFinishDuration = 0.25f;
        public float SpecialSteeringSpeed = 3;
        public float SpecialThrustHalfWidth = 2;
        public float SpecialPushDuration = 0.3f;
        public float DefenseCastDuration = 0.4f;
        public float ComboDamagePerPoint = 50;
        public float FirstSpecialCost = 6;
        public float SubsequentSpecialCost = 12;
        public float SpecialCostIncrease = 1;
        public float ComboIdleSeconds = 3;
        public float ComboDecayFraction = 0.1f;
        public float ComboInjuryFraction = 0.15f;
        public float LowStaminaRecovery = 40;
        public float HitCameraStrength = 0.12f;
        public float SpecialCameraStrength = 0.3f;
        public float EnemyPlayerTargetPriority = 1;
        public float EnemyChurchTargetPriority = 1;
        public float EnemyBuildingTargetPriority = 1;
        public float EnemyTargetDistanceOffset = 2;
        public float EnemyTargetTokenPenalty = 0.5f;
        public float EnemyTargetSwitchRatio = 1.2f;

        public void Validate()
        {
            foreach (float Value in new[] { EnemyPlayerTargetPriority, EnemyChurchTargetPriority,
                EnemyBuildingTargetPriority, EnemyTargetDistanceOffset })
            {
                if (!float.IsFinite(Value) || Value <= 0)
                {
                    throw new ArgumentException("Enemy target priorities and distance offset must be finite and positive.");
                }
            }
            if (!float.IsFinite(EnemyTargetTokenPenalty) || EnemyTargetTokenPenalty < 0 ||
                ShieldHalfAngleDegrees > 90 || !float.IsFinite(EnemyTargetSwitchRatio) || EnemyTargetSwitchRatio < 1)
            {
                throw new ArgumentException("Invalid enemy target token penalty or switch ratio.");
            }
            if (!float.IsFinite(HeroDamageMultiplier) || HeroDamageMultiplier <= 0)
            {
                throw new ArgumentException("Hero damage multiplier must be finite and positive.");
            }
            foreach (float Value in new[] { CannonSpeed, CannonBlastRadius, CannonPush, CannonDamageMultiplier,
                CannonIntervalMultiplier, ArcherIntervalMultiplier, ShieldHalfAngleDegrees, AutoPushDuration, AutoRecoilDuration, DashPushDuration,
                PlayerHitDuration, InterruptRecovery, HitFlashDuration, CorpseDuration, SwingDuration,
                SpecialFinishDuration, SpecialThrustHalfWidth, SpecialPushDuration, DefenseCastDuration,
                ComboDamagePerPoint, FirstSpecialCost, SubsequentSpecialCost })
            {
                if (!float.IsFinite(Value) || Value <= 0)
                {
                    throw new ArgumentException("Invalid combat feel duration or cost.");
                }
            }
            foreach (float Value in new[] { AutoPush, DashPush, PlayerHitPush, SpecialCostIncrease,
                ComboIdleSeconds, ComboDecayFraction, ComboInjuryFraction, LowStaminaRecovery,
                HitCameraStrength, SpecialCameraStrength, SpecialSteeringSpeed })
            {
                if (!float.IsFinite(Value) || Value < 0)
                {
                    throw new ArgumentException("Invalid combat feel parameter.");
                }
            }
            if (!float.IsFinite(AutoForwardSpeed) || AutoForwardSpeed < 0 || AutoForwardSpeed > 1 ||
                !float.IsFinite(DashDamageVariation) || DashDamageVariation < 0 || DashDamageVariation > 1)
            {
                throw new ArgumentException("Invalid combat feel fraction.");
            }
        }
    }
}
