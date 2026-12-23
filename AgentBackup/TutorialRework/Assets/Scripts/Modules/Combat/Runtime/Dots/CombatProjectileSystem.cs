using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using VaticanDefendor.Navigation;
using VaticanDefendor.Session;

namespace VaticanDefendor.Combat
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation | WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(CombatSimulationGroup))]
    [UpdateAfter(typeof(EnemyCombatResolutionSystem))]
    public partial class CombatProjectileSystem : SystemBase
    {
        private EntityQuery _actors;

        protected override void OnCreate()
        {
            RequireForUpdate(GetEntityQuery(typeof(CombatFeelSettings)));
            RequireForUpdate<CombatProjectileState>();
            _actors = GetEntityQuery(typeof(CombatHealth), typeof(LocalTransform));
        }

        protected override void OnUpdate()
        {
            RunActivityState Activity = SystemAPI.GetSingleton<RunActivityState>();
            if (Activity.Paused != 0 || Activity.Terminal != 0)
            {
                return;
            }
            bool HasProjectiles = false;
            foreach (DynamicBuffer<CombatProjectileState> Buffer in SystemAPI.Query<DynamicBuffer<CombatProjectileState>>().WithAll<ChurchTag, Simulate>())
            {
                if (Buffer.Length == 0) continue;
                HasProjectiles = true;
                break;
            }
            if (!HasProjectiles) return;
            CombatFeelConfiguration Feel = SystemAPI.ManagedAPI.GetSingleton<CombatFeelSettings>().Configuration;
            NavigationFlowSystem Navigation = World.GetExistingSystemManaged<NavigationFlowSystem>();
            using NativeArray<Entity> Actors = _actors.ToEntityArray(Allocator.Temp);
            float Delta = SystemAPI.Time.DeltaTime * Activity.Speed;
            foreach (DynamicBuffer<CombatProjectileState> ProjectileBuffer in SystemAPI.Query<DynamicBuffer<CombatProjectileState>>().WithAll<ChurchTag, Simulate>())
            {
                DynamicBuffer<CombatProjectileState> Projectiles = ProjectileBuffer;
                for (int Index = Projectiles.Length - 1; Index >= 0; Index--)
                {
                    CombatProjectileState Projectile = Projectiles[Index];
                    float Travel = math.min(Projectile.Remaining, Projectile.Speed * Delta);
                    float2 Previous = Projectile.Position;
                    float2 Next = Previous + Projectile.Direction * Travel;
                    if (Projectile.BlastRadius > 0)
                    {
                        Projectile.Position = Next;
                        Projectile.Remaining -= Travel;
                        if (Projectile.Remaining > 0)
                        {
                            Projectiles[Index] = Projectile;
                        }
                        else
                        {
                            ResolveBlast(Projectile, Actors, Feel);
                            Projectiles.RemoveAt(Index);
                        }
                        continue;
                    }
                    bool bDestroyed = false;
                    bool bWardImpact = false;
                    float FirstImpact = 1;
                    Entity Victim = Entity.Null;
                    foreach (Entity Actor in Actors)
                    {
                        if (EntityManager.GetComponentData<CombatHealth>(Actor).Dead != 0)
                        {
                            continue;
                        }
                        bool bEnemy = EntityManager.HasComponent<CombatTargetTag>(Actor);
                        bool bHero = EntityManager.HasComponent<HeroActionState>(Actor);
                        float2 Position = EntityManager.GetComponentData<LocalTransform>(Actor).Position.xz;
                        if (Projectile.Friendly == 0 && bHero && EntityManager.HasBuffer<EquippedWeapon>(Actor))
                        {
                            HeroActionState Action = EntityManager.GetComponentData<HeroActionState>(Actor);
                            DynamicBuffer<EquippedWeapon> Weapons = EntityManager.GetBuffer<EquippedWeapon>(Actor, true);
                            if (Action.GuardRemaining > 0 && Action.DefenseSlot < Weapons.Length)
                            {
                                EquippedWeapon Defense = Weapons[Action.DefenseSlot];
                                if (Defense.DefenseAbility == SpecialAbilityKind.Guard && Defense.DefensePulse > 0 &&
                                    TryCircleImpact(Position, Previous, Next, Defense.DefenseRadius, out float WardImpact) &&
                                    WardImpact <= FirstImpact)
                                {
                                    FirstImpact = WardImpact;
                                    bWardImpact = true;
                                    Victim = Entity.Null;
                                }
                            }
                        }
                        if (Projectile.Friendly != 0 && !bEnemy || Projectile.Friendly == 0 && bEnemy)
                        {
                            continue;
                        }
                        bool bNaturalObstacle = Projectile.Friendly == 0 &&
                            (EntityManager.HasComponent<DestructibleTree>(Actor) || EntityManager.HasComponent<DestructibleRock>(Actor));
                        if (!bHero && !bEnemy && !bNaturalObstacle && !EntityManager.HasComponent<ChurchTag>(Actor) &&
                            (!EntityManager.HasComponent<StructureCombatState>(Actor) || EntityManager.GetComponentData<StructureCombatState>(Actor).Level <= 0))
                        {
                            continue;
                        }
                        float Radius = 0.55f;
                        if (bNaturalObstacle || EntityManager.HasComponent<StructureCombatState>(Actor) && !bEnemy && !bHero)
                        {
                            Radius = 0.9f;
                        }
                        if (TryCircleImpact(Position, Previous, Next, Radius, out float Weight) &&
                            (Weight < FirstImpact || Weight == FirstImpact && !bWardImpact))
                        {
                            FirstImpact = Weight;
                            bWardImpact = false;
                            Victim = Actor;
                        }
                    }
                    int Steps = math.max(1, (int)math.ceil(Travel / 0.2f));
                    for (int Step = 1; Step <= Steps; Step++)
                    {
                        float Weight = (float)Step / Steps;
                        if (Weight > FirstImpact)
                        {
                            break;
                        }
                        if (Navigation != null && !Navigation.IsStaticWalkable(math.lerp(Previous, Next, Weight)))
                        {
                            bDestroyed = true;
                            break;
                        }
                    }
                    bDestroyed |= bWardImpact;
                    if (!bDestroyed && Victim != Entity.Null)
                    {
                        float Push = Projectile.Push;
                        float Duration = Feel.AutoPushDuration;
                        if (Projectile.Friendly == 0 && EntityManager.HasComponent<HeroActionState>(Victim))
                        {
                            Push = Feel.PlayerHitPush * 0.6f;
                            Duration = Feel.PlayerHitDuration;
                        }
                        CombatDamage.Hit(EntityManager, Victim, Projectile.Damage, Projectile.Direction, Push, Duration, 0, true, Feel, Projectile.Friendly != 0 ? MatchDamageSource.Tower : MatchDamageSource.Unattributed);
                        bDestroyed = true;
                    }
                    Projectile.Position = Next;
                    Projectile.Remaining -= Travel;
                    if (bDestroyed || Projectile.Remaining <= 0)
                    {
                        Projectiles.RemoveAt(Index);
                    }
                    else
                    {
                        Projectiles[Index] = Projectile;
                    }
                }
            }
        }

        private void ResolveBlast(CombatProjectileState Projectile, NativeArray<Entity> Actors, CombatFeelConfiguration Feel)
        {
            bool bFriendly = Projectile.Friendly != 0;
            MatchDamageSource Source = MatchDamageSource.Unattributed;
            if (bFriendly)
            {
                Source = MatchDamageSource.Tower;
            }
            else
            {
                foreach (Entity Hero in Actors)
                {
                    if (!EntityManager.HasComponent<HeroActionState>(Hero) || EntityManager.GetComponentData<CombatHealth>(Hero).Dead != 0)
                    {
                        continue;
                    }
                    HeroActionState Action = EntityManager.GetComponentData<HeroActionState>(Hero);
                    if (Action.GuardRemaining <= 0 || !EntityManager.HasBuffer<EquippedWeapon>(Hero))
                    {
                        continue;
                    }
                    DynamicBuffer<EquippedWeapon> Weapons = EntityManager.GetBuffer<EquippedWeapon>(Hero, true);
                    if (Action.DefenseSlot < Weapons.Length)
                    {
                        EquippedWeapon Defense = Weapons[Action.DefenseSlot];
                        if (Defense.DefenseAbility == SpecialAbilityKind.Guard && Defense.DefensePulse > 0 &&
                            math.distance(EntityManager.GetComponentData<LocalTransform>(Hero).Position.xz, Projectile.Position) <= Defense.DefenseRadius)
                        {
                            return;
                        }
                    }
                }
            }
            foreach (Entity Actor in Actors)
            {
                if (EntityManager.HasComponent<CombatTargetTag>(Actor) != bFriendly ||
                    EntityManager.GetComponentData<CombatHealth>(Actor).Dead != 0)
                {
                    continue;
                }
                float2 Offset = EntityManager.GetComponentData<LocalTransform>(Actor).Position.xz - Projectile.Position;
                if (math.lengthsq(Offset) > math.square(Projectile.BlastRadius))
                {
                    continue;
                }
                bool bHero = EntityManager.HasComponent<HeroActionState>(Actor);
                if (!bFriendly && !bHero && !EntityManager.HasComponent<ChurchTag>(Actor) &&
                    !EntityManager.HasComponent<DestructibleTree>(Actor) && !EntityManager.HasComponent<DestructibleRock>(Actor) &&
                    (!EntityManager.HasComponent<StructureCombatState>(Actor) || EntityManager.GetComponentData<StructureCombatState>(Actor).Level <= 0))
                {
                    continue;
                }
                float2 Direction = Projectile.Direction;
                if (math.lengthsq(Offset) > 0.25f)
                {
                    Direction = math.normalize(Offset);
                }
                CombatDamage.Hit(EntityManager, Actor, Projectile.Damage, Direction,
                    math.select(Projectile.Push, Feel.PlayerHitPush, bHero), math.select(Feel.DashPushDuration, Feel.PlayerHitDuration, bHero),
                    0, true, Feel, Source);
            }
        }

        private static bool TryCircleImpact(float2 Position, float2 Start, float2 End, float Radius, out float Weight)
        {
            Weight = 0;
            float2 Offset = Start - Position;
            float Constant = math.lengthsq(Offset) - Radius * Radius;
            if (Constant <= 0)
            {
                return true;
            }
            float2 Travel = End - Start;
            float DistanceSquared = math.lengthsq(Travel);
            float Projection = math.dot(Offset, Travel);
            float Discriminant = Projection * Projection - DistanceSquared * Constant;
            if (DistanceSquared <= 0.000001f || Projection >= 0 || Discriminant < 0)
            {
                return false;
            }
            Weight = (-Projection - math.sqrt(Discriminant)) / DistanceSquared;
            return Weight <= 1;
        }
    }
}
