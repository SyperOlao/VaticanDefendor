#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Networking.Transport;
using Unity.Transforms;
using Unity.Scenes;
using UnityEngine;
using VaticanDefendor.Client;
using VaticanDefendor.Network;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.Production;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.RunRules;
using VaticanDefendor.Backend;
using VaticanDefendor.Gameplay;
using VaticanDefendor.Tutorial;

namespace VaticanDefendor.Client.Shell
{
    public sealed class NetcodeClientSessionPort : IClientSessionPort, IClientGameplayPort
    {
        private readonly World _world;
        private readonly EntityQuery _stateQuery;
        private readonly EntityQuery _heroQuery;
        private readonly EntityQuery _connectionQuery;
        private readonly EntityQuery _driverQuery;
        private readonly EntityQuery _constructionQuery;
        private readonly EntityQuery _constructionTuningQuery;
        private readonly EntityQuery _structureQuery;
        private readonly EntityQuery _enemyQuery;
        private readonly List<Vector3> _enemyPositions = new();
        private readonly EntityQuery _runStatusQuery;
        private readonly EntityQuery _reconnectQuery;
        private readonly EntityQuery _tutorialQuery;
        private readonly EntityQuery _requiredScenesQuery;
        private readonly float _comboIdleSeconds;
        private readonly float _initialWaveDelaySeconds;
        private bool _disposed;
        private CancellationTokenSource _renewalStop;
        private Task<string> _renewal;
        private Task _renewalCleanup;
        private int _lastReadFrame = -1;
        private ClientSessionSnapshot _cachedSnapshot;
        private ClientWeaponSnapshot[] _equippedWeapons = Array.Empty<ClientWeaponSnapshot>();
        private ClientConstructionOfferModel[] _offers = Array.Empty<ClientConstructionOfferModel>();
        private ClientStructureSnapshot[] _structures = Array.Empty<ClientStructureSnapshot>();
        private bool _restorationCompleted;
        private bool _backendResult;
        private float _nextResultPoll;
        private bool _waitingForScenes;

        public NetcodeClientSessionPort(World world)
        {
            if (world == null || !world.IsCreated || (world.Flags & WorldFlags.GameClient) == 0)
            {
                throw new ArgumentException("A live client World is required.", nameof(world));
            }

            _world = world;
            EntityManager entities = world.EntityManager;
            _requiredScenesQuery = entities.CreateEntityQuery(typeof(ClientRequiredScene));
            using (EntityQuery settings = entities.CreateEntityQuery(typeof(RunGameplayConfiguration)))
            {
                var configuration = entities.GetComponentObject<RunGameplayConfiguration>(settings.GetSingletonEntity());
                _comboIdleSeconds = configuration.Configuration.Combat.ComboIdleSeconds;
                _initialWaveDelaySeconds = configuration.InitialWaveDelaySeconds;
            }
            _stateQuery = entities.CreateEntityQuery(
                ComponentType.ReadWrite<ClientJoinConfiguration>(),
                ComponentType.ReadWrite<ClientConnectionStatus>(),
                ComponentType.ReadWrite<ClientMoveIntent>(),
                ComponentType.ReadOnly<ClientConnectionTarget>());
            _heroQuery = entities.CreateEntityQuery(
                ComponentType.ReadOnly<GhostOwnerIsLocal>(),
                ComponentType.ReadOnly<LocalTransform>());
            _connectionQuery = entities.CreateEntityQuery(ComponentType.ReadOnly<NetworkStreamConnection>());
            _driverQuery = entities.CreateEntityQuery(ComponentType.ReadWrite<NetworkStreamDriver>());
            _constructionQuery = entities.CreateEntityQuery(
                ComponentType.ReadWrite<ClientConstructionState>(),
                ComponentType.ReadWrite<ClientConstructionOffer>());
            _constructionTuningQuery = entities.CreateEntityQuery(ComponentType.ReadOnly<ConstructionEconomyTuning>());
            _enemyQuery = entities.CreateEntityQuery(
                ComponentType.ReadOnly<EnemyCombatAttackState>(),
                ComponentType.ReadOnly<CombatHealth>(),
                ComponentType.ReadOnly<LocalTransform>());
            _structureQuery = entities.CreateEntityQuery(
                ComponentType.ReadOnly<StructureInstance>(),
                ComponentType.ReadOnly<ProductionSource>(),
                ComponentType.ReadOnly<LocalTransform>());
            _runStatusQuery = entities.CreateEntityQuery(ComponentType.ReadWrite<ClientRunStatus>());
            _reconnectQuery = entities.CreateEntityQuery(ComponentType.ReadOnly<ClientBackendReconnect>());
            _tutorialQuery = entities.CreateEntityQuery(ComponentType.ReadOnly<ClientTutorialStatus>());
            _backendResult = _runStatusQuery.GetSingleton<ClientRunStatus>().BackendResult != 0;
            _restorationCompleted = _backendResult;
            if (_stateQuery.IsEmptyIgnoreFilter || _driverQuery.IsEmptyIgnoreFilter)
            {
                throw new InvalidOperationException("Client World is missing shell state or transport driver.");
            }
        }

