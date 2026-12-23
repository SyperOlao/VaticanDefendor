#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using VaticanDefendor.Network;
using VaticanDefendor.Construction;
using VaticanDefendor.RunRules;

namespace VaticanDefendor.Client.Shell
{
    public enum ClientShellScreen
    {
        Launch,
        Connecting,
        Game,
        Menu,
        Settings,
        Lost,
        Error
    }

    public readonly struct ClientRunSnapshot
    {
        public readonly RunPhase Phase;
        public readonly RunOutcome Outcome;
        public readonly uint Revision;
        public readonly long ConfirmedPermanentReward;
        public readonly float ChurchHealth;
        public readonly float ChurchMaximumHealth;
        public readonly Vector3 ChurchPosition;
        public readonly byte Paused;
        public readonly byte BackendResult;
        public readonly bool bRequiresResultDelivery;
        public readonly double SimulationSeconds;
        public readonly ulong SimulationTick;

        public ClientRunSnapshot(RunPhase Phase, RunOutcome Outcome, uint Revision, long ConfirmedPermanentReward,
            float ChurchHealth, float ChurchMaximumHealth, Vector3 ChurchPosition, byte Paused, byte BackendResult,
            double SimulationSeconds, ulong SimulationTick, bool bRequiresResultDelivery)
        {
            this.Phase = Phase;
            this.Outcome = Outcome;
            this.Revision = Revision;
            this.ConfirmedPermanentReward = ConfirmedPermanentReward;
            this.ChurchHealth = ChurchHealth;
            this.ChurchMaximumHealth = ChurchMaximumHealth;
            this.ChurchPosition = ChurchPosition;
            this.Paused = Paused;
            this.BackendResult = BackendResult;
            this.bRequiresResultDelivery = bRequiresResultDelivery;
            this.SimulationSeconds = SimulationSeconds;
            this.SimulationTick = SimulationTick;
        }
    }

    public readonly struct ClientSessionSnapshot
    {
        public readonly ClientConnectionPhase Phase;
        public readonly string Message;
        public readonly string RunId;
        public readonly string ContentReleaseId;
        public readonly bool HasHero;
        public readonly Vector3 HeroPosition;
        public readonly bool CanConnect;
        public readonly string ProfileDisplayName;
        public readonly int ProfileVersion;
        public readonly ClientCombatSnapshot Combat;
        public readonly ClientConstructionSnapshot Construction;
        public readonly ClientRunSnapshot Run;
        public readonly ClientTutorialSnapshot Tutorial;

        public ClientSessionSnapshot(ClientConnectionPhase phase, string message, string runId,
            string contentReleaseId, bool hasHero, Vector3 heroPosition, bool canConnect,
            string profileDisplayName = null, int profileVersion = 0,
            ClientCombatSnapshot combat = default,
            ClientConstructionSnapshot construction = default,
            ClientRunSnapshot run = default,
            ClientTutorialSnapshot tutorial = default)
        {
            Tutorial = tutorial;
            Phase = phase;
            Message = message;
            RunId = runId;
            ContentReleaseId = contentReleaseId;
            HasHero = hasHero;
            HeroPosition = heroPosition;
            CanConnect = canConnect;
            ProfileDisplayName = profileDisplayName;
            ProfileVersion = profileVersion;
            Combat = combat;
            Construction = construction;
            Run = run;
        }
    }

    public readonly struct ClientStructureSnapshot
    {
        public readonly int StructureId;
        public readonly StructureKind Kind;
        public readonly Vector3 Position;
        public readonly float Health;
        public readonly uint HitSequence;
        public readonly float MaximumHealth;
        public readonly float HalfExtent;
        public readonly float RotationRadians;
        public readonly int Level;
        public readonly int UpgradeSecondsRemaining;
        public readonly float UpgradeDurationSeconds;
        public readonly bool InfiniteResource;
        public readonly ResourceKind DepositKind;
        public readonly bool bCanInteract;
        public readonly bool bSupportsUpgrades;
        public readonly Combat.TowerBranch Branch;

        public ClientStructureSnapshot(int StructureId, StructureKind Kind, Vector3 Position,
            float Health, float MaximumHealth, float HalfExtent, int Level, float RotationRadians,
            int UpgradeSecondsRemaining, bool InfiniteResource, ResourceKind DepositKind,
            bool bCanInteract, bool bSupportsUpgrades, float UpgradeDurationSeconds, uint HitSequence, Combat.TowerBranch Branch)
        {
            this.StructureId = StructureId;
            this.Kind = Kind;
            this.Position = Position;
            this.Health = Health;
            this.HitSequence = HitSequence;
            this.MaximumHealth = MaximumHealth;
            this.HalfExtent = HalfExtent;
            this.RotationRadians = RotationRadians;
            this.Level = Level;
            this.UpgradeSecondsRemaining = UpgradeSecondsRemaining;
            this.UpgradeDurationSeconds = UpgradeDurationSeconds;
            this.InfiniteResource = InfiniteResource;
            this.DepositKind = DepositKind;
            this.bCanInteract = bCanInteract;
            this.bSupportsUpgrades = bSupportsUpgrades;
            this.Branch = Branch;
        }
    }

