using System;

namespace VaticanDefendor
{
    [Serializable]
    public sealed class TutorialMissionConfiguration
    {
        public const int CurrentSchemaVersion = 1;

        public int SchemaVersion;
        public string[] LoadoutConfigurationIds;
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
        public float ChurchEnemyHealthMultiplier;
        public int DemonstrationEnemyKind;
        public int CannonEnemyCount;
        public float DemonstrationSpawnDistance;
        public float ShowcaseSearchRadius;
        public float CameraFocusSeconds;
        public string SpeakerName;
        public string FailureSpeech;
        public string SpecialReadySpeech;
        public string SpecialChargeSpeech;
        public string SpecialReleaseSpeech;
        public string CompletionTitle;
        public string CompletionText;
        public TutorialShopOffer[] TrainingShop;
        public TutorialChapterScript[] Chapters;

        public void Validate(int[] StepCounts, int EnemyKindCount)
        {
            if (SchemaVersion != CurrentSchemaVersion)
            {
                throw new InvalidOperationException("Tutorial mission schema version is not supported.");
            }
            if (LoadoutConfigurationIds == null || LoadoutConfigurationIds.Length < 1 || LoadoutConfigurationIds.Length > 3)
            {
                throw new InvalidOperationException("Tutorial loadout must contain one to three weapons.");
            }
            foreach (string Identifier in LoadoutConfigurationIds)
            {
                if (string.IsNullOrWhiteSpace(Identifier))
                {
                    throw new InvalidOperationException("Tutorial loadout contains an empty weapon identifier.");
                }
            }
            foreach (float Value in new[] { FordReachRadius, ChurchReachRadius, RunSecondsRequired, ScriptedKillDistance,
                DemonstrationSpawnDistance, ShowcaseSearchRadius, CameraFocusSeconds })
            {
                if (!float.IsFinite(Value) || Value <= 0)
                {
                    throw new InvalidOperationException("Tutorial distances and durations must be positive.");
                }
            }
            if (!float.IsFinite(ChapterDelaySeconds) || ChapterDelaySeconds < 0 ||
                !float.IsFinite(PickupWaitSeconds) || PickupWaitSeconds < 0 ||
                !float.IsFinite(ChurchFailFraction) || ChurchFailFraction <= 0 || ChurchFailFraction >= 1)
            {
                throw new InvalidOperationException("Tutorial delays or church failure fraction are invalid.");
            }
            if (!float.IsFinite(ChurchEnemyHealthMultiplier) || ChurchEnemyHealthMultiplier < 1)
            {
                throw new InvalidOperationException("Tutorial church enemy health multiplier must be at least one.");
            }
            foreach (int Kind in new[] { AutoAttackEnemyKind, DashEnemyKind, SpecialEnemyKind, ChurchEnemyKind, DemonstrationEnemyKind })
            {
                if (Kind < 0 || Kind >= EnemyKindCount)
                {
                    throw new InvalidOperationException("Tutorial references an unknown enemy kind.");
                }
            }
            if (DashEnemyCount < 1 || DashEnemyCount > 8)
            {
                throw new InvalidOperationException("Tutorial dash chapter needs one to eight enemies.");
            }
            if (CannonEnemyCount < 2 || CannonEnemyCount > 8)
            {
                throw new InvalidOperationException("Tutorial cannon demonstration needs two to eight enemies.");
            }
            if (EnemyKindCount < 4)
            {
                throw new InvalidOperationException("Tutorial wave needs four enemy kinds.");
            }
            if (TrainingShop == null || TrainingShop.Length < 1 || TrainingShop.Length > 12)
            {
                throw new InvalidOperationException("Tutorial shop needs one to twelve offers.");
            }
            foreach (TutorialShopOffer Offer in TrainingShop)
            {
                if (Offer == null || string.IsNullOrWhiteSpace(Offer.Title) || Offer.Price < 0)
                {
                    throw new InvalidOperationException("Tutorial shop offer needs a title and a non-negative price.");
                }
            }
            if (string.IsNullOrWhiteSpace(SpeakerName) || string.IsNullOrWhiteSpace(FailureSpeech) ||
                string.IsNullOrWhiteSpace(SpecialReadySpeech) || string.IsNullOrWhiteSpace(SpecialChargeSpeech) ||
                string.IsNullOrWhiteSpace(SpecialReleaseSpeech) ||
                string.IsNullOrWhiteSpace(CompletionTitle) || string.IsNullOrWhiteSpace(CompletionText))
            {
                throw new InvalidOperationException("Tutorial speaker, failure and completion texts are required.");
            }
            if (Chapters == null || StepCounts == null || Chapters.Length != StepCounts.Length)
            {
                throw new InvalidOperationException("Tutorial chapter scripts do not match the mission chapters.");
            }
            for (int Index = 0; Index < Chapters.Length; Index++)
            {
                TutorialChapterScript Chapter = Chapters[Index];
                if (Chapter == null || string.IsNullOrWhiteSpace(Chapter.Title) || Chapter.Steps == null ||
                    Chapter.Steps.Length != StepCounts[Index])
                {
                    throw new InvalidOperationException($"Tutorial chapter {Index + 1} needs a title and {StepCounts[Index]} steps.");
                }
                foreach (TutorialStepScript Step in Chapter.Steps)
                {
                    if (Step == null || string.IsNullOrWhiteSpace(Step.Speech) || string.IsNullOrWhiteSpace(Step.Goal))
                    {
                        throw new InvalidOperationException($"Tutorial chapter {Index + 1} has a step without speech or goal.");
                    }
                }
            }
        }
    }

    [Serializable]
    public sealed class TutorialShopOffer
    {
        public string Title;
        public int Price;
    }

    [Serializable]
    public sealed class TutorialChapterScript
    {
        public string Title;
        public TutorialStepScript[] Steps;
    }

    [Serializable]
    public sealed class TutorialStepScript
    {
        public string Speech;
        public string Goal;
    }
}