        public ClientSessionSnapshot Read()
        {
            FinishRenewal();
            if (!_disposed && _world.IsCreated && _backendResult && _renewal == null &&
                Time.realtimeSinceStartup >= _nextResultPoll &&
                _stateQuery.GetSingleton<ClientConnectionStatus>().Phase == ClientConnectionPhase.InGame &&
                _runStatusQuery.GetSingleton<ClientRunStatus>().Phase != RunPhase.Completed)
            {
                _nextResultPoll = Time.realtimeSinceStartup + 5f;
                Connect(out _);
            }
            if (!_disposed && _world.IsCreated && _lastReadFrame == Time.frameCount)
                return _cachedSnapshot;
            if (_disposed || !_world.IsCreated)
            {
                return new ClientSessionSnapshot(ClientConnectionPhase.Error, "Client World has stopped.",
                    string.Empty, string.Empty, false, Vector3.zero, false);
            }

            ClientJoinConfiguration config = _stateQuery.GetSingleton<ClientJoinConfiguration>();
            if (_waitingForScenes && !StartTransportConnect(out string ConnectionError))
            {
                _waitingForScenes = false;
                SetConnectionStatus(ClientConnectionPhase.Error, ConnectionError);
            }
            ClientConnectionStatus status = _stateQuery.GetSingleton<ClientConnectionStatus>();
            bool hasHero = !_heroQuery.IsEmpty;
            Vector3 position = Vector3.zero;
            CombatHealth heroHealth = default;
            RunEconomyView economyView = default;
            if (hasHero)
            {
                // GhostOwnerIsLocal is enableable; singleton APIs reject such
                // queries in Editor. Materialize only the enabled local owners.
                using NativeArray<Entity> heroes = _heroQuery.ToEntityArray(Allocator.Temp);
                Entity hero = heroes[0];
                position = _world.EntityManager.GetComponentData<LocalTransform>(hero).Position;
                heroHealth = _world.EntityManager.GetComponentData<CombatHealth>(hero);
                if (_world.EntityManager.HasComponent<RunEconomyView>(hero))
                    economyView = _world.EntityManager.GetComponentData<RunEconomyView>(hero);
            }

            bool canConnect = _connectionQuery.IsEmptyIgnoreFilter && status.Rejection != JoinRejectionCode.SessionExpired;
            var combat = new ClientCombatSnapshot(heroHealth.Current, heroHealth.Maximum, heroHealth.Dead != 0,
                economyView.Experience, economyView.Kills);
            ClientConstructionState constructionState = _constructionQuery.GetSingleton<ClientConstructionState>();
            DynamicBuffer<ClientConstructionOffer> offersBuffer =
                _world.EntityManager.GetBuffer<ClientConstructionOffer>(
                    _constructionQuery.GetSingletonEntity());
            if (_offers.Length != offersBuffer.Length)
            {
                _offers = new ClientConstructionOfferModel[offersBuffer.Length];
                for (int index = 0; index < offersBuffer.Length; index++)
                {
                ConstructionOfferRpc offer = offersBuffer[index].Value;
                _offers[index] = new ClientConstructionOfferModel(offer.DefinitionId.ToString(),
                    offer.Kind, offer.WoodPrice, offer.HalfExtentMeters, offer.GridWidth,
                    offer.GridHeight, offer.CellSizeMeters, offer.MaximumWallCells,
                    offer.ProductionAmountPerCycle, offer.ProductionCycleSeconds,
                    offer.PickupOffsetZMeters, offer.StonePrice, offer.IronPrice);
            }
            }
            ClientRunStatus runStatus = _runStatusQuery.GetSingleton<ClientRunStatus>();
            using (NativeArray<Entity> entities = _structureQuery.ToEntityArray(Allocator.Temp))
            {
                if (_structures.Length != entities.Length)
                {
                    _structures = new ClientStructureSnapshot[entities.Length];
                }
                int StructureIndex = 0;
                foreach (Entity entity in entities)
                {
                    StructureInstance structure = _world.EntityManager.GetComponentData<StructureInstance>(entity);
                    CombatHealth StructureHealth = _world.EntityManager.GetComponentData<CombatHealth>(entity);
                    Vector3 place = _world.EntityManager.GetComponentData<LocalTransform>(entity).Position;
                    ResourceNode Deposit = default;
                    if (structure.Kind == StructureKind.ResourceDeposit)
                    {
                        Deposit = _world.EntityManager.GetComponentData<ResourceNode>(entity);
                    }
                    _structures[StructureIndex++] = new ClientStructureSnapshot(structure.StructureId,
                        structure.Kind, place, StructureHealth.Current, StructureHealth.Maximum, structure.HalfExtent,
                        structure.Level, structure.RotationRadians, structure.UpgradeSecondsRemaining, Deposit.Infinite != 0, Deposit.Kind,
                        StructureActionRules.CanInteract(structure.Kind), StructureActionRules.CanUpgrade(structure.Kind),
                        structure.UpgradeDurationSeconds, StructureHealth.HitSequence,
                        _world.EntityManager.GetComponentData<StructureCombatState>(entity).Branch);
                    if (structure.Kind == StructureKind.Church)
                    {
                        runStatus.ChurchHealth = StructureHealth.Current;
                        runStatus.ChurchMaximumHealth = StructureHealth.Maximum;
                        runStatus.ChurchPosition = place;
                    }
                }
            }
            ClientTutorialSnapshot tutorial = default;
            if (!_tutorialQuery.IsEmptyIgnoreFilter)
            {
                ClientTutorialStatus state = _tutorialQuery.GetSingleton<ClientTutorialStatus>();
                tutorial = new ClientTutorialSnapshot(state.Chapter, state.Step, state.Progress, state.Goal,
                    state.Completed != 0, state.Failed != 0, state.ShowMarker != 0, state.ShowGather != 0,
                    state.PaletteKind, state.ShowArtillery != 0, state.ActionMask, state.ShowWheel != 0,
                    state.TrainingPage, state.AwaitAcknowledge != 0, state.MoveHint, state.Approach != 0, state.FocusFirstId, state.FocusCount,
                    new Vector2(state.Marker.x, state.Marker.y));
            }
            ClientStructureActions Actions = default;
            if (hasHero && heroHealth.Current > 0 && runStatus.Paused == 0 && runStatus.Phase == RunPhase.Active)
            {
                Actions = ReadStructureActions(new float2(position.x, position.z), tutorial);
            }
            var construction = new ClientConstructionSnapshot(_offers, _structures,
                economyView.Wood, constructionState.LastResultOperationId,
                constructionState.LastOutcome, constructionState.LastBuiltCount, Actions);
            bool restoring = !_restorationCompleted && status.Phase == ClientConnectionPhase.InGame &&
                (runStatus.SyncReady == 0 || !hasHero || _structures.Length < runStatus.ExpectedStructures);
            if (!restoring && status.Phase == ClientConnectionPhase.InGame)
            {
                _restorationCompleted = true;
            }
            _cachedSnapshot = new ClientSessionSnapshot(
                restoring ? ClientConnectionPhase.Connecting : status.Phase,
                restoring ? "Восстановление состояния забега" : status.Message.ToString(),
                config.RunId.ToString(), config.ContentReleaseId.ToString(),
                hasHero, position, canConnect, config.ProfileDisplayName.ToString(),
                config.ProfileVersion, combat, construction,
                new ClientRunSnapshot(runStatus.Phase, runStatus.Outcome, runStatus.Revision, runStatus.ConfirmedPermanentReward,
                    runStatus.ChurchHealth, runStatus.ChurchMaximumHealth, runStatus.ChurchPosition, runStatus.Paused,
                    runStatus.BackendResult, runStatus.SimulationSeconds, runStatus.SimulationTick, !_reconnectQuery.IsEmptyIgnoreFilter), tutorial);
            _lastReadFrame = Time.frameCount;
            return _cachedSnapshot;
        }

