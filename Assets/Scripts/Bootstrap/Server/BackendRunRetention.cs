#if UNITY_SERVER || UNITY_EDITOR
using System;
using System.Threading;
using System.Threading.Tasks;
using Unity.Entities;
using UnityEngine;
using VaticanDefendor.Backend;
using VaticanDefendor.RunRules;
using VaticanDefendor.Session;

namespace VaticanDefendor.Server
{
    public sealed class BackendRunRetention : MonoBehaviour
    {
        private World _world;
        private Entity _session;
        private Entity _connectionState;
        private BackendServerGateway _gateway;
        private int _generation;
        private CancellationTokenSource _stop;
        private Task _request;
        private float _retryAt;

        public void Initialize(World world, Entity session, Entity connectionState,
            BackendServerGateway gateway, int generation)
        {
            _world = world;
            _session = session;
            _connectionState = connectionState;
            _gateway = gateway;
            _generation = generation;
            _stop = new CancellationTokenSource();
        }

        private void Update()
        {
            if (_world == null || !_world.IsCreated ||
                !_world.EntityManager.Exists(_connectionState)) return;
            EntityManager entities = _world.EntityManager;
            if (entities.GetComponentData<RunConnectionState>(_connectionState).Expired == 0 ||
                entities.GetComponentData<RunDisconnectPolicy>(_connectionState).ContinueAfterExpiry != 0)
            {
                return;
            }
            using (EntityQuery query = entities.CreateEntityQuery(typeof(RunLifecycle)))
            {
                if (query.IsEmptyIgnoreFilter) return;
                Entity clock = query.GetSingletonEntity();
                RunLifecycle lifecycle = entities.GetComponentData<RunLifecycle>(clock);
                if (lifecycle.Phase != RunPhase.Active) return;
                if (_gateway == null)
                {
                    Application.Quit();
                    return;
                }

                // Retention also starts before the first join. Only a spawned hero starts a match.
                RunActivityState activity = entities.GetComponentData<RunActivityState>(clock);
                if (activity.Started != 0)
                {
                    ulong tick = entities.GetComponentData<RunSimulationTime>(clock).Tick;
                    if (RunLifecycleRules.TryFinish(ref lifecycle, ref activity, RunOutcome.Defeat, tick))
                    {
                        entities.SetComponentData(clock, activity);
                        entities.SetComponentData(clock, lifecycle);
                        Debug.Log($"[Session] Reconnect timeout ended the battle in defeat at tick {tick}.");
                    }
                    return;
                }
            }
            if (_request == null && Time.realtimeSinceStartup >= _retryAt)
            {
                RunSession session = entities.GetComponentData<RunSession>(_session);
                _request = _gateway.AbandonAsync(session.RunId.ToString(), _generation, _stop.Token);
                return;
            }
            if (_request == null || !_request.IsCompleted) return;
            try
            {
                _request.GetAwaiter().GetResult();
                Debug.Log("[Session] Expired run abandoned by backend.");
                GetComponentInParent<ServerRunLifetime>().Restart();
            }
            catch (Exception error)
            {
                _request = null;
                _retryAt = Time.realtimeSinceStartup + 5f;
                Debug.LogWarning($"[Session] Abandon delivery retry in 5s: {error.GetType().Name}.");
            }
        }

        private void OnDestroy()
        {
            if (_stop == null) return;
            _stop.Cancel();
            if (_request != null)
            {
                try { _request.GetAwaiter().GetResult(); }
                catch (Exception error)
                {
                    Debug.LogWarning("[Session] Abandon request stopped: " +
                        error.GetType().Name + ".");
                }
            }
            _stop.Dispose();
        }
    }
}
#endif
