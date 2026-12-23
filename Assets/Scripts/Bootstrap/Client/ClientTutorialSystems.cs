#if !UNITY_SERVER || UNITY_EDITOR
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using VaticanDefendor.Tutorial;

namespace VaticanDefendor.Client
{
    // Present only in a tutorial client World; a read model of the server director.
    public struct ClientTutorialStatus : IComponentData
    {
        public byte Chapter;
        public byte Step;
        public byte Completed;
        public byte Failed;
        public byte ShowMarker;
        public byte ShowGather;
        public byte PaletteKind;
        public byte ActionMask;
        public byte ShowWheel;
        public byte TrainingPage;
        public byte AwaitAcknowledge;
        public byte MoveHint;
        public byte Approach;
        public byte BlockControls;
        public byte FocusCamera;
        public byte InHub;
        public int FocusFirstId;
        public int FocusCount;
        public int Progress;
        public int Goal;
        public uint Revision;
        public float2 Marker;
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(NetworkReceiveSystemGroup))]
    public partial class ClientTutorialReceiveSystem : SystemBase
    {
        protected override void OnCreate()
        {
            RequireForUpdate<ClientTutorialStatus>();
        }

        protected override void OnUpdate()
        {
            ClientTutorialStatus current = SystemAPI.GetSingleton<ClientTutorialStatus>();
            var commands = new EntityCommandBuffer(Allocator.Temp);
            foreach (var (rpc, entity) in SystemAPI.Query<RefRO<TutorialProgressRpc>>().WithEntityAccess())
            {
                TutorialProgressRpc data = rpc.ValueRO;
                if (data.Revision > current.Revision)
                {
                    current = new ClientTutorialStatus
                    {
                        Chapter = data.Chapter,
                        Step = data.Step,
                        Completed = data.Completed,
                        Failed = data.Failed,
                        ShowMarker = data.ShowMarker,
                        ShowGather = data.ShowGather,
                        PaletteKind = data.PaletteKind,
                        ActionMask = data.ActionMask,
                        ShowWheel = data.ShowWheel,
                        TrainingPage = data.TrainingPage,
                        AwaitAcknowledge = data.AwaitAcknowledge,
                        MoveHint = data.MoveHint,
                        Approach = data.Approach,
                        BlockControls = data.BlockControls,
                        FocusCamera = data.FocusCamera,
                        InHub = data.InHub,
                        FocusFirstId = data.FocusFirstId,
                        FocusCount = data.FocusCount,
                        Progress = data.Progress,
                        Goal = data.Goal,
                        Revision = data.Revision,
                        Marker = data.Marker
                    };
                }
                commands.DestroyEntity(entity);
            }
            commands.Playback(EntityManager);
            commands.Dispose();
            SystemAPI.SetSingleton(current);
        }
    }
}
#endif
