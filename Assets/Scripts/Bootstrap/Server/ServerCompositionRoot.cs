using System;
using System.Globalization;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using Unity.Scenes;
using Unity.Networking.Transport;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using VaticanDefendor.Content;
using VaticanDefendor.Backend;
using VaticanDefendor.Network;
using VaticanDefendor.Combat;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.Session;
using VaticanDefendor.Navigation;
using VaticanDefendor.Agents;
using VaticanDefendor.Waves;
using VaticanDefendor.Construction;
using VaticanDefendor.RunRules;
using VaticanDefendor.Gameplay;
using VaticanDefendor.MetaProgression;
using VaticanDefendor.Tutorial;

namespace VaticanDefendor.Server
{
    public static class ServerCompositionRoot
    {
        public static World Create(NetworkLaunchArguments launch, ContentRelease release, Action Restart = null,
            Action<RunOutcome> OnFinished = null)
        {
            GameplayConfiguration Configuration = release.GetGameplay();
            if (!release.TryGetDefaultHeroMovement(out HeroMovementSnapshot movement))
            {
                throw new InvalidOperationException("Selected ContentRelease has no default hero movement.");
            }
            if (release.ContentSchemaVersion != ContentRelease.CurrentContentSchemaVersion ||
                string.IsNullOrEmpty(release.HeroAttack.StableId) ||
                string.IsNullOrEmpty(release.CombatTarget.StableId) ||
                string.IsNullOrEmpty(release.RunEconomy.StableId) ||
                string.IsNullOrEmpty(release.EnemyAgent.StableId) ||
                string.IsNullOrEmpty(release.Navigation.StableId) ||
                string.IsNullOrEmpty(release.WaveSchedule.StableId) ||
                string.IsNullOrEmpty(release.ConstructionRules.StableId) ||
                string.IsNullOrEmpty(release.SawmillProduction.StableId) ||
                Configuration == null)
            {
                throw new InvalidOperationException("Selected ContentRelease lacks compiled Combat and RunEconomy definitions.");
            }

#if UNITY_SERVER || UNITY_EDITOR
            BackendServerGateway backendGateway = null;
#else
            if (!launch.DevelopmentIdentity)
            {
                throw new InvalidOperationException("Local sessions require a development identity.");
            }
#endif
            World world = ClientServerBootstrap.CreateServerWorld(
                $"Dedicated {(launch.DevelopmentIdentity ? launch.RunId : launch.ServerId)}");
            ServerRunLifetime lifetime = null;
            try
            {
                lifetime = new GameObject("Server run services").AddComponent<ServerRunLifetime>();
                lifetime.Initialize(world, Restart, launch.ShutdownRequestPath);
                EntityManager entities = world.EntityManager;
                launch.Motion.Apply(world);
                using (EntityQuery driverQuery = entities.CreateEntityQuery(ComponentType.ReadWrite<NetworkStreamDriver>()))
                {
                    RefRW<NetworkStreamDriver> driver = driverQuery.GetSingletonRW<NetworkStreamDriver>();
                    driver.ValueRW.RequireConnectionApproval = true;
                    if (!NetworkEndpoint.TryParse(launch.BindAddress, launch.Port, out NetworkEndpoint endpoint))
                    {
                        throw new InvalidOperationException("Invalid server bind endpoint.");
                    }
                    bool bListening;
                    if (Environment.GetEnvironmentVariable("VD_WEBSOCKET_ENABLED") == "1")
                    {
                        string WebBindAddress = Environment.GetEnvironmentVariable("VD_WEBSOCKET_BIND_ADDRESS") ?? "127.0.0.1";
                        if (!NetworkEndpoint.TryParse(WebBindAddress, launch.Port, out NetworkEndpoint WebEndpoint) ||
                            WebEndpoint == NetworkEndpoint.AnyIpv4.WithPort(launch.Port))
                        {
                            throw new InvalidOperationException("The internal WebSocket listener requires a specific bind address.");
                        }
                        bListening = true;
                        ref NetworkDriverStore Drivers = ref driver.ValueRW.DriverStore;
                        for (int DriverIndex = Drivers.FirstDriver; DriverIndex < Drivers.LastDriver; DriverIndex++)
                        {
                            NetworkEndpoint DriverEndpoint = endpoint;
                            if (DriverIndex == Drivers.LastDriver - 1)
                            {
                                DriverEndpoint = WebEndpoint;
                            }
                            ref NetworkDriver Driver = ref Drivers.GetDriverRW(DriverIndex);
                            if (Driver.Bind(DriverEndpoint) != 0 || Driver.Listen() != 0)
                            {
                                bListening = false;
                            }
                        }
                    }
                    else
                    {
                        bListening = driver.ValueRW.Listen(endpoint);
                    }
                    if (!bListening)
                    {
                        throw new InvalidOperationException($"Could not start the game listeners on port {launch.Port}.");
                    }
                }

                int campaignStage = launch.CampaignStage;
                int campaignSeed = launch.CampaignSeed;
#if UNITY_SERVER || UNITY_EDITOR
                ServerAssignment assignment = null;
                RunCheckpointData checkpoint = null;
                RunResultJournal resultJournal = null;
                if (!launch.DevelopmentIdentity)
                {
                    backendGateway = new BackendServerGateway(launch.BackendUrl, launch.ServerId, launch.ServerSecret,
                        launch.SecureTransport ? "dtls" : "udp-loopback", lifetime.StopToken);
                    resultJournal = new RunResultJournal(launch.ServerId);
                    resultJournal.RecoverBeforeReady(backendGateway, lifetime.StopToken);
                    assignment = backendGateway.TryRecover(release.ReleaseId, JoinProtocol.Version);
                    if (assignment != null)
                    {
                        checkpoint = JsonUtility.FromJson<RunCheckpointData>(assignment.snapshotJson);
                        if (checkpoint == null)
                        {
                            throw new InvalidOperationException("Backend recovery checkpoint is empty.");
                        }
                        checkpoint.Validate(assignment.runId, assignment.accountId, release.ReleaseId);
                        Debug.Log($"[Server] Recovering run={assignment.runId} from checkpoint tick={checkpoint.simulationTick}.");
                    }
                    else
                    {
                        backendGateway.Ready(release.ReleaseId, JoinProtocol.Version);
                        Debug.Log($"[Server] Listening on UDP {launch.Port}; waiting for backend assignment as {launch.ServerId}.");
                        assignment = backendGateway.WaitForAssignment(release.ReleaseId);
                    }
                }
                campaignStage = assignment?.campaignStage ?? campaignStage;
                campaignSeed = assignment?.campaignSeed ?? campaignSeed;
#endif
                if (campaignSeed > 0)
                {
                    Configuration = SharedGameplayInitialization.ConfigureMap(release, campaignSeed);
                }
                Entity importance = entities.CreateSingleton(new GhostDistanceData
                {
                    TileSize = new int3(launch.Motion.SnapshotTileMeters, 256, launch.Motion.SnapshotTileMeters),
                    TileCenter = int3.zero,
                    TileBorderWidth = new float3(2f, 0f, 2f)
                });
                entities.AddComponentData(importance, new GhostImportance
                {
                    BatchScaleImportanceFunction = GhostDistanceImportance.BatchScaleFunctionPointer,
                    GhostConnectionComponentType = ComponentType.ReadOnly<GhostConnectionPosition>(),
                    GhostImportanceDataType = ComponentType.ReadOnly<GhostDistanceData>(),
                    GhostImportancePerChunkDataType = ComponentType.ReadOnly<GhostDistancePartitionShared>()
                });
                VaticanDefendor.Maps.RiverMapAccess.Install(entities, Configuration.RiverMap);
                foreach (SubScene Scene in UnityEngine.Object.FindObjectsByType<SubScene>(FindObjectsSortMode.None))
                {
                    if (Scene.AutoLoadScene && Scene.SceneGUID.IsValid)
                    {
                        SceneSystem.LoadSceneAsync(world.Unmanaged, Scene.SceneGUID);
                    }
                }
                RunDisconnectPolicy disconnectPolicy = ReadDisconnectPolicy();
                Entity connectionState = entities.CreateEntity(typeof(RunDisconnectPolicy),
                    typeof(RunConnectionState));
                entities.SetComponentData(connectionState, disconnectPolicy);
                HeroAttackSnapshot attack = release.HeroAttack;
                CombatTargetSnapshot target = release.CombatTarget;
                RunEconomySnapshot economy = release.RunEconomy;
                CombatSession.CreateRun(entities, new CombatRunTuning
                {
                    Damage = attack.Damage,
                    IntervalSeconds = attack.IntervalSeconds,
                    RangeMeters = attack.WeaponRadiusMeters * attack.RangeScale,
                    HitPaddingMeters = attack.HitPaddingMeters,
                    StaminaCost = attack.StaminaCost,
                    HeroMaximumHealth = attack.HeroMaximumHealth,
                    MaximumStamina = attack.MaximumStamina,
                    StaminaRecoveryPerSecond = attack.StaminaRecoveryPerSecond,
                    TargetMaximumHealth = target.MaximumHealth,
                    TargetSpawnForwardMeters = target.SpawnForwardMeters
                });
                RunEconomySession.Create(entities, economy.InitialWood, economy.WoodPerKill,
                    economy.ExperiencePerKill);
                ChurchSnapshot church = release.Church;
                if (string.IsNullOrEmpty(church.StableId) || church.MaximumHealth <= 0f ||
                    church.InitialLevel < 1)
                    throw new InvalidOperationException("Selected release lacks a valid church.");
                Entity churchEntity = entities.CreateEntity(typeof(ChurchTag),
                    typeof(ChurchRunState), typeof(CombatHealth), typeof(LocalTransform));
                entities.AddBuffer<CombatProjectileState>(churchEntity);
                entities.AddBuffer<EnemySpawnMark>(churchEntity);
                entities.AddBuffer<ResourcePickup>(churchEntity);
                entities.AddBuffer<IronChest>(churchEntity);
                entities.SetComponentData(churchEntity, new ChurchRunState
                {
                    Level = church.InitialLevel
                });
                entities.SetComponentData(churchEntity, new CombatHealth
                {
                    Current = church.MaximumHealth, Maximum = church.MaximumHealth
                });
                RiverMapConfiguration Map = Configuration.RiverMap;
                entities.SetComponentData(churchEntity, LocalTransform.FromPosition(
                    VaticanDefendor.Maps.RiverMapAccess.Position(Map, new float2(Map.ChurchHorizontal, Map.ChurchVertical))));
                entities.CreateEntity(typeof(ServerTickMetricState));
                EnemyAgentSnapshot enemy = release.EnemyAgent;
                Entity agentTuning = entities.CreateEntity(typeof(EnemyAgentRunTuning));
                entities.SetComponentData(agentTuning, new EnemyAgentRunTuning
                {
                    SpeedMetersPerSecond = enemy.SpeedMetersPerSecond,
                    SpeedVariationMetersPerSecond = enemy.SpeedVariationMetersPerSecond,
                    FormationDistanceMeters = enemy.FormationDistanceMeters,
                    AttackDamage = enemy.AttackDamage,
                    AttackRadiusMeters = enemy.AttackRadiusMeters,
                    WindupSeconds = enemy.WindupSeconds,
                    RecoverySeconds = enemy.RecoverySeconds,
                    DespawnDelaySeconds = enemy.DespawnDelaySeconds
                });
                Entity attackLimit = entities.CreateEntity(typeof(EnemyCombatConcurrency));
                entities.SetComponentData(attackLimit, new EnemyCombatConcurrency
                {
                    MaximumSimultaneousWindups = enemy.MaximumSimultaneousWindups
                });
                NavigationSnapshot navigation = release.Navigation;
                NavigationObstacleDefinition[] obstacles = navigation.GetStaticObstacles();
                var obstacleData = new float3[obstacles.Length];
                for (int index = 0; index < obstacles.Length; index++)
                    obstacleData[index] = new float3(obstacles[index].XMeters,
                        obstacles[index].ZMeters, obstacles[index].RadiusMeters);
                world.GetOrCreateSystemManaged<NavigationFlowSystem>().Initialize(new NavigationGridConfig
                {
                    Width = navigation.WidthCells,
                    Height = navigation.HeightCells,
                    CellSizeMeters = navigation.CellSizeMeters,
                    FlowCellsPerTick = navigation.FlowCellsPerTick,
                    GoalRefreshSeconds = navigation.GoalRefreshSeconds,
                    GoalMoveThresholdMeters = navigation.GoalMoveThresholdMeters,
                    MaximumDynamicObstacles = navigation.MaximumDynamicObstacles
                }, obstacleData);
                ConstructionRulesSnapshot construction = release.ConstructionRules;
                ConstructionSession.Create(entities, new ConstructionRunRules
                {
                    GridWidth = 129,
                    GridHeight = 129,
                    CellSizeMeters = Map.WidthMeters / 128,
                    MaximumWallCells = construction.MaximumWallCellsPerCommand,
                    MinimumCommandIntervalSeconds = construction.MinimumCommandIntervalSeconds,
                    HeroClearanceMeters = construction.HeroClearanceMeters
                }, Array.Empty<ConstructionDefinitionRuntime>());
                SharedGameplayInitialization.Initialize(world, release, true, Configuration);
                if (launch.Tutorial && !launch.DevelopmentIdentity)
                {
                    throw new InvalidOperationException("The tutorial runs only in a local session.");
                }
                TutorialMissionConfiguration tutorial = null;
                if (launch.Tutorial)
                {
                    tutorial = TutorialSession.Load(Configuration.Enemies.Length);
                    TutorialSession.Create(entities, tutorial, Map);
                }
                else
                {
                    CreateWaves(entities, release.WaveSchedule, launch, Configuration, campaignStage);
                }
                Entity protocol = entities.CreateEntity(typeof(GameProtocolVersion));
                entities.SetComponentData(protocol, new GameProtocolVersion { Version = JoinProtocol.Version });
                if (launch.DevelopmentIdentity)
                {
                    WeaponInventory bundledWeapons = JsonUtility.FromJson<WeaponInventory>(Resources.Load<TextAsset>("DevelopmentWeapons").text);
                    if (tutorial != null)
                    {
                        bundledWeapons = TutorialSession.CreateLoadout(bundledWeapons, tutorial);
                    }
                    SharedGameplayInitialization.SetWeapons(entities, bundledWeapons);
                    Entity session = entities.CreateEntity(typeof(RunSession), typeof(DevelopmentIdentityGrant));
                    entities.SetComponentData(session, CreateSession(launch.RunId, launch.DevelopmentAccountId,
                        release.ReleaseId, movement, 0, string.Empty));
                    entities.AddComponent<RunLifecycle>(RunSimulationSession.Create(entities, launch.RunId, campaignSeed));
                    if (OnFinished != null)
                    {
                        world.GetExistingSystemManaged<RunTerminalSystem>().Finished += OnFinished;
                    }
                    entities.SetComponentData(session, new DevelopmentIdentityGrant
                    {
                        Ticket = new FixedString128Bytes(launch.DevelopmentTicket),
                        RunId = new FixedString64Bytes(launch.RunId),
                        AccountId = new FixedString64Bytes(launch.DevelopmentAccountId)
                    });
#if UNITY_SERVER || UNITY_EDITOR
                    lifetime.CreateService<BackendRunRetention>("Run retention")
                        .Initialize(world, session, connectionState, null, 0);
#endif
                    Debug.Log($"[Server] Listening on UDP {launch.Port}; run={launch.RunId}; content={release.ReleaseId}; development identity only.");
                }
#if UNITY_SERVER || UNITY_EDITOR
                else
                {
                    SharedGameplayInitialization.SetWeapons(entities, JsonUtility.FromJson<WeaponInventory>(assignment.weaponsJson));
                    movement = PrestigeRunBonuses.Read(assignment.prestigeJson).Apply(entities, movement);
                    Entity session = entities.CreateEntity(typeof(RunSession), typeof(BackendIdentityGrant));
                    entities.SetComponentData(session, CreateSession(assignment.runId, assignment.accountId,
                        release.ReleaseId, movement, assignment.profileVersion, assignment.displayName));
                    RunSession AssignedSession = entities.GetComponentData<RunSession>(session);
                    AssignedSession.ServerId = new FixedString64Bytes(launch.ServerId);
                    AssignedSession.RulesetId = new FixedString512Bytes(assignment.rulesetId);
                    entities.SetComponentData(session, AssignedSession);
                    Entity lifecycleEntity = RunSimulationSession.Create(entities, assignment.runId, campaignSeed);
                    entities.AddComponent<RunLifecycle>(lifecycleEntity);
                    entities.SetComponentData(session, new BackendIdentityGrant
                    {
                        ServerId = new FixedString64Bytes(launch.ServerId),
                        Secret = new FixedString128Bytes(launch.ServerSecret),
                        Generation = assignment.generation,
                        Active = 1
                    });
                    if (checkpoint != null)
                    {
                        RunActivityState activity = entities.GetComponentData<RunActivityState>(lifecycleEntity);
                        activity.Paused = 1;
                        entities.SetComponentData(lifecycleEntity, activity);
                        world.GetOrCreateSystemManaged<ServerCheckpointRestoreSystem>()
                            .Initialize(checkpoint, assignment.checkpointAgeSeconds, assignment.recoveryDisconnectedSeconds);
                    }
                    // The existing retention policy also bounds an assigned client that never arrives.
                    if (checkpoint == null)
                    {
                        RunConnectionState awaiting = entities.GetComponentData<RunConnectionState>(connectionState);
                        awaiting.HasDisconnected = 1;
                        awaiting.DisconnectedAtWorldSeconds = world.Time.ElapsedTime;
                        entities.SetComponentData(connectionState, awaiting);
                    }
                    backendGateway.Acknowledge(assignment);
                    lifetime.CreateService<BackendServerHeartbeat>("Backend server heartbeat").Initialize(world, session, backendGateway);
                    lifetime.CreateService<BackendRunCheckpoint>("Run checkpoint")
                        .Initialize(world, session, backendGateway, assignment.generation);
                    lifetime.CreateService<BackendRunResultDelivery>("Run result delivery").Initialize(world, lifecycleEntity,
                        session, backendGateway, resultJournal, assignment.generation);
                    lifetime.CreateService<BackendRunRetention>("Run retention")
                        .Initialize(world, session, connectionState, backendGateway,
                            assignment.generation);
                    backendGateway = null;
                    Debug.Log($"[Server] Backend assigned run={assignment.runId}, account={assignment.accountId}, profile version={assignment.profileVersion}.");
                }
#endif
                return world;
            }
            catch
            {
                if (lifetime != null) UnityEngine.Object.DestroyImmediate(lifetime.gameObject);
#if UNITY_SERVER || UNITY_EDITOR
                backendGateway?.Dispose();
#endif
                ScriptBehaviourUpdateOrder.RemoveWorldFromCurrentPlayerLoop(world);
                world.Dispose();
                throw;
            }
        }

