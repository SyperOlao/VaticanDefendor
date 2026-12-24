#if !UNITY_SERVER || UNITY_EDITOR
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using VaticanDefendor.Combat;
using VaticanDefendor.Content;
using VaticanDefendor.Navigation;
using VaticanDefendor.Network;
using VaticanDefendor.Session;

[WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
[UpdateInGroup(typeof(PresentationSystemGroup))]
[UpdateAfter(typeof(EcsWorldPresentationSystem))]
[UpdateBefore(typeof(CharacterAnimationSystem))]
public partial class CharacterImpactPreviewSystem : SystemBase
{
    protected override void OnCreate()
    {
        RequireForUpdate<CombatImpactPreviewRequest>();
        RequireForUpdate<CharacterImpactPreview>();
    }

    protected override void OnUpdate()
    {
        ClientPresentationDefinition Settings = World.GetExistingSystemManaged<EcsWorldPresentationSystem>().Presentation;
        if (Settings == null)
        {
            return;
        }
        float Delta = SystemAPI.Time.DeltaTime;
        if (SystemAPI.TryGetSingleton(out RunActivityState Activity))
        {
            Delta *= Activity.Speed;
            if (Activity.Paused != 0 || Activity.Terminal != 0)
            {
                Delta = 0;
            }
        }
        NavigationFlowSystem Navigation = World.GetExistingSystemManaged<NavigationFlowSystem>();
        NetworkMotionSettings Motion = SystemAPI.GetSingleton<NetworkMotionSettings>();
        DynamicBuffer<CombatImpactPreviewRequest> Requests = SystemAPI.GetSingletonBuffer<CombatImpactPreviewRequest>();
        foreach (var (Preview, Root) in SystemAPI.Query<RefRW<CharacterImpactPreview>, RefRO<CharacterVisualRoot>>())
        {
            Entity Owner = Root.ValueRO.Owner;
            if (!EntityManager.HasComponent<CombatHealth>(Owner))
            {
                continue;
            }
            CombatHealth Health = EntityManager.GetComponentData<CombatHealth>(Owner);
            if (Health.Dead != 0)
            {
                Preview.ValueRW.Active = 0;
                continue;
            }
            CombatImpactState ConfirmedImpact = EntityManager.GetComponentData<CombatImpactState>(Owner);
            foreach (CombatImpactPreviewRequest Request in Requests)
            {
                if (Request.Target != Owner || Preview.ValueRO.Attacker == Request.Attacker &&
                    Preview.ValueRO.AttackSequence == Request.AttackSequence && Preview.ValueRO.Stage == Request.Stage &&
                    (Request.Stage != CombatImpactPreviewStage.Defense || Preview.ValueRO.ContactTick == Request.ContactTick))
                {
                    continue;
                }
                Preview.ValueRW.Attacker = Request.Attacker;
                Preview.ValueRW.AttackSequence = Request.AttackSequence;
                Preview.ValueRW.Stage = Request.Stage;
                Preview.ValueRW.ContactTick = Request.ContactTick;
                if (ConfirmedImpact.ImpulseSequence != Request.ImpulseSequence)
                {
                    continue;
                }
                if (Preview.ValueRO.Active == 0)
                {
                    Preview.ValueRW.Transform = EntityManager.GetComponentData<LocalTransform>(Owner);
                    Preview.ValueRW.Impact = ConfirmedImpact;
                }
                if (Request.KeepStronger != 0 && Preview.ValueRO.Impact.SkeletalFlight != 0 &&
                    math.length(Preview.ValueRO.Impact.ChestVelocity.xz) > Request.Push * 2 / Request.Duration)
                {
                    continue;
                }
                EnemySkeletalImpact.Launch(ref Preview.ValueRW.Impact, Preview.ValueRO.Transform.Position,
                    Request.Direction, Request.Push, Request.Height);
                Preview.ValueRW.ImpulseSequence = Request.ImpulseSequence;
                Preview.ValueRW.Active = 1;
                Preview.ValueRW.Remaining = Settings.ImpactPreviewTimeout;
                Preview.ValueRW.Reconciliation = 0;
            }
            if (Preview.ValueRO.Active == 0)
            {
                continue;
            }
            Preview.ValueRW.Remaining = math.max(0, Preview.ValueRO.Remaining - Delta);
            bool bConfirmed = ConfirmedImpact.ImpulseSequence != Preview.ValueRO.ImpulseSequence;
            if (bConfirmed && !EntityManager.HasComponent<PredictedGhost>(Owner) &&
                (ConfirmedImpact.SkeletalFlight != 0 || Preview.ValueRO.Impact.SkeletalFlight != 0))
            {
                bConfirmed = math.distancesq(ConfirmedImpact.PelvisPosition, Preview.ValueRO.Impact.PelvisPosition) <=
                    Motion.CorrectionSnapMeters * Motion.CorrectionSnapMeters;
            }
            if (bConfirmed || Preview.ValueRO.Remaining <= 0 || Preview.ValueRO.Reconciliation > 0)
            {
                Preview.ValueRW.Reconciliation = math.saturate(Preview.ValueRO.Reconciliation + Delta / Settings.ImpactReconciliationDuration);
                if (Preview.ValueRO.Reconciliation >= 1)
                {
                    Preview.ValueRW.Active = 0;
                    continue;
                }
            }
            if (Preview.ValueRO.Impact.SkeletalFlight != 0 && Delta > 0)
            {
                EnemySkeletalImpact.Simulate(ref Preview.ValueRW.Impact, ref Preview.ValueRW.Transform, Navigation, Delta);
            }
        }
        Requests.Clear();
    }
}
#endif
