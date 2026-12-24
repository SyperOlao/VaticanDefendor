using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;

namespace VaticanDefendor.Combat
{
    public struct DestructibleTree : Unity.Entities.IComponentData { }
    public struct DestructibleRock : Unity.Entities.IComponentData { }



    [System.Serializable]
    public struct CombatHealth : IComponentData
    {
        [GhostField] public float Current;
        [GhostField] public float Maximum;
        [GhostField] public byte Dead;
        [GhostField] public uint HitSequence;
        [GhostField] public uint BlockSequence;
    }

    public struct HeroCombatStamina : IComponentData
    {
        [GhostField] public float Current;
        [GhostField] public float Maximum;
    }

    // Server-only: a scripted owner keeps the target alive until it removes this component.
    public struct CombatHealthFloor : IComponentData
    {
        public float Minimum;
    }

    public struct CombatInvulnerability : IComponentData
    {
    }


    [System.Serializable]
    public struct CombatImpactState : IComponentData
    {
        [GhostField] public float2 Velocity;
        [GhostField] public float PushRemaining;
        [GhostField] public float PushDuration;
        [GhostField] public float LaunchHeight;
        [GhostField] public byte SkeletalFlight;
        [GhostField] public uint ImpulseSequence;
        [GhostField(Quantization = 1000, Smoothing = SmoothingAction.Interpolate)] public float3 PelvisPosition;
        [GhostField(Quantization = 1000, Smoothing = SmoothingAction.Interpolate)] public float3 ChestPosition;
        [GhostField(Quantization = 1000)] public float3 PelvisVelocity;
        [GhostField(Quantization = 1000)] public float3 ChestVelocity;
        [GhostField] public float FlashRemaining;
        [GhostField] public float DeathElapsed;
        [GhostField] public float LastDamage;
        [GhostField] public float2 Direction;

        public void StopMotion()
        {
            Velocity = float2.zero;
            PushRemaining = 0;
            PushDuration = 0;
            LaunchHeight = 0;
            SkeletalFlight = 0;
            PelvisVelocity = float3.zero;
            ChestVelocity = float3.zero;
        }
    }

    public enum CombatImpactPreviewStage : byte
    {
        AutomaticAttack,
        Movement,
        Finish,
        Defense
    }

    public struct CombatImpactPreviewRequest : IBufferElementData
    {
        public Entity Target;
        public Entity Attacker;
        public uint AttackSequence;
        public CombatImpactPreviewStage Stage;
        public uint ImpulseSequence;
        public uint ContactTick;
        public float2 Direction;
        public float Push;
        public float Duration;
        public byte KeepStronger;
        public float Height;
    }

    [System.Serializable]
    public struct CombatHitState : IComponentData
    {
        [GhostField] public Entity Attacker;
        [GhostField] public uint MovementSequence;
        [GhostField] public uint FinishSequence;
    }

    public sealed class CombatFeelSettings : IComponentData
    {
        public CombatFeelConfiguration Configuration;
    }

    public struct CombatTargetTag : IComponentData { }

    public struct PersistentTargetId : IComponentData
    {
        [GhostField] public int Value;
    }

    public struct CombatTargetRole : IComponentData
    {
        [GhostField] public byte AgentControlled;
    }

    [System.Serializable]
    public struct EnemyCombatTuning : IComponentData
    {
        [GhostField] public int Kind;
        [GhostField] public float ShieldCosine;
        [GhostField] public int ArmorTier;
        [GhostField] public float HalfWidth;
        [GhostField] public float MinimumRange;
        [GhostField] public float DashDistance;
        [GhostField] public float DashDuration;
        [GhostField] public float ThrustLength;
        [GhostField] public float ProjectileSpeed;
        [GhostField] public float Damage;
        [GhostField] public float AttackRadiusMeters;
        [GhostField] public float WindupSeconds;
        [GhostField] public float RecoverySeconds;

        public readonly float AttackStartDistance(bool bHero)
        {
            if (Kind == 2)
            {
                float ContactReach = DashDistance + ThrustLength + 0.4f;
                if (!bHero)
                {
                    ContactReach += 0.6f;
                }
                return Unity.Mathematics.math.min(AttackRadiusMeters, ContactReach);
            }
            if (Kind == 3 || !bHero)
            {
                return AttackRadiusMeters + 0.5f;
            }
            return AttackRadiusMeters + 0.4f;
        }

        public readonly float ApproachDistance(bool bHero)
        {
            return Unity.Mathematics.math.max(0, AttackStartDistance(bHero) - 0.05f);
        }
    }

    public struct EnemyCombatConcurrency : IComponentData
    {
        public int MaximumSimultaneousWindups;
    }

    public struct EnemyCombatAttackState : IComponentData
    {
        [GhostField] public Entity Target;
        [GhostField] public double PhaseEndsSeconds;
        [GhostField] public float Remaining;
        [GhostField] public byte Phase;
        [GhostField] public float AimDistance;
        [GhostField] public float2 Origin;
        [GhostField] public float2 Direction;
        [GhostField] public uint Sequence;
    }

    public struct EnemySpawnMark : IBufferElementData
    {
        public const float Duration = 1.1f;
        [GhostField(Quantization = 1000)] public float2 Position;
        [GhostField(Quantization = 1000)] public float Remaining;
    }

    [System.Serializable]
    public struct CombatProjectileState : IBufferElementData
    {
        [GhostField] public float2 Position;
        [GhostField] public float2 Direction;
        [GhostField] public float Speed;
        [GhostField] public float Damage;
        [GhostField] public float Remaining;
        [GhostField] public float Push;
        [GhostField] public float FlightDistance;
        [GhostField] public float BlastRadius;
        [GhostField] public byte Friendly;
        [GhostField] public uint Sequence;
        [GhostField] public int SourceId;
    }

    public struct CombatAttackVictim : IBufferElementData
    {
        [GhostField] public Entity Target;
    }

    public struct EnemyAttackIntent : IBufferElementData
    {
        public Entity Target;
    }

    public struct CombatDeathLifecycle : IComponentData
    {
        public float DespawnDelaySeconds;
        public double DespawnAtSeconds;
        public byte Scheduled;
    }


    public struct CombatRunTuning : IComponentData
    {
        public float Damage;
        public float IntervalSeconds;
        public float RangeMeters;
        public float HitPaddingMeters;
        public float StaminaCost;
        public float StaminaRecoveryPerSecond;
        public float HeroMaximumHealth;
        public float MaximumStamina;
        public float TargetMaximumHealth;
        public float TargetSpawnForwardMeters;
    }

    public struct CombatRunState : IComponentData
    {
        public uint NextEventSequence;
    }


}