        private ClientStructureActions ReadStructureActions(float2 Hero, ClientTutorialSnapshot Tutorial)
        {
            if (Tutorial.Active && (Tutorial.ActionMask == 0 || Tutorial.FocusCount == 0))
            {
                return default;
            }
            ConstructionEconomyTuning Tuning = _constructionTuningQuery.GetSingleton<ConstructionEconomyTuning>();
            ClientStructureSnapshot Selected = default;
            float BestDistance = float.PositiveInfinity;
            foreach (ClientStructureSnapshot Structure in _structures)
            {
                if (Structure.StructureId == 0 || Structure.Health <= 0 || !Structure.bCanInteract)
                {
                    continue;
                }
                if (Tutorial.Active && (Structure.StructureId < Tutorial.FocusFirstId ||
                    Structure.StructureId >= Tutorial.FocusFirstId + Tutorial.FocusCount))
                {
                    continue;
                }
                var Position = new float2(Structure.Position.x, Structure.Position.z);
                if (!StructureActionRules.InInteractionRange(Hero, Position, Structure.HalfExtent, Tuning))
                {
                    continue;
                }
                float Distance = math.length(Position - Hero) - Structure.HalfExtent;
                if (Distance < BestDistance || Distance == BestDistance && Structure.StructureId < Selected.StructureId)
                {
                    BestDistance = Distance;
                    Selected = Structure;
                }
            }
            if (Selected.StructureId == 0)
            {
                return default;
            }
            int Level = Selected.Level;
            int UpgradeLevel = Level + 1;
            float WallSectionLength = 0;
            ResourceAmounts UpgradeCost = default;
            if (Selected.Kind != StructureKind.Wall)
            {
                UpgradeCost = StructureActionRules.Cost(ConstructionOperation.Upgrade, Selected.Kind, Tuning);
            }
            if (Selected.Kind == StructureKind.Wall)
            {
                var Walls = new List<WallSectionSegment>();
                foreach (ClientStructureSnapshot Structure in _structures)
                {
                    if (Structure.Kind != StructureKind.Wall || Structure.Health <= 0)
                    {
                        continue;
                    }
                    Walls.Add(new WallSectionSegment
                    {
                        StructureId = Structure.StructureId,
                        Position = new float2(Structure.Position.x, Structure.Position.z),
                        RotationRadians = Structure.RotationRadians,
                        HalfExtent = Structure.HalfExtent,
                        Level = Structure.Level
                    });
                }
                List<WallSectionSegment> Section = WallSection.Find(Walls, Selected.StructureId);
                Level = WallSection.MinimumLevel(Section);
                UpgradeLevel = WallSection.UpgradeLevel(Section, Tuning.MaximumLevel);
                float UpgradeLength = 0;
                foreach (WallSectionSegment Segment in Section)
                {
                    WallSectionLength += Segment.Length;
                    UpgradeLength += Segment.Length * math.max(0, UpgradeLevel - Segment.Level);
                }
                UpgradeCost = WallSection.Cost(Tuning.FortificationCost, UpgradeLength, Selected.HalfExtent * 2);
            }
            bool bCanUpgrade = Selected.bSupportsUpgrades &&
                Level < StructureActionRules.MaximumLevel(Selected.Kind, Tuning) && Selected.UpgradeSecondsRemaining == 0;
            return new ClientStructureActions(Selected, bCanUpgrade,
                UpgradeCost,
                StructureActionRules.Cost(ConstructionOperation.ForgeWeapon, Selected.Kind, Tuning),
                StructureActionRules.Cost(ConstructionOperation.ForgeHealth, Selected.Kind, Tuning), WallSectionLength, UpgradeLevel, Level,
                StructureActionRules.ChooseTowerBranch(Selected.Kind, Level, Tuning));
        }