    public readonly struct ClientConstructionOfferModel
    {
        public readonly string DefinitionId;
        public readonly StructureKind Kind;
        public readonly int WoodPrice;
        public readonly int StonePrice;
        public readonly int IronPrice;
        public readonly float HalfExtentMeters;
        public readonly int GridWidth;
        public readonly int GridHeight;
        public readonly float CellSizeMeters;
        public readonly int MaximumWallCells;
        public readonly int ProductionAmountPerCycle;
        public readonly float ProductionCycleSeconds;
        public readonly float PickupOffsetZMeters;

        public ClientConstructionOfferModel(string definitionId, StructureKind kind,
            int woodPrice, float halfExtentMeters, int gridWidth, int gridHeight,
            float cellSizeMeters, int maximumWallCells, int productionAmountPerCycle,
            float productionCycleSeconds, float pickupOffsetZMeters, int StonePrice = 0, int IronPrice = 0)
        {
            DefinitionId = definitionId;
            Kind = kind;
            WoodPrice = woodPrice;
            this.StonePrice = StonePrice;
            this.IronPrice = IronPrice;
            HalfExtentMeters = halfExtentMeters;
            GridWidth = gridWidth;
            GridHeight = gridHeight;
            CellSizeMeters = cellSizeMeters;
            MaximumWallCells = maximumWallCells;
            ProductionAmountPerCycle = productionAmountPerCycle;
            ProductionCycleSeconds = productionCycleSeconds;
            PickupOffsetZMeters = pickupOffsetZMeters;
        }
    }

    public readonly struct ClientConstructionSnapshot
    {
        public readonly ClientConstructionOfferModel[] Offers;
        public readonly ClientStructureSnapshot[] Structures;
        public readonly ClientStructureActions Actions;
        public readonly long Wood;
        public readonly uint LastOperationId;
        public readonly ConstructionOutcome LastOutcome;
        public readonly int LastBuiltCount;

        public ClientConstructionSnapshot(ClientConstructionOfferModel[] offers,
            ClientStructureSnapshot[] structures, long wood, uint lastOperationId,
            ConstructionOutcome lastOutcome, int lastBuiltCount, ClientStructureActions Actions)
        {
            Offers = offers;
            Structures = structures;
            this.Actions = Actions;
            Wood = wood;
            LastOperationId = lastOperationId;
            LastOutcome = lastOutcome;
            LastBuiltCount = lastBuiltCount;
        }
    }

    public readonly struct ClientTutorialSnapshot
    {
        public readonly bool Active;
        public readonly int Chapter;
        public readonly int Step;
        public readonly int Progress;
        public readonly int Goal;
        public readonly bool Completed;
        public readonly bool Failed;
        public readonly bool ShowMarker;
        public readonly bool ShowGather;
        public readonly byte PaletteKind;
        public readonly byte ActionMask;
        public readonly bool ShowWheel;
        public readonly byte TrainingPage;
        public readonly bool AwaitAcknowledge;
        public readonly byte MoveHint;
        public readonly bool Approach;
        public readonly bool BlockControls;
        public readonly bool FocusCamera;
        public readonly bool InHub;
        public readonly int FocusFirstId;
        public readonly int FocusCount;
        public readonly Vector2 Marker;

        public ClientTutorialSnapshot(int Chapter, int Step, int Progress, int Goal, bool Completed, bool Failed,
            bool ShowMarker, bool ShowGather, byte PaletteKind, byte ActionMask, bool ShowWheel,
            byte TrainingPage, bool AwaitAcknowledge, byte MoveHint, bool Approach, int FocusFirstId, int FocusCount, Vector2 Marker,
            bool BlockControls, bool FocusCamera, bool InHub)
        {
            Active = true;
            this.Chapter = Chapter;
            this.Step = Step;
            this.Progress = Progress;
            this.Goal = Goal;
            this.Completed = Completed;
            this.Failed = Failed;
            this.ShowMarker = ShowMarker;
            this.ShowGather = ShowGather;
            this.PaletteKind = PaletteKind;
            this.ActionMask = ActionMask;
            this.ShowWheel = ShowWheel;
            this.TrainingPage = TrainingPage;
            this.AwaitAcknowledge = AwaitAcknowledge;
            this.MoveHint = MoveHint;
            this.Approach = Approach;
            this.BlockControls = BlockControls;
            this.FocusCamera = FocusCamera;
            this.InHub = InHub;
            this.FocusFirstId = FocusFirstId;
            this.FocusCount = FocusCount;
            this.Marker = Marker;
        }
    }

