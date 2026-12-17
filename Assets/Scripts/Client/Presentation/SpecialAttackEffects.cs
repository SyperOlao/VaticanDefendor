#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Pool;
using VaticanDefendor;
using VaticanDefendor.Combat;

public partial class EcsWorldPresentationSystem
{
    private const int MaximumImportedEffects = 32;
    private readonly List<ImportedEffectPlayback> _importedEffectInstances = new();
    private readonly Dictionary<GameObject, ObjectPool<ImportedEffectPlayback>> _importedEffectPools = new();
    private ImportedCombatEffects _importedCombatEffects;
    private bool _importedEffectsPaused;

    private sealed class ImportedEffectPlayback
    {
        public GameObject Instance;
        public ParticleSystem[] Particles;
        public AudioSource[] Audio;
        public SquigglyFish.FX.FxPlayer Player;
        public ObjectPool<ImportedEffectPlayback> Pool;
        public float Remaining;
        public float TravelRemaining;
        public float TravelSpeed;
        public Vector3 Direction;
    }

    private ImportedCombatEffects CombatEffectAssets()
    {
        if (_importedCombatEffects == null)
        {
            _importedCombatEffects = Resources.Load<ImportedCombatEffects>("ImportedCombatEffects");
        }
        return _importedCombatEffects;
    }

    private void AddImportedBloodSpatter(float3 Position, float2 Direction, RiverMapConfiguration Map)
    {
        ImportedCombatEffects Effects = CombatEffectAssets();
        if (Effects != null && _importedEffectInstances.Count < MaximumImportedEffects - 8)
        {
            PlayImportedEffect(Effects.BloodSpatter, OnGround(Position, Map), Direction, 0.65f, 2.1f);
        }
    }

    private void AddSpecialAttackEffects(float3 Position, HeroActionState Action, WorldVisualFeedback Previous, RiverMapConfiguration Map)
    {
        bool bSpearStart = Action.SpecialWeaponIndex == 1 && Action.MotionKind == 2 && Previous.MotionKind != 2;
        if (!bSpearStart && Action.SpecialSequence <= Previous.SpecialSequence)
        {
            return;
        }
        ImportedCombatEffects Effects = CombatEffectAssets();
        if (Effects == null)
        {
            return;
        }
        if (bSpearStart)
        {
            float3 Origin = Position;
            if (Action.HasMotionOrigin != 0)
            {
                Origin.xz = Action.MotionOrigin;
            }
            PlayImportedEffect(Effects.SpearTrail, OnGround(Origin, Map) + new float3(0, 0.65f, 0),
                Action.AttackDirection, math.clamp(Action.MotionDistance / 4f, 0.6f, 1.35f), 1.2f, Action.MotionDistance);
        }
        if (Action.SpecialSequence <= Previous.SpecialSequence)
        {
            return;
        }

        float Scale = math.clamp(Action.SpecialVisualRadius / 3f, 0.55f, 1.75f);
        float3 Ground = OnGround(Position, Map);
        if (Action.GuardRemaining > 0 && Action.SpecialVisualRemaining <= 0)
        {
            PlayImportedEffect(Effects.Defense, Ground + new float3(0, 0.8f, 0), Action.Facing, Scale, 1.2f);
        }
        else if (Action.SpecialWeaponIndex == 1)
        {
            float2 Direction = math.normalizesafe(Action.Facing);
            float3 Tip = Ground + new float3(Direction.x, 0, Direction.y) * 0.6f;
            PlayImportedEffect(Effects.SpearFinish, Tip + new float3(0, 0.65f, 0), Direction, Scale, 1.2f);
        }
        else if (Action.SpecialWeaponIndex == 2)
        {
            PlayImportedEffect(Effects.AxeShockwave, Ground, Action.Facing, Scale, 1.3f);
            PlayImportedEffect(Effects.AxeImpact, Ground, Action.Facing, Scale, 1.2f);
        }
        else
        {
            PlayImportedEffect(Effects.SwordSweep, Ground + new float3(0, 0.65f, 0), Action.Facing, Scale, 1.1f);
        }
    }

