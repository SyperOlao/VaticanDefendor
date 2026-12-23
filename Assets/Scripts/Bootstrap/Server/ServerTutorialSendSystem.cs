using Unity.Entities;
using Unity.NetCode;
using VaticanDefendor.Tutorial;

namespace VaticanDefendor.Server
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(TutorialDirectorSystem))]
    public partial class ServerTutorialSendSystem : SystemBase
    {
        private uint _sentRevision;
        private Entity _sentConnection;

        protected override void OnCreate()
        {
            RequireForUpdate<TutorialMissionState>();
            RequireForUpdate<TutorialPresentation>();
            RequireForUpdate<RunSession>();
        }

        protected override void OnUpdate()
        {
            TutorialMissionState state = SystemAPI.GetSingleton<TutorialMissionState>();
            TutorialPresentation view = SystemAPI.GetSingleton<TutorialPresentation>();
            RunSession session = SystemAPI.GetSingleton<RunSession>();
            if (state.Revision == 0 || (state.Revision == _sentRevision && _sentConnection == session.Connection) ||
                session.Connection == Entity.Null || !EntityManager.Exists(session.Connection) ||
                !EntityManager.HasComponent<NetworkStreamInGame>(session.Connection))
            {
                return;
            }
            Entity rpc = EntityManager.CreateEntity(typeof(TutorialProgressRpc), typeof(SendRpcCommandRequest));
            EntityManager.SetComponentData(rpc, new TutorialProgressRpc
            {
                Chapter = state.Chapter,
                Step = state.Step,
                Completed = state.Completed,
                Failed = state.Failed,
                ShowMarker = view.ShowMarker,
                ShowGather = view.ShowGather,
                PaletteKind = view.PaletteKind,
                ActionMask = view.ActionMask,
                ShowWheel = view.ShowWheel,
                TrainingPage = view.TrainingPage,
                AwaitAcknowledge = view.AwaitAcknowledge,
                MoveHint = view.MoveHint,
                Approach = view.Approach,
                BlockControls = view.BlockControls,
                FocusCamera = view.FocusCamera,
                InHub = view.InHub,
                FocusFirstId = view.FocusFirstId,
                FocusCount = view.FocusCount,
                Progress = state.Progress,
                Goal = state.Goal,
                Revision = state.Revision,
                Marker = view.Marker
            });
            EntityManager.SetComponentData(rpc, new SendRpcCommandRequest { TargetConnection = session.Connection });
            _sentRevision = state.Revision;
            _sentConnection = session.Connection;
        }
    }
}
