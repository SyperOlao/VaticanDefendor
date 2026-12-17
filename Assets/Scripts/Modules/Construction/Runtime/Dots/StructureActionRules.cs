using Unity.Collections;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using VaticanDefendor.Combat;
using VaticanDefendor.Navigation;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.Session;

namespace VaticanDefendor.Construction
{
    public enum ConstructionOperation : byte
    {
        Build,
        Sell,
        Upgrade,
        ForgeWeapon,
        ForgeHealth,
        Artillery,
        UpgradeArchers,
        UpgradeCannon
    }

    public struct ConstructionEconomyTuning : IComponentData
    {
        public ResourceAmounts FortificationCost;
        public ResourceAmounts ArmamentCost;
        public ResourceAmounts ForgeWeaponCost;
        public ResourceAmounts ForgeHealthCost;
        public float ForgeWeaponSeconds;
        public float ForgeWeaponTimeMultiplier;
        public ResourceAmounts ArtilleryCost;
        public ResourceAmounts ChurchUpgradeCost;
        public float RefundFraction;
        public float HealthMultiplier;
        public float DamageMultiplier;
        public float WeaponDamageMultiplier;
        public float WeaponSpeedMultiplier;
        public float HeroHealthIncrease;
        public int MaximumLevel;
        public int ChurchMaximumLevel;
        public float ChurchUpgradeSeconds;
        public float InteractionRange;
        public float ArtilleryRadius;
        public float ArtilleryDamage;
        public float ArtilleryDelay;
    }

    public static class StructureActionRules
    {
        public static bool ChooseTowerBranch(StructureKind Kind, int Level, ConstructionEconomyTuning Tuning)
        {
            return Kind == StructureKind.Tower && Level == Tuning.MaximumLevel - 1;
        }

        public static bool CanUpgrade(StructureKind Kind)
        {
            return Kind == StructureKind.Wall || Kind == StructureKind.Tower ||
                Kind == StructureKind.HealingShrine || Kind == StructureKind.Church;
        }

        public static bool CanInteract(StructureKind Kind)
        {
            return Kind >= StructureKind.Wall && Kind <= StructureKind.HealingShrine || Kind == StructureKind.Church;
        }

        public static bool InInteractionRange(float2 Hero, float2 Position, float HalfExtent, ConstructionEconomyTuning Tuning)
        {
            return math.distancesq(Hero, Position) <= math.square(Tuning.InteractionRange + HalfExtent);
        }

        public static int MaximumLevel(StructureKind Kind, ConstructionEconomyTuning Tuning)
        {
            if (Kind == StructureKind.Church && Tuning.ChurchMaximumLevel > 0)
            {
                return Tuning.ChurchMaximumLevel;
            }
            return Tuning.MaximumLevel;
        }

        public static ResourceAmounts Cost(ConstructionOperation Operation, StructureKind Kind, ConstructionEconomyTuning Tuning)
        {
            switch (Operation)
            {
                case ConstructionOperation.UpgradeArchers:
                case ConstructionOperation.UpgradeCannon:
                    return Tuning.ArmamentCost;
                case ConstructionOperation.Upgrade:
                    if (Kind == StructureKind.Wall)
                    {
                        throw new System.InvalidOperationException("Wall upgrade costs require the connected section length.");
                    }
                    if (Kind == StructureKind.Church && Tuning.ChurchMaximumLevel > 0)
                    {
                        return Tuning.ChurchUpgradeCost;
                    }
                    if (Kind == StructureKind.Tower)
                    {
                        return Tuning.ArmamentCost;
                    }
                    return Tuning.FortificationCost;
                case ConstructionOperation.ForgeWeapon: return Tuning.ForgeWeaponCost;
                case ConstructionOperation.ForgeHealth: return Tuning.ForgeHealthCost;
                case ConstructionOperation.Artillery: return Tuning.ArtilleryCost;
                default: return default;
            }
        }