        private static void CreateWaves(EntityManager entities, WaveScheduleSnapshot waves, NetworkLaunchArguments launch,
            GameplayConfiguration Configuration, int campaignStage)
        {
            var waveConfig = new WaveScheduleConfig
            {
                InitialDelaySeconds = waves.InitialDelaySeconds,
                InitialEnemyCount = waves.InitialEnemyCount,
                EnemiesAddedPerWave = waves.EnemiesAddedPerWave,
                SpawnIntervalSeconds = waves.SpawnIntervalSeconds,
                MaximumSpawnsPerTick = waves.MaximumSpawnsPerTick,
                WaveDelaySeconds = waves.WaveDelaySeconds,
                RemainingEnemiesBeforeNextWave = Configuration.RemainingEnemiesBeforeNextWave,
                MaximumSimultaneousEnemies = waves.MaximumSimultaneousEnemies,
                MaximumWaves = waves.MaximumWaves,
                SpawnRadiusMeters = waves.SpawnRadiusMeters
            };
            if (launch.LoadEnemyCount > 0)
            {
                waveConfig.InitialDelaySeconds = 0f;
                waveConfig.InitialEnemyCount = launch.LoadEnemyCount;
                waveConfig.EnemiesAddedPerWave = 0;
                waveConfig.SpawnIntervalSeconds = 0.001f;
                waveConfig.MaximumSpawnsPerTick = 16;
                waveConfig.MaximumSimultaneousEnemies = launch.LoadEnemyCount;
                waveConfig.MaximumWaves = 1;
                Debug.Log($"[LoadStand] Measurement profile {launch.LoadEnemyCount} enemies; normal wave values overridden only for this development process.");
            }
            else if (Configuration.ChurchMaximumLevel > 0)
            {
                Entity Goal = entities.CreateEntity();
                var churchGoal = new ChurchRunGoal { Level = Configuration.ChurchMaximumLevel };
                if (campaignStage > 0)
                {
                    int circle = InfernalCircles.Circle(campaignStage);
                    int difficulty = math.min(campaignStage - 1, 299);
                    waveConfig.InitialEnemyCount += difficulty / 5;
                    waveConfig.SpawnIntervalSeconds /= 1 + difficulty * 0.006f;
                    waveConfig.WaveDelaySeconds /= 1 + difficulty * 0.005f;
                    waveConfig.CampaignDifficulty = difficulty;
                    if (circle == InfernalCircles.CirclesPerCycle)
                    {
                        churchGoal.FinalAssault = 1;
                    }
                }
                entities.AddComponentData(Goal, churchGoal);
            }
            WaveSession.Create(entities, waveConfig);
        }

