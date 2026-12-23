#if !UNITY_SERVER || UNITY_EDITOR
using Unity.Entities;
using Unity.NetCode;
using VaticanDefendor.RunRules;
using VaticanDefendor.Session;
using VaticanDefendor.Tutorial;

namespace VaticanDefendor.Client
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup), OrderFirst = true)]
    public partial class ClientPredictionClockSystem : SystemBase
    {
        protected override void OnCreate()
        {
            RequireForUpdate<ClientRunStatus>();
            RequireForUpdate<RunSimulationTime>();
        }

        protected override void OnUpdate()
        {
            ClientRunStatus Status = SystemAPI.GetSingleton<ClientRunStatus>();
            NetworkTime Network = SystemAPI.GetSingleton<NetworkTime>();
            int TickRate = SystemAPI.GetSingleton<ClientServerTickRate>().SimulationTickRate;
            var Activity = new RunActivityState
            {
                Started = 1,
                Paused = Status.Paused,
                Terminal = System.Convert.ToByte(Status.Phase != RunPhase.Active)
            };
            if (SystemAPI.TryGetSingleton(out ClientTutorialStatus Tutorial) &&
                TutorialMission.IsSpecialPractice(Tutorial.Chapter, Tutorial.Step, Tutorial.Completed))
            {
                Activity.PreserveFullSpecial = 1;
            }
            if (Status.MapOpenedAt.IsValid && Network.ServerTick.IsValid && Network.ServerTick.TicksSince(Status.MapOpenedAt) >= 0)
            {
                Activity.MapOpenedAt = Status.MapOpenedAt.SerializedData;
            }
            SystemAPI.SetSingleton(Activity);
            var Clock = new RunSimulationTime { ElapsedSeconds = Status.ClockSeconds };
            if (Activity.Paused == 0 && Activity.Terminal == 0 && Status.SnapshotTick.IsValid && Network.ServerTick.IsValid)
            {
                double Ticks = Network.ServerTick.TicksSince(Status.SnapshotTick) + (double)Network.ServerTickFraction - 1;
                if (Status.MapOpenedAt.IsValid)
                {
                    // The snapshot includes its own tick. A prediction rollback can cross the opening tick in reverse.
                    int Completed = Status.SnapshotTick.TicksSince(Status.MapOpenedAt) + 1;
                    double SlowedTicks = System.Math.Max(Ticks, -Completed);
                    Ticks -= SlowedTicks * (1 - RunActivityState.MapSlowMotionSpeed);
                }
                Clock.ElapsedSeconds += Ticks / TickRate;
                Clock.DeltaSeconds = SystemAPI.Time.DeltaTime * Activity.Speed;
            }
            SystemAPI.SetSingleton(Clock);
        }
    }
}
#endif
