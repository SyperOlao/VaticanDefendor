using System;
using System.Collections.Generic;
using System.Reflection;
using System.IO;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Networking.Transport.Utilities;
using Unity.Transforms;
using UnityEngine;
using VaticanDefendor;
using VaticanDefendor.Agents;
using VaticanDefendor.Client;
using VaticanDefendor.Combat;
using VaticanDefendor.Movement;
using VaticanDefendor.Network;

public static class CombatReplicationReview
{
    public static async Task<object> PreviewRegression()
    {
        World Server = (World)typeof(RiverNetworkPlayVerification).GetField("_server", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        World Client = World.DefaultGameObjectInjectionWorld;
        using EntityQuery HeroQuery = Server.EntityManager.CreateEntityQuery(typeof(HeroActionState), typeof(HeroMoveInput));
        Entity Hero = HeroQuery.GetSingletonEntity();
        HeroActionState Action = Server.EntityManager.GetComponentData<HeroActionState>(Hero);
        Action.AttackRemaining = 60;
        Server.EntityManager.SetComponentData(Hero, Action);
        using EntityQuery PrefabQuery = Server.EntityManager.CreateEntityQuery(typeof(TargetGhostPrefab));
        using EntityQuery TuningQuery = Server.EntityManager.CreateEntityQuery(typeof(CombatRunTuning));
        Entity Target = CombatSession.SpawnTarget(Server.EntityManager, PrefabQuery.GetSingleton<TargetGhostPrefab>().Value,
            TuningQuery.GetSingleton<CombatRunTuning>());
        try
        {
            Server.EntityManager.SetComponentData(Target, new PersistentTargetId { Value = 910999 });
            Server.EntityManager.SetComponentData(Target, new CombatTargetRole { AgentControlled = 1 });
            Server.EntityManager.SetComponentData(Target, new CombatHealth { Current = 10000, Maximum = 10000 });
            Server.EntityManager.SetComponentData(Target, new EnemyCombatTuning { Kind = 0, RecoverySeconds = 10 });
            Server.EntityManager.SetComponentData(Target, new EnemyAgentTuning());
            Server.EntityManager.SetComponentData(Target, LocalTransform.FromPosition(
                Server.EntityManager.GetComponentData<LocalTransform>(Hero).Position + new float3(0, 0, -4)));
            Entity ClientTarget = Entity.Null;
            double Deadline = Time.realtimeSinceStartupAsDouble + 5;
            while (Time.realtimeSinceStartupAsDouble < Deadline)
            {
                ClientTarget = FindTarget(Client.EntityManager, 910999);
                if (ClientTarget != Entity.Null && Client.EntityManager.HasComponent<CharacterVisualInstance>(ClientTarget))
                {
                    break;
                }
                await Task.Delay(20);
            }
            Entity Rig = Client.EntityManager.GetComponentData<CharacterVisualInstance>(ClientTarget).Root;
            using EntityQuery ClientHeroQuery = Client.EntityManager.CreateEntityQuery(typeof(HeroActionState), typeof(HeroMoveInput));
            using EntityQuery RequestQuery = Client.EntityManager.CreateEntityQuery(typeof(CombatImpactPreviewRequest));
            CombatImpactState InitialImpact = Client.EntityManager.GetComponentData<CombatImpactState>(ClientTarget);
            LocalTransform InitialTransform = Client.EntityManager.GetComponentData<LocalTransform>(ClientTarget);
            CombatImpactPreviewRequest Request = new CombatImpactPreviewRequest
            {
                Target = ClientTarget, Attacker = ClientHeroQuery.GetSingletonEntity(), AttackSequence = 1000000, Stage = CombatImpactPreviewStage.Movement,
                ImpulseSequence = InitialImpact.ImpulseSequence, Direction = new float2(1, 0), Push = 1.5f, Duration = 0.3f, Height = 0.25f
            };
            CharacterImpactPreviewSystem PreviewSystem = Client.GetExistingSystemManaged<CharacterImpactPreviewSystem>();
            RequestQuery.GetSingletonBuffer<CombatImpactPreviewRequest>().Add(Request);
            PreviewSystem.Update();
            CharacterImpactPreview First = Client.EntityManager.GetComponentData<CharacterImpactPreview>(Rig);
            RequestQuery.GetSingletonBuffer<CombatImpactPreviewRequest>().Add(Request);
            PreviewSystem.Update();
            CharacterImpactPreview Repeated = Client.EntityManager.GetComponentData<CharacterImpactPreview>(Rig);
            if (First.Active == 0 || math.length(Repeated.Impact.ChestVelocity.xz) > math.length(First.Impact.ChestVelocity.xz) + 1)
            {
                throw new InvalidOperationException("Repeated contact added a second presentation impulse.");
            }
            if (Client.EntityManager.GetComponentData<CombatImpactState>(ClientTarget).ImpulseSequence != InitialImpact.ImpulseSequence ||
                math.distance(Client.EntityManager.GetComponentData<LocalTransform>(ClientTarget).Position, InitialTransform.Position) > 0.0001f ||
                Client.EntityManager.GetComponentData<CombatHealth>(ClientTarget).Current != 10000)
            {
                throw new InvalidOperationException("Presentation preview mutated canonical ghost state.");
            }
            await Task.Delay(2000);
            CharacterImpactPreview Finished = Client.EntityManager.GetComponentData<CharacterImpactPreview>(Rig);
            CharacterVisualRoot Root = Client.EntityManager.GetComponentData<CharacterVisualRoot>(Rig);
            if (Finished.Active != 0 || Root.SkeletalBlend > 0.001f ||
                math.distance(Root.WorldMatrix.c3.xyz, Client.EntityManager.GetComponentData<LocalTransform>(ClientTarget).Position) > 0.05f)
            {
                throw new InvalidOperationException("Rejected impact did not reconcile to the canonical pose.");
            }
            return new { Passed = true, DuplicateSuppressed = true, CanonicalStateUnchanged = true, TimeoutReconciled = true };
        }
        finally
        {
            Server.EntityManager.DestroyEntity(Target);
        }
    }

    public static async Task<object> InterpolationProbe()
    {
        World Server = (World)typeof(RiverNetworkPlayVerification).GetField("_server", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        return await Measure(Server, World.DefaultGameObjectInjectionWorld, false, false);
    }

    public static async Task<object> ShieldProbe()
    {
        World Server = (World)typeof(RiverNetworkPlayVerification).GetField("_server", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        return await Measure(Server, World.DefaultGameObjectInjectionWorld, false, true, true);
    }

    public static object SerializerProbe()
    {
        foreach (Type Candidate in typeof(CombatImpactState).Assembly.GetTypes())
        {
            if (!Candidate.Name.EndsWith("CombatImpactStateGhostComponentSerializer"))
            {
                continue;
            }
            Type Snapshot = Candidate.GetNestedType("Snapshot", BindingFlags.Public | BindingFlags.NonPublic);
            object Before = Activator.CreateInstance(Snapshot);
            object After = Activator.CreateInstance(Snapshot);
            Snapshot.GetField("PelvisPosition_x").SetValue(Before, 1000);
            Snapshot.GetField("PelvisPosition_x").SetValue(After, 2000);
            Snapshot.GetField("PelvisVelocity_x").SetValue(Before, 3000);
            object[] Arguments = { default(GhostDeserializerState), default(CombatImpactState), 0.5f, 0.5f, Before, After };
            Candidate.GetMethod("CopyFromSnapshotGenerated", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, Arguments);
            CombatImpactState Result = (CombatImpactState)Arguments[1];
            return new { PelvisHorizontal = Result.PelvisPosition.x, VelocityHorizontal = Result.PelvisVelocity.x };
        }
        throw new InvalidOperationException("Combat impact serializer was not found.");
    }

    public static object StartDelayed()
    {
        RiverNetworkPlayVerification.Stop();
        string Profile = Path.GetFullPath("Temp/CombatReplicationSimulator.json");
        File.WriteAllText(Profile, JsonUtility.ToJson(new SimulatorUtility.Parameters
        {
            Mode = ApplyMode.AllPackets, MaxPacketCount = 1000, MaxPacketSize = 1400,
            PacketDelayMs = 100, PacketJitterMs = 15, PacketDropPercentage = 2
        }));
        INetworkStreamDriverConstructor OriginalConstructor = NetworkStreamReceiveSystem.DriverConstructor;
        try
        {
            Type Simulator = Type.GetType("VaticanDefendor.Bootstrap.DevelopmentNetworkSimulator, VaticanDefendor.Network.Bootstrap", true);
            NetworkStreamReceiveSystem.DriverConstructor = (INetworkStreamDriverConstructor)Simulator.GetMethod("Load").Invoke(null, new object[] { Profile });
            return RiverNetworkPlayVerification.Start();
        }
        finally
        {
            NetworkStreamReceiveSystem.DriverConstructor = OriginalConstructor;
        }
    }

    public static async Task<object> Run()
    {
        World Server = (World)typeof(RiverNetworkPlayVerification).GetField("_server", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        World Client = World.DefaultGameObjectInjectionWorld;
        using EntityQuery ReadyQuery = Client.EntityManager.CreateEntityQuery(typeof(NetworkStreamInGame));
        double ReadyDeadline = Time.realtimeSinceStartupAsDouble + 10;
        while (ReadyQuery.IsEmptyIgnoreFilter && Time.realtimeSinceStartupAsDouble < ReadyDeadline)
        {
            await Task.Delay(20);
        }
        using EntityQuery SettingsQuery = Client.EntityManager.CreateEntityQuery(typeof(NetworkMotionSettings));
        NetworkMotionSettings OriginalSettings = SettingsQuery.GetSingleton<NetworkMotionSettings>();
        var Results = new List<object>();
        try
        {
            Results.Add(await Measure(Server, Client, true, false));
            Results.Add(await Measure(Server, Client, false, false));
            Results.Add(await Measure(Server, Client, true, true));
            Results.Add(await Measure(Server, Client, false, true));
            Results.Add(await Measure(Server, Client, false, true, true));
            return new { Cases = Results, Transport = "Two worlds in one process; see measured RTT and configured driver" };
        }
        finally
        {
            SettingsQuery.SetSingleton(OriginalSettings);
        }
    }

    private static async Task<object> Measure(World Server, World Client, bool bPredicted, bool bDash, bool bShield = false)
    {
        EntityManager ServerEntities = Server.EntityManager;
        EntityManager ClientEntities = Client.EntityManager;
        using EntityQuery SettingsQuery = ClientEntities.CreateEntityQuery(typeof(NetworkMotionSettings));
        NetworkMotionSettings Settings = SettingsQuery.GetSingleton<NetworkMotionSettings>();
        Settings.MaximumPredictedEnemies = 0;
        if (bPredicted)
        {
            Settings.MaximumPredictedEnemies = 32;
            Settings.EnemyPredictionMaxRttMs = 1000;
        }
        SettingsQuery.SetSingleton(Settings);
        using EntityQuery HeroQuery = ServerEntities.CreateEntityQuery(typeof(HeroActionState), typeof(HeroMoveInput));
        Entity Hero = HeroQuery.GetSingletonEntity();
        HeroActionState Action = ServerEntities.GetComponentData<HeroActionState>(Hero);
        Action.AttackRemaining = 60;
        Action.Facing = new float2(0, -1);
        ServerEntities.SetComponentData(Hero, Action);
        ServerEntities.SetComponentData(Hero, new HeroCombatStamina { Current = 100, Maximum = 100 });
        using EntityQuery PrefabQuery = ServerEntities.CreateEntityQuery(typeof(TargetGhostPrefab));
        using EntityQuery TuningQuery = ServerEntities.CreateEntityQuery(typeof(CombatRunTuning));
        Entity Target = CombatSession.SpawnTarget(ServerEntities, PrefabQuery.GetSingleton<TargetGhostPrefab>().Value,
            TuningQuery.GetSingleton<CombatRunTuning>());
        int Identifier = 910001;
        if (bPredicted)
        {
            Identifier += 10;
        }
        if (bDash)
        {
            Identifier += 100;
        }
        if (bShield)
        {
            Identifier += 1000;
        }
        try
        {
            ServerEntities.SetComponentData(Target, new PersistentTargetId { Value = Identifier });
            ServerEntities.SetComponentData(Target, new CombatTargetRole { AgentControlled = 1 });
            ServerEntities.SetComponentData(Target, new CombatHealth { Current = 10000, Maximum = 10000 });
            ServerEntities.SetComponentData(Target, new EnemyCombatTuning { Kind = 0, RecoverySeconds = 10 });
            if (bShield)
            {
                ServerEntities.SetComponentData(Target, new EnemyCombatTuning
                {
                    Kind = EnemyCombatConfiguration.ShieldBearer, RecoverySeconds = 10, ShieldCosine = math.cos(math.radians(65))
                });
                ServerEntities.SetComponentData(Target, new EnemyCombatAttackState { Phase = 1, Remaining = 10, Direction = new float2(0, 1) });
            }
            ServerEntities.SetComponentData(Target, new EnemyAgentTuning());
            float3 TargetPosition = ServerEntities.GetComponentData<LocalTransform>(Hero).Position + new float3(0, 0, -3.8f);
            ServerEntities.SetComponentData(Target, LocalTransform.FromPosition(TargetPosition));
            Entity ClientTarget = Entity.Null;
            double Deadline = Time.realtimeSinceStartupAsDouble + 5;
            while (Time.realtimeSinceStartupAsDouble < Deadline)
            {
                ClientTarget = FindTarget(ClientEntities, Identifier);
                if (ClientTarget != Entity.Null && ClientEntities.HasComponent<PredictedGhost>(ClientTarget) == bPredicted &&
                    !ClientEntities.HasComponent<SwitchPredictionSmoothing>(ClientTarget))
                {
                    break;
                }
                await Task.Delay(10);
            }
            if (ClientTarget == Entity.Null || ClientEntities.HasComponent<PredictedGhost>(ClientTarget) != bPredicted)
            {
                throw new InvalidOperationException("Verification target did not reach the requested ghost mode.");
            }
            await Task.Delay(250);
            using EntityQuery ClientHeroQuery = ClientEntities.CreateEntityQuery(typeof(HeroActionState), typeof(HeroMoveInput));
            Entity ClientHero = ClientHeroQuery.GetSingletonEntity();
            double Started = Time.realtimeSinceStartupAsDouble;
            if (bDash)
            {
                using EntityQuery IntentQuery = ClientEntities.CreateEntityQuery(typeof(ClientMoveIntent));
                ClientMoveIntent Intent = IntentQuery.GetSingleton<ClientMoveIntent>();
                Intent.PendingDash = 1;
                IntentQuery.SetSingleton(Intent);
            }
            else
            {
                CombatDamage.Hit(ServerEntities, Target, 1, new float2(0, -1), 1.5f, 0.3f, 0.25f, true, null);
            }
            double ClientDash = -1;
            double ServerHit = -1;
            double ClientHit = -1;
            double FirstPreview = -1;
            string FirstPreviewStage = null;
            int PreviewSamples = 0;
            int Samples = 0;
            int PositionChanges = 0;
            int FrozenAirborneSamples = 0;
            float3 PreviousPelvis = default;
            float MaximumClientVelocity = 0;
            float MaximumBackwardVisualStep = 0;
            float3 PreviousVisualPosition = TargetPosition;
            bool bHadVisual = false;
            var Timeline = new List<object>();
            int PreviousFrame = -1;
            while (Time.realtimeSinceStartupAsDouble - Started < 1.3)
            {
                await Task.Delay(1);
                if (PreviousFrame == Time.frameCount)
                {
                    continue;
                }
                PreviousFrame = Time.frameCount;
                double Elapsed = (Time.realtimeSinceStartupAsDouble - Started) * 1000;
                HeroActionState ClientAction = ClientEntities.GetComponentData<HeroActionState>(ClientHero);
                CombatImpactState ServerImpact = ServerEntities.GetComponentData<CombatImpactState>(Target);
                CombatImpactState ClientImpact = ClientEntities.GetComponentData<CombatImpactState>(ClientTarget);
                if (ClientEntities.HasComponent<CharacterVisualInstance>(ClientTarget))
                {
                    Entity Rig = ClientEntities.GetComponentData<CharacterVisualInstance>(ClientTarget).Root;
                    CharacterImpactPreview Preview = ClientEntities.GetComponentData<CharacterImpactPreview>(Rig);
                    float3 VisualPosition = ClientEntities.GetComponentData<CharacterVisualRoot>(Rig).WorldMatrix.c3.xyz;
                    if (bHadVisual && FirstPreview >= 0)
                    {
                        MaximumBackwardVisualStep = math.max(MaximumBackwardVisualStep,
                            math.dot(PreviousVisualPosition.xz - VisualPosition.xz, new float2(0, -1)));
                    }
                    PreviousVisualPosition = VisualPosition;
                    bHadVisual = true;
                    if (Preview.Active != 0 && (!bDash || Preview.Stage == CombatImpactPreviewStage.Movement))
                    {
                        PreviewSamples++;
                        if (FirstPreview < 0)
                        {
                            FirstPreview = Elapsed;
                            FirstPreviewStage = Preview.Stage.ToString();
                        }
                    }
                }
                if (ClientDash < 0 && ClientAction.MotionKind == 1)
                {
                    ClientDash = Elapsed;
                }
                if (ServerHit < 0 && ServerImpact.SkeletalFlight != 0)
                {
                    ServerHit = Elapsed;
                }
                if (ClientHit < 0 && ClientImpact.SkeletalFlight != 0)
                {
                    ClientHit = Elapsed;
                }
                if (ClientImpact.SkeletalFlight != 0)
                {
                    Samples++;
                    MaximumClientVelocity = math.max(MaximumClientVelocity, math.length(ClientImpact.PelvisVelocity));
                    if (math.distance(PreviousPelvis, ClientImpact.PelvisPosition) > 0.0001f)
                    {
                        PositionChanges++;
                        Timeline.Add(new { Milliseconds = Math.Round(Elapsed, 1), ServerPelvis = ServerImpact.PelvisPosition.ToString(), ClientPelvis = ClientImpact.PelvisPosition.ToString(),
                            ServerVelocity = ServerImpact.PelvisVelocity.ToString(), ClientVelocity = ClientImpact.PelvisVelocity.ToString(),
                            PredictedNow = ClientEntities.HasComponent<PredictedGhost>(ClientTarget),
                            SimulateEnabled = ClientEntities.HasComponent<Simulate>(ClientTarget) && ClientEntities.IsComponentEnabled<Simulate>(ClientTarget) });
                    }
                    else
                    {
                        FrozenAirborneSamples++;
                    }
                    PreviousPelvis = ClientImpact.PelvisPosition;
                }
            }
            using EntityQuery Acknowledgements = ClientEntities.CreateEntityQuery(typeof(NetworkSnapshotAck), typeof(NetworkStreamInGame));
            float RoundTripMilliseconds = Acknowledgements.GetSingleton<NetworkSnapshotAck>().EstimatedRTT;
            bool bCompleted = ClientHit >= 0 && ServerHit >= 0 && (!bDash || ClientDash >= 0);
            CombatHealth ServerHealth = ServerEntities.GetComponentData<CombatHealth>(Target);
            if (bShield)
            {
                bCompleted = ClientDash >= 0 && FirstPreview < 0 && ServerHit < 0 && ClientHit < 0 &&
                    ServerHealth.Current == 10000 && ServerHealth.BlockSequence > 0;
            }
            return new { Completed = bCompleted, Predicted = bPredicted, Dash = bDash, Shield = bShield, RoundTripMilliseconds,
                ServerBlockSequence = ServerHealth.BlockSequence,
                FirstPreviewMilliseconds = Math.Round(FirstPreview, 1), FirstPreviewStage, PreviewSamples, ClientDashMilliseconds = Math.Round(ClientDash, 1),
                ServerHitMilliseconds = Math.Round(ServerHit, 1), ClientHitMilliseconds = Math.Round(ClientHit, 1),
                ConfirmationDelayMilliseconds = Math.Round(ClientHit - ServerHit, 1), Samples, PositionChanges,
                FrozenAirborneSamples, MaximumClientVelocity, MaximumBackwardVisualStep, Timeline,
                ServerHeroPosition = ServerEntities.GetComponentData<LocalTransform>(Hero).Position.ToString(),
                ServerTargetPosition = ServerEntities.GetComponentData<LocalTransform>(Target).Position.ToString(),
                ClientHeroPosition = ClientEntities.GetComponentData<LocalTransform>(ClientHero).Position.ToString() };
        }
        finally
        {
            ServerEntities.DestroyEntity(Target);
            await Task.Delay(250);
        }
    }

    private static Entity FindTarget(EntityManager Entities, int Identifier)
    {
        using EntityQuery Query = Entities.CreateEntityQuery(typeof(PersistentTargetId), typeof(CombatImpactState));
        using NativeArray<Entity> Targets = Query.ToEntityArray(Allocator.Temp);
        foreach (Entity Target in Targets)
        {
            if (Entities.GetComponentData<PersistentTargetId>(Target).Value == Identifier)
            {
                return Target;
            }
        }
        return Entity.Null;
    }
}