    private void PlayImportedEffect(GameObject Prefab, float3 Position, float2 Direction, float Scale, float Lifetime,
        float TravelDistance = 0)
    {
        if (Prefab == null || _bloodCamera == null || _importedEffectsPaused || _importedEffectInstances.Count >= MaximumImportedEffects)
        {
            return;
        }

        float2 Heading = math.normalizesafe(Direction, new float2(0, 1));
        Quaternion Rotation = Quaternion.Euler(0, math.atan2(Heading.x, Heading.y) * Mathf.Rad2Deg, 0);
        if (!_importedEffectPools.TryGetValue(Prefab, out ObjectPool<ImportedEffectPlayback> Pool))
        {
            Pool = new ObjectPool<ImportedEffectPlayback>(() => CreateImportedEffect(Prefab),
                actionOnRelease: ReleaseImportedEffect, actionOnDestroy: Playback => Object.Destroy(Playback.Instance),
                defaultCapacity: 2, maxSize: 8);
            _importedEffectPools.Add(Prefab, Pool);
        }
        ImportedEffectPlayback Playback = Pool.Get();
        Playback.Pool = Pool;
        Playback.Instance.transform.SetPositionAndRotation(Position, Rotation * Prefab.transform.localRotation);
        Playback.Instance.transform.localScale = Prefab.transform.localScale * Scale;
        Playback.Remaining = Lifetime;
        Playback.TravelRemaining = TravelDistance;
        Playback.TravelSpeed = TravelDistance / 0.3f;
        Playback.Direction = Rotation * Vector3.forward;
        Playback.Instance.SetActive(true);
        if (Playback.Player != null)
        {
            Playback.Player.Play();
        }
        else
        {
            foreach (ParticleSystem Particle in Playback.Particles)
            {
                Particle.Play(false);
            }
        }
        _importedEffectInstances.Add(Playback);
    }

    private ImportedEffectPlayback CreateImportedEffect(GameObject Prefab)
    {
        GameObject Instance = Object.Instantiate(Prefab);
        Instance.SetActive(false);
        foreach (Transform Child in Instance.GetComponentsInChildren<Transform>(true))
        {
            Child.gameObject.layer = _buildingBattleLayer;
        }
        var Playback = new ImportedEffectPlayback
        {
            Instance = Instance,
            Particles = Instance.GetComponentsInChildren<ParticleSystem>(true),
            Audio = Instance.GetComponentsInChildren<AudioSource>(true),
            Player = Instance.GetComponent<SquigglyFish.FX.FxPlayer>()
        };
        if (Playback.Player != null)
        {
            Playback.Player.destroyWhenDone = false;
            Playback.Player.playOnEnable = false;
            Playback.Player.CancelInvoke();
        }
        foreach (ParticleSystem Particle in Playback.Particles)
        {
            ParticleSystem.MainModule Main = Particle.main;
            Main.stopAction = ParticleSystemStopAction.None;
            Main.loop = false;
        }
        ReleaseImportedEffect(Playback);
        return Playback;
    }

    private static void ReleaseImportedEffect(ImportedEffectPlayback Playback)
    {
        foreach (ParticleSystem Particle in Playback.Particles)
        {
            Particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        foreach (AudioSource Source in Playback.Audio)
        {
            Source.Stop();
        }
        Playback.Instance.SetActive(false);
    }

    private void UpdateImportedCombatEffects(float Delta)
    {
        bool bPaused = Delta <= 0;
        for (int Index = _importedEffectInstances.Count - 1; Index >= 0; Index--)
        {
            ImportedEffectPlayback Playback = _importedEffectInstances[Index];
            Playback.Remaining -= Delta;
            if (Playback.Instance == null || Playback.Remaining <= 0)
            {
                Playback.Pool.Release(Playback);
                _importedEffectInstances.RemoveAt(Index);
                continue;
            }
            if (Playback.TravelRemaining > 0 && Delta > 0)
            {
                float Distance = math.min(Playback.TravelRemaining, Playback.TravelSpeed * Delta);
                Playback.Instance.transform.position += Playback.Direction * Distance;
                Playback.TravelRemaining -= Distance;
            }
            if (_importedEffectsPaused != bPaused)
            {
                foreach (ParticleSystem Particle in Playback.Particles)
                {
                    if (Particle == null)
                    {
                        continue;
                    }
                    if (bPaused && Particle.isPlaying)
                    {
                        Particle.Pause(false);
                    }
                    else if (!bPaused && Particle.isPaused)
                    {
                        Particle.Play(false);
                    }
                }
                foreach (AudioSource Source in Playback.Audio)
                {
                    if (Source == null)
                    {
                        continue;
                    }
                    if (bPaused)
                    {
                        Source.Pause();
                    }
                    else
                    {
                        Source.UnPause();
                    }
                }
            }
        }
        _importedEffectsPaused = bPaused;
    }

    private void DisposeImportedCombatEffects()
    {
        foreach (ImportedEffectPlayback Playback in _importedEffectInstances)
        {
            Playback.Pool.Release(Playback);
        }
        _importedEffectInstances.Clear();
        foreach (ObjectPool<ImportedEffectPlayback> Pool in _importedEffectPools.Values)
        {
            Pool.Dispose();
        }
        _importedEffectPools.Clear();
    }
}
#endif
