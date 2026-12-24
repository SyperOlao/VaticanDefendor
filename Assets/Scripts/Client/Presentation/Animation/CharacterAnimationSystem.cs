#if !UNITY_SERVER || UNITY_EDITOR
using Unity.Burst;
using Unity.Collections;
using Unity.Deformations;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Rendering;
using Unity.Transforms;
using VaticanDefendor;
using VaticanDefendor.Combat;
using VaticanDefendor.Session;

[WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.Presentation)]
[UpdateInGroup(typeof(PresentationSystemGroup))]
[UpdateAfter(typeof(EcsWorldPresentationSystem))]
[UpdateBefore(typeof(DeformationsInPresentation))]
public partial class CharacterAnimationSystem : SystemBase
{
    protected override void OnCreate()
    {
        RequireForUpdate<CharacterVisualRoot>();
        RequireForUpdate<CombatFeelSettings>();
        RequireForUpdate<HeroActionTuning>();
    }

    protected override void OnUpdate()
    {
        float Delta = UnityEngine.Time.deltaTime;
        if (SystemAPI.TryGetSingleton(out RunActivityState Activity))
        {
            Delta *= Activity.Speed;
            if (Activity.Paused != 0 || Activity.Terminal != 0)
            {
                Delta = 0;
            }
        }
        CombatFeelConfiguration Feel = SystemAPI.ManagedAPI.GetSingleton<CombatFeelSettings>().Configuration;
        float ChargeDuration = SystemAPI.GetSingleton<HeroActionTuning>().ChargeSeconds;
        Dependency = new CharacterPoseJob
        {
            Delta = Delta, SwingDuration = Feel.SwingDuration, SpecialFinishDuration = Feel.SpecialFinishDuration,
            ChargeDuration = ChargeDuration, DefenseCastDuration = Feel.DefenseCastDuration,
            Positions = GetComponentLookup<LocalTransform>(true), Health = GetComponentLookup<CombatHealth>(true),
            Stamina = GetComponentLookup<HeroCombatStamina>(true),
            PredictionTransitions = GetComponentLookup<SwitchPredictionSmoothing>(true),
            WorldTransforms = GetComponentLookup<LocalToWorld>(true),
            Actions = GetComponentLookup<HeroActionState>(true), Impacts = GetComponentLookup<CombatImpactState>(true),
            EnemyAttacks = GetComponentLookup<EnemyCombatAttackState>(true), EnemyTuning = GetComponentLookup<EnemyCombatTuning>(true),
            Weapons = GetBufferLookup<EquippedWeapon>(true)
        }.ScheduleParallel(Dependency);
        Dependency = new CharacterSkinJob { Poses = GetBufferLookup<CharacterPoseMatrix>(true) }.ScheduleParallel(Dependency);
        Dependency = new CharacterRenderJob { Roots = GetComponentLookup<CharacterVisualRoot>(true) }.ScheduleParallel(Dependency);
        Dependency = new CharacterColorJob
        {
            Roots = GetComponentLookup<CharacterVisualRoot>(true), Impacts = GetComponentLookup<CombatImpactState>(true),
            Health = GetComponentLookup<CombatHealth>(true),
            Enemies = GetComponentLookup<EnemyCombatTuning>(true),
            Actions = GetComponentLookup<HeroActionState>(true),
            Attacks = GetComponentLookup<EnemyCombatAttackState>(true), FlashDuration = Feel.HitFlashDuration,
            bLinear = UnityEngine.QualitySettings.activeColorSpace == UnityEngine.ColorSpace.Linear
        }.ScheduleParallel(Dependency);
    }
}

[BurstCompile]
public partial struct CharacterPoseJob : IJobEntity
{
    public float Delta;
    public float SwingDuration;
    public float SpecialFinishDuration;
    public float ChargeDuration;
    public float DefenseCastDuration;
    [ReadOnly] public ComponentLookup<LocalTransform> Positions;
    [ReadOnly] public ComponentLookup<SwitchPredictionSmoothing> PredictionTransitions;
    [ReadOnly] public ComponentLookup<LocalToWorld> WorldTransforms;
    [ReadOnly] public ComponentLookup<HeroCombatStamina> Stamina;
    [ReadOnly] public ComponentLookup<CombatHealth> Health;
    [ReadOnly] public ComponentLookup<HeroActionState> Actions;
    [ReadOnly] public ComponentLookup<CombatImpactState> Impacts;
    [ReadOnly] public ComponentLookup<EnemyCombatAttackState> EnemyAttacks;
    [ReadOnly] public ComponentLookup<EnemyCombatTuning> EnemyTuning;
    [ReadOnly] public BufferLookup<EquippedWeapon> Weapons;