        public static ConstructionOutcome Apply(EntityManager Entities, Entity Run, Entity Hero,
            ConstructionRequest Request, RunSimulationTime Time, ref RunEconomyState Economy)
        {
            using EntityQuery TuningQuery = Entities.CreateEntityQuery(typeof(ConstructionEconomyTuning));
            ConstructionEconomyTuning Tuning = TuningQuery.GetSingleton<ConstructionEconomyTuning>();
            if (Request.Operation == ConstructionOperation.Artillery)
            {
                ConstructionRunRules Rules = Entities.GetComponentData<ConstructionRunRules>(Run);
                if (math.abs(Request.StartX) > Rules.GridWidth / 2 || math.abs(Request.StartZ) > Rules.GridHeight / 2)
                {
                    return ConstructionOutcome.OutOfBounds;
                }
                if (!RunEconomySession.TrySpend(ref Economy, Tuning.ArtilleryCost))
                {
                    return ConstructionOutcome.InsufficientResources;
                }
                using EntityQuery PrefabQuery = Entities.CreateEntityQuery(typeof(StructureGhostPrefab));
                Entity Strike = Entities.Instantiate(PrefabQuery.GetSingleton<StructureGhostPrefab>().Value);
                ConstructionRunState RunState = Entities.GetComponentData<ConstructionRunState>(Run);
                Entities.SetComponentData(Strike, new StructureInstance
                {
                    StructureId = RunState.NextStructureId++, Kind = StructureKind.Artillery,
                    DefinitionId = "ability.artillery", Level = 1
                });
                Entities.SetComponentData(Run, RunState);
                Entities.SetComponentData(Strike, LocalTransform.FromPosition(new float3(Request.StartX, 0.1f, Request.StartZ)));
                Entities.SetComponentData(Strike, new CombatHealth { Current = 1, Maximum = 1 });
                Entities.SetComponentData(Strike, new StructureCombatState
                {
                    Range = Tuning.ArtilleryRadius, Damage = Tuning.ArtilleryDamage,
                    Remaining = Tuning.ArtilleryDelay, Interval = 0.1f, Healing = 2, Level = 1
                });
                return ConstructionOutcome.Built;
            }
            Entity Target = Entity.Null;
            using (EntityQuery Query = Entities.CreateEntityQuery(typeof(StructureInstance), typeof(CombatHealth)))
            using (NativeArray<Entity> Structures = Query.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity Candidate in Structures)
                {
                    if (Entities.GetComponentData<StructureInstance>(Candidate).StructureId == Request.TargetStructureId)
                    {
                        Target = Candidate;
                        break;
                    }
                }
            }
            if (Target == Entity.Null)
            {
                return ConstructionOutcome.InvalidDefinition;
            }
            StructureInstance Structure = Entities.GetComponentData<StructureInstance>(Target);
            CombatHealth Health = Entities.GetComponentData<CombatHealth>(Target);
            if (Health.Dead != 0 || !CanInteract(Structure.Kind))
            {
                return ConstructionOutcome.InvalidDefinition;
            }
            float2 HeroPosition = Entities.GetComponentData<LocalTransform>(Hero).Position.xz;
            float2 StructurePosition = Entities.GetComponentData<LocalTransform>(Target).Position.xz;
            if (!InInteractionRange(HeroPosition, StructurePosition, Structure.HalfExtent, Tuning))
            {
                return ConstructionOutcome.HeroTooFar;
            }
            if (Request.Operation == ConstructionOperation.Sell)
            {
                if (Structure.Kind == StructureKind.Church)
                {
                    return ConstructionOutcome.InvalidDefinition;
                }
                float Fraction = Tuning.RefundFraction * math.saturate(Health.Current / Health.Maximum);
                RunEconomySession.Credit(ref Economy, new ResourceAmounts((long)(Structure.PaidWood * Fraction),
                    (long)(Structure.PaidStone * Fraction), (long)(Structure.PaidIron * Fraction)));
                Health.Current = 0;
                Health.Dead = 1;
                Entities.SetComponentData(Target, Health);
                return ConstructionOutcome.Built;
            }
            bool bBranch = Request.Operation == ConstructionOperation.UpgradeArchers || Request.Operation == ConstructionOperation.UpgradeCannon;
            if (Request.Operation == ConstructionOperation.Upgrade || bBranch)
            {
                if (!CanUpgrade(Structure.Kind) || bBranch != ChooseTowerBranch(Structure.Kind, Structure.Level, Tuning))
                {
                    return ConstructionOutcome.InvalidDefinition;
                }
                if (Structure.Kind == StructureKind.Wall)
                {
                    return UpgradeWallSection(Entities, Structure, Tuning, ref Economy);
                }
                bool bTimedChurchUpgrade = Structure.Kind == StructureKind.Church && Tuning.ChurchUpgradeSeconds > 0;
                ChurchRunState Church = default;
                if (bTimedChurchUpgrade)
                {
                    Church = Entities.GetComponentData<ChurchRunState>(Target);
                    if (Church.UpgradeEndsAtSeconds > 0)
                    {
                        return ConstructionOutcome.UpgradeInProgress;
                    }
                }
                if (Structure.Level >= MaximumLevel(Structure.Kind, Tuning))
                {
                    return ConstructionOutcome.CapacityReached;
                }
                ResourceAmounts Price = Cost(Request.Operation, Structure.Kind, Tuning);
                if (!RunEconomySession.TrySpend(ref Economy, Price))
                {
                    return ConstructionOutcome.InsufficientResources;
                }
                if (bTimedChurchUpgrade)
                {
                    Church.UpgradeEndsAtSeconds = Time.ElapsedSeconds + Tuning.ChurchUpgradeSeconds;
                    Structure.UpgradeSecondsRemaining = (int)math.ceil(Tuning.ChurchUpgradeSeconds);
                    Structure.UpgradeDurationSeconds = Tuning.ChurchUpgradeSeconds;
                    Entities.SetComponentData(Target, Church);
                    Entities.SetComponentData(Target, Structure);
                    return ConstructionOutcome.Built;
                }
                Structure.PaidWood += checked((int)Price.Wood);
                Structure.PaidStone += checked((int)Price.Stone);
                Structure.PaidIron += checked((int)Price.Iron);
                if (bBranch)
                {
                    StructureCombatState Weapon = Entities.GetComponentData<StructureCombatState>(Target);
                    Weapon.Branch = TowerBranch.Archers;
                    if (Request.Operation == ConstructionOperation.UpgradeCannon)
                    {
                        Weapon.Branch = TowerBranch.Cannon;
                    }
                    Entities.SetComponentData(Target, Weapon);
                }
                CompleteUpgrade(Entities, Target, Structure, Health, Tuning);
                return ConstructionOutcome.Built;
            }
            if ((Request.Operation != ConstructionOperation.ForgeWeapon && Request.Operation != ConstructionOperation.ForgeHealth) ||
                Structure.Kind != StructureKind.Forge)
            {
                return ConstructionOutcome.InvalidDefinition;
            }
            HeroActionState Action = Entities.GetComponentData<HeroActionState>(Hero);
            DynamicBuffer<EquippedWeapon> Weapons = Entities.GetBuffer<EquippedWeapon>(Hero);
            if (Entities.HasComponent<ForgeOrder>(Target))
            {
                return ConstructionOutcome.UpgradeInProgress;
            }
            if (Request.Operation == ConstructionOperation.ForgeWeapon &&
                Weapons[Action.ActiveSlot].MatchUpgrades >= Tuning.MaximumLevel ||
                Request.Operation == ConstructionOperation.ForgeHealth && Action.HealthUpgrades >= Tuning.MaximumLevel)
            {
                return ConstructionOutcome.CapacityReached;
            }
            if (Request.Operation == ConstructionOperation.ForgeWeapon)
            {
                using EntityQuery Orders = Entities.CreateEntityQuery(typeof(ForgeOrder), typeof(CombatHealth));
                using NativeArray<Entity> Forges = Orders.ToEntityArray(Allocator.Temp);
                foreach (Entity Forge in Forges)
                {
                    ForgeOrder Order = Entities.GetComponentData<ForgeOrder>(Forge);
                    if (Order.Hero == Hero && Order.WeaponSlot == Action.ActiveSlot &&
                        Entities.GetComponentData<CombatHealth>(Forge).Dead == 0)
                    {
                        return ConstructionOutcome.UpgradeInProgress;
                    }
                }
            }
            if (!RunEconomySession.TrySpend(ref Economy, Cost(Request.Operation, Structure.Kind, Tuning)))
            {
                return ConstructionOutcome.InsufficientResources;
            }
            if (Request.Operation == ConstructionOperation.ForgeWeapon)
            {
                EquippedWeapon Weapon = Weapons[Action.ActiveSlot];
                float Duration = Tuning.ForgeWeaponSeconds *
                    math.pow(Tuning.ForgeWeaponTimeMultiplier, Weapon.MatchUpgrades);
                Entities.AddComponentData(Target, new ForgeOrder
                {
                    Hero = Hero, WeaponSlot = Action.ActiveSlot, UpgradeLevel = Weapon.MatchUpgrades + 1,
                    EndsAtSeconds = Time.ElapsedSeconds + Duration
                });
                Structure.UpgradeSecondsRemaining = (int)math.ceil(Duration);
                Structure.UpgradeDurationSeconds = Duration;
                Entities.SetComponentData(Target, Structure);
            }
            else
            {
                CombatHealth HeroHealth = Entities.GetComponentData<CombatHealth>(Hero);
                HeroHealth.Maximum += Tuning.HeroHealthIncrease;
                HeroHealth.Current += Tuning.HeroHealthIncrease;
                Entities.SetComponentData(Hero, HeroHealth);
                Action.HealthUpgrades++;
                Entities.SetComponentData(Hero, Action);
            }
            return ConstructionOutcome.Built;
        }

