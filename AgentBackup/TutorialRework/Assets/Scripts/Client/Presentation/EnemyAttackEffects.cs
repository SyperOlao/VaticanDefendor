#if !UNITY_SERVER || UNITY_EDITOR
using Unity.Entities;
using Unity.Mathematics;
using VaticanDefendor;
using VaticanDefendor.Combat;

public partial class EcsWorldPresentationSystem
{
    private const int EnemyEffectLimit = MaximumImportedEffects - 8;

    private void EnemyHit(Entity Actor, float3 Position, CombatHealth Health, CombatImpactState Impact, RiverMapConfiguration Map)
    {
        float3 Center = Position + math.up() * 0.9f;
        if (EntityManager.GetComponentData<EnemyCombatTuning>(Actor).Kind == EnemyCombatConfiguration.Catapult)
        {
            PlayImportedEffect(CombatEffectAssets().ContactSparks, Center, Impact.Direction, 1, 0.32f);
            return;
        }
        if (Impact.SkeletalFlight != 0)
        {
            Center = Impact.ChestPosition;
        }
        else if (EntityManager.HasComponent<CharacterVisualInstance>(Actor))
        {
            Entity Rig = EntityManager.GetComponentData<CharacterVisualInstance>(Actor).Root;
            CharacterVisualRoot Root = EntityManager.GetComponentData<CharacterVisualRoot>(Rig);
            if (Root.Initialized != 0)
            {
                ref CharacterAnimationGraph Graph = ref EntityManager.GetComponentData<CharacterAnimationGraphData>(Rig).Value.Value;
                DynamicBuffer<CharacterPoseMatrix> Pose = EntityManager.GetBuffer<CharacterPoseMatrix>(Rig, true);
                float3 Chest = math.lerp(Pose[Graph.Pelvis].Value.c3.xyz, Pose[Graph.Neck].Value.c3.xyz, 0.72f);
                Center = math.transform(Root.WorldMatrix, Chest);
            }
        }
        float Severity = math.saturate(Impact.LastDamage * 2 / math.max(1, Health.Maximum));
        float Scale = math.lerp(0.8f, 1.38f, Severity);
        AddBloodSpray(Center, Impact.Direction, (uint)Actor.Index ^ Health.HitSequence, Scale);
        AddImportedBloodSpatter(Position, Impact.Direction, Map);
        if (_importedEffectInstances.Count < EnemyEffectLimit)
        {
            float3 Contact = Center - new float3(Impact.Direction.x, 0, Impact.Direction.y) * 0.18f;
            PlayImportedEffect(CombatEffectAssets().ContactSparks, Contact, Impact.Direction, Scale, 0.32f);
        }
    }

    private void UpdateEnemyEffects(Entity Actor, float3 Position, EnemyCombatAttackState Attack, CombatImpactState Impact,
        ref WorldVisualFeedback Previous, RiverMapConfiguration Map)
    {
        bool bLanding = Previous.SkeletalFlight != 0 && Impact.SkeletalFlight == 0;
        bool bRelease = Previous.EnemyPhase == 1 && Attack.Phase >= 2 && Attack.Sequence > Previous.AttackSequence;
        bool bBraking = Previous.EnemyPhase == 3 && Attack.Phase == 2;
        Previous.EnemyPhase = Attack.Phase;
        Previous.SkeletalFlight = Impact.SkeletalFlight;
        if (Attack.Phase != 1)
        {
            Previous.AttackSequence = math.max(Attack.Sequence, Previous.AttackSequence);
        }
        if (Impact.SkeletalFlight != 0 || Impact.PushRemaining > 0)
        {
            return;
        }
        if (Attack.Phase == 3)
        {
            FollowCombatEffect(Actor, CombatEffectAssets().LanceWake, Position, Attack.Direction, 1, -1);
        }
        if (_importedEffectInstances.Count >= EnemyEffectLimit || (!bLanding && !bBraking && !bRelease))
        {
            return;
        }
        ImportedCombatEffects Effects = CombatEffectAssets();
        float3 Ground = OnGround(Position, Map);
        EnemyCombatTuning Enemy = EntityManager.GetComponentData<EnemyCombatTuning>(Actor);
        if (bLanding || bBraking)
        {
            float Size = math.select(1f, 1.45f, Enemy.Kind == 1);
            PlayImportedEffect(Effects.LandingDust, Ground, Attack.Direction, Size, 0.63f);
        }
        if (!bRelease)
        {
            return;
        }
        float3 Forward = new float3(Attack.Direction.x, 0, Attack.Direction.y);
        switch (Enemy.Kind)
        {
            case EnemyCombatConfiguration.ShieldBearer:
            case 0:
                PlayImportedEffect(Effects.ClawStrike, Ground + Forward * 1.05f, Attack.Direction, 1, 0.32f);
                break;
            case 1:
                PlayImportedEffect(Effects.GroundPound, Ground, Attack.Direction, Enemy.AttackRadiusMeters / 2.9f, 0.83f);
                break;
            case 3:
                PlayImportedEffect(Effects.ArrowRelease, Ground + math.up() * 1.02f + Forward * 0.63f, Attack.Direction, 1, 0.29f);
                break;
        }
    }
}
#endif