    private void Execute(ref CharacterVisualRoot Root, ref CharacterHandPose Hands, ref CharacterImpactPreview Preview, in CharacterAnimationGraphData Data,
        DynamicBuffer<CharacterPoseMatrix> Poses, DynamicBuffer<CharacterAnimationParameter> Parameters)
    {
        if (!Positions.HasComponent(Root.Owner))
        {
            return;
        }
        if (Delta == 0 && Root.Initialized != 0)
        {
            return;
        }
        ref CharacterAnimationGraph Graph = ref Data.Value.Value;
        LocalTransform OwnerTransform = Positions[Root.Owner];
        float3 Position = OwnerTransform.Position;
        quaternion Rotation = OwnerTransform.Rotation;
        bool bHadPose = Root.Initialized != 0;
        bool bDead = Health.TryGetComponent(Root.Owner, out CombatHealth OwnerHealth) && OwnerHealth.Dead != 0;
        if (bDead)
        {
            return;
        }
        Impacts.TryGetComponent(Root.Owner, out CombatImpactState SkeletalImpact);
        bool bConfirmedFlight = SkeletalImpact.SkeletalFlight != 0;
        if (Preview.Active == 0 && Preview.Reconciliation >= 1)
        {
            Root.SkeletalBlend = 0;
            Preview.Reconciliation = 0;
        }
        if (Preview.Active != 0)
        {
            float PreviewWeight = 1 - Preview.Reconciliation;
            OwnerTransform.Position = math.lerp(OwnerTransform.Position, Preview.Transform.Position, PreviewWeight);
            Position = OwnerTransform.Position;
            if (bConfirmedFlight)
            {
                SkeletalImpact.PelvisPosition = math.lerp(SkeletalImpact.PelvisPosition, Preview.Impact.PelvisPosition, PreviewWeight);
                SkeletalImpact.ChestPosition = math.lerp(SkeletalImpact.ChestPosition, Preview.Impact.ChestPosition, PreviewWeight);
            }
            else
            {
                SkeletalImpact = Preview.Impact;
            }
        }
        bool bEnemy = EnemyAttacks.TryGetComponent(Root.Owner, out EnemyCombatAttackState Attack);
        if (SkeletalImpact.SkeletalFlight != 0)
        {
            Root.SkeletalBlend = 1;
        }
        else
        {
            Root.SkeletalBlend = math.max(0, Root.SkeletalBlend - Delta * 3.2f);
        }
        if (Preview.Active != 0 && !bConfirmedFlight)
        {
            Root.SkeletalBlend = 1 - Preview.Reconciliation;
        }
        if (Delta > 0 || Root.Initialized == 0)
        {
            Root.Mode = 0;
            Root.Progress = 0;
            Root.Attack = 0;
            if (Actions.HasComponent(Root.Owner))
            {
                const float ChargeEnd = 0.22f;
                const float SpecialContact = 0.78f;
                const float DashContact = 0.72f;
                const float DashSettleSeconds = 0.17f;
                HeroActionState Action = Actions[Root.Owner];
                if (Action.MotionKind != 0)
                {
                    Root.Speed = 0;
                }
                else if (bHadPose)
                {
                    float Speed = math.length((Position - Root.PreviousPosition).xz) / Delta;
                    Root.Speed = math.lerp(Root.Speed, math.min(Speed, 8), math.saturate(Delta * 12));
                }
                float2 Facing = Action.Facing;
                if (Action.MotionKind != 0)
                {
                    Facing = math.normalizesafe(Action.AttackDirection, Facing);
                }
                Rotation = quaternion.LookRotationSafe(new float3(Facing.x, 0, Facing.y), math.up());
                if (Weapons.HasBuffer(Root.Owner) && Action.ActiveSlot < Weapons[Root.Owner].Length)
                {
                    EquippedWeapon Weapon = Weapons[Root.Owner][Action.ActiveSlot];
                    Root.Weapon = Weapon.ModelIndex;
                    Root.Variation = Root.Weapon;
                    if (Action.MotionKind == 2)
                    {
                        float Progress = math.saturate(Action.MotionElapsed / Action.MotionDuration);
                        Position.y += math.sin(Progress * math.PI) * Weapon.JumpHeight;
                        if (Weapon.SpecialAbility == SpecialAbilityKind.SweepingStrike)
                        {
                            Rotation = math.mul(Rotation, quaternion.RotateY(Progress * math.PI * 6));
                        }
                    }
                }
                if (Action.AttackSequence > Root.AttackSequence)
                {
                    Root.Attack = 1;
                    Root.DashRecovery = 0;
                }
                Root.AttackSequence = math.max(Action.AttackSequence, Root.AttackSequence);
                if (Action.MotionKind == 1)
                {
                    Root.Mode = 4;
                    Root.Progress = DashContact * math.saturate(Action.MotionElapsed / Action.MotionDuration);
                    Root.DashRecovery = DashSettleSeconds;
                }
                else if (Action.MotionKind == 2)
                {
                    Root.Mode = 2;
                    Root.Progress = math.lerp(ChargeEnd, SpecialContact, math.saturate(Action.MotionElapsed / Action.MotionDuration));
                }
                else if (Action.SpecialRecoveryRemaining > 0)
                {
                    if (Action.SpecialVisualRemaining > 0)
                    {
                        Root.Mode = 2;
                        Root.Progress = math.lerp(1, SpecialContact, math.saturate(Action.SpecialRecoveryRemaining / SpecialFinishDuration));
                    }
                    else
                    {
                        Root.Mode = 3;
                        Root.Progress = math.lerp(1, ChargeEnd, math.saturate(Action.SpecialRecoveryRemaining / DefenseCastDuration));
                    }
                }
                else if (Action.ChargeProgress > 0)
                {
                    Root.Mode = 5;
                    Root.Progress = math.saturate(Action.ChargeProgress / ChargeDuration) * ChargeEnd;
                    Root.DashRecovery = 0;
                }
                else if (Action.Gathering != 0 && Action.GatheringTarget != 0)
                {
                    Root.Mode = CharacterVisualRoot.GatheringMode;
                    Root.DashRecovery = 0;
                }
                else if (Root.DashRecovery > 0)
                {
                    Root.Mode = 4;
                    Root.DashRecovery = math.max(0, Root.DashRecovery - Delta);
                    Root.Progress = math.lerp(1, DashContact, Root.DashRecovery / DashSettleSeconds);
                }
                else if (Action.SwingRemaining > 0)
                {
                    Root.Mode = 1;
                    Root.Progress = 1 - math.saturate(Action.SwingRemaining / SwingDuration);
                }
            }
            else if (bEnemy)
            {
                Rotation = EnemyPose(ref Root, OwnerTransform, SkeletalImpact, Attack, Data.ContactTime,
                    Poses[Graph.Pelvis].Value.c3.xyz);
            }
            if (SkeletalImpact.PushRemaining > 0 && SkeletalImpact.PushDuration > 0)
            {
                Position.y += math.sin((1 - math.saturate(SkeletalImpact.PushRemaining / SkeletalImpact.PushDuration)) * math.PI) * SkeletalImpact.LaunchHeight;
            }
            UpdateReaction(ref Root, OwnerHealth, SkeletalImpact, Rotation, bEnemy && Root.Weapon == 1);
            Set(Parameters, Graph.SpeedParameter, Root.Speed);
            Set(Parameters, Graph.ModeParameter, Root.Mode);
            Set(Parameters, Graph.WeaponParameter, Root.Weapon);
            Set(Parameters, Graph.VariationParameter, Root.Variation);
            Set(Parameters, Graph.ProgressParameter, Root.Progress);
            Set(Parameters, Graph.AttackParameter, Root.Attack);
            if (Root.Initialized == 0)
            {
                Root.State = Graph.DefaultState;
                Root.PreviousState = Root.State;
                Root.Initialized = 1;
                if (bEnemy)
                {
                    Root.Time = math.frac(Root.Owner.Index * 0.618034f);
                }
            }
            CharacterAnimationState Current = Graph.States[Root.State];
            float DurationSeconds = Duration(ref Graph, Current, Parameters);
            if (bEnemy && Current.UsesTime == 0 && Current.MotionCount > 1)
            {
                CharacterAnimationMotion Run = Graph.Motions[Current.FirstMotion + Current.MotionCount - 1];
                float Rate = math.clamp(Root.Speed / Run.Threshold, 0.4f, 1.4f);
                DurationSeconds = math.lerp(DurationSeconds, Graph.Clips[Run.Clip].Duration / Rate,
                    math.smoothstep(0, Run.Threshold * 0.55f, Root.Speed));
            }
            Root.Time += Delta / DurationSeconds;
            Root.PreviousTime += Delta / Duration(ref Graph, Graph.States[Root.PreviousState], Parameters);
            Root.TransitionTime += Delta;
            for (int Index = 0; Index < Graph.Transitions.Length; Index++)
            {
                CharacterAnimationTransition Transition = Graph.Transitions[Index];
                if ((Transition.Source >= 0 && Transition.Source != Root.State) || (Transition.Destination == Root.State && Transition.CanTransitionToSelf == 0))
                {
                    continue;
                }
                if (Transition.UsesExitTime != 0 && Root.Time < Transition.ExitTime)
                {
                    continue;
                }
                bool bValid = true;
                for (int ConditionIndex = 0; ConditionIndex < Transition.ConditionCount; ConditionIndex++)
                {
                    CharacterAnimationCondition Condition = Graph.Conditions[Transition.FirstCondition + ConditionIndex];
                    float Value = Parameters[Condition.Parameter].Value;
                    switch (Condition.Mode)
                    {
                        case 1: bValid &= Value != 0; break;
                        case 2: bValid &= Value == 0; break;
                        case 3: bValid &= Value > Condition.Threshold; break;
                        case 4: bValid &= Value < Condition.Threshold; break;
                        case 6: bValid &= Value == Condition.Threshold; break;
                        case 7: bValid &= Value != Condition.Threshold; break;
                    }
                }
                if (!bValid)
                {
                    continue;
                }
                Root.PreviousState = Root.State;
                Root.PreviousTime = Root.Time;
                Root.PreviousProgress = Root.LastProgress;
                Root.State = Transition.Destination;
                Root.Time = 0;
                if (bEnemy && Root.Mode == 0)
                {
                    Root.Time = math.frac(Root.Owner.Index * 0.618034f + Root.AttackSequence * 0.37f);
                }
                Root.TransitionTime = 0;
                Root.TransitionDuration = Transition.Duration;
                if (!bEnemy && (Root.Mode == 1 || Root.Mode == 4))
                {
                    Root.TransitionTime = Delta * 0.42f;
                }
                break;
            }
            for (int Index = 0; Index < Parameters.Length; Index++)
            {
                if (Graph.ParameterTypes[Index] == 9)
                {
                    Parameters[Index] = default;
                }
            }
            Root.LastProgress = Root.Progress;
        }
        Root.PreviousPosition = OwnerTransform.Position;
        if (PredictionTransitions.HasComponent(Root.Owner) &&
            WorldTransforms.TryGetComponent(Root.Owner, out LocalToWorld Smoothed))
        {
            Position += Smoothed.Position - Positions[Root.Owner].Position;
        }
        Root.WorldMatrix = float4x4.TRS(Position, Rotation, new float3(OwnerTransform.Scale * Root.Scale));
        float Weight = 1;
        if (Root.TransitionDuration > 0)
        {
            Weight = math.saturate(Root.TransitionTime / Root.TransitionDuration);
            if (bEnemy)
            {
                Weight = math.smoothstep(0, 1, Weight);
            }
        }
        float breath = 0;
        if (!bEnemy && !bDead && Root.Mode == 0 && Stamina.TryGetComponent(Root.Owner, out HeroCombatStamina stamina) &&
            stamina.Maximum > 0)
        {
            float fatigue = 1 - math.smoothstep(0.06f, 0.45f, stamina.Current / stamina.Maximum);
            Root.BreathPhase = math.fmod(Root.BreathPhase + Delta * (5 + 4 * fatigue), 2 * math.PI);
            breath = fatigue * (0.13f + 0.08f * math.sin(Root.BreathPhase));
        }
        for (int Bone = 0; Bone < Graph.BoneCount; Bone++)
        {
            CharacterBonePose Pose = SampleState(ref Graph, Root.State, Root.Time, Root.Progress, Parameters, Bone);
            if (Weight < 1)
            {
                CharacterBonePose Previous = SampleState(ref Graph, Root.PreviousState, Root.PreviousTime, Root.PreviousProgress, Parameters, Bone);
                Pose = Blend(Previous, Pose, Weight);
            }
            float4x4 Matrix = float4x4.TRS(Pose.Position, Pose.Rotation, Pose.Scale);
            int Parent = Graph.Parents[Bone];
            if (Parent >= 0)
            {
                Matrix = math.mul(Poses[Parent].Value, Matrix);
            }
            if (Bone == Graph.Pelvis && Root.SkeletalBlend > 0)
            {
                float4x4 WorldToModel = math.inverse(Root.WorldMatrix);
                float3 TargetPelvis = math.transform(WorldToModel, SkeletalImpact.PelvisPosition);
                float3 TorsoUp = math.normalizesafe(math.rotate(math.inverse(Rotation),
                    SkeletalImpact.ChestPosition - SkeletalImpact.PelvisPosition), math.up());
                float3 TiltAxis = math.cross(math.up(), TorsoUp);
                float Tilt = math.acos(math.clamp(TorsoUp.y, -1, 1));
                float Blend = math.smoothstep(0, 1, Root.SkeletalBlend);
                quaternion Bend = quaternion.AxisAngle(math.normalizesafe(TiltAxis, math.right()), Tilt * Blend);
                float3 Pelvis = math.lerp(Matrix.c3.xyz, TargetPelvis, Blend);
                Matrix = math.mul(new float4x4(Bend, float3.zero), Matrix);
                Matrix.c3 = new float4(Pelvis, 1);
            }
            if (breath > 0 && Bone == Graph.Spine)
            {
                float4 origin = Matrix.c3;
                Matrix = math.mul(float4x4.RotateX(breath), Matrix);
                Matrix.c3 = origin;
            }
            if (Root.ReactionRemaining > 0 && (Bone == Graph.Spine || Bone == Graph.Neck))
            {
                float Age = 1 - Root.ReactionRemaining;
                float Strength = math.smoothstep(0, 0.16f, Age) * (1 - math.smoothstep(0.23f, 0.88f, Age));
                if (Bone == Graph.Neck)
                {
                    Strength = 0.55f * math.smoothstep(0.08f, 0.29f, Age) * (1 - math.smoothstep(0.32f, 1, Age));
                }
                float4 Origin = Matrix.c3;
                Matrix = math.mul(new float4x4(quaternion.EulerXYZ(Root.Recoil * Strength), float3.zero), Matrix);
                Matrix.c3 = Origin;
            }
            Poses[Bone] = new CharacterPoseMatrix { Value = Matrix };
        }
        float4x4 RightHand = math.mul(Root.WorldMatrix, Poses[Graph.RightHand].Value);
        float4x4 LeftHand = math.mul(Root.WorldMatrix, Poses[Graph.LeftHand].Value);
        if (bEnemy)
        {
            Hands.Right = RightHand;
            Hands.Left = LeftHand;
            return;
        }
        float4x4 Grip = float4x4.TRS(Data.WeaponOffset, Data.WeaponRotation, new float3(Data.WeaponScale));
        Hands.Right = math.mul(RightHand, Grip);
        Hands.Left = math.mul(LeftHand, Grip);
        if (Root.Mode == CharacterVisualRoot.GatheringMode)
        {
            float3 UpperGrip = math.transform(RightHand, new float3(0.055f, 0, 0));
            float3 LowerGrip = math.transform(LeftHand, new float3(-0.055f, 0, 0));
            quaternion ShovelRotation = quaternion.LookRotationSafe(LowerGrip - UpperGrip, RightHand.c2.xyz);
            Hands.Shovel = float4x4.TRS(UpperGrip, ShovelRotation, new float3(OwnerTransform.Scale * Root.Scale));
        }
    }