        private static ConstructionOutcome UpgradeWallSection(EntityManager Entities,
            StructureInstance Selected, ConstructionEconomyTuning Tuning, ref RunEconomyState Economy)
        {
            var Walls = new List<WallSectionSegment>();
            var Owners = new Dictionary<int, Entity>();
            using (EntityQuery Query = Entities.CreateEntityQuery(typeof(StructureInstance), typeof(CombatHealth), typeof(LocalTransform)))
            using (NativeArray<Entity> Candidates = Query.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity Candidate in Candidates)
                {
                    StructureInstance Structure = Entities.GetComponentData<StructureInstance>(Candidate);
                    if (Structure.Kind != StructureKind.Wall || Entities.GetComponentData<CombatHealth>(Candidate).Dead != 0)
                    {
                        continue;
                    }
                    Walls.Add(new WallSectionSegment
                    {
                        StructureId = Structure.StructureId,
                        Position = Entities.GetComponentData<LocalTransform>(Candidate).Position.xz,
                        RotationRadians = Structure.RotationRadians,
                        HalfExtent = Structure.HalfExtent,
                        Level = Structure.Level
                    });
                    Owners.Add(Structure.StructureId, Candidate);
                }
            }
            List<WallSectionSegment> Section = WallSection.Find(Walls, Selected.StructureId);
            int Level = WallSection.MinimumLevel(Section);
            if (Level >= Tuning.MaximumLevel)
            {
                return ConstructionOutcome.CapacityReached;
            }
            int UpgradeLevel = WallSection.UpgradeLevel(Section, Tuning.MaximumLevel);
            float Length = 0;
            ResourceAmounts Price = default;
            var Upgrades = new List<(Entity Owner, StructureInstance Structure, CombatHealth Health)>();
            foreach (WallSectionSegment Segment in Section)
            {
                if (Segment.Level >= UpgradeLevel)
                {
                    continue;
                }
                Length += Segment.Length * (UpgradeLevel - Segment.Level);
                ResourceAmounts Total = WallSection.Cost(Tuning.FortificationCost, Length, Selected.HalfExtent * 2);
                ResourceAmounts Share = Total - Price;
                Price = Total;
                Entity Owner = Owners[Segment.StructureId];
                StructureInstance Structure = Entities.GetComponentData<StructureInstance>(Owner);
                Structure.PaidWood = checked(Structure.PaidWood + (int)Share.Wood);
                Structure.PaidStone = checked(Structure.PaidStone + (int)Share.Stone);
                Structure.PaidIron = checked(Structure.PaidIron + (int)Share.Iron);
                Upgrades.Add((Owner, Structure, Entities.GetComponentData<CombatHealth>(Owner)));
            }
            if (!RunEconomySession.TrySpend(ref Economy, Price))
            {
                return ConstructionOutcome.InsufficientResources;
            }
            foreach (var Upgrade in Upgrades)
            {
                CompleteUpgrade(Entities, Upgrade.Owner, Upgrade.Structure, Upgrade.Health, Tuning, UpgradeLevel - Upgrade.Structure.Level);
            }
            return ConstructionOutcome.Built;
        }

        internal static void CompleteUpgrade(EntityManager Entities, Entity Target, StructureInstance Structure,
            CombatHealth Health, ConstructionEconomyTuning Tuning, int Levels = 1)
        {
            float PreviousMaximum = Health.Maximum;
            Health.Maximum *= math.pow(Tuning.HealthMultiplier, Levels);
            Health.Current += Health.Maximum - PreviousMaximum;
            Structure.Level += Levels;
            Structure.UpgradeSecondsRemaining = 0;
            Structure.UpgradeDurationSeconds = 0;
            RunMatchLedger.Find(Entities)?.Record(MatchMetric.Upgraded, Levels, Structure.Kind.ToString().ToLowerInvariant());
            StructureCombatState Combat = Entities.GetComponentData<StructureCombatState>(Target);
            Combat.Damage *= math.pow(Tuning.DamageMultiplier, Levels);
            Combat.Level = Structure.Level;
            Entities.SetComponentData(Target, Combat);
            Entities.SetComponentData(Target, Structure);
            Entities.SetComponentData(Target, Health);
            if (Structure.Kind == StructureKind.Church)
            {
                Entities.SetComponentData(Target, new ChurchRunState { Level = Structure.Level });
            }
        }
    }
}
