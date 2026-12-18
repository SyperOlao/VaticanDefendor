using System;
using UnityEngine;

namespace VaticanDefendor.Content
{
    [Serializable]
    public sealed class GameplayConfiguration
    {
        public const float DefaultStructureInteractionRange = 3;

        public RiverMapConfiguration RiverMap;
        public int CombatRevision;
        public float EnemyDamageMultiplier = 2;
        public int RemainingEnemiesBeforeNextWave = 2;
        public CombatFeelConfiguration Combat = new CombatFeelConfiguration();
        public EnemyCombatConfiguration[] Enemies = EnemyCombatConfiguration.CreateDefaults();
        public ResourceAmounts InitialResources;
        public ResourceAmounts FortificationCost;
        public ResourceAmounts ArmamentCost;
        public ResourceAmounts ForgeWeaponCost;
        public ResourceAmounts ForgeHealthCost;
        public float ForgeWeaponSeconds = 10;
        public float ForgeWeaponTimeMultiplier = 1.5f;
        public ResourceAmounts ArtilleryCost;
        public float StructureHealthMultiplier;
        public float StructureDamageMultiplier;
        public float WeaponDamageMultiplier;
        public float WeaponSpeedMultiplier;
        public float HeroHealthIncrease;
        public int MaximumUpgradeLevel;
        public int ChurchMaximumLevel;
        public float ChurchHalfExtentMeters = 1.5f;
        public float ChurchUpgradeSeconds;
        public ResourceAmounts ChurchUpgradeCost;
        public float StructureInteractionRange = DefaultStructureInteractionRange;
        public int DistantDepositsPerResource;
        public float DistantDepositMinimumDistance;
        public float DistantDepositMaximumDistance;
        public float ArtilleryRadius;
        public float ArtilleryDamage;
        public float ArtilleryDelay;
        public ResourceAmounts LootPerKill;
        public float GatheringRange;
        public float GatheringCycle;
        public float GatheringTurnDegreesPerSecond = 540;
        public int GatheringAmount;
        public int DepositReservePerWave;
        public float PickupAttractionRadius = 3;
        public float PickupAttractionSeconds = 0.35f;
        public float PickupScatterRadius = 0.8f;
        public float PickupReleaseDelay = 0.3f;
        public int ResourceAmountPerPickup = 2;
        public int MaximumResourcePiecesPerDrop = 8;
        public int IronChestCount;
        public int IronChestMinimumIron = 2;
        public int IronChestMaximumIron = 4;
        public float IronChestPickupRadius = 2.2f;
        public float IronChestOpeningSeconds = 0.42f;
        public float ProductionRange;
        public float SpecialChargeSeconds;
        public float DashDistance;
        public float DashDuration;
        public float DashStaminaCost;
        public float RespawnSeconds;
        public float ChurchHealingPerSecond;
        public float HeroHealingPerSecond;
        public float ChurchHealingRange;
        public float TowerRange;
        public float TowerDamage;
        public float TowerInterval;
        public float StructureHealth;
        public float RefundFraction;
        public float EnemyHealthGrowth;
        public float EnemyDamageGrowth;
        public ResourceDepositDefinition[] Deposits;
        public BuildingConfiguration[] Buildings;