        public ClientGameplaySnapshot ReadGameplay()
        {
            if (_disposed || !_world.IsCreated || _heroQuery.IsEmpty)
            {
                return default;
            }
            EntityManager Entities = _world.EntityManager;
            using NativeArray<Entity> Heroes = _heroQuery.ToEntityArray(Allocator.Temp);
            Entity Hero = Heroes[0];
            if (!Entities.HasComponent<HeroActionState>(Hero))
            {
                return default;
            }
            RunEconomyView Resources = Entities.GetComponentData<RunEconomyView>(Hero);
            HeroCombatStamina Stamina = Entities.GetComponentData<HeroCombatStamina>(Hero);
            HeroActionState Action = Entities.GetComponentData<HeroActionState>(Hero);
            DynamicBuffer<EquippedWeapon> Weapons = Entities.GetBuffer<EquippedWeapon>(Hero);
            if (_equippedWeapons.Length != Weapons.Length)
            {
                _equippedWeapons = new ClientWeaponSnapshot[Weapons.Length];
            }
            for (int Index = 0; Index < Weapons.Length; Index++)
            {
                EquippedWeapon Weapon = Weapons[Index];
                _equippedWeapons[Index] = new ClientWeaponSnapshot(Weapon.ModelIndex, Weapon.Level, Weapon.Rarity);
            }
            float3 Position = Entities.GetComponentData<LocalTransform>(Hero).Position;
            using EntityQuery TuningQuery = Entities.CreateEntityQuery(typeof(GatheringTuning));
            GatheringTuning Tuning = TuningQuery.GetSingleton<GatheringTuning>();
            bool bNearGatheringSource = false;
            float GatheringRangeSquared = Tuning.Range * Tuning.Range;
            using NativeArray<Entity> Structures = _structureQuery.ToEntityArray(Allocator.Temp);
            foreach (Entity Structure in Structures)
            {
                ResourceNode Node = Entities.GetComponentData<ResourceNode>(Structure);
                if (Node.Kind == ResourceKind.None || !Node.HasResources ||
                    Entities.GetComponentData<StructureInstance>(Structure).Kind != StructureKind.ResourceDeposit ||
                    Entities.GetComponentData<CombatHealth>(Structure).Dead != 0)
                {
                    continue;
                }
                if (math.distancesq(Position.xz, Entities.GetComponentData<LocalTransform>(Structure).Position.xz) <= GatheringRangeSquared)
                {
                    bNearGatheringSource = true;
                    break;
                }
            }
            using EntityQuery ActionTuningQuery = Entities.CreateEntityQuery(typeof(HeroActionTuning));
            _enemyPositions.Clear();
            using NativeArray<Entity> Enemies = _enemyQuery.ToEntityArray(Allocator.Temp);
            foreach (Entity Enemy in Enemies)
            {
                if (Entities.GetComponentData<CombatHealth>(Enemy).Dead == 0)
                {
                    _enemyPositions.Add(Entities.GetComponentData<LocalTransform>(Enemy).Position);
                }
            }
            var ActionSnapshot = new ClientActionSnapshot(Action.ActiveSlot, Action.SpecialRemaining,
                Action.Combo, Action.ComboRequired, Action.ComboIdle, Action.ChargeProgress, Action.Shield, Action.CameraImpactRemaining);
            return new ClientGameplaySnapshot(new ResourceAmounts(Resources.Wood, Resources.Stone, Resources.Iron),
                ActionSnapshot, _equippedWeapons, bNearGatheringSource, ActionTuningQuery.GetSingleton<HeroActionTuning>().ChargeSeconds,
                Resources.WaveNumber, Resources.WavePhase, Resources.WaveCountdown, Stamina.Current, Stamina.Maximum,
                Entities.GetComponentData<CombatImpactState>(Hero).FlashRemaining, _comboIdleSeconds, _initialWaveDelaySeconds, _enemyPositions);
        }

