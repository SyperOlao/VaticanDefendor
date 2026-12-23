using System;
using System.Reflection;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEngine;
using VaticanDefendor;
using VaticanDefendor.Agents;
using VaticanDefendor.Movement;
using VaticanDefendor.Client.Shell;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.Navigation;
using VaticanDefendor.Production;
using VaticanDefendor.RunRules;
using VaticanDefendor.Session;
using VaticanDefendor.Tutorial;
using VaticanDefendor.Waves;

public static class TutorialReworkVerification
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    public static string Observe()
    {
        var Report = new System.Text.StringBuilder();
        Report.Append(UnityEngine.JsonUtility.ToJson(State()));
        EntityManager Entities = Server().EntityManager;
        if (State().TowerId != 0)
        {
            Entity Tower = Structure(State().TowerId);
            Report.Append(" Tower=").Append(UnityEngine.JsonUtility.ToJson(Entities.GetComponentData<StructureCombatState>(Tower)));
            Report.Append(" Position=").Append(Entities.GetComponentData<LocalTransform>(Tower).Position);
        }
        Report.Append(" Hero=").Append(Entities.GetComponentData<LocalTransform>(Hero()).Position);
        Report.Append(" HeroInput=").Append(UnityEngine.JsonUtility.ToJson(Entities.GetComponentData<HeroMoveInput>(Hero())));
        Report.Append(" Slot=").Append(Entities.GetComponentData<HeroActionState>(Hero()).ActiveSlot);
        Report.Append(" ControlEnabled=").Append(((Behaviour)typeof(ClientShellView).GetField("_combatPointer", PrivateInstance).GetValue(View())).enabled);
        using EntityQuery Enemies = Entities.CreateEntityQuery(typeof(EnemyAgentTag), typeof(CombatHealth), typeof(LocalTransform));
        using NativeArray<Entity> Targets = Enemies.ToEntityArray(Allocator.Temp);
        foreach (Entity Target in Targets)
        {
            Report.Append(" Enemy=").Append(UnityEngine.JsonUtility.ToJson(Entities.GetComponentData<CombatHealth>(Target)));
            Report.Append(" Position=").Append(Entities.GetComponentData<LocalTransform>(Target).Position);
        }
        return Report.ToString();
    }

    private static World Server()
    {
        foreach (World Candidate in World.All)
        {
            if (Candidate.IsServer())
            {
                return Candidate;
            }
        }
        throw new InvalidOperationException("Tutorial server is unavailable.");
    }

    private static Entity SingletonEntity<Component>() where Component : unmanaged, IComponentData
    {
        using EntityQuery Query = Server().EntityManager.CreateEntityQuery(typeof(Component));
        return Query.GetSingletonEntity();
    }

    private static Component Singleton<Component>() where Component : unmanaged, IComponentData
    {
        return Server().EntityManager.GetComponentData<Component>(SingletonEntity<Component>());
    }

    private static ClientShellView View()
    {
        return UnityEngine.Object.FindAnyObjectByType<ClientShellView>();
    }

    private static IClientSessionPort Port()
    {
        object Presenter = typeof(ClientShellView).GetField("_presenter", PrivateInstance).GetValue(View());
        return (IClientSessionPort)typeof(ClientShellPresenter).GetField("_session", PrivateInstance).GetValue(Presenter);
    }

    private static TutorialMissionState State()
    {
        return Singleton<TutorialMissionState>();
    }

    private static async Task Until(Func<bool> Condition, string Description, int Seconds = 20)
    {
        double Deadline = Time.realtimeSinceStartupAsDouble + Seconds;
        while (!Condition())
        {
            if (Time.realtimeSinceStartupAsDouble >= Deadline)
            {
                throw new InvalidOperationException("Timed out waiting for " + Description);
            }
            await Task.Delay(50);
        }
    }

    private static async Task Step(int Chapter, int Step)
    {
        await Until(() => Port().Read().Tutorial.Chapter == Chapter && Port().Read().Tutorial.Step == Step,
            "tutorial " + Chapter + "/" + Step);
    }

    private static async Task Next(int Chapter, int StepNumber)
    {
        Port().SubmitTutorialAcknowledge(Chapter, StepNumber);
        await Step(Chapter, StepNumber + 1);
    }

    private static Entity Structure(int Identifier)
    {
        using EntityQuery Query = Server().EntityManager.CreateEntityQuery(typeof(StructureInstance));
        using NativeArray<Entity> Candidates = Query.ToEntityArray(Allocator.Temp);
        foreach (Entity Candidate in Candidates)
        {
            if (Server().EntityManager.GetComponentData<StructureInstance>(Candidate).StructureId == Identifier)
            {
                return Candidate;
            }
        }
        throw new InvalidOperationException("Tutorial structure not found: " + Identifier);
    }

    private static Entity Hero()
    {
        using EntityQuery Query = Server().EntityManager.CreateEntityQuery(typeof(HeroActionState), typeof(HeroMoveInput));
        return Query.GetSingletonEntity();
    }

    private static async Task MoveNear(Entity Target)
    {
        EntityManager Entities = Server().EntityManager;
        LocalTransform Transform = Entities.GetComponentData<LocalTransform>(Hero());
        Transform.Position = Entities.GetComponentData<LocalTransform>(Target).Position + new float3(2, 0, 0);
        Entities.SetComponentData(Hero(), Transform);
        await Task.Delay(500);
    }

    private static async Task Build(StructureKind Kind, float2 Center)
    {
        EntityManager Entities = Server().EntityManager;
        DynamicBuffer<ConstructionDefinitionRuntime> Definitions = Entities.GetBuffer<ConstructionDefinitionRuntime>(SingletonEntity<ConstructionRunState>());
        ConstructionDefinitionRuntime Definition = default;
        foreach (ConstructionDefinitionRuntime Candidate in Definitions)
        {
            if (Candidate.Kind == Kind)
            {
                Definition = Candidate;
            }
        }
        NavigationFlowSystem Navigation = Server().GetExistingSystemManaged<NavigationFlowSystem>();
        for (float Radius = 0; Radius <= 12; Radius += 1)
        {
            for (int DirectionIndex = 0; DirectionIndex < 16; DirectionIndex++)
            {
                float Angle = DirectionIndex * math.PI * 2 / 16;
                float2 Position = Center + new float2(math.cos(Angle), math.sin(Angle)) * Radius;
                if (!Navigation.Map.CanSupport(Position.x, Position.y, Definition.HalfExtentMeters, 0))
                {
                    continue;
                }
                uint Operation = Port().SubmitConstruction(Definition.StableId.ToString(), Position.x, Position.y, Position.x, Position.y);
                await Until(() => Singleton<ConstructionRunState>().LastOperationId == Operation, "construction response", 5);
                if (Singleton<ConstructionRunState>().LastOutcome == ConstructionOutcome.Built)
                {
                    return;
                }
                await Task.Delay(150);
            }
        }
        throw new InvalidOperationException("No valid player construction position found: " + Kind);
    }

    public static async Task<string> Tower()
    {
        await Until(() => View() != null && typeof(ClientShellView).GetField("_presenter", PrivateInstance).GetValue(View()) != null,
            "initialized client view");
        EntityManager Entities = Server().EntityManager;
        TutorialMissionState Initial = State();
        Initial.Chapter = (byte)TutorialChapter.Buildings;
        Initial.Step = 0;
        Initial.GatherArmed = 0;
        Initial.Spawned = 0;
        Initial.Revision++;
        Initial.Initialized = 1;
        Entities.SetComponentData(SingletonEntity<TutorialMissionState>(), Initial);
        await Step(7, 0);
        await Next(7, 0);
        await Build(StructureKind.Tower, Singleton<TutorialMissionTuning>().TowerSite);
        await Step(7, 3);
        Entity Tower = Structure(State().TowerId);
        Require(Entities.GetComponentData<StructureInstance>(Tower).Level == 1, "First demonstration must use a level-one tower.");
        await MoveNear(Tower);
        ((IClientGameplayPort)Port()).SubmitStructureAction(ConstructionOperation.Upgrade, State().TowerId);
        await Step(7, 4);
        Require(Entities.GetComponentData<StructureInstance>(Tower).Level == Singleton<ConstructionEconomyTuning>().MaximumLevel,
            "One player action must complete the cannon upgrade.");
        Require(Entities.GetComponentData<StructureCombatState>(Tower).Branch == TowerBranch.Cannon, "Cannon branch was not selected.");
        await Step(7, 5);
        return "Tower placement, one-enemy demonstration, one-click cannon upgrade and three-enemy demonstration passed.";
    }

    public static async Task<string> Death()
    {
        await Until(() => View() != null && typeof(ClientShellView).GetField("_presenter", PrivateInstance).GetValue(View()) != null,
            "initialized client view");
        EntityManager Entities = Server().EntityManager;
        using (EntityQuery PreviousEnemies = Entities.CreateEntityQuery(typeof(EnemyAgentTag)))
        {
            Entities.DestroyEntity(PreviousEnemies);
        }
        Entities.GetBuffer<TutorialTrackedEnemy>(SingletonEntity<TutorialMissionState>()).Clear();
        Entities.GetBuffer<WaveSpawnRequest>(SingletonEntity<WaveState>()).Clear();
        TutorialMissionState Initial = State();
        Initial.Chapter = (byte)TutorialChapter.ChurchFirst;
        Initial.Step = 0;
        Initial.Initialized = 1;
        Initial.Spawned = 0;
        Initial.ChapterStartedSeconds = Singleton<RunSimulationTime>().ElapsedSeconds;
        Initial.Revision++;
        Entities.SetComponentData(SingletonEntity<TutorialMissionState>(), Initial);
        using EntityQuery Enemies = Entities.CreateEntityQuery(typeof(EnemyAgentTag), typeof(CombatHealth), typeof(LocalTransform));
        await Until(() => Enemies.CalculateEntityCount() == 1, "scripted spearman");
        Entity Spearman;
        using (NativeArray<Entity> Targets = Enemies.ToEntityArray(Allocator.Temp))
        {
            Spearman = Targets[0];
        }
        await MoveNear(Spearman);
        await Until(() => Entities.GetComponentData<CombatHealth>(Hero()).Dead != 0, "scripted hero death");
        await Until(() => Entities.GetComponentData<CombatHealth>(Hero()).Dead == 0, "hero respawn");
        using (NativeArray<Entity> Targets = Enemies.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity Target in Targets)
            {
                CombatDamage.Apply(Entities, Target, 100000);
            }
        }
        await Step(6, 0);
        return "Scripted spearman death, real respawn and church defense transition passed.";
    }

    public static async Task<string> Overview()
    {
        await Until(() => State().SawmillId != 0, "sawmill showcase");
        CheckProducer(State().SawmillId, ResourceKind.Wood);
        await Task.Delay(2500);
        ClientTutorialSnapshot Presentation = Port().Read().Tutorial;
        Require(Presentation.FocusCamera && Presentation.BlockControls && Presentation.AwaitAcknowledge,
            "Production overview must focus the camera, block combat input and wait for Next.");
        Camera Battle = ((CombatRenderSurface)typeof(ClientShellView)
            .GetField("_battleSurface", PrivateInstance).GetValue(View())).OutputCamera;
        Vector3 Focus = Server().EntityManager.GetComponentData<LocalTransform>(Structure(State().SawmillId)).Position;
        Require(Vector3.Dot(Battle.transform.forward, (Focus - Battle.transform.position).normalized) > 0.99f,
            "Camera is not looking at the showcased building.");
        await Next(7, 5);
        await Until(() => State().QuarryId != 0, "quarry showcase");
        CheckProducer(State().QuarryId, ResourceKind.Stone);
        await Next(7, 6);
        await Until(() => State().IronMineId != 0, "mine showcase");
        CheckProducer(State().IronMineId, ResourceKind.Iron);
        await Next(7, 7);
        await Next(7, 8);
        return "Three real production buildings, camera focus and explicit Next transitions passed.";
    }

    public static async Task<string> StartOverview()
    {
        await Until(() => View() != null && typeof(ClientShellView).GetField("_presenter", PrivateInstance).GetValue(View()) != null,
            "initialized client view");
        TutorialMissionState Initial = State();
        Initial.Chapter = (byte)TutorialChapter.Buildings;
        Initial.Step = (byte)TutorialBuildingStep.SawmillOverview;
        Initial.Initialized = 1;
        Initial.GatherArmed = 0;
        Initial.Revision++;
        Server().EntityManager.SetComponentData(SingletonEntity<TutorialMissionState>(), Initial);
        await Step(7, 5);
        return await Overview();
    }

    public static async Task<string> ChurchOrder()
    {
        await Step(7, 9);
        Entity Church = SingletonEntity<ChurchRunState>();
        await MoveNear(Church);
        int Identifier = Server().EntityManager.GetComponentData<StructureInstance>(Church).StructureId;
        ((IClientGameplayPort)Port()).SubmitStructureAction(ConstructionOperation.Upgrade, Identifier);
        await Until(() => Singleton<ChurchRunState>().UpgradeEndsAtSeconds > 0, "church upgrade order");
        Require(State().Step == 9, "Church lesson must wait for the real upgrade completion.");
        return "Church upgrade ordered. Tutorial correctly waits for completion.";
    }

    public static async Task<string> Forge()
    {
        await Step(7, 10);
        Require(Singleton<ChurchRunState>().Level == 2, "Tutorial must upgrade the church exactly once.");
        await Next(7, 10);
        await Build(StructureKind.Forge, Singleton<TutorialMissionTuning>().Church + new float2(5, 0));
        await Step(7, 12);
        await Next(7, 12);
        await MoveNear(Structure(State().ForgeId));
        ((IClientGameplayPort)Port()).SubmitStructureAction(ConstructionOperation.ForgeWeapon, State().ForgeId);
        await Until(() => Server().EntityManager.HasComponent<ForgeOrder>(Structure(State().ForgeId)), "forge order");
        Require(State().Step == 13, "Forge lesson must wait for the actual weapon upgrade.");
        await Step(8, 0);
        Require(Server().EntityManager.GetBuffer<EquippedWeapon>(Hero())[0].MatchUpgrades == 1,
            "Weapon upgrade must persist after leaving the construction chapter.");
        return "One completed church upgrade, player-built forge and completed weapon forging passed.";
    }

    public static async Task<string> Wave()
    {
        await Until(() => State().Spawned != 0, "final wave");
        EntityManager Entities = Server().EntityManager;
        using EntityQuery Enemies = Entities.CreateEntityQuery(typeof(EnemyAgentTag), typeof(CombatHealth));
        Require(Entities.GetBuffer<TutorialTrackedEnemy>(SingletonEntity<TutorialMissionState>()).Length == 4,
            "Final wave must contain four tracked enemies.");
        await Until(() => Entities.GetBuffer<WaveSpawnRequest>(SingletonEntity<WaveState>()).Length == 0,
            "all final-wave spawns");
        using (NativeArray<Entity> Targets = Enemies.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity Target in Targets)
            {
                CombatDamage.Apply(Entities, Target, 100000);
            }
        }
        await Step(9, 0);
        Require(State().BattleWon != 0 && Port().Read().Tutorial.InHub, "Wave completion must enter the tutorial hub.");
        Require(Singleton<RunLifecycle>().Phase == RunPhase.Active, "Hub weapon practice must remain playable.");
        return "Final wave completion enters the hub without terminating weapon practice or requiring church level V.";
    }

    public static async Task<string> StartFinalWave()
    {
        await Until(() => View() != null && typeof(ClientShellView).GetField("_presenter", PrivateInstance).GetValue(View()) != null,
            "initialized client view");
        EntityManager Entities = Server().EntityManager;
        Require(Entities.HasBuffer<WaveSpawnPoint>(SingletonEntity<WaveState>()), "Tutorial wave spawn points must be initialized.");
        TutorialMissionState Initial = State();
        Initial.Chapter = (byte)TutorialChapter.Wave;
        Initial.Step = 0;
        Initial.Initialized = 1;
        Initial.Spawned = 0;
        Initial.Revision++;
        Entities.SetComponentData(SingletonEntity<TutorialMissionState>(), Initial);
        await Step(8, 0);
        return await Wave();
    }

    public static async Task<string> Hub()
    {
        await Next(9, 0);
        Require(Port().Read().Tutorial.TrainingPage == TutorialMission.PageShop, "Shop lesson was lost.");
        await Next(9, 1);
        Require(Port().Read().Tutorial.TrainingPage == TutorialMission.PageLoadout, "Loadout lesson was lost.");
        await Next(9, 2);
        Require(Port().Read().Tutorial.InHub && Port().Read().Tutorial.ShowWheel, "Hub practice must expose weapon selection.");
        await Practice(1, 3);
        await Practice(2, 4);
        Require(Port().Read().Tutorial.TrainingPage == TutorialMission.PageRating, "Rating lesson was lost.");
        Port().SubmitTutorialAcknowledge(9, 5);
        await Until(() => UnityEngine.Object.FindAnyObjectByType<ClientShellView>() == null, "return to the normal hub");
        return "All six hub steps, real spear and axe hits, and return to the normal hub passed.";
    }

    private static async Task Practice(int Slot, int StepNumber)
    {
        ((IClientGameplayPort)Port()).SelectWeapon(Slot);
        await Until(() => Server().EntityManager.GetComponentData<HeroActionState>(Hero()).ActiveSlot == Slot, "weapon selection");
        double Deadline = Time.realtimeSinceStartupAsDouble + 20;
        while (State().Step == StepNumber)
        {
            using (EntityQuery Enemies = Server().EntityManager.CreateEntityQuery(typeof(EnemyAgentTag), typeof(CombatHealth), typeof(LocalTransform)))
            {
                using NativeArray<Entity> Targets = Enemies.ToEntityArray(Allocator.Temp);
                foreach (Entity Target in Targets)
                {
                    float2 Direction = math.normalizesafe(Server().EntityManager.GetComponentData<LocalTransform>(Target).Position.xz -
                        Server().EntityManager.GetComponentData<LocalTransform>(Hero()).Position.xz);
                    typeof(ClientShellView).GetField("_movement", PrivateInstance).SetValue(View(), new Vector2(Direction.x, Direction.y));
                }
            }
            if (Time.realtimeSinceStartupAsDouble > Deadline)
            {
                throw new InvalidOperationException("Hub weapon hit was not registered.");
            }
            await Task.Delay(50);
        }
        typeof(ClientShellView).GetField("_movement", PrivateInstance).SetValue(View(), Vector2.zero);
        await Step(9, StepNumber + 1);
    }

    public static async Task<string> FinishHub()
    {
        typeof(ClientShellView).GetField("_movement", PrivateInstance).SetValue(View(), Vector2.zero);
        await Practice(2, 4);
        Require(Port().Read().Tutorial.TrainingPage == TutorialMission.PageRating, "Rating lesson was lost.");
        Port().SubmitTutorialAcknowledge(9, 5);
        await Until(() => UnityEngine.Object.FindAnyObjectByType<ClientShellView>() == null, "return to the normal hub");
        return "Axe hit, rating lesson and return to the normal hub passed.";
    }

    private static void CheckProducer(int Identifier, ResourceKind Kind)
    {
        EntityManager Entities = Server().EntityManager;
        Entity Producer = Structure(Identifier);
        ProductionSource Source = Entities.GetComponentData<ProductionSource>(Producer);
        Require(Source.Kind == Kind && Source.CycleSeconds > 0 && Source.AmountPerCycle > 0,
            "Showcase must use the real production component.");
        float2 Position = Entities.GetComponentData<LocalTransform>(Producer).Position.xz;
        float Range = Singleton<GatheringTuning>().ProductionRange;
        using EntityQuery Nodes = Entities.CreateEntityQuery(typeof(ResourceNode), typeof(LocalTransform));
        using NativeArray<Entity> Candidates = Nodes.ToEntityArray(Allocator.Temp);
        bool bSourceInRange = false;
        foreach (Entity Candidate in Candidates)
        {
            ResourceNode Node = Entities.GetComponentData<ResourceNode>(Candidate);
            if (Node.Kind == Kind && Node.HasResources &&
                math.distance(Position, Entities.GetComponentData<LocalTransform>(Candidate).Position.xz) <= Range)
            {
                bSourceInRange = true;
            }
        }
        Require(bSourceInRange, "Showcase must have a matching production source within range.");
    }

    private static void Require(bool Condition, string Message)
    {
        if (!Condition)
        {
            throw new InvalidOperationException(Message);
        }
    }
}