    private quaternion EnemyPose(ref CharacterVisualRoot Root, LocalTransform Owner,
        CombatImpactState Impact, EnemyCombatAttackState Attack, float Contact, float3 ModelPelvis)
    {
        const float ChargeEnd = 0.72f;
        ref EnemyMotionState Motion = ref Root.Enemy;
        EnemyCombatTuning Tuning = EnemyTuning[Root.Owner];
        Root.Weapon = math.select(Tuning.Kind, 0, Tuning.Kind == EnemyCombatConfiguration.ShieldBearer);
        if (Attack.Sequence > Root.AttackSequence || Attack.Phase == 0)
        {
            Motion.bInterrupted = false;
        }
        Root.AttackSequence = math.max(Attack.Sequence, Root.AttackSequence);
        float2 Heading = math.forward(Owner.Rotation).xz;
        if (Root.Initialized != 0)
        {
            Heading = math.normalizesafe(Root.WorldMatrix.c2.xz, Heading);
            float3 Displacement = Owner.Position - Root.PreviousPosition;
            if (Impact.SkeletalFlight != 0)
            {
                float3 PreviousPelvis = math.transform(Root.WorldMatrix, ModelPelvis);
                Displacement = Impact.PelvisPosition - PreviousPelvis;
            }
            float3 Velocity = Displacement / Delta;
            Velocity *= math.min(1, 16 / math.max(0.01f, math.length(Velocity)));
            Motion.Velocity = math.lerp(Motion.Velocity, Velocity, 1 - math.exp(-17 * Delta));
        }
        Root.Speed = math.length(Motion.Velocity.xz);
        if (Impact.SkeletalFlight != 0 || Impact.PushRemaining > 0)
        {
            Motion.bInterrupted = true;
            Motion.KnockbackProgress = math.min(0.55f, Motion.KnockbackProgress + Delta * 0.85f);
        }
        else if (Motion.KnockbackProgress > 0)
        {
            Motion.KnockbackProgress = math.max(0.55f, Motion.KnockbackProgress) + Delta * 0.96f;
            if (Motion.KnockbackProgress >= 1 || Attack.Phase == 1)
            {
                Motion.KnockbackProgress = 0;
            }
        }
        if (Motion.KnockbackProgress > 0)
        {
            Root.Mode = 6;
            Root.Speed = 0;
            Root.Progress = Motion.KnockbackProgress;
        }
        else if (Attack.Phase == 1)
        {
            Root.Mode = 1;
            Root.Progress = (1 - math.saturate(Attack.Remaining / Tuning.WindupSeconds)) * Contact;
        }
        else if (Attack.Phase == 3)
        {
            Root.Mode = 1;
            Root.Progress = math.lerp(Contact, ChargeEnd, 1 - math.saturate(Attack.Remaining / Tuning.DashDuration));
        }
        else if (Attack.Phase == 2 && !Motion.bInterrupted && Attack.Sequence != 0)
        {
            float RecoveryStart = Contact;
            if (Tuning.Kind == 2)
            {
                RecoveryStart = ChargeEnd;
            }
            float Recovery = (Tuning.RecoverySeconds - Attack.Remaining) / (Tuning.RecoverySeconds * 0.42f);
            if (Recovery < 1)
            {
                Root.Mode = 1;
                Root.Progress = math.lerp(RecoveryStart, 1, math.saturate(Recovery));
            }
        }
        if (Tuning.Kind == EnemyCombatConfiguration.ShieldBearer)
        {
            Heading = math.normalizesafe(Attack.Direction, new float2(0, 1));
        }
        else if (Root.Mode == 1)
        {
            Heading = Attack.Direction;
        }
        else if (Root.Mode == 0)
        {
            float2 Desired = Heading;
            if (Root.Speed > 0.28f)
            {
                Desired = Motion.Velocity.xz;
            }
            else if (Positions.TryGetComponent(Attack.Target, out LocalTransform Target))
            {
                Desired = (Target.Position - Owner.Position).xz;
            }
            Desired = math.normalizesafe(Desired, Heading);
            float Angle = math.atan2(Heading.y * Desired.x - Heading.x * Desired.y, math.dot(Heading, Desired));
            float MaximumTurn = math.min(math.PI, Delta * 10);
            if (Root.Initialized == 0)
            {
                MaximumTurn = math.PI;
            }
            Heading = math.rotate(quaternion.RotateY(math.clamp(Angle, -MaximumTurn, MaximumTurn)),
                new float3(Heading.x, 0, Heading.y)).xz;
        }
        return quaternion.LookRotationSafe(new float3(Heading.x, 0, Heading.y), math.up());
    }