        public bool Connect(out string error)
        {
            error = null;
            if (_disposed || !_world.IsCreated)
            {
                error = "Client World has stopped.";
                return false;
            }

            if (_stateQuery.GetSingleton<ClientConnectionStatus>().Rejection == JoinRejectionCode.SessionExpired)
            {
                error = "SessionExpired";
                return false;
            }
            if (!_connectionQuery.IsEmptyIgnoreFilter)
            {
                error = "The previous connection is still closing. Try again shortly.";
                return false;
            }
            if (_renewal != null)
            {
                error = "Reconnect is already in progress.";
                return false;
            }
            if (!_reconnectQuery.IsEmptyIgnoreFilter)
            {
                ClientBackendReconnect auth = _reconnectQuery.GetSingleton<ClientBackendReconnect>();
                ClientJoinConfiguration config = _stateQuery.GetSingleton<ClientJoinConfiguration>();
                _renewalStop = new CancellationTokenSource();
                using EntityQuery accountQuery = _world.EntityManager.CreateEntityQuery(typeof(ClientAccountConnection));
                if (!accountQuery.IsEmptyIgnoreFilter)
                {
                    var account = _world.EntityManager.GetComponentObject<ClientAccountConnection>(accountQuery.GetSingletonEntity());
                    _renewal = BackendClientGateway.RenewRawAsync(auth.BackendUrl.ToString(),
                        auth.GuestToken.ToString(), config.RunId.ToString(), _renewalStop.Token, account.Account);
                }
                else
                {
                    _renewal = BackendClientGateway.RenewRawAsync(auth.BackendUrl.ToString(),
                        auth.GuestToken.ToString(), config.RunId.ToString(), _renewalStop.Token);
                }
                if (!_backendResult || _stateQuery.GetSingleton<ClientConnectionStatus>().Phase != ClientConnectionPhase.InGame) SetConnectionStatus(ClientConnectionPhase.Connecting, "Получение права на возврат");
                return true;
            }
            return StartTransportConnect(out error);
        }