        private static RunSession CreateSession(string runId, string accountId, string releaseId,
            HeroMovementSnapshot movement, int profileVersion, string displayName)
        {
            return new RunSession
            {
                RunId = new FixedString64Bytes(runId),
                AccountId = new FixedString64Bytes(accountId),
                ProfileVersion = profileVersion,
                ProfileDisplayName = new FixedString128Bytes(displayName ?? string.Empty),
                ContentReleaseId = new FixedString128Bytes(releaseId),
                WalkSpeedMetersPerSecond = movement.WalkSpeedMetersPerSecond,
                RunSpeedMetersPerSecond = movement.RunSpeedMetersPerSecond,
                Connection = Entity.Null,
                Hero = Entity.Null,
                Occupied = 0
            };
        }

        private static RunDisconnectPolicy ReadDisconnectPolicy()
        {
            float grace = ReadSeconds("VD_SESSION_GRACE_SECONDS", 10f, 0f, 3600f);
            float retention = ReadSeconds("VD_SESSION_RETENTION_SECONDS", 300f, 1f, 86400f);
            if (retention <= grace)
                throw new InvalidOperationException("VD_SESSION_RETENTION_SECONDS must exceed grace seconds.");
            string afterGrace = Environment.GetEnvironmentVariable("VD_SESSION_AFTER_GRACE") ?? "pause";
            string onExpiry = Environment.GetEnvironmentVariable("VD_SESSION_ON_EXPIRY") ?? "abandon";
            if (afterGrace != "pause" && afterGrace != "continue")
                throw new InvalidOperationException("VD_SESSION_AFTER_GRACE must be pause or continue.");
            if (onExpiry != "abandon" && onExpiry != "continue")
                throw new InvalidOperationException("VD_SESSION_ON_EXPIRY must be abandon or continue.");
            return new RunDisconnectPolicy
            {
                GraceSeconds = grace,
                RetentionSeconds = retention,
                PauseAfterGrace = (byte)(afterGrace == "pause" ? 1 : 0),
                ContinueAfterExpiry = (byte)(onExpiry == "continue" ? 1 : 0)
            };
        }

        private static float ReadSeconds(string name, float fallback, float minimum, float maximum)
        {
            string raw = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(raw)) return fallback;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                !float.IsFinite(value) || value < minimum || value > maximum)
                throw new InvalidOperationException($"{name} must be a finite number in [{minimum}, {maximum}].");
            return value;
        }
    }
}