    private void UpdateReaction(ref CharacterVisualRoot Root, CombatHealth HealthState, CombatImpactState Impact, quaternion Facing, bool bHeavy)
    {
        Root.ReactionRemaining = math.max(0, Root.ReactionRemaining - Delta / 0.34f);
        if (HealthState.HitSequence > Root.HitSequence)
        {
            Root.HitSequence = HealthState.HitSequence;
            if (Root.Initialized != 0 || Impact.FlashRemaining > 0)
            {
                float3 Local = math.rotate(math.inverse(Facing), new float3(Impact.Direction.x, 0, Impact.Direction.y));
                float Strength = math.lerp(0.15f, 0.45f, math.saturate(Impact.LastDamage * 2 / math.max(1, HealthState.Maximum)));
                if (bHeavy)
                {
                    Strength *= 0.72f;
                }
                if (Root.Mode != 0)
                {
                    Strength *= 0.35f;
                }
                float Twist = math.select(-0.45f, 0.45f, (Root.HitSequence & 1) != 0);
                Root.Recoil = new float3(Local.z, Local.x * 0.6f + Twist, -Local.x) * Strength;
                Root.ReactionRemaining = 1;
            }
        }
    }

    private static void Set(DynamicBuffer<CharacterAnimationParameter> Parameters, int Index, float Value)
    {
        if (Index >= 0)
        {
            Parameters[Index] = new CharacterAnimationParameter { Value = Value };
        }
    }

