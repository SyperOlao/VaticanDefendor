using System;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine;
using VaticanDefendor.Content;
using VaticanDefendor.Backend;
using VaticanDefendor.Network;
using VaticanDefendor.Server;
#if !UNITY_SERVER || UNITY_EDITOR
using VaticanDefendor.RunRules;
using VaticanDefendor.Client;
#endif

namespace VaticanDefendor.Bootstrap
{
    [UnityEngine.Scripting.Preserve]
    public sealed class NetworkPrototypeBootstrap : ClientServerBootstrap
    {
        private static World _ownedWorld;
        private static World _startupWorld;
        private static bool _simulatorInstalled;
#if !UNITY_SERVER || UNITY_EDITOR
        private static World _localServerWorld;
        private const string EditorCampaignStageKey = "VaticanDefendor.EditorCampaignStage";
        private const string EditorCampaignSeedKey = "VaticanDefendor.EditorCampaignSeed";

        internal static int LocalCampaignStage => Mathf.Max(1, PlayerPrefs.GetInt(EditorCampaignStageKey, 1));
#endif

        public override bool Initialize(string defaultWorldName)
        {
            AutoConnectPort = 0;
            NetworkLaunchArguments launch = null;
            try
            {
                string[] launchArgs = Environment.GetCommandLineArgs();
                ContentSelection selection = Resources.Load<ContentSelection>("NetworkContent");
                if (selection == null || selection.Release == null ||
                    string.IsNullOrEmpty(selection.Release.ReleaseId))
                {
                    throw new InvalidOperationException("Resources/NetworkContent must reference a built ContentRelease.");
                }

                Application.quitting -= DisposeOwnedWorld;
                Application.quitting += DisposeOwnedWorld;
#if UNITY_EDITOR
                UnityEditor.EditorApplication.playModeStateChanged -= CleanUpEditorSession;
                UnityEditor.EditorApplication.playModeStateChanged += CleanUpEditorSession;
                if (UnityEditor.SessionState.GetBool("VaticanDefendor.LocalEditorPlay", false))
                {
                    StartLocalLobby(selection.Release, UnityEditor.SessionState.GetBool("VaticanDefendor.LocalEditorMenu", false));
                    return true;
                }
                if (UnityEditor.SessionState.GetBool("VaticanDefendor.LocalOnlinePlay", false))
                {
                    launch = NetworkLaunchArguments.ParseEditorOnline(launchArgs);
                    Debug.Log($"[LocalOnline] Backend gateway: {launch.BackendUrl}");
                }
                else
#endif
                {
#if UNITY_ANDROID && DEVELOPMENT_BUILD && !UNITY_EDITOR
                    if (Debug.isDebugBuild && NetworkLaunchArguments.NeedsAndroidTestSession(launchArgs))
                    {
                        StartLocalLobby(selection.Release, true);
                        return true;
                    }
#endif
                    launch = NetworkLaunchArguments.Parse(launchArgs);
                }
                if (launch.Role == "client")
                {
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = 60;
                }
                if (!launch.DevelopmentIdentity)
                {
                    // Entities requires a default World before Initialize returns. It has no
                    // gameplay systems; the network World is created only after authentication.
                    _startupWorld = new World("Online startup", WorldFlags.None);
                    World.DefaultGameObjectInjectionWorld = _startupWorld;
                    var startup = new GameObject("Online startup").AddComponent<OnlineStartup>();
                    UnityEngine.Object.DontDestroyOnLoad(startup.gameObject);
#if !UNITY_SERVER || UNITY_EDITOR
                    Action createTutorial = () => CreateLocalPair(selection.Release, true);
#else
                    Action createTutorial = null;
#endif
                    startup.Initialize(launch, selection.Release, CreateWorld, ResetStartupWorld, createTutorial);
                    return true;
                }
                CreateWorld(launch, selection.Release, null);
                return true;
            }
#if UNITY_SERVER || UNITY_EDITOR
            catch (OperationCanceledException) when (launch != null && launch.Role == "server" &&
                !string.IsNullOrEmpty(launch.ShutdownRequestPath) && System.IO.File.Exists(launch.ShutdownRequestPath))
            {
                Debug.Log("[Server] Stop requested during startup; resources released.");
                ResetStartupWorld();
                if (!Application.isEditor) Application.Quit(0);
                return true;
            }
#endif
            catch (Exception exception)
            {
                Debug.LogError($"[Bootstrap] {exception.Message}");
                ResetStartupWorld();
                if (!Application.isEditor) Application.Quit(2);
                return true;
            }
        }

#if UNITY_EDITOR || (UNITY_ANDROID && DEVELOPMENT_BUILD)
        private static void StartLocalLobby(ContentRelease Release, bool StartWithMenu)
        {
            _startupWorld = new World("Local startup", WorldFlags.None);
            World.DefaultGameObjectInjectionWorld = _startupWorld;
            var Startup = new GameObject("Local session").AddComponent<OnlineStartup>();
            UnityEngine.Object.DontDestroyOnLoad(Startup.gameObject);
            Startup.InitializeLocal(Tutorial => CreateLocalPair(Release, Tutorial), DisposeOwnedWorld, StartWithMenu);
        }
#endif

#if !UNITY_SERVER || UNITY_EDITOR
        private static void CreateLocalPair(ContentRelease Release, bool Tutorial)
        {
            DisposeOwnedWorld();
#if UNITY_WEBGL
            NetworkStreamReceiveSystem.DriverConstructor = new BrowserLocalGameDriver();
            _simulatorInstalled = true;
#endif
            string RunIdentifier = Guid.NewGuid().ToString("D");
            string Ticket = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
            int campaignStage = 0;
            int campaignSeed = 0;
            if (!Tutorial)
            {
                campaignStage = LocalCampaignStage;
                if (!Guid.TryParse(PlayerPrefs.GetString(EditorCampaignSeedKey), out Guid campaignIdentity))
                {
                    campaignIdentity = Guid.NewGuid();
                    PlayerPrefs.SetString(EditorCampaignSeedKey, campaignIdentity.ToString("D"));
                    PlayerPrefs.Save();
                }
                campaignSeed = InfernalCircles.Seed(campaignIdentity, campaignStage);
            }
            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                Application.runInBackground = true;
                _localServerWorld = ServerCompositionRoot.Create(
                    NetworkLaunchArguments.CreateLocal("server", RunIdentifier, 0, Ticket, campaignStage, campaignSeed, Tutorial), Release,
                    OnFinished: outcome =>
                    {
                        if (!Tutorial && outcome == RunOutcome.Victory && LocalCampaignStage == campaignStage && campaignStage < int.MaxValue)
                        {
                            PlayerPrefs.SetInt(EditorCampaignStageKey, campaignStage + 1);
                            PlayerPrefs.Save();
                        }
                    });
                using EntityQuery Driver = _localServerWorld.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<NetworkStreamDriver>());
                using EntityQuery DebugSettings = _localServerWorld.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<NetDebug>());
                TransportType Transport = TransportType.IPC;
#if !UNITY_WEBGL
                if (DefaultDriverBuilder.ClientUseSocketDriver(DebugSettings.GetSingleton<NetDebug>()))
                {
                    Transport = TransportType.Socket;
                }
#endif
                NetworkStreamDriver ServerDriver = Driver.GetSingleton<NetworkStreamDriver>();
                ushort Port = 0;
                for (int DriverIndex = ServerDriver.DriverStore.FirstDriver;
                    DriverIndex < ServerDriver.DriverStore.LastDriver; DriverIndex++)
                {
                    if (ServerDriver.DriverStore.GetDriverType(DriverIndex) == Transport)
                    {
                        Port = ServerDriver.GetLocalEndPoint(DriverIndex).Port;
                        break;
                    }
                }
                if (Port == 0)
                {
                    throw new InvalidOperationException("The local server has no endpoint matching the client transport.");
                }
                _ownedWorld = ClientCompositionRoot.Create(
                    NetworkLaunchArguments.CreateLocal("client", RunIdentifier, Port, Ticket, campaignStage, campaignSeed, Tutorial), Release);
                World.DefaultGameObjectInjectionWorld = _ownedWorld;
                Application.quitting -= DisposeOwnedWorld;
                Application.quitting += DisposeOwnedWorld;
                Debug.Log($"[LocalSession] Client and server Worlds started; port={Port}; run={RunIdentifier}; tutorial={Tutorial}.");
            }
            catch
            {
                DisposeOwnedWorld();
                throw;
            }
        }
