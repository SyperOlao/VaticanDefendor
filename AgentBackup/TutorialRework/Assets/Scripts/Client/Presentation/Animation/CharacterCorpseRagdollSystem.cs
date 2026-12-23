#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.SceneManagement;
using VaticanDefendor.Combat;
using VaticanDefendor.Session;

[WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.Presentation)]
[UpdateInGroup(typeof(PresentationSystemGroup))]
[UpdateAfter(typeof(EcsWorldPresentationSystem))]
[UpdateAfter(typeof(RiverWorldPresentationSystem))]
[UpdateBefore(typeof(CharacterAnimationSystem))]
public partial class CharacterCorpseRagdollSystem : SystemBase
{
    private const float PhysicsStep = 1f / 90f;
    private static readonly string[] TemplateNames = { "Demon", "BossDemon", "ArmoredDemon", "Demon", "Player" };
    private readonly Dictionary<Entity, Corpse> _corpses = new();
    private readonly List<Entity> _removed = new();
    private readonly GameObject[] _templates = new GameObject[TemplateNames.Length];
    private Scene _scene;
    private PhysicsScene _physics;
    private MeshCollider _ground;
    private int _terrainRevision;
    private float _remainingTime;
    private int _movingCorpses;

    private sealed class Corpse
    {
        public Entity Owner;
        public GameObject PhysicsRoot;
        public Rigidbody[] Bodies;
        public Rigidbody[] BodiesByBone;
        public float4x4[] LocalBones;
        public float3[] WorldBoneScales;
        public float QuietTime;
        public float Age;
    }

    protected override void OnCreate()
    {
        RequireForUpdate<CharacterVisualRoot>();
    }

    protected override void OnUpdate()
    {
        var Terrain = World.GetExistingSystemManaged<RiverWorldPresentationSystem>();
        if (Terrain == null || Terrain.GroundMesh == null)
        {
            return;
        }

        float Delta = math.min(UnityEngine.Time.deltaTime, 0.1f);
        if (SystemAPI.TryGetSingleton(out RunActivityState Activity))
        {
            Delta *= Activity.Speed;
            if (Activity.Paused != 0 || Activity.Terminal != 0)
            {
                Delta = 0;
            }
        }

        foreach (var Entry in _corpses)
        {
            if (!EntityManager.HasComponent<CharacterVisualRoot>(Entry.Key))
            {
                Release(Entry.Value);
                _removed.Add(Entry.Key);
            }
            else if (EntityManager.HasComponent<CombatHealth>(Entry.Value.Owner) &&
                EntityManager.GetComponentData<CombatHealth>(Entry.Value.Owner).Dead == 0)
            {
                Release(Entry.Value);
                CharacterVisualRoot Root = EntityManager.GetComponentData<CharacterVisualRoot>(Entry.Key);
                Root.Initialized = 0;
                Root.Time = 0;
                Root.PreviousTime = 0;
                Root.TransitionTime = 0;
                Root.TransitionDuration = 0;
                Root.Speed = 0;
                Root.SkeletalBlend = 0;
                Root.DashRecovery = 0;
                Root.Recoil = float3.zero;
                Root.ReactionRemaining = 0;
                Root.HitSequence = EntityManager.GetComponentData<CombatHealth>(Entry.Value.Owner).HitSequence;
                EntityManager.SetComponentData(Entry.Key, Root);
                _removed.Add(Entry.Key);
            }
        }
        foreach (Entity Removed in _removed)
        {
            _corpses.Remove(Removed);
        }
        _removed.Clear();

        foreach (var (Root, Graph, Poses, Rig) in SystemAPI.Query<RefRW<CharacterVisualRoot>, RefRO<CharacterAnimationGraphData>,
            DynamicBuffer<CharacterPoseMatrix>>().WithEntityAccess())
        {
            Entity Owner = Root.ValueRO.Owner;
            if (!_corpses.ContainsKey(Rig) && EntityManager.HasComponent<CombatHealth>(Owner) &&
                EntityManager.GetComponentData<CombatHealth>(Owner).Dead != 0)
            {
                PrepareGround(Terrain);
                _corpses.Add(Rig, Activate(Owner, ref Root.ValueRW, Graph.ValueRO, Poses, Delta));
                _movingCorpses++;
            }
        }

        if (_movingCorpses == 0 || Delta <= 0)
        {
            return;
        }

        PrepareGround(Terrain);
        _remainingTime += Delta;
        while (_remainingTime >= PhysicsStep)
        {
            _physics.Simulate(PhysicsStep);
            _remainingTime -= PhysicsStep;
        }

        foreach (var Entry in _corpses)
        {
            Corpse Body = Entry.Value;
            if (Body.PhysicsRoot == null)
            {
                continue;
            }

            Entity Rig = Entry.Key;
            CharacterVisualRoot Root = EntityManager.GetComponentData<CharacterVisualRoot>(Rig);
            CharacterAnimationGraphData Animation = EntityManager.GetComponentData<CharacterAnimationGraphData>(Rig);
            ref CharacterAnimationGraph Graph = ref Animation.Value.Value;
            DynamicBuffer<CharacterPoseMatrix> Poses = EntityManager.GetBuffer<CharacterPoseMatrix>(Rig);
            float3 Pelvis = Body.BodiesByBone[Graph.Pelvis].position;
            Root.WorldMatrix.c3.xyz = Pelvis;
            EntityManager.SetComponentData(Rig, Root);
            CopyPose(Body, Root.WorldMatrix, ref Graph, Poses);

            Body.Age += Delta;
            bool bMoving = false;
            foreach (Rigidbody Bone in Body.Bodies)
            {
                if (!Bone.IsSleeping() && (Bone.linearVelocity.sqrMagnitude > 0.025f || Bone.angularVelocity.sqrMagnitude > 0.2f))
                {
                    bMoving = true;
                    break;
                }
            }
            if (bMoving)
            {
                Body.QuietTime = 0;
            }
            else
            {
                Body.QuietTime += Delta;
            }
            if (Body.Age >= 0.6f && Body.QuietTime >= 0.32f)
            {
                var Presentation = World.GetExistingSystemManaged<EcsWorldPresentationSystem>();
                var Map = Presentation.Surface;
                if (Map == null || Map.Height(Pelvis.x, Pelvis.z) > Map.WaterLevel + 0.015f)
                {
                    Presentation.AddBloodPool(Pelvis, (uint)Body.Owner.Index);
                }
                Release(Body);
            }
        }
    }