    private static float Duration(ref CharacterAnimationGraph Graph, CharacterAnimationState State, DynamicBuffer<CharacterAnimationParameter> Parameters)
    {
        SelectMotions(ref Graph, State, Parameters, out int Lower, out int Upper, out float Weight);
        CharacterAnimationMotion First = Graph.Motions[Lower];
        CharacterAnimationMotion Second = Graph.Motions[Upper];
        float Speed = State.Speed;
        if (State.UsesSpeed != 0)
        {
            Speed *= Parameters[State.SpeedParameter].Value;
        }
        return math.max(0.0001f, math.lerp(Graph.Clips[First.Clip].Duration / First.Speed, Graph.Clips[Second.Clip].Duration / Second.Speed, Weight) / math.max(0.0001f, Speed));
    }

    private static CharacterBonePose SampleState(ref CharacterAnimationGraph Graph, int StateIndex, float Time, float Progress,
        DynamicBuffer<CharacterAnimationParameter> Parameters, int Bone)
    {
        CharacterAnimationState State = Graph.States[StateIndex];
        float Normalized = Time;
        if (State.UsesTime != 0)
        {
            Normalized = Parameters[State.TimeParameter].Value;
            if (State.TimeParameter == Graph.ProgressParameter)
            {
                Normalized = Progress;
            }
        }
        SelectMotions(ref Graph, State, Parameters, out int Lower, out int Upper, out float Weight);
        CharacterBonePose First = SampleClip(ref Graph, Graph.Motions[Lower], Normalized, State.UsesTime == 0, Bone);
        if (Lower == Upper)
        {
            return First;
        }
        return Blend(First, SampleClip(ref Graph, Graph.Motions[Upper], Normalized, State.UsesTime == 0, Bone), Weight);
    }