    public readonly struct ClientCombatSnapshot
    {
        public readonly float HeroHealth;
        public readonly float HeroMaximumHealth;
        public readonly bool HeroDead;
        public readonly long Experience;
        public readonly int Kills;

        public ClientCombatSnapshot(float HeroHealth, float HeroMaximumHealth, bool HeroDead, long Experience, int Kills)
        {
            this.HeroHealth = HeroHealth;
            this.HeroMaximumHealth = HeroMaximumHealth;
            this.HeroDead = HeroDead;
            this.Experience = Experience;
            this.Kills = Kills;
        }
    }

    public readonly struct ClientShellViewModel
    {
        public readonly ClientShellScreen Screen;
        public readonly string Title;
        public readonly string Message;
        public readonly string ActionLabel;
        public readonly string RunId;
        public readonly string ContentReleaseId;
        public readonly bool CanAct;
        public readonly bool HasHero;
        public readonly Vector3 HeroPosition;
        public readonly float MapFraction;
        public readonly string ProfileDisplayName;
        public readonly int ProfileVersion;
        public readonly ClientCombatSnapshot Combat;
        public readonly ClientConstructionSnapshot Construction;
        public readonly ClientRunSnapshot Run;
        public readonly ClientTutorialSnapshot Tutorial;
        public readonly ClientGameplaySnapshot Gameplay;

        public ClientShellViewModel(ClientShellScreen screen, string title, string message,
            string actionLabel, ClientSessionSnapshot session, bool canAct, float mapFraction, ClientGameplaySnapshot Gameplay = default)
        {
            Tutorial = session.Tutorial;
            Screen = screen;
            Title = title;
            Message = message;
            ActionLabel = actionLabel;
            RunId = session.RunId;
            ContentReleaseId = session.ContentReleaseId;
            CanAct = canAct;
            HasHero = session.HasHero;
            HeroPosition = session.HeroPosition;
            MapFraction = mapFraction;
            ProfileDisplayName = session.ProfileDisplayName;
            ProfileVersion = session.ProfileVersion;
            Combat = session.Combat;
            Construction = session.Construction;
            Run = session.Run;
            this.Gameplay = Gameplay;
        }
    }

    public readonly struct ClientDamageNumber
    {
        public readonly Vector3 Position;
        public readonly float Amount;
        public readonly float Opacity;
        public readonly bool bHero;

        public ClientDamageNumber(Vector3 Position, float Amount, float Opacity, bool bHero)
        {
            this.Position = Position;
            this.Amount = Amount;
            this.Opacity = Opacity;
            this.bHero = bHero;
        }
    }

    public interface IClientWorldPresentation
    {
        RiverMapConfiguration Surface { get; }
        void ReadDamageNumbers(List<ClientDamageNumber> Numbers);
        void ConfigureOcclusionCameras(Camera Battle, Camera Map);
        void SetOcclusionTarget(Camera Battle, Vector3 Hero);
        void ClearOcclusionTarget();
    }

    public interface IClientShellView
    {
        event Action StartRequested;
        event Action MenuRequested;
        event Action ResumeRequested;
        event Action SettingsRequested;
        event Action BackRequested;
        event Action LeaveRequested;
        event Action ExitRequested;
        event Action<float> MapRatioRequested;

        void Render(ClientShellViewModel model);
    }

    public interface IClientSessionPort : IDisposable
    {
        ClientSessionSnapshot Read();
        bool Connect(out string error);
        void Disconnect();
        void SubmitMovement(Vector2 direction, bool run);
        void SubmitAttack(Vector2 aim);
        void SubmitPause(bool pause);
        void SubmitMapExpansion(bool bExpanded);
        uint SubmitConstruction(string definitionId, float startX, float startZ, float endX, float endZ);
        void SubmitTutorialAcknowledge(int Chapter, int Step);
        void Exit();
    }
}
#endif
