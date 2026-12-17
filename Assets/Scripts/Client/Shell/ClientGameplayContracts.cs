#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using VaticanDefendor.Construction;

namespace VaticanDefendor.Client.Shell
{
    public readonly struct ClientActionSnapshot
    {
        public readonly byte ActiveSlot;
        public readonly float SpecialRemaining;
        public readonly float Combo;
        public readonly float ComboRequired;
        public readonly float ComboIdle;
        public readonly float ChargeProgress;
        public readonly float Shield;
        public readonly float CameraImpactRemaining;

        public ClientActionSnapshot(byte ActiveSlot, float SpecialRemaining, float Combo,
            float ComboRequired, float ComboIdle, float ChargeProgress, float Shield, float CameraImpactRemaining)
        {
            this.ActiveSlot = ActiveSlot;
            this.SpecialRemaining = SpecialRemaining;
            this.Combo = Combo;
            this.ComboRequired = ComboRequired;
            this.ComboIdle = ComboIdle;
            this.ChargeProgress = ChargeProgress;
            this.Shield = Shield;
            this.CameraImpactRemaining = CameraImpactRemaining;
        }
    }

    public readonly struct ClientWeaponSnapshot
    {
        public readonly int ModelIndex;
        public readonly int Level;
        public readonly WeaponRarity Rarity;

        public ClientWeaponSnapshot(int ModelIndex, int Level, WeaponRarity Rarity)
        {
            this.ModelIndex = ModelIndex;
            this.Level = Level;
            this.Rarity = Rarity;
        }
    }

    public readonly struct ClientStructureActions
    {
        public readonly ClientStructureSnapshot Selected;
        public readonly bool bCanUpgrade;
        public readonly bool bChooseBranch;
        public readonly ResourceAmounts UpgradeCost;
        public readonly ResourceAmounts ForgeWeaponCost;
        public readonly ResourceAmounts ForgeHealthCost;
        public readonly float WallSectionLength;
        public readonly int UpgradeLevel;
        public readonly int WallSectionLevel;

        public ClientStructureActions(ClientStructureSnapshot Selected, bool bCanUpgrade, ResourceAmounts UpgradeCost,
            ResourceAmounts ForgeWeaponCost, ResourceAmounts ForgeHealthCost, float WallSectionLength,
            int UpgradeLevel, int WallSectionLevel, bool bChooseBranch)
        {
            this.Selected = Selected;
            this.bCanUpgrade = bCanUpgrade;
            this.bChooseBranch = bChooseBranch;
            this.UpgradeCost = UpgradeCost;
            this.ForgeWeaponCost = ForgeWeaponCost;
            this.ForgeHealthCost = ForgeHealthCost;
            this.WallSectionLength = WallSectionLength;
            this.UpgradeLevel = UpgradeLevel;
            this.WallSectionLevel = WallSectionLevel;
        }
    }

    public readonly struct ClientGameplaySnapshot
    {
        public readonly float FlashRemaining;
        public readonly float ComboIdleSeconds;
        public readonly ResourceAmounts Resources;
        public readonly ClientActionSnapshot Action;
        public readonly ClientWeaponSnapshot[] Weapons;
        public readonly IReadOnlyList<Vector3> EnemyPositions;
        public readonly bool bNearGatheringSource;
        public readonly float ChargeSeconds;
        public readonly float Stamina;
        public readonly float MaximumStamina;
        public readonly int WaveNumber;
        public readonly byte WavePhase;
        public readonly float WaveCountdown;
        public readonly float InitialWaveDelaySeconds;

        public ClientGameplaySnapshot(ResourceAmounts Resources, ClientActionSnapshot Action,
            ClientWeaponSnapshot[] Weapons, bool bNearGatheringSource, float ChargeSeconds,
            int WaveNumber, byte WavePhase, float WaveCountdown,
            float Stamina, float MaximumStamina, float FlashRemaining, float ComboIdleSeconds, float InitialWaveDelaySeconds,
            IReadOnlyList<Vector3> EnemyPositions)
        {
            this.FlashRemaining = FlashRemaining;
            this.ComboIdleSeconds = ComboIdleSeconds;
            this.Resources = Resources;
            this.Action = Action;
            this.Weapons = Weapons;
            this.EnemyPositions = EnemyPositions;
            this.bNearGatheringSource = bNearGatheringSource;
            this.ChargeSeconds = ChargeSeconds;
            this.WaveNumber = WaveNumber;
            this.WavePhase = WavePhase;
            this.WaveCountdown = WaveCountdown;
            this.InitialWaveDelaySeconds = InitialWaveDelaySeconds;
            this.Stamina = Stamina;
            this.MaximumStamina = MaximumStamina;
        }
    }

    public interface IClientGameplayPort
    {
        ClientGameplaySnapshot ReadGameplay();
        void SetCharging(bool bCharging);
        void SubmitDash();
        void SubmitDefense();
        void SelectWeapon(int Slot);
        void SubmitStructureAction(ConstructionOperation Operation, int StructureId, float Horizontal = 0, float Vertical = 0);
    }
}
#endif