    private void PrepareGround(RiverWorldPresentationSystem Terrain)
    {
        if (!_scene.IsValid())
        {
            _scene = SceneManager.CreateScene("Corpse physics " + World.SequenceNumber, new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            _physics = _scene.GetPhysicsScene();
            var Ground = new GameObject("Ragdoll terrain");
            SceneManager.MoveGameObjectToScene(Ground, _scene);
            _ground = Ground.AddComponent<MeshCollider>();
        }
        if (_ground.sharedMesh == null || _terrainRevision != Terrain.TerrainRevision)
        {
            _ground.sharedMesh = null;
            _ground.sharedMesh = Terrain.GroundMesh;
            _terrainRevision = Terrain.TerrainRevision;
        }
    }

    private Corpse Activate(Entity Owner, ref CharacterVisualRoot Root, CharacterAnimationGraphData Animation,
        DynamicBuffer<CharacterPoseMatrix> Poses, float Delta)
    {
        ref CharacterAnimationGraph Graph = ref Animation.Value.Value;
        LocalTransform Location = EntityManager.GetComponentData<LocalTransform>(Owner);
        float3 Travel = Root.Enemy.Velocity;
        if (EntityManager.HasComponent<HeroActionState>(Owner) && Root.Initialized != 0)
        {
            Travel = (Location.Position - Root.PreviousPosition) / math.max(0.001f, Delta);
        }
        if (Root.Initialized == 0)
        {
            Root.WorldMatrix = float4x4.TRS(Location.Position, Location.Rotation, new float3(Location.Scale * Root.Scale));
            CharacterAnimationMotion Motion = Graph.Motions[Graph.States[Graph.DefaultState].FirstMotion];
            int PoseOffset = Graph.Clips[Motion.Clip].FirstFrame * Graph.BoneCount;
            for (int Bone = 0; Bone < Graph.BoneCount; Bone++)
            {
                CharacterBonePose Rest = Graph.Poses[PoseOffset + Bone];
                float4x4 Matrix = float4x4.TRS(Rest.Position, Rest.Rotation, Rest.Scale);
                int Parent = Graph.Parents[Bone];
                if (Parent >= 0)
                {
                    Matrix = math.mul(Poses[Parent].Value, Matrix);
                }
                Poses[Bone] = new CharacterPoseMatrix { Value = Matrix };
            }
            Root.Initialized = 1;
        }
        else
        {
            Root.WorldMatrix.c3.xyz += Location.Position - Root.PreviousPosition;
        }
        Root.PreviousPosition = Location.Position;
        Root.Mode = 0;
        Root.Progress = 0;
        Root.Attack = 0;
        Root.DashRecovery = 0;

        int Kind = TemplateNames.Length - 1;
        if (EntityManager.HasComponent<EnemyCombatTuning>(Owner))
        {
            Kind = EntityManager.GetComponentData<EnemyCombatTuning>(Owner).Kind;
        }
        if (Kind == VaticanDefendor.EnemyCombatConfiguration.ShieldBearer)
        {
            Kind = 0;
        }
        if (_templates[Kind] == null)
        {
            _templates[Kind] = Resources.Load<GameObject>("EnemyRagdolls/" + TemplateNames[Kind]);
        }
        var PhysicsRoot = Object.Instantiate(_templates[Kind]);
        SceneManager.MoveGameObjectToScene(PhysicsRoot, _scene);
        var Body = new Corpse
        {
            Owner = Owner, PhysicsRoot = PhysicsRoot, Bodies = PhysicsRoot.GetComponentsInChildren<Rigidbody>(),
            BodiesByBone = new Rigidbody[Graph.BoneCount], LocalBones = new float4x4[Graph.BoneCount],
            WorldBoneScales = new float3[Graph.BoneCount]
        };

        for (int Bone = 0; Bone < Graph.BoneCount; Bone++)
        {
            float4x4 Matrix = Poses[Bone].Value;
            int Parent = Graph.Parents[Bone];
            if (Parent >= 0)
            {
                Matrix = math.mul(math.inverse(Poses[Parent].Value), Matrix);
            }
            Body.LocalBones[Bone] = Matrix;
        }

        foreach (Rigidbody BoneBody in Body.Bodies)
        {
            int Bone = int.Parse(BoneBody.name, CultureInfo.InvariantCulture);
            Body.BodiesByBone[Bone] = BoneBody;
            var WorldMatrix = (Matrix4x4)math.mul(Root.WorldMatrix, Poses[Bone].Value);
            BoneBody.transform.SetPositionAndRotation(WorldMatrix.GetColumn(3), WorldMatrix.rotation);
            Body.WorldBoneScales[Bone] = WorldMatrix.lossyScale;
        }

        Collider[] Colliders = PhysicsRoot.GetComponentsInChildren<Collider>();
        for (int First = 0; First < Colliders.Length; First++)
        {
            for (int Second = First + 1; Second < Colliders.Length; Second++)
            {
                Physics.IgnoreCollision(Colliders[First], Colliders[Second]);
            }
        }

        CombatImpactState Impact = EntityManager.GetComponentData<CombatImpactState>(Owner);
        CombatHealth Health = EntityManager.GetComponentData<CombatHealth>(Owner);
        float2 Heading = math.normalizesafe(Impact.Direction, -math.normalizesafe(Root.WorldMatrix.c2.xz, new float2(0, 1)));
        float Severity = math.sqrt(math.saturate(Impact.LastDamage / math.max(1, Health.Maximum)));
        float Response = math.select(1f, 0.69f, Kind == 1);
        if (Root.SkeletalBlend == 0)
        {
            Travel.y = 0;
            Travel *= 0.34f;
        }
        Travel *= math.min(1, 5 / math.max(0.01f, math.length(Travel)));
        Vector3 Direction = new Vector3(Heading.x, 0, Heading.y);
        Vector3 Velocity = (Vector3)Travel + Response * (Direction * (0.68f + 1.65f * Severity) + Vector3.up * (1.55f * Severity));
        float Offset = math.select(-0.09f, 0.09f, (math.hash(new uint2((uint)Owner.Index, Health.HitSequence)) & 1) != 0);
        foreach (Rigidbody BoneBody in Body.Bodies)
        {
            if (BoneBody.TryGetComponent(out CharacterJoint Joint))
            {
                Joint.autoConfigureConnectedAnchor = false;
                Joint.connectedAnchor = Joint.connectedBody.transform.InverseTransformPoint(BoneBody.transform.TransformPoint(Joint.anchor));
            }
        }
        foreach (Rigidbody BoneBody in Body.Bodies)
        {
            BoneBody.isKinematic = false;
            BoneBody.linearVelocity = Velocity;
            BoneBody.maxDepenetrationVelocity = 2f;
            BoneBody.sleepThreshold = 0.02f;
        }
        Rigidbody PelvisBody = Body.BodiesByBone[Graph.Pelvis];
        Vector3 Contact = PelvisBody.worldCenterOfMass + Vector3.up * 0.22f + Vector3.Cross(Vector3.up, Direction) * Offset;
        PelvisBody.AddForceAtPosition(Direction * ((0.95f + Severity) * Response), Contact, ForceMode.VelocityChange);
        return Body;
    }

    private static void CopyPose(Corpse Body, float4x4 Root, ref CharacterAnimationGraph Graph,
        DynamicBuffer<CharacterPoseMatrix> Poses)
    {
        float4x4 WorldToModel = math.inverse(Root);
        for (int Bone = 0; Bone < Graph.BoneCount; Bone++)
        {
            Rigidbody BoneBody = Body.BodiesByBone[Bone];
            float4x4 Matrix = Body.LocalBones[Bone];
            if (BoneBody != null)
            {
                Matrix = math.mul(WorldToModel, float4x4.TRS(BoneBody.position, BoneBody.rotation, Body.WorldBoneScales[Bone]));
            }
            else if (Graph.Parents[Bone] >= 0)
            {
                Matrix = math.mul(Poses[Graph.Parents[Bone]].Value, Matrix);
            }
            Poses[Bone] = new CharacterPoseMatrix { Value = Matrix };
        }
    }

    private void Release(Corpse Body)
    {
        if (Body.PhysicsRoot != null)
        {
            Body.PhysicsRoot.SetActive(false);
            Object.Destroy(Body.PhysicsRoot);
            Body.PhysicsRoot = null;
            Body.Bodies = null;
            Body.BodiesByBone = null;
            Body.LocalBones = null;
            Body.WorldBoneScales = null;
            _movingCorpses--;
        }
    }

    protected override void OnDestroy()
    {
        if (_scene.IsValid() && _scene.isLoaded)
        {
            SceneManager.UnloadSceneAsync(_scene);
        }
    }
}
#endif