        private void FinishRenewal()
        {
            if (_disposed || !_world.IsCreated || _renewal == null || !_renewal.IsCompleted) return;
            try
            {
                if (_stateQuery.GetSingleton<ClientConnectionStatus>().Phase ==
                    ClientConnectionPhase.Idle)
                {
                    _renewal.GetAwaiter().GetResult();
                    return;
                }
                BackendAssignment assignment = JsonUtility.FromJson<BackendAssignment>(
                    _renewal.GetAwaiter().GetResult());
                ClientBackendReconnect auth = _reconnectQuery.GetSingleton<ClientBackendReconnect>();
                ClientJoinConfiguration config = _stateQuery.GetSingleton<ClientJoinConfiguration>();
                if (assignment != null && assignment.status == "completed")
                {
                    ClientBackendResult.Apply(_world.EntityManager, assignment, config.RunId.ToString());
                    _backendResult = true;
                    _restorationCompleted = true;
                    _nextResultPoll = Time.realtimeSinceStartup + 5f;
                    return;
                }
                ClientConnectionTarget target = _stateQuery.GetSingleton<ClientConnectionTarget>();
                if (assignment == null || string.IsNullOrEmpty(assignment.grant) ||
                    assignment.runId != config.RunId.ToString() ||
                    assignment.serverId != auth.ServerId.ToString() ||
                    assignment.contentReleaseId != config.ContentReleaseId.ToString() ||
                    assignment.protocolVersion != JoinProtocol.Version ||
                    assignment.host != target.Host.ToString() || assignment.port != target.Port)
                    throw new InvalidOperationException("Backend returned a different run or server assignment.");
                if (!target.WebSocketUrl.IsEmpty && assignment.webSocketUrl != target.WebSocketUrl.ToString())
                {
                    throw new InvalidOperationException("Backend returned a different browser endpoint.");
                }
                config.ConnectionCredential = new FixedString128Bytes(assignment.grant);
                _stateQuery.SetSingleton(config);
                if (!StartTransportConnect(out string error))
                    throw new InvalidOperationException(error);
            }
            catch (OperationCanceledException)
            {
                if (_stateQuery.GetSingleton<ClientConnectionStatus>().Phase !=
                    ClientConnectionPhase.Idle)
                    SetConnectionStatus(ClientConnectionPhase.Error, "Reconnect cancelled");
            }
            catch (BackendApiException exception) when (exception.StatusCode == 410)
            {
                SetConnectionStatus(ClientConnectionPhase.Error, "SessionExpired: срок возврата истёк", JoinRejectionCode.SessionExpired);
            }
            catch (Exception exception)
            {
                if (_backendResult)
                {
                    _nextResultPoll = Time.realtimeSinceStartup + 5f;
                    SetConnectionStatus(ClientConnectionPhase.InGame, "Результат сохранён; подтверждение награды пока недоступно");
                }
                else if (_stateQuery.GetSingleton<ClientConnectionStatus>().Phase !=
                    ClientConnectionPhase.Idle)
                    SetConnectionStatus(ClientConnectionPhase.Error,
                        "Reconnect grant rejected: " + exception.Message);
            }
            finally
            {
                _renewal = null;
                _renewalStop.Dispose();
                _renewalStop = null;
            }
        }

        private bool StartTransportConnect(out string error)
        {
            error = null;
            _waitingForScenes = _requiredScenesQuery.IsEmptyIgnoreFilter;
            if (!_waitingForScenes)
            {
                DynamicBuffer<ClientRequiredScene> Scenes = _world.EntityManager.GetBuffer<ClientRequiredScene>(
                    _requiredScenesQuery.GetSingletonEntity());
                _waitingForScenes = Scenes.Length == 0;
                foreach (ClientRequiredScene Scene in Scenes)
                {
                    if (!SceneSystem.IsSceneLoaded(_world.Unmanaged, Scene.Value))
                    {
                        _waitingForScenes = true;
                        break;
                    }
                }
            }
            if (_waitingForScenes)
            {
                SetConnectionStatus(ClientConnectionPhase.Connecting, "Connecting");
                return true;
            }
            _restorationCompleted = false;
            _offers = Array.Empty<ClientConstructionOfferModel>();
            ClientConnectionTarget target = _stateQuery.GetSingleton<ClientConnectionTarget>();
            ushort ConnectionPort = target.Port;
            if (!target.WebSocketUrl.IsEmpty)
            {
                ConnectionPort = checked((ushort)new Uri(target.WebSocketUrl.ToString()).Port);
            }
            if (!NetworkEndpoint.TryParse(target.Host.ToString(), ConnectionPort, out NetworkEndpoint endpoint))
            {
                error = $"Invalid server address {target.Host}:{target.Port}.";
                return false;
            }

            EntityManager entities = _world.EntityManager;
            ClientRunStatus runStatus = _runStatusQuery.GetSingleton<ClientRunStatus>();
            runStatus.SyncReady = 0;
            runStatus.Revision = 0;
            runStatus.ChurchSeen = 0;
            _runStatusQuery.SetSingleton(runStatus);
            RefRW<NetworkStreamDriver> driver = _driverQuery.GetSingletonRW<NetworkStreamDriver>();
            Entity connection = driver.ValueRW.Connect(entities, endpoint);
            if (connection == Entity.Null)
            {
                error = $"Could not connect to {target.Host}:{target.Port}.";
                return false;
            }

            SetConnectionStatus(ClientConnectionPhase.Connecting, "Connecting");
            Debug.Log($"[Client] Connecting to {target.Host}:{ConnectionPort}.");
            return true;
        }

