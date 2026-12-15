#if !UNITY_SERVER || UNITY_EDITOR
using VaticanDefendor.Construction;

namespace VaticanDefendor.Client.Shell
{
    public readonly struct ClientActionSnapshot
    {
        public readonly byte ActiveSlot;
        public readonly byte Gathering;
        public readonly float SpecialRemaining;
        public readonly float Combo;
        public readonly float ComboRequired;
        public readonly float ComboIdle;
        public readonly float ChargeProgress;
        public readonly float Shield;
        public readonly float CameraImpactRemaining;

        public ClientActionSnapshot(byte ActiveSlot, byte Gathering, float SpecialRemaining, float Combo,
            float ComboRequired, float ComboIdle, float ChargeProgress, float Shield, float CameraImpactRemaining)
        {
            this.ActiveSlot = ActiveSlot;
            this.Gathering = Gathering;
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
        public readonly ResourceAmounts UpgradeCost;
        public readonly ResourceAmounts ForgeWeaponCost;
        public readonly ResourceAmounts ForgeHealthCost;

        public ClientStructureActions(ClientStructureSnapshot Selected, bool bCanUpgrade, ResourceAmounts UpgradeCost,
            ResourceAmounts ForgeWeaponCost, ResourceAmounts ForgeHealthCost)
        {
            this.Selected = Selected;
            this.bCanUpgrade = bCanUpgrade;
            this.UpgradeCost = UpgradeCost;
            this.ForgeWeaponCost = ForgeWeaponCost;
            this.ForgeHealthCost = ForgeHealthCost;
        }
    }

    public readonly struct ClientGameplaySnapshot
    {
        public readonly float FlashRemaining;
        public readonly float ComboIdleSeconds;
        public readonly ResourceAmounts Resources;
        public readonly ClientActionSnapshot Action;
        public readonly ClientWeaponSnapshot[] Weapons;
        public readonly ResourceKind GatheringKind;
        public readonly int GatheringRemaining;
        public readonly float ChargeSeconds;
        public readonly float Stamina;
        public readonly float MaximumStamina;
        public readonly int WaveNumber;
        public readonly byte WavePhase;
        public readonly float WaveCountdown;
        public readonly float InitialWaveDelaySeconds;

        public ClientGameplaySnapshot(ResourceAmounts Resources, ClientActionSnapshot Action,
            ClientWeaponSnapshot[] Weapons, ResourceKind GatheringKind, int GatheringRemaining, float ChargeSeconds,
            int WaveNumber, byte WavePhase, float WaveCountdown,
            float Stamina, float MaximumStamina, float FlashRemaining, float ComboIdleSeconds, float InitialWaveDelaySeconds)
        {
            this.FlashRemaining = FlashRemaining;
            this.ComboIdleSeconds = ComboIdleSeconds;
            this.Resources = Resources;
            this.Action = Action;
            this.Weapons = Weapons;
            this.GatheringKind = GatheringKind;
            this.GatheringRemaining = GatheringRemaining;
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
        void SubmitGathering();
        void SubmitDash();
        void SubmitDefense();
        void SelectWeapon(int Slot);
        void SubmitStructureAction(ConstructionOperation Operation, int StructureId, float Horizontal = 0, float Vertical = 0);
    }
}
#endif
