#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using VaticanDefendor;
using VaticanDefendor.Combat;

public partial class EcsWorldPresentationSystem
{
    private struct BladeSample
    {
        public Entity Actor;
        public uint Sequence;
        public int Weapon;
        public WeaponRarity Rarity;
        public float3x2 Edge;
        public float3x2 Tangent;
        public float Age;
    }

    private readonly List<BladeSample> _weaponTrails = new();
    private readonly List<Entity> _swingingHeroes = new();

    private void UpdateHeroMotionEffects(Entity Actor, float3 Position, HeroActionState Action,
        ref WorldVisualFeedback Previous, RiverMapConfiguration Map)
    {
        bool bDashing = Action.MotionKind == 1;
        if (bDashing || Previous.HeroMotion == 1)
        {
            ImportedCombatEffects Effects = CombatEffectAssets();
            float3 Ground = OnGround(Position, Map);
            if (Previous.HeroMotion != Action.MotionKind)
            {
                PlayImportedEffect(Effects.LandingDust, Ground, Action.AttackDirection, math.select(1.06f, 0.78f, bDashing), 0.59f);
            }
            if (bDashing)
            {
                int Weapon = EntityManager.GetBuffer<EquippedWeapon>(Actor)[Action.ActiveSlot].ModelIndex;
                FollowCombatEffect(Actor, Effects.DashWake, Ground, Action.AttackDirection, 1, Weapon);
            }
        }
        Previous.HeroMotion = Action.MotionKind;
        if ((bDashing || Action.SwingRemaining > 0) && EntityManager.HasComponent<CharacterVisualInstance>(Actor))
        {
            _swingingHeroes.Add(Actor);
        }
    }

    private void SampleWeapon(Entity Actor)
    {
        Entity Rig = EntityManager.GetComponentData<CharacterVisualInstance>(Actor).Root;
        CharacterVisualRoot Pose = EntityManager.GetComponentData<CharacterVisualRoot>(Rig);
        if (Pose.Progress < 0.1f || !(Pose.Mode == 4 || Pose.Mode == 1 && Pose.Progress < 0.7f))
        {
            return;
        }
        HeroActionState action = EntityManager.GetComponentData<HeroActionState>(Actor);
        DynamicBuffer<EquippedWeapon> weapons = EntityManager.GetBuffer<EquippedWeapon>(Actor, true);
        if (action.ActiveSlot >= weapons.Length || weapons[action.ActiveSlot].ModelIndex != Pose.Weapon)
        {
            return;
        }
        DynamicBuffer<WorldVisualChild> Parts = EntityManager.GetBuffer<WorldVisualChild>(Actor, true);
        foreach (WorldVisualChild Child in Parts)
        {
            if (!EntityManager.HasComponent<WorldVisualPart>(Child.Value))
            {
                continue;
            }
            WorldVisualPart Part = EntityManager.GetComponentData<WorldVisualPart>(Child.Value);
            if (Part.WeaponIndex != Pose.Weapon)
            {
                continue;
            }
            float4x4 Model = EntityManager.GetComponentData<LocalToWorld>(Child.Value).Value;
            float3 End = Model.c3.xyz + Model.c1.xyz * (Part.WeaponLength * 0.96f);
            float3 Start = math.lerp(Model.c3.xyz, End, 0.29f);
            if (Pose.Weapon == 1)
            {
                float3 Width = math.normalizesafe(Pose.WorldMatrix.c0.xyz) * 0.105f;
                Start = End - Width;
                End += Width;
            }
            _weaponTrails.Add(new BladeSample
            {
                Actor = Actor, Sequence = Pose.AttackSequence, Weapon = Pose.Weapon,
                Rarity = weapons[action.ActiveSlot].Rarity, Edge = new float3x2(Start, End)
            });
            break;
        }
    }

    private void DrawWeaponTrails(float Delta)
    {
        foreach (Entity Actor in _swingingHeroes)
        {
            SampleWeapon(Actor);
        }
        const float Lifetime = 0.1f;
        for (int Index = _weaponTrails.Count - 1; Index >= 0; Index--)
        {
            BladeSample Current = _weaponTrails[Index];
            if (Current.Age >= Lifetime)
            {
                _weaponTrails.RemoveRange(0, Index + 1);
                break;
            }
            float4 Tint = Current.Rarity == WeaponRarity.Common
                ? WeaponColor(Current.Weapon)
                : (float4)_presentation.WeaponColor(Current.Rarity);
            for (int Earlier = Index - 1; Earlier >= 0; Earlier--)
            {
                BladeSample Previous = _weaponTrails[Earlier];
                if (Previous.Actor != Current.Actor)
                {
                    continue;
                }
                if (Previous.Sequence == Current.Sequence && Previous.Weapon == Current.Weapon &&
                    Previous.Rarity == Current.Rarity &&
                    math.distancesq(Previous.Edge.c1, Current.Edge.c1) < 9)
                {
                    if (Current.Age == 0)
                    {
                        Current.Tangent = Current.Edge - Previous.Edge;
                        Previous.Tangent = (Previous.Tangent + Current.Tangent) * 0.5f;
                        _weaponTrails[Earlier] = Previous;
                    }
                    const int Sections = 3;
                    for (int Section = 0; Section <= Sections; Section++)
                    {
                        float Progress = Section / (float)Sections;
                        float Remaining = 1 - Progress;
                        float3x2 Edge = Previous.Edge + (Current.Edge - Previous.Edge) * math.smoothstep(0, 1, Progress)
                            + (Previous.Tangent * Remaining - Current.Tangent * Progress) * (Progress * Remaining);
                        float Age = math.lerp(Previous.Age, Current.Age, Progress);
                        var Color = new Color(Tint.x, Tint.y, Tint.z, 1 - math.smoothstep(0, Lifetime, Age));
                        int Start = _bloodVertices.Count;
                        AddBloodVertex(Edge.c0, Color, new Vector3(0, Progress, 4));
                        AddBloodVertex(Edge.c1, Color, new Vector3(1, Progress, 4));
                        if (Section > 0)
                        {
                            AddBloodTriangle(Start - 2, Start - 1, Start + 1);
                            AddBloodTriangle(Start - 2, Start + 1, Start);
                        }
                    }
                }
                break;
            }
            Current.Age += Delta;
            _weaponTrails[Index] = Current;
        }
    }
}
#endif