        private void SetConnectionStatus(ClientConnectionPhase phase, string message,
            JoinRejectionCode rejection = JoinRejectionCode.None)
        {
            ClientConnectionStatus status = _stateQuery.GetSingleton<ClientConnectionStatus>();
            status.Phase = phase;
            status.Rejection = rejection;
            while (System.Text.Encoding.UTF8.GetByteCount(message) > 120) message = message.Substring(0, message.Length - 1);
            status.Message = new FixedString128Bytes(message);
            _stateQuery.SetSingleton(status);
        }

        public void Disconnect()
        {
            _waitingForScenes = false;
            if (_disposed || !_world.IsCreated)
            {
                return;
            }

            _renewalStop?.Cancel();
            ClientMoveIntent input = _stateQuery.GetSingleton<ClientMoveIntent>();
            _stateQuery.SetSingleton(new ClientMoveIntent { SelectedSlot = input.SelectedSlot });
            ClientRunStatus runStatus = _runStatusQuery.GetSingleton<ClientRunStatus>();
            runStatus.SyncReady = 0;
            _runStatusQuery.SetSingleton(runStatus);
            EntityManager entities = _world.EntityManager;
            if (!_connectionQuery.IsEmptyIgnoreFilter)
            {
                Entity connection = _connectionQuery.GetSingletonEntity();
                if (!entities.HasComponent<NetworkStreamRequestDisconnect>(connection))
                {
                    entities.AddComponentData(connection, new NetworkStreamRequestDisconnect
                    {
                        Reason = NetworkStreamDisconnectReason.ConnectionClose
                    });
                }
            }

            ClientConnectionStatus status = _stateQuery.GetSingleton<ClientConnectionStatus>();
            status.Phase = ClientConnectionPhase.Idle;
            status.Message = "Ready to connect";
            _stateQuery.SetSingleton(status);
        }

        public void SubmitMovement(Vector2 direction, bool run)
        {
            if (_disposed || !_world.IsCreated)
            {
                return;
            }

            ClientMoveIntent intent = _stateQuery.GetSingleton<ClientMoveIntent>();
            intent.Direction = new float2(direction.x, direction.y);
            intent.Run = (byte)(run ? 1 : 0);
            _stateQuery.SetSingleton(intent);
        }

        public void SubmitAttack(Vector2 aim)
        {
            if (_disposed || !_world.IsCreated ||
                _stateQuery.GetSingleton<ClientConnectionStatus>().Phase != ClientConnectionPhase.InGame)
            {
                return;
            }

            ClientMoveIntent Input = _stateQuery.GetSingleton<ClientMoveIntent>();
            Input.PendingSpecial = 1;
            Input.Aim = new float2(aim.x, aim.y);
            _stateQuery.SetSingleton(Input);
        }

        public void SetCharging(bool bCharging)
        {
            ClientMoveIntent Input = _stateQuery.GetSingleton<ClientMoveIntent>();
            if ((Input.Charging != 0) != bCharging)
            {
                Input.Charging = Convert.ToByte(bCharging);
                _stateQuery.SetSingleton(Input);
            }
        }

        public void SubmitDefense()
        {
            ClientMoveIntent Input = _stateQuery.GetSingleton<ClientMoveIntent>();
            Input.PendingDefense = 1;
            _stateQuery.SetSingleton(Input);
        }

        public void SubmitDash()
        {
            ClientMoveIntent Input = _stateQuery.GetSingleton<ClientMoveIntent>();
            Input.PendingDash = 1;
            _stateQuery.SetSingleton(Input);
        }

        public void SelectWeapon(int Slot)
        {
            if (Slot < 0 || Slot > 2)
            {
                return;
            }
            ClientMoveIntent Input = _stateQuery.GetSingleton<ClientMoveIntent>();
            Input.SelectedSlot = (byte)(Slot + 1);
            _stateQuery.SetSingleton(Input);
        }

        public void SubmitPause(bool pause)
        {
            SendRunCommand(new RunPauseRequestRpc { Pause = Convert.ToByte(pause) });
        }

        public void SubmitMapExpansion(bool bExpanded)
        {
            SendRunCommand(new MapExpansionRpc { Expanded = Convert.ToByte(bExpanded) });
        }