    private static void SelectMotions(ref CharacterAnimationGraph Graph, CharacterAnimationState State,
        DynamicBuffer<CharacterAnimationParameter> Parameters, out int Lower, out int Upper, out float Weight)
    {
        Lower = State.FirstMotion;
        Upper = Lower;
        Weight = 0;
        if (State.MotionCount > 1)
        {
            float Value = Parameters[Graph.Motions[Lower].Parameter].Value;
            for (int Index = 1; Index < State.MotionCount; Index++)
            {
                Upper = State.FirstMotion + Index;
                float Threshold = Graph.Motions[Upper].Threshold;
                if (Value <= Threshold)
                {
                    Weight = math.saturate((Value - Graph.Motions[Lower].Threshold) / (Threshold - Graph.Motions[Lower].Threshold));
                    break;
                }
                Lower = Upper;
            }
        }
    }

    private static CharacterBonePose SampleClip(ref CharacterAnimationGraph Graph, CharacterAnimationMotion Motion, float Normalized, bool bLoop, int Bone)
    {
        CharacterAnimationClip Clip = Graph.Clips[Motion.Clip];
        if (bLoop && Clip.Loop != 0)
        {
            Normalized = math.frac(Normalized);
        }
        float Frame = math.saturate(Normalized) * (Clip.FrameCount - 1);
        int First = (int)Frame;
        int Second = math.min(First + 1, Clip.FrameCount - 1);
        return Blend(Graph.Poses[(Clip.FirstFrame + First) * Graph.BoneCount + Bone], Graph.Poses[(Clip.FirstFrame + Second) * Graph.BoneCount + Bone], Frame - First);
    }