#endif

#if UNITY_EDITOR
        private static void CleanUpEditorSession(UnityEditor.PlayModeStateChange State)
        {
            if (State == UnityEditor.PlayModeStateChange.EnteredEditMode)
            {
                DisposeOwnedWorld();
            }
        }
#endif

        private static void CreateWorld(NetworkLaunchArguments launch, ContentRelease release,
            BackendAccountClient account)
        {
            try
            {
                DisposeStartupWorld();
                if (launch.UsesWebSocket)
                {
                    NetworkStreamReceiveSystem.DriverConstructor = new WebSocketGameDriver(launch.WebSocketUrl);
                    _simulatorInstalled = true;
                }
#if !UNITY_WEBGL || UNITY_EDITOR
                else if (launch.SecureTransport)
                {
                    NetworkStreamReceiveSystem.DriverConstructor = new SecureGameDriver(launch.Role == "server", launch.CertificateName);
                    _simulatorInstalled = true;
                }
#endif
                Application.runInBackground = true;
                if (launch.Role == "server")
                {
#if UNITY_SERVER || UNITY_EDITOR
                    _ownedWorld = ServerCompositionRoot.Create(launch, release, () =>
                    {
                        DisposeOwnedWorld();
                        CreateWorld(launch, release, null);
                    });
#else
                    throw new InvalidOperationException("A client build cannot host a dedicated server.");
#endif
                }
                else
                {
#if !UNITY_SERVER || UNITY_EDITOR
                    // With project vSync disabled, an uncapped menu/game client can
                    // consume a core and allocate continuously even while idle.
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = 60;
#if !UNITY_WEBGL || UNITY_EDITOR
                    string[] args = Environment.GetCommandLineArgs();
                    for (int index = 0; index < args.Length; index++)
                    {
                        if (args[index] != "--loadNetworkSimulatorJsonFile") continue;
                        if (index + 1 >= args.Length)
                            throw new ArgumentException("Network simulator profile path is missing.");
                        if (launch.SecureTransport)
                            throw new InvalidOperationException("The development simulator cannot replace a DTLS driver.");
                        NetworkStreamReceiveSystem.DriverConstructor =
                            DevelopmentNetworkSimulator.Load(args[index + 1]);
                        _simulatorInstalled = true;
                        break;
                    }
#endif
                    _ownedWorld = ClientCompositionRoot.Create(launch, release);
                    if (account != null)
                    {
                        Entity identity = _ownedWorld.EntityManager.CreateEntity();
                        _ownedWorld.EntityManager.AddComponentObject(identity, new ClientAccountConnection { Account = account });
                    }
#else
                    throw new InvalidOperationException("A dedicated server build cannot create a client world.");
#endif
                }
                World.DefaultGameObjectInjectionWorld = _ownedWorld;
                Application.quitting -= DisposeOwnedWorld;
                Application.quitting += DisposeOwnedWorld;
            }
            catch
            {
                ResetStartupWorld();
                throw;
            }
        }

        private static void ResetStartupWorld()
        {
            DisposeOwnedWorld();
            _startupWorld = new World("Online startup", WorldFlags.None);
            World.DefaultGameObjectInjectionWorld = _startupWorld;
            Application.quitting += DisposeOwnedWorld;
        }

        private static void DisposeOwnedWorld()
        {
            Application.quitting -= DisposeOwnedWorld;
            DisposeStartupWorld();
            if (_ownedWorld != null && _ownedWorld.IsCreated)
            {
#if UNITY_SERVER || UNITY_EDITOR
                ServerRunLifetime.StopForWorld(_ownedWorld);
#endif
                ScriptBehaviourUpdateOrder.RemoveWorldFromCurrentPlayerLoop(_ownedWorld);
                if (World.DefaultGameObjectInjectionWorld == _ownedWorld)
                {
                    World.DefaultGameObjectInjectionWorld = null;
                }

                string worldName = _ownedWorld.Name;
                _ownedWorld.Dispose();
                Debug.Log($"[Bootstrap] World disposed: {worldName}.");
            }

            _ownedWorld = null;
#if !UNITY_SERVER || UNITY_EDITOR
            if (_localServerWorld != null && _localServerWorld.IsCreated)
            {
                ServerRunLifetime.StopForWorld(_localServerWorld);
                ScriptBehaviourUpdateOrder.RemoveWorldFromCurrentPlayerLoop(_localServerWorld);
                _localServerWorld.Dispose();
            }
            _localServerWorld = null;
#endif
            if (_simulatorInstalled)
            {
                NetworkStreamReceiveSystem.DriverConstructor = DefaultDriverBuilder.DefaultDriverConstructor;
                _simulatorInstalled = false;
            }
        }

        private static void DisposeStartupWorld()
        {
            if (_startupWorld == null) return;
            if (_startupWorld.IsCreated)
            {
                if (World.DefaultGameObjectInjectionWorld == _startupWorld)
                    World.DefaultGameObjectInjectionWorld = null;
                _startupWorld.Dispose();
            }
            _startupWorld = null;
        }
    }
}