        private void SendRunCommand<TCommand>(TCommand Command) where TCommand : unmanaged, IRpcCommand
        {
            if (_disposed || !_world.IsCreated ||
                _stateQuery.GetSingleton<ClientConnectionStatus>().Phase != ClientConnectionPhase.InGame)
            {
                return;
            }
            EntityManager entities = _world.EntityManager;
            if (_connectionQuery.IsEmptyIgnoreFilter)
            {
                return;
            }
            Entity connection = _connectionQuery.GetSingletonEntity();
            if (!entities.HasComponent<NetworkStreamInGame>(connection))
            {
                return;
            }
            Entity rpc = entities.CreateEntity(typeof(TCommand), typeof(SendRpcCommandRequest));
            entities.SetComponentData(rpc, Command);
            entities.SetComponentData(rpc, new SendRpcCommandRequest
            {
                TargetConnection = connection
            });
        }

        public void SubmitTutorialAcknowledge(int Chapter, int Step)
        {
            if (_disposed || !_world.IsCreated || Chapter < 1 || Chapter > 255 || Step < 0 || Step > 255 ||
                _stateQuery.GetSingleton<ClientConnectionStatus>().Phase != ClientConnectionPhase.InGame)
            {
                return;
            }
            EntityManager entities = _world.EntityManager;
            if (_connectionQuery.IsEmptyIgnoreFilter)
            {
                return;
            }
            Entity connection = _connectionQuery.GetSingletonEntity();
            if (!entities.HasComponent<NetworkStreamInGame>(connection))
            {
                return;
            }
            Entity rpc = entities.CreateEntity(typeof(TutorialAcknowledgeRpc), typeof(SendRpcCommandRequest));
            entities.SetComponentData(rpc, new TutorialAcknowledgeRpc { Chapter = (byte)Chapter, Step = (byte)Step });
            entities.SetComponentData(rpc, new SendRpcCommandRequest { TargetConnection = connection });
        }

        public uint SubmitConstruction(string definitionId, float startX, float startZ,
            float endX, float endZ)
        {
            if (_disposed || !_world.IsCreated || string.IsNullOrEmpty(definitionId) ||
                _stateQuery.GetSingleton<ClientConnectionStatus>().Phase != ClientConnectionPhase.InGame)
                return 0;
            ClientConstructionState state = _constructionQuery.GetSingleton<ClientConstructionState>();
            if (state.HasPending != 0 || state.NextOperationId == 0) return 0;
            state.Pending = new ConstructionRequest
            {
                OperationId = state.NextOperationId++,
                DefinitionId = new FixedString64Bytes(definitionId),
                StartX = startX,
                StartZ = startZ,
                EndX = endX,
                EndZ = endZ
            };
            state.HasPending = 1;
            _constructionQuery.SetSingleton(state);
            return state.Pending.OperationId;
        }

        public void SubmitStructureAction(ConstructionOperation Operation, int StructureId, float Horizontal = 0, float Vertical = 0)
        {
            if (_disposed || !_world.IsCreated ||
                _stateQuery.GetSingleton<ClientConnectionStatus>().Phase != ClientConnectionPhase.InGame)
            {
                return;
            }
            ClientConstructionState State = _constructionQuery.GetSingleton<ClientConstructionState>();
            if (State.HasPending != 0 || State.NextOperationId == 0)
            {
                return;
            }
            State.Pending = new ConstructionRequest
            {
                OperationId = State.NextOperationId++, Operation = Operation,
                TargetStructureId = StructureId, StartX = Horizontal, StartZ = Vertical
            };
            State.HasPending = 1;
            _constructionQuery.SetSingleton(State);
        }

        public void Exit()
        {
            Disconnect();
            Application.Quit();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CancellationTokenSource stop = _renewalStop;
            Task<string> pending = _renewal;
            _renewal = null;
            _renewalStop = null;
            stop?.Cancel();
            if (pending != null)
            {
                // Account refresh/HTTP may resume on Unity's synchronization context.
                // Never block the main thread while disposing the World they used to serve.
                _renewalCleanup = pending.ContinueWith(completed =>
                {
                    if (completed.IsFaulted) _ = completed.Exception;
                    stop?.Dispose();
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            else stop?.Dispose();
            if (_world.IsCreated)
            {
                _stateQuery.Dispose();
                _heroQuery.Dispose();
                _connectionQuery.Dispose();
                _driverQuery.Dispose();
                _constructionQuery.Dispose();
                _constructionTuningQuery.Dispose();
                _structureQuery.Dispose();
                _enemyQuery.Dispose();
                _runStatusQuery.Dispose();
                _reconnectQuery.Dispose();
                _tutorialQuery.Dispose();
                _requiredScenesQuery.Dispose();
            }
        }
    }
}
#endif