    private static CharacterBonePose Blend(CharacterBonePose First, CharacterBonePose Second, float Weight)
    {
        return new CharacterBonePose { Position = math.lerp(First.Position, Second.Position, Weight), Rotation = math.slerp(First.Rotation, Second.Rotation, Weight), Scale = math.lerp(First.Scale, Second.Scale, Weight) };
    }
}

[BurstCompile]
public partial struct CharacterSkinJob : IJobEntity
{
    [ReadOnly] public BufferLookup<CharacterPoseMatrix> Poses;

    private void Execute(in CharacterSkinData Data, DynamicBuffer<SkinMatrix> Matrices)
    {
        DynamicBuffer<CharacterPoseMatrix> Pose = Poses[Data.Root];
        ref CharacterSkinBinding Binding = ref Data.Binding.Value;
        for (int Index = 0; Index < Matrices.Length; Index++)
        {
            float4x4 Matrix = math.mul(Binding.RootInverse, math.mul(Pose[Binding.Bones[Index]].Value, Binding.BindPoses[Index]));
            Matrices[Index] = new SkinMatrix { Value = new float3x4(Matrix.c0.xyz, Matrix.c1.xyz, Matrix.c2.xyz, Matrix.c3.xyz) };
        }
    }
}

[BurstCompile]
public partial struct CharacterRenderJob : IJobEntity
{
    [ReadOnly] public ComponentLookup<CharacterVisualRoot> Roots;