        public void Validate()
        {
            if (Combat == null)
            {
                throw new InvalidOperationException("Combat feel configuration is required.");
            }
            Combat.Validate();
            if (RemainingEnemiesBeforeNextWave < 0)
            {
                throw new InvalidOperationException("The remaining enemy threshold must be non-negative.");
            }
            if (!float.IsFinite(ForgeWeaponSeconds) || ForgeWeaponSeconds <= 0 ||
                !float.IsFinite(ForgeWeaponTimeMultiplier) || ForgeWeaponTimeMultiplier < 1)
            {
                throw new InvalidOperationException("Forge duration must be positive and its level multiplier must be at least one.");
            }
            if (Enemies == null || Enemies.Length != 6 && (CombatRevision >= 2 || Enemies.Length != 4))
            {
                throw new InvalidOperationException("Invalid enemy profile count for this combat revision.");
            }
            var EnemyKinds = new System.Collections.Generic.HashSet<int>();
            foreach (EnemyCombatConfiguration Enemy in Enemies)
            {
                if (Enemy == null || !EnemyKinds.Add(Enemy.Kind))
                {
                    throw new InvalidOperationException("Enemy combat profiles must have unique kinds.");
                }
                Enemy.Validate();
            }
            foreach (float Value in new[] { GatheringRange, GatheringCycle, GatheringTurnDegreesPerSecond, ProductionRange, SpecialChargeSeconds,
                DashDistance, DashDuration, RespawnSeconds, ChurchHealingRange, TowerRange, TowerDamage, TowerInterval,
                StructureHealthMultiplier, StructureDamageMultiplier, WeaponDamageMultiplier, WeaponSpeedMultiplier, ChurchHalfExtentMeters,
                HeroHealthIncrease, ArtilleryRadius, ArtilleryDamage, ArtilleryDelay,
                PickupAttractionRadius, PickupAttractionSeconds, PickupScatterRadius, PickupReleaseDelay })
            {
                if (!float.IsFinite(Value) || Value <= 0)
                {
                    throw new InvalidOperationException("Gameplay contains an invalid positive parameter.");
                }
            }
            foreach (float Value in new[] { DashStaminaCost, ChurchHealingPerSecond, HeroHealingPerSecond,
                EnemyHealthGrowth, EnemyDamageGrowth, EnemyDamageMultiplier, StructureInteractionRange })
            {
                if (!float.IsFinite(Value) || Value < 0)
                {
                    throw new InvalidOperationException("Gameplay contains an invalid nonnegative parameter.");
                }
            }
            if (!InitialResources.IsValid || !LootPerKill.IsValid || !FortificationCost.IsValid ||
                !ArmamentCost.IsValid || !ForgeWeaponCost.IsValid || !ForgeHealthCost.IsValid || !ArtilleryCost.IsValid ||
                !float.IsFinite(RefundFraction) || RefundFraction < 0 || RefundFraction > 1 ||
                MaximumUpgradeLevel < 1 || GatheringAmount < 1 || DepositReservePerWave < 1 ||
                ResourceAmountPerPickup < 1 || MaximumResourcePiecesPerDrop < 1 ||
                Buildings == null || Buildings.Length == 0 || Deposits == null || Deposits.Length == 0)
            {
                throw new InvalidOperationException("Gameplay economy or content is invalid.");
            }
            if (ChurchMaximumLevel != 0 && (ChurchMaximumLevel < 2 || ChurchMaximumLevel > 5 ||
                !float.IsFinite(ChurchUpgradeSeconds) || ChurchUpgradeSeconds <= 0 ||
                !ChurchUpgradeCost.IsValid || ChurchUpgradeCost.Iron <= 0))
            {
                throw new InvalidOperationException("Church progression is invalid.");
            }
            if (DistantDepositsPerResource < 0 || DistantDepositsPerResource > 8 ||
                DistantDepositsPerResource > 0 && (!float.IsFinite(DistantDepositMinimumDistance) ||
                !float.IsFinite(DistantDepositMaximumDistance) || DistantDepositMinimumDistance <= 0 ||
                DistantDepositMaximumDistance <= DistantDepositMinimumDistance))
            {
                throw new InvalidOperationException("Distant deposit placement is invalid.");
            }
            if (IronChestCount < 0 || IronChestCount > 16 ||
                IronChestCount > 0 && (IronChestMinimumIron <= 0 || IronChestMaximumIron < IronChestMinimumIron ||
                IronChestMaximumIron == int.MaxValue || !float.IsFinite(IronChestPickupRadius) || IronChestPickupRadius <= 0 ||
                !float.IsFinite(IronChestOpeningSeconds) || IronChestOpeningSeconds <= 0))
            {
                throw new InvalidOperationException("Iron chest configuration is invalid.");
            }
            var Identifiers = new System.Collections.Generic.HashSet<string>();
            foreach (BuildingConfiguration Building in Buildings)
            {
                if (Building == null || string.IsNullOrWhiteSpace(Building.Id) || !Identifiers.Add(Building.Id) ||
                    (int)Building.Kind < 1 || (int)Building.Kind > 7 || !Building.Cost.IsValid || Building.Cost.IsEmpty ||
                    !float.IsFinite(Building.Health) || Building.Health <= 0 || !float.IsFinite(Building.HalfExtent) || Building.HalfExtent <= 0 ||
                    !Enum.IsDefined(typeof(ResourceKind), Building.ProductionKind) ||
                    Building.ProductionKind != ResourceKind.None && (Building.ProductionAmount < 1 ||
                    !float.IsFinite(Building.ProductionCycle) || Building.ProductionCycle <= 0))
                {
                    throw new InvalidOperationException("Gameplay building is invalid.");
                }
            }
            foreach (ResourceDepositDefinition Deposit in Deposits)
            {
                if (Deposit == null || Deposit.Kind == ResourceKind.None || !Enum.IsDefined(typeof(ResourceKind), Deposit.Kind) ||
                    !float.IsFinite(Deposit.Horizontal) || !float.IsFinite(Deposit.Vertical))
                {
                    throw new InvalidOperationException("Gameplay deposit is invalid.");
                }
            }
        }

    }

    [Serializable]
    public sealed class ResourceDepositDefinition
    {
        public ResourceKind Kind;
        public float Horizontal;
        public float Vertical;
    }

    [Serializable]
    public sealed class BuildingConfiguration
    {
        public string Id;
        public VaticanDefendor.Construction.StructureKind Kind;
        public ResourceAmounts Cost;
        public float Health;
        public float HalfExtent;
        public ResourceKind ProductionKind;
        public int ProductionAmount;
        public float ProductionCycle;
    }

    [CreateAssetMenu(menuName = "VaticanDefendor/Content/Gameplay")]
    public sealed class GameplayDefinition : ScriptableObject
    {
        [SerializeField] private GameplayConfiguration _configuration;

        public GameplayConfiguration Configuration => _configuration;
    }
}
