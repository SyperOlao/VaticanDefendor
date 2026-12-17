#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Pool;
using VaticanDefendor;
using VaticanDefendor.Combat;

public partial class EcsWorldPresentationSystem
{
    private const int MaximumImportedEffects = 32;
    private static readonly int WaveWeapon = Shader.PropertyToID("_Weapon");
    private MaterialPropertyBlock _waveProperties;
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
        public GameObject Prefab;
        public Entity Owner;
        public int Weapon;
        public bool bUpdated;
        public ParticleSystemRenderer WaveRenderer;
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
        if (Effects != null && _importedEffectInstances.Count < EnemyEffectLimit)
        {
            PlayImportedEffect(Effects.BloodSpatter, OnGround(Position, Map), Direction, 0.65f, 2.1f);
        }
    }

    private void UpdateSpecialEffects(Entity Actor, float3 Position, HeroActionState Action,
        ref WorldVisualFeedback Previous, RiverMapConfiguration Map)
    {
        bool bNewSpecial = Action.SpecialSequence > Previous.SpecialSequence;
        if (!bNewSpecial && Action.ChargeProgress <= 0 && Action.MotionKind != 2 &&
            Action.GuardRemaining <= 0 && Action.DamageBonusRemaining <= 0)
        {
            return;
        }

        ImportedCombatEffects Effects = CombatEffectAssets();
        if (Effects == null)
        {
            return;
        }
        float3 Ground = OnGround(Position, Map);
        float3 Center = Ground + new float3(0, 0.9f, 0);
        int Weapon = Action.SpecialWeaponIndex;
        float Radius = Action.SpecialVisualRadius;
        if (Action.ChargeProgress > 0)
        {
            int ChargingWeapon = EntityManager.GetBuffer<EquippedWeapon>(Actor)[Action.ActiveSlot].ModelIndex;
            float Charge = math.saturate(Action.ChargeProgress / SystemAPI.GetSingleton<HeroActionTuning>().ChargeSeconds);
            FollowCombatEffect(Actor, Effects.Charge, Ground, Action.Facing, math.lerp(1.45f, 0.84f, Charge), ChargingWeapon);
        }
        if (Action.MotionKind == 2)
        {
            float Progress = math.saturate(Action.MotionElapsed / Action.MotionDuration);
            if (Weapon == 1)
            {
                float2 Heading = Action.AttackDirection;
                FollowCombatEffect(Actor, Effects.SpearTrail, Center + new float3(Heading.x, 0, Heading.y),
                    Heading, 0.86f, Weapon);
            }
            else if (Weapon == 2)
            {
                float Height = EntityManager.GetBuffer<EquippedWeapon>(Actor)[Action.ActiveSlot].JumpHeight;
                Center.y += math.sin(Progress * math.PI) * Height;
                FollowCombatEffect(Actor, Effects.AxeLeap, Center, Action.AttackDirection, 1, Weapon);
            }
            else
            {
                float2 Heading = math.mul(float2x2.Rotate(-Progress * math.PI * 6), Action.Facing);
                FollowCombatEffect(Actor, Effects.SwordWhirl, Center, Heading, Radius, Weapon);
            }
        }
        if (Action.DamageBonusRemaining > 0)
        {
            FollowCombatEffect(Actor, Effects.AxeBlessing, Ground, Action.Facing, 1, 2);
        }
        if (Action.GuardRemaining > 0 && Action.SpecialVisualRemaining <= 0)
        {
            bool bPulse = bNewSpecial;
            if (bNewSpecial)
            {
                PlayImportedEffect(Effects.Defense, Center, Action.Facing, 1, 1.2f);
            }
            if (Weapon == 0 && Action.Shield > 0)
            {
                FollowCombatEffect(Actor, Effects.SwordWard, Center, Action.Facing, 1, Weapon);
            }
            if (Weapon == 1)
            {
                FollowCombatEffect(Actor, Effects.SpearWard, Ground, Action.Facing, 1, Weapon);
                float NextPulse = Action.GuardRemaining - Action.DefensePulseRemaining;
                if (bNewSpecial || NextPulse < Previous.NextDefensePulse - 0.001f)
                {
                    Previous.NextDefensePulse = NextPulse;
                    bPulse = true;
                }
            }
            if (bPulse)
            {
                PlayImportedEffect(Effects.Pulse, Ground, Action.Facing, Radius, 0.55f, Weapon);
            }
            return;
        }
        if (!bNewSpecial)
        {
            return;
        }

        float Scale = math.clamp(Radius / 3f, 0.55f, 1.75f);
        PlayImportedEffect(Effects.Pulse, Ground, Action.Facing, Radius, 0.55f, Weapon);
        if (Weapon == 1)
        {
            float2 Direction = math.normalizesafe(Action.Facing);
            PlayImportedEffect(Effects.SpearFinish, Center + new float3(Direction.x, 0, Direction.y) * 0.6f,
                Direction, Scale, 1.2f);
        }
        else if (Weapon == 2)
        {
            PlayImportedEffect(Effects.AxeShockwave, Ground, Action.Facing, Scale, 1.3f);
            PlayImportedEffect(Effects.AxeImpact, Ground, Action.Facing, Scale, 1.2f);
        }
        else
        {
            PlayImportedEffect(Effects.SwordSweep, Center, Action.Facing, Scale, 1.1f);
        }
    }

    private void FollowCombatEffect(Entity Actor, GameObject Prefab, float3 Position, float2 Direction, float Scale, int Weapon)
    {
        foreach (ImportedEffectPlayback Playback in _importedEffectInstances)
        {
            if (Playback.Owner == Actor && Playback.Prefab == Prefab && Playback.Weapon == Weapon)
            {
                Playback.bUpdated = true;
                PlaceEffect(Playback, Position, Direction, Scale);
                return;
            }
        }
        if (Weapon >= 0 || _importedEffectInstances.Count < EnemyEffectLimit)
        {
            PlayImportedEffect(Prefab, Position, Direction, Scale, 0, Weapon, Actor);
        }
    }

    private static void PlaceEffect(ImportedEffectPlayback Playback, float3 Position, float2 Direction, float Scale)
    {
        float2 Heading = math.normalizesafe(Direction, new float2(0, 1));
        Quaternion Rotation = Quaternion.Euler(0, math.atan2(Heading.x, Heading.y) * Mathf.Rad2Deg, 0);
        Transform Template = Playback.Prefab.transform;
        Playback.Instance.transform.SetPositionAndRotation(Position, Rotation * Template.localRotation);
        Playback.Instance.transform.localScale = Template.localScale * Scale;
    }

    private void PlayImportedEffect(GameObject Prefab, float3 Position, float2 Direction, float Scale, float Lifetime,
        int Weapon = -1, Entity Owner = default)
    {
        if (Prefab == null || _bloodCamera == null || _importedEffectsPaused || _importedEffectInstances.Count >= MaximumImportedEffects)
        {
            return;
        }
        if (!_importedEffectPools.TryGetValue(Prefab, out ObjectPool<ImportedEffectPlayback> Pool))
        {
            Pool = new ObjectPool<ImportedEffectPlayback>(() => CreateImportedEffect(Prefab),
                actionOnRelease: ReleaseImportedEffect, actionOnDestroy: Playback => Object.Destroy(Playback.Instance),
                defaultCapacity: 2, maxSize: 8);
            _importedEffectPools.Add(Prefab, Pool);
        }
        ImportedEffectPlayback Playback = Pool.Get();
        Playback.Pool = Pool;
        PlaceEffect(Playback, Position, Direction, Scale);
        Playback.Remaining = Lifetime;
        Playback.Owner = Owner;
        Playback.Weapon = Weapon;
        Playback.bUpdated = true;
        if (Playback.WaveRenderer != null)
        {
            _waveProperties ??= new MaterialPropertyBlock();
            _waveProperties.SetFloat(WaveWeapon, Weapon);
            Playback.WaveRenderer.SetPropertyBlock(_waveProperties);
        }
        if (Weapon >= 0 && (Prefab == _importedCombatEffects.Charge || Prefab == _importedCombatEffects.Pulse ||
            Prefab == _importedCombatEffects.DashWake))
        {
            float4 Tint = WeaponColor(Weapon);
            foreach (ParticleSystem Particle in Playback.Particles)
            {
                ParticleSystem.MainModule Main = Particle.main;
                Main.startColor = new Color(Tint.x, Tint.y, Tint.z, 1);
            }
        }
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
            Prefab = Prefab,
            Instance = Instance,
            Particles = Instance.GetComponentsInChildren<ParticleSystem>(true),
            Audio = Instance.GetComponentsInChildren<AudioSource>(true),
            Player = Instance.GetComponent<SquigglyFish.FX.FxPlayer>()
        };
        if (Prefab == _importedCombatEffects.Pulse)
        {
            Playback.WaveRenderer = Instance.GetComponentInChildren<ParticleSystemRenderer>(true);
        }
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
            Main.playOnAwake = false;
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
            if (Playback.Owner == Entity.Null && Playback.Remaining <= 0)
            {
                Playback.Pool.Release(Playback);
                _importedEffectInstances.RemoveAt(Index);
                continue;
            }
            Playback.bUpdated = false;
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

    private void ReleaseInactiveCombatEffects()
    {
        if (_importedEffectsPaused)
        {
            return;
        }
        for (int Index = _importedEffectInstances.Count - 1; Index >= 0; Index--)
        {
            ImportedEffectPlayback Playback = _importedEffectInstances[Index];
            if (Playback.Owner != Entity.Null && !Playback.bUpdated)
            {
                Playback.Pool.Release(Playback);
                _importedEffectInstances.RemoveAt(Index);
            }
        }
    }

    private void DisposeImportedCombatEffects()
    {
        foreach (ImportedEffectPlayback Playback in _importedEffectInstances)
        {
            if (Playback.Instance != null)
            {
                Playback.Pool.Release(Playback);
            }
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