    private void Execute(ref LocalToWorld Transform, in CharacterRenderTransform Binding)
    {
        Transform.Value = math.mul(Roots[Binding.Root].WorldMatrix, Binding.LocalMatrix);
    }
}

[BurstCompile]
public partial struct CharacterColorJob : IJobEntity
{
    [ReadOnly] public ComponentLookup<CharacterVisualRoot> Roots;
    [ReadOnly] public ComponentLookup<CombatImpactState> Impacts;
    [ReadOnly] public ComponentLookup<CombatHealth> Health;
    [ReadOnly] public ComponentLookup<EnemyCombatTuning> Enemies;
    [ReadOnly] public ComponentLookup<EnemyCombatAttackState> Attacks;
    [ReadOnly] public ComponentLookup<HeroActionState> Actions;
    public float FlashDuration;
    public bool bLinear;

    private void Execute(ref URPMaterialPropertyBaseColor Color, ref CharacterCorpseDissolve Dissolve, ref CharacterCombatLight Light,
        ref CharacterUpgradeColor Upgrade, ref CharacterWounds wounds, in CharacterRenderTransform Binding)
    {
        CharacterVisualRoot Root = Roots[Binding.Root];
        float4 Tint = Root.Color;
        Dissolve.Value = 0;
        Light.Value = float4.zero;
        Upgrade.Value = float4.zero;
        wounds.Value = 0;
        if (Actions.TryGetComponent(Root.Owner, out HeroActionState Action))
        {
            if (Health.TryGetComponent(Root.Owner, out CombatHealth hp) && hp.Maximum > 0)
            {
                wounds.Value = 1 - math.smoothstep(0.05f, 0.52f, hp.Current / hp.Maximum);
            }
            Upgrade.Value = CombatRenderColor.UpgradeColor(Action.HealthUpgrades);
            if (bLinear)
            {
                Upgrade.Value = CombatRenderColor.ToLinear(Upgrade.Value);
            }
        }
        bool bEnemy = Enemies.HasComponent(Root.Owner);
        if (Attacks.TryGetComponent(Root.Owner, out EnemyCombatAttackState Attack) && Attack.Phase == 1)
        {
            float Charge = 1 - math.saturate(Attack.Remaining / Enemies[Root.Owner].WindupSeconds);
            Light.Value.w = math.lerp(0.12f, 1, Charge * Charge);
            Tint = math.lerp(Tint, new float4(1, 0.28f, 0.13f, 1), 0.13f + Charge * 0.25f);
        }
        if (Impacts.TryGetComponent(Root.Owner, out CombatImpactState Impact))
        {
            float Flash = math.saturate(Impact.FlashRemaining / FlashDuration);
            if (bEnemy)
            {
                Light.Value.xy = -Impact.Direction;
                Light.Value.z = Flash * Flash;
            }
            else
            {
                Tint.xyz = math.lerp(Tint.xyz, new float3(1.8f), Flash);
            }
            if (Impact.DeathElapsed > 0 && bEnemy)
            {
                Light.Value.w = 0;
                Dissolve.Value = math.unlerp(
                    CombatFeelConfiguration.EnemyCorpseLifetime - CombatFeelConfiguration.EnemyCorpseDissolveDuration,
                    CombatFeelConfiguration.EnemyCorpseLifetime, Impact.DeathElapsed);
                Dissolve.Value = math.saturate(Dissolve.Value);
            }
        }
        if (bLinear)
        {
            Tint = CombatRenderColor.ToLinear(Tint);
        }
        Color.Value = Tint;
    }
}
#endif
