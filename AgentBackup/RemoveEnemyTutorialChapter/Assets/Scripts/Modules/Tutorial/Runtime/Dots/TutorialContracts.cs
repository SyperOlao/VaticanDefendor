using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;

namespace VaticanDefendor.Tutorial
{
    public enum TutorialChapter : byte
    {
        RoadToFord = 1,
        AutoAttack = 2,
        Dash = 3,
        Special = 4,
        ChurchFirst = 5,
        Enemies = 6,
        Resources = 7,
        Buildings = 8,
        Wave = 9,
        Training = 10
    }

    public static class TutorialMission
    {
        public const string ResourcePath = "TutorialMission";
        public const byte ActionSell = 1;
        public const byte ActionUpgrade = 2;
        public const byte ActionForgeWeapon = 4;
        public const byte ActionForgeHealth = 8;
        public const byte PageEnergy = 1;
        public const byte PageShop = 2;
        public const byte PageLoadout = 3;
        public const byte PageRating = 4;
        public const byte MoveWalk = 1;
        public const byte MoveRun = 2;

        // Steps per chapter, in TutorialChapter order. The director owns what each step waits for;
        // TutorialPresentation tells the client which control to reveal.
        // 1 road, 2 attack, 3 dash, 4 special, 5 church, 6 four enemies, 7 resources,
        // 8 buildings, 9 one wave, 10 training screens.
        public static readonly int[] StepCounts = { 1, 2, 2, 3, 3, 4, 3, 14, 2, 6 };

        public static int ChapterCount => StepCounts.Length;

        public static bool IsSpecialPractice(int Chapter, int Step, byte Completed)
        {
            return Chapter == (int)TutorialChapter.Special && Step <= 1 && Completed == 0;
        }

        public static bool IsSpecialActivation(int Chapter, int Step, byte Completed)
        {
            return Chapter == (int)TutorialChapter.Special && Step == 1 && Completed == 0;
        }
    }

    public struct TutorialMissionTuning : IComponentData
    {
        public float ChapterDelaySeconds;
        public float FordReachRadius;
        public float ChurchReachRadius;
        public float RunSecondsRequired;
        public float ChurchFailFraction;
        public float ScriptedKillDistance;
        public float PickupWaitSeconds;
        public int AutoAttackEnemyKind;
        public int DashEnemyKind;
        public int DashEnemyCount;
        public int SpecialEnemyKind;
        public int ChurchEnemyKind;
        public float2 Ford;
        public float2 Church;
        public float2 FarBank;
        public float2 WallSite;
        public float2 TowerSite;
    }

    // What the client may show for the current step. The director writes it; the speech stays in the mission JSON.
    public struct TutorialPresentation : IComponentData
    {
        public byte ShowMarker;
        public byte ShowGather;
        public byte PaletteKind;
        public byte ShowArtillery;
        public byte ActionMask;
        public byte ShowWheel;
        public byte TrainingPage;
        public byte AwaitAcknowledge;
        public byte MoveHint;
        public byte Approach;
        public int FocusFirstId;
        public int FocusCount;
        public float2 Marker;
    }

    // Server-only mission progress; the client receives TutorialProgressRpc.
    public struct TutorialMissionState : IComponentData
    {
        public byte Initialized;
        public byte Chapter;
        public byte Step;
        public byte Completed;
        public byte Failed;
        public byte Spawned;
        public byte DashedLastTick;
        public int Progress;
        public int Goal;
        public uint Revision;
        public double ChapterStartedSeconds;
        public double StepStartedSeconds;
        public float RunSeconds;
        public long ResourceBaseline;
        public int SpecialUses;
        public int NextStableId;
        public int WatchedId;
        public int CombatFirstId;
        public int CombatCount;
        public int PracticeFirstId;
        public int PracticeCount;
        public int ForgeId;
        public int ShrineId;
        public uint SeenOperationId;
        public byte GatherArmed;
        public int NodeRemaining;
        public float2 Marker;
    }

    public struct TutorialTrackedEnemy : IBufferElementData
    {
        public int StableId;
        public uint LastHitSequence;
        public byte Protected;
    }

    public struct TutorialProgressRpc : IRpcCommand
    {
        public byte Chapter;
        public byte Step;
        public byte Completed;
        public byte Failed;
        public byte ShowMarker;
        public byte ShowGather;
        public byte PaletteKind;
        public byte ShowArtillery;
        public byte ActionMask;
        public byte ShowWheel;
        public byte TrainingPage;
        public byte AwaitAcknowledge;
        public byte MoveHint;
        public byte Approach;
        public int FocusFirstId;
        public int FocusCount;
        public int Progress;
        public int Goal;
        public uint Revision;
        public float2 Marker;
    }

    public struct TutorialAcknowledgeRpc : IRpcCommand
    {
        public byte Chapter;
        public byte Step;
    }
}
