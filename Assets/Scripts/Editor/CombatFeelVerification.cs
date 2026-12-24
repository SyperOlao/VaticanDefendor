using System;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;
using VaticanDefendor.Agents;
using VaticanDefendor.Combat;
using VaticanDefendor.Content;
using VaticanDefendor.Construction;
using VaticanDefendor.RunEconomy;
using VaticanDefendor.Movement;
using VaticanDefendor.Navigation;
using VaticanDefendor.Session;

namespace VaticanDefendor.Editor
{
    public static class CombatFeelVerification
    {
        [MenuItem("VaticanDefendor/Gameplay/Verify Combat Feel")]
        public static string Run()
        {
            VerifySkeletalImpact();
            VerifyClientSkeletalImpact();
            VerifyTutorialDamageProtection();
            foreach (WorldFlags Flags in new[] { WorldFlags.GameServer, WorldFlags.GameClient })
            {
                VerifyAuto(Flags, 0);
                VerifyAuto(Flags, 1);
                VerifyAuto(Flags, 2);
                VerifyPush(Flags);
                VerifyDashArea(Flags, 0);
                VerifyDashArea(Flags, 1);
                VerifyDashArea(Flags, 2);
                VerifyDefense(Flags, 0);
                VerifyDefense(Flags, 1);
                VerifyDefense(Flags, 2);
                VerifyTutorialSpecialPractice(Flags);
                VerifyReplay(Flags);
                VerifyMotion(Flags, 0, false);
                VerifyMotion(Flags, 1, false);
                VerifyMotion(Flags, 2, false);
                VerifyMotion(Flags, 0, true);
                VerifyMotion(Flags, 1, true);
                VerifyMotion(Flags, 2, true);
                VerifyEnemy(Flags, 0, false);
                VerifyEnemy(Flags, 0, true);
                VerifyEnemy(Flags, 1, false);
                VerifyEnemy(Flags, 2, false);
                VerifyEnemy(Flags, 3, false);
                VerifyEnemy(Flags, 3, true);
                VerifyEnemy(Flags, EnemyCombatConfiguration.ShieldBearer, false);
                VerifyEnemy(Flags, EnemyCombatConfiguration.Catapult, false);
                VerifyEnemy(Flags, EnemyCombatConfiguration.Catapult, true);
            }
            VerifyShield();
            VerifyTower(ConstructionOperation.UpgradeCannon);
            VerifyTower(ConstructionOperation.UpgradeArchers);
            VerifyClientPartialReplay();
            VerifyUntrustedDirections();
            VerifySpecialThrustAndSteering();
            VerifyDefenseProjectileInterception(0);
            VerifyDefenseProjectileInterception(1);
            var Checkpoint = new VaticanDefendor.Server.RunCheckpointData
            {
                Projectiles = new[] { new CombatProjectileState { Position = new float2(1, 2), Remaining = 5, Damage = 9, Speed = 11, BlastRadius = 2.4f, FlightDistance = 18 } },
                hero = new VaticanDefendor.Server.CheckpointActor
                {
                    Impact = new CombatImpactState { PushRemaining = 0.3f, Velocity = new float2(8, 0) },
                    Action = new HeroActionState { MotionKind = 2, MotionElapsed = 0.4f, ComboRequired = 12 }
                },
                targets = new[] { new VaticanDefendor.Server.CheckpointActor { AttackDirection = new float2(0, 1), AimDistance = 18, EnemyAttackSequence = 7, AttackVictims = new[] { -1, 42 } } }
            };
            var Restored = JsonUtility.FromJson<VaticanDefendor.Server.RunCheckpointData>(JsonUtility.ToJson(Checkpoint));
            Require(Restored.Projectiles.Length == 1 && Restored.Projectiles[0].Position.y == 2 &&
                Restored.hero.Impact.Velocity.x == 8 && Restored.hero.Action.MotionKind == 2 &&
                Restored.Projectiles[0].BlastRadius == 2.4f && Restored.Projectiles[0].FlightDistance == 18 &&
                Restored.targets[0].AimDistance == 18 && Restored.targets[0].AttackVictims[1] == 42, "Combat checkpoint serialization lost live combat state.");
            return "Combat feel passed: 55 authority/prediction cases, tutorial invulnerability, special preservation and hold timing, directional shield and both tower branches plus client partial replay, weapon areas, recoil, push integration and interruption, swept dash damage, special movement/finish, enemy archetypes, telegraph dodge, projectile travel/dodge, checkpoint serialization.";
        }

        private static void VerifySkeletalImpact()
        {
            using var Fixture = new CombatFixture(WorldFlags.GameServer, 0);
            Entity Enemy = Fixture.CreateEnemy(new float2(2, 0), 0);
            Fixture.Entities.AddComponentData(Enemy, new CombatTargetRole { AgentControlled = 1 });
            Fixture.Entities.AddComponent<EnemyAgentTag>(Enemy);
            Fixture.Entities.AddComponentData(Enemy, new EnemyAgentTuning { SpeedMetersPerSecond = 4 });
            Fixture.Entities.AddComponentData(Enemy, new NavigationSteering { Direction = new float2(0, 1) });
            float2 Start = Fixture.Position(Enemy);
            Require(CombatDamage.Hit(Fixture.Entities, Enemy, 5, new float2(1, 0), 1.5f, 0.3f, 0.25f, true, Fixture.Feel),
                "The hit did not reach the enemy.");
            CombatImpactState Launch = Fixture.Entities.GetComponentData<CombatImpactState>(Enemy);
            Require(Launch.SkeletalFlight != 0 && Launch.ChestVelocity.x > Launch.PelvisVelocity.x && Launch.PushRemaining == 0 &&
                math.distancesq(Fixture.Position(Enemy), Start) < 0.00001f, "The hit did not apply its impulse to the skeletal bodies.");
            var Movement = Fixture.World.GetOrCreateSystemManaged<EnemyMovementSystem>();
            var Combat = Fixture.World.GetOrCreateSystemManaged<EnemyCombatResolutionSystem>();
            var Impacts = Fixture.World.GetOrCreateSystemManaged<CombatImpactSystem>();
            Fixture.TickClock();
            Movement.Update();
            Combat.Update();
            Require(math.distancesq(Fixture.Position(Enemy), Start) < 0.00001f &&
                Fixture.Entities.GetComponentData<EnemyCombatAttackState>(Enemy).Remaining == Fixture.Feel.InterruptRecovery,
                "AI resumed before the skeleton touched the ground.");
            Impacts.Update();
            CombatImpactState Airborne = Fixture.Entities.GetComponentData<CombatImpactState>(Enemy);
            Require(Airborne.SkeletalFlight != 0 && Airborne.PelvisPosition.y > Launch.PelvisPosition.y,
                "The first physics step did not lift the skeleton.");
            for (int Frame = 0; Frame < 180 && Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).SkeletalFlight != 0; Frame++)
            {
                Fixture.TickClock();
                Impacts.Update();
            }
            float2 Landed = Fixture.Position(Enemy);
            Require(Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).SkeletalFlight == 0 && Landed.x > Start.x,
                "The skeleton did not land after travelling in the direction of the impulse.");
            Movement.Update();
            Require(Fixture.Position(Enemy).y > Landed.y, "AI movement did not return after landing.");
            CombatDamage.Hit(Fixture.Entities, Enemy, 1, new float2(1, 0), 2f, 0.3f, 0.25f, true, Fixture.Feel);
            Fixture.TickClock();
            Impacts.Update();
            Require(Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).SkeletalFlight != 0,
                "The second hit did not launch the enemy.");
            CombatDamage.Hit(Fixture.Entities, Enemy, 1000, new float2(1, 0), 2f, 0.3f, 0.25f, true, Fixture.Feel);
            CombatImpactState Death = Fixture.Entities.GetComponentData<CombatImpactState>(Enemy);
            Require(Death.SkeletalFlight == 0 && Death.PushRemaining == 0 &&
                math.lengthsq(Death.PelvisVelocity) == 0 && math.lengthsq(Death.ChestVelocity) == 0,
                "The authoritative combat skeleton kept moving after death.");
            float2 DeathPosition = Fixture.Position(Enemy);
            Fixture.TickClock();
            Impacts.Update();
            Require(math.distancesq(Fixture.Position(Enemy), DeathPosition) == 0, "The dead combat target moved.");
        }

        private static void VerifyClientSkeletalImpact()
        {
            using var Server = new CombatFixture(WorldFlags.GameServer, 0);
            using var Client = new CombatFixture(WorldFlags.GameClient, 0);
            Entity ServerEnemy = Server.CreateEnemy(new float2(2, 0), 0);
            Entity ClientEnemy = Client.CreateEnemy(new float2(2, 0), 0);
            Server.Entities.AddComponentData(ServerEnemy, new CombatTargetRole { AgentControlled = 1 });
            CombatDamage.Hit(Server.Entities, ServerEnemy, 5, new float2(1, 0), 1.5f, 0.3f, 0.25f, true, Server.Feel);
            CombatImpactState Snapshot = Server.Entities.GetComponentData<CombatImpactState>(ServerEnemy);
            Client.Entities.SetComponentData(ClientEnemy, Snapshot);
            LocalTransform InitialTransform = Client.Entities.GetComponentData<LocalTransform>(ClientEnemy);
            var ServerImpacts = Server.World.GetOrCreateSystemManaged<CombatImpactSystem>();
            var ClientImpacts = Client.World.GetOrCreateSystemManaged<CombatImpactSystem>();
            for (int Frame = 0; Frame < 90; Frame++)
            {
                Server.TickClock();
                Client.TickClock();
                ServerImpacts.Update();
                ClientImpacts.Update();
                CombatImpactState ServerImpact = Server.Entities.GetComponentData<CombatImpactState>(ServerEnemy);
                CombatImpactState ClientImpact = Client.Entities.GetComponentData<CombatImpactState>(ClientEnemy);
                Require(math.distance(ServerImpact.PelvisPosition, ClientImpact.PelvisPosition) < 0.0001f &&
                    math.distance(ServerImpact.ChestPosition, ClientImpact.ChestPosition) < 0.0001f &&
                    ServerImpact.SkeletalFlight == ClientImpact.SkeletalFlight,
                    "Client skeletal prediction diverged from the authoritative flight.");
            }
            float2 Landed = Client.Position(ClientEnemy);
            Client.Entities.SetComponentData(ClientEnemy, Snapshot);
            Client.Entities.SetComponentData(ClientEnemy, InitialTransform);
            for (int Frame = 0; Frame < 90; Frame++)
            {
                Client.TickClock();
                ClientImpacts.Update();
            }
            Require(math.distance(Landed, Client.Position(ClientEnemy)) < 0.0001f,
                "Replaying a skeletal snapshot added a second impulse.");
            Client.Entities.SetComponentData(ClientEnemy, Snapshot);
            Client.Entities.SetComponentData(ClientEnemy, InitialTransform);
            Client.Entities.RemoveComponent<PredictedGhost>(ClientEnemy);
            Client.TickClock();
            ClientImpacts.Update();
            Require(math.distance(Client.Position(ClientEnemy), InitialTransform.Position.xz) < 0.0001f &&
                math.distance(Client.Entities.GetComponentData<CombatImpactState>(ClientEnemy).PelvisPosition, Snapshot.PelvisPosition) < 0.0001f,
                "The client simulated an interpolated skeletal ghost.");
        }

        private static void VerifyAuto(WorldFlags Flags, int Model)
        {
            using var Fixture = new CombatFixture(Flags, Model);
            Entity Front = Fixture.CreateEnemy(new float2(0, 2), 0);
            Entity Back = Fixture.CreateEnemy(new float2(0, -2), 0);
            Fixture.Step();
            Require(Fixture.World.IsServer() ? Fixture.Health(Front) < 1000 : Fixture.Health(Front) == 1000,
                "Server auto attack missed or client applied authoritative damage.");
            if (Model == 2)
            {
                Require(Fixture.World.IsServer() ? Fixture.Health(Back) < 1000 : Fixture.Health(Back) == 1000,
                    "Server circular attack missed or client applied damage.");
            }
            else
            {
                Require(Fixture.Health(Back) == 1000, "Directional auto attack hit behind the hero.");
            }
            Require(Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).RecoilRemaining > 0, "Auto attack did not apply recoil.");
            Fixture.SetInput(new HeroMoveInput { Direction = new float2(0, 1) });
            Fixture.Step();
            Require(Fixture.Position(Fixture.Hero).y < 4.8f * Fixture.Delta, "Recoil did not slow forward movement.");
        }

        private static void VerifyDashArea(WorldFlags Flags, int Model)
        {
            using var Fixture = new CombatFixture(Flags, Model);
            float Distance = 3.4f;
            if (Model == 1)
            {
                Distance = 6;
            }
            else if (Model == 2)
            {
                Distance = 3.2f;
            }
            Entity Enemy = Fixture.CreateEnemy(new float2(0, Distance), 0);
            HeroMoveInput Input = default;
            Input.Dash.Set();
            Fixture.SetInput(Input);
            Fixture.Step();
            Fixture.SetInput(default);
            Fixture.Step();
            if (Model == 2)
            {
                Require(Fixture.Health(Enemy) == 1000, "Axe dash incorrectly used its larger automatic attack radius.");
            }
            else
            {
                Require(Fixture.World.IsServer() ? Fixture.Health(Enemy) < 1000 : Fixture.Health(Enemy) == 1000,
                    "Server dash missed or client applied authoritative damage.");
            }
        }

        private static void VerifyPush(WorldFlags Flags)
        {
            using var Fixture = new CombatFixture(Flags, 0);
            Entity Enemy = Fixture.CreateEnemy(new float2(0, 2), 0);
            Fixture.Entities.SetComponentData(Enemy, new EnemyCombatAttackState { Phase = 1, Remaining = 0.7f });
            CombatDamage.Hit(Fixture.Entities, Enemy, 10, new float2(0, 1), 1.2f, 0.2f, 0, true, Fixture.Feel);
            if (Fixture.World.IsClient())
            {
                Require(Fixture.Health(Enemy) == 1000 &&
                    Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).PushRemaining == 0 &&
                    Fixture.Entities.GetComponentData<EnemyCombatAttackState>(Enemy).Phase == 1,
                    "Client contact changed a victim outside the attacker's rollback state.");
                // Simulate receiving an authoritative impact; trajectory integration
                // remains shared and must still cover exactly the configured distance.
                Fixture.Entities.SetComponentData(Enemy, new CombatImpactState
                { Velocity = new float2(0, 12), PushDuration = 0.2f, PushRemaining = 0.2f });
            }
            else Require(Fixture.Entities.GetComponentData<EnemyCombatAttackState>(Enemy).Phase == 2, "Push did not interrupt a windup.");
            for (int Step = 0; Step < 12; Step++)
            {
                Fixture.TickClock();
                Fixture.World.GetOrCreateSystemManaged<CombatImpactSystem>().Update();
            }
            Require(math.abs(Fixture.Position(Enemy).y - 3.2f) < 0.002f, "Push distance changed with simulation ticks.");
            CombatDamage.Hit(Fixture.Entities, Enemy, 10, new float2(1, 0), 4, 0.45f, 0.5f, false, Fixture.Feel);
            float2 Velocity = Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).Velocity;
            CombatDamage.Hit(Fixture.Entities, Enemy, 10, new float2(0, 1), 1.2f, 0.2f, 0, true, Fixture.Feel);
            Require(math.distance(Velocity, Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).Velocity) < 0.001f,
                "A weaker auto push replaced a stronger special push.");
        }

        private static void VerifyTutorialDamageProtection()
        {
            using var Fixture = new CombatFixture(WorldFlags.GameServer, 0);
            Fixture.Entities.AddComponent<CombatInvulnerability>(Fixture.Hero);
            Require(CombatDamage.Hit(Fixture.Entities, Fixture.Hero, 1000, new float2(1, 0), 4, 0.3f, 0, false, Fixture.Feel),
                "A protected target did not register the attack.");
            Require(Fixture.Health(Fixture.Hero) == 100 &&
                Fixture.Entities.GetComponentData<CombatHealth>(Fixture.Hero).Dead == 0 &&
                Fixture.Entities.GetComponentData<CombatImpactState>(Fixture.Hero).PushRemaining == 0 &&
                Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).ComboPendingLoss == 0,
                "Tutorial invulnerability allowed damage, death or interruption.");
            Fixture.Entities.RemoveComponent<CombatInvulnerability>(Fixture.Hero);
            CombatDamage.Apply(Fixture.Entities, Fixture.Hero, 1000);
            Require(Fixture.Entities.GetComponentData<CombatHealth>(Fixture.Hero).Dead != 0,
                "The hero stayed immortal after tutorial protection was removed.");
        }

        private static void VerifyTutorialSpecialPractice(WorldFlags Flags)
        {
            using var Fixture = new CombatFixture(Flags, 0);
            using EntityQuery ActivityQuery = Fixture.Entities.CreateEntityQuery(typeof(RunActivityState));
            ActivityQuery.SetSingleton(new RunActivityState { PreserveFullSpecial = 1, MapOpenedAt = 1 });
            HeroActionState Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Action.Combo = Fixture.Feel.FirstSpecialCost;
            Action.ComboRequired = Fixture.Feel.FirstSpecialCost;
            Action.ComboIdle = Fixture.Feel.ComboIdleSeconds + 10;
            Action.ComboPendingLoss = Action.ComboRequired;
            Fixture.Entities.SetComponentData(Fixture.Hero, Action);
            for (int Tick = 0; Tick < 120; Tick++)
            {
                Fixture.Step();
            }
            Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Require(Action.Combo == Action.ComboRequired && Action.ComboPendingLoss == 0,
                "The tutorial lost a full special to idle time or pending injury.");
            CombatDamage.Hit(Fixture.Entities, Fixture.Hero, 10, new float2(1, 0), 0, 0, 0, false, Fixture.Feel);
            Fixture.Step();
            Require(Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).Combo == Action.ComboRequired,
                "Taking damage removed the full tutorial special.");
            Fixture.SetInput(new HeroMoveInput { Charging = 1 });
            for (int Tick = 0; Tick < 45; Tick++)
            {
                Fixture.Step();
            }
            Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Require(Action.ChargeProgress >= 0.7f, "Tutorial slow motion lengthened the hold gesture.");
            HeroMoveInput Input = default;
            Input.Defense.Set();
            Fixture.SetInput(Input);
            Fixture.Step();
            Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Require(Action.SpecialUses == 1 && Action.Combo == 0, "The tutorial did not consume the activated special.");
            Action.SpecialUses = 0;
            Action.Combo = Fixture.Feel.FirstSpecialCost * 0.5f;
            Action.ComboIdle = Fixture.Feel.ComboIdleSeconds + 10;
            Fixture.Entities.SetComponentData(Fixture.Hero, Action);
            Fixture.SetInput(default);
            Fixture.Step();
            Require(Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).Combo < Fixture.Feel.FirstSpecialCost * 0.5f,
                "The tutorial preserved an incomplete special.");
            ActivityQuery.SetSingleton(default(RunActivityState));
            Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Action.Combo = Fixture.Feel.FirstSpecialCost;
            Action.ComboIdle = Fixture.Feel.ComboIdleSeconds + 10;
            Fixture.Entities.SetComponentData(Fixture.Hero, Action);
            Fixture.Step();
            Require(Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).Combo < Fixture.Feel.FirstSpecialCost,
                "Normal combat inherited the tutorial special preservation.");
        }

        private static void VerifyDefense(WorldFlags Flags, int Model)
        {
            using var Fixture = new CombatFixture(Flags, Model);
            Entity Enemy = Fixture.CreateEnemy(new float2(0, 3), 0);
            HeroActionState Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Action.Combo = Fixture.Feel.FirstSpecialCost;
            Action.ChargeProgress = 0.7f;
            Fixture.Entities.SetComponentData(Fixture.Hero, new CombatHealth { Current = 30, Maximum = 100 });
            Fixture.Entities.SetComponentData(Fixture.Hero, Action);
            HeroMoveInput Input = default;
            Input.Defense.Set();
            Fixture.SetInput(Input);
            Fixture.Step();
            Fixture.SetInput(new HeroMoveInput { Charging = 1 });
            Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Require(Action.GuardRemaining > 0 && Action.SpecialUses == 1, "Defense was not activated from combat charge.");
            Require(Fixture.Health(Enemy) == 1000 && (Fixture.World.IsServer()
                    ? Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).PushRemaining > 0
                    : Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).PushRemaining == 0),
                "Only the server may originate defense push on another ghost.");
            if (Model == 0)
            {
                CombatDamage.Hit(Fixture.Entities, Fixture.Hero, 20, new float2(1, 0), 0.7f, 0.18f, 0, false, Fixture.Feel);
                Require(Fixture.Health(Fixture.Hero) == 30 && Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).Shield == (Fixture.World.IsServer() ? 100 : 120),
                    "Sword shield did not absorb damage.");
                Require(Fixture.Entities.GetComponentData<CombatImpactState>(Fixture.Hero).PushRemaining == 0,
                    "A fully blocked hit still pushed the hero.");
            }
            else if (Model == 1)
            {
                for (int Step = 0; Step < 40; Step++)
                {
                    Fixture.Step();
                }
                Require(Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).GuardRemaining > 0,
                    "Spear guard ended before its configured duration.");
            }
            else
            {
                Require(Fixture.Health(Fixture.Hero) == (Fixture.World.IsServer() ? 85 : 30) && Action.DamageBonusRemaining > 0 &&
                    Fixture.Entities.GetComponentData<HeroCombatStamina>(Fixture.Hero).Current == 150,
                    "Axe defense did not heal and grant its temporary combat bonuses.");
                Fixture.Step();
                Require(Fixture.Entities.GetComponentData<HeroCombatStamina>(Fixture.Hero).Current == 150,
                    "Axe stamina bonus disappeared on the next tick.");
            }
        }

        private static void VerifyReplay(WorldFlags Flags)
        {
            using var Fixture = new CombatFixture(Flags, 0);
            Entity Enemy = Fixture.CreateEnemy(new float2(0, 4), 0);
            HeroActionState SavedAction = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            HeroCombatStamina SavedStamina = Fixture.Entities.GetComponentData<HeroCombatStamina>(Fixture.Hero);
            CombatHealth SavedHealth = Fixture.Entities.GetComponentData<CombatHealth>(Enemy);
            float2 ExpectedPosition = float2.zero;
            CombatHealth ExpectedHealth = default;
            for (int Replay = 0; Replay < 2; Replay++)
            {
                Fixture.Entities.SetComponentData(Fixture.Hero, SavedAction);
                Fixture.Entities.SetComponentData(Fixture.Hero, SavedStamina);
                Fixture.Entities.SetComponentData(Fixture.Hero, LocalTransform.Identity);
                Fixture.Entities.SetComponentData(Enemy, SavedHealth);
                Fixture.Entities.SetComponentData(Enemy, LocalTransform.FromPosition(new float3(0, 0, 4)));
                Fixture.Entities.SetComponentData(Enemy, new CombatImpactState());
                Fixture.Entities.SetComponentData(Enemy, new CombatHitState());
                Fixture.Entities.SetComponentData(Enemy, new EnemyCombatAttackState());
                HeroMoveInput Input = default;
                Input.Dash.Set();
                Fixture.SetInput(Input);
                Fixture.Step();
                Fixture.SetInput(default);
                for (int Step = 0; Step < 19; Step++)
                {
                    Fixture.Step();
                }
                if (Replay == 0)
                {
                    ExpectedPosition = Fixture.Position(Fixture.Hero);
                    ExpectedHealth = Fixture.Entities.GetComponentData<CombatHealth>(Enemy);
                }
                else
                {
                    CombatHealth Health = Fixture.Entities.GetComponentData<CombatHealth>(Enemy);
                    Require(math.distance(ExpectedPosition, Fixture.Position(Fixture.Hero)) < 0.0001f &&
                        Health.Current == ExpectedHealth.Current && Health.HitSequence == ExpectedHealth.HitSequence,
                        "Replaying restored combat state changed movement or repeated damage.");
                }
            }
        }

        private static void VerifyMotion(WorldFlags Flags, int Model, bool bSpecial)
        {
            using var Fixture = new CombatFixture(Flags, Model);
            EquippedWeapon Weapon = Fixture.Entities.GetBuffer<EquippedWeapon>(Fixture.Hero)[0];
            float Distance = Weapon.DashDistance;
            if (bSpecial)
            {
                Distance = Weapon.SpecialDistance;
            }
            Entity Enemy = Fixture.CreateEnemy(new float2(0, Distance), 0);
            HeroActionState Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Action.Combo = Fixture.Feel.FirstSpecialCost;
            Action.ChargeProgress = 0.7f;
            Fixture.Entities.SetComponentData(Fixture.Hero, Action);
            HeroMoveInput Input = default;
            float Duration = Weapon.DashDuration;
            if (bSpecial)
            {
                Input.Special.Set();
                Duration = Weapon.SpecialDuration;
            }
            else
            {
                Input.Dash.Set();
            }
            Fixture.SetInput(Input);
            Fixture.Step();
            Fixture.SetInput(default);
            int Steps = (int)math.ceil(Duration / Fixture.Delta) + 1;
            for (int Step = 0; Step < Steps; Step++)
            {
                Fixture.Step();
            }
            Require(math.abs(Fixture.Position(Fixture.Hero).y - Distance) < 0.003f, "Movement attack distance was not preserved.");
            uint Hits = Fixture.Entities.GetComponentData<CombatHealth>(Enemy).HitSequence;
            if (Fixture.World.IsClient())
            {
                Require(Hits == 0 && Fixture.Health(Enemy) == 1000,
                    "Predicted movement attack changed confirmed hit/death state.");
            }
            else if (bSpecial && Model != 2)
            {
                Require(Hits == 2, "Special must hit once along its path and once at its finish. Model=" + Model + " Hits=" + Hits + " Enemy=" + Fixture.Position(Enemy));
            }
            else
            {
                Require(Hits == 1, "Movement attack repeated damage or missed its target.");
            }
            if (bSpecial)
            {
                Require(Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).SpecialUses == 1, "Special did not consume its combat charge.");
            }
        }

        private static void VerifySpecialThrustAndSteering()
        {
            using var Fixture = new CombatFixture(WorldFlags.GameServer, 1);
            Entity LaneTarget = Fixture.CreateEnemy(new float2(-1.8f, 2), 0);
            Entity OutsideTarget = Fixture.CreateEnemy(new float2(-3, 2), 0);
            HeroActionState Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Action.Combo = Fixture.Feel.FirstSpecialCost;
            Action.ChargeProgress = 0.7f;
            Fixture.Entities.SetComponentData(Fixture.Hero, Action);
            HeroMoveInput Input = default;
            Input.Special.Set();
            var Navigation = Fixture.World.GetOrCreateSystemManaged<NavigationFlowSystem>();
            using EntityQuery Grid = Fixture.Entities.CreateEntityQuery(typeof(NavigationObstacleRequest));
            DynamicBuffer<NavigationObstacleRequest> Obstacles = Grid.GetSingletonBuffer<NavigationObstacleRequest>();
            Obstacles.Add(new NavigationObstacleRequest
            {
                StableId = 1,
                Center = new float2(0, Fixture.Entities.GetBuffer<EquippedWeapon>(Fixture.Hero)[0].SpecialDistance),
                RadiusMeters = 0.5f
            });
            Navigation.Update();
            Fixture.SetInput(Input);
            Fixture.Step();
            HeroActionState Rejected = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Require(Rejected.SpecialMotionRemaining == 0 && Rejected.SpecialUses == 0 && Rejected.Combo == Action.Combo,
                "A moving special with an occupied destination started or spent its combat charge.");
            Obstacles.Add(new NavigationObstacleRequest { StableId = 1, Remove = 1 });
            Navigation.Update();
            Fixture.Entities.SetComponentData(Fixture.Hero, Action);
            Fixture.SetInput(Input);
            Fixture.Step();
            Fixture.SetInput(default);
            Fixture.Step();
            Require(Fixture.Health(LaneTarget) == 900 && Fixture.Health(OutsideTarget) == 1000,
                "Spear special did not use its own thrust width.");

            Fixture.SetInput(new HeroMoveInput { Direction = new float2(1, 0) });
            Fixture.Step();
            Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Require(math.abs(math.atan2(Action.AttackDirection.x, Action.AttackDirection.y) - Fixture.Feel.SpecialSteeringSpeed * Fixture.Delta) < 0.001f &&
                Fixture.Position(Fixture.Hero).x > 0, "Directed special did not steer within its turn rate.");
        }

        private static void VerifyDefenseProjectileInterception(int Model)
        {
            using var Fixture = new CombatFixture(WorldFlags.GameServer, Model);
            HeroActionState Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            Action.Combo = Fixture.Feel.FirstSpecialCost;
            Action.ChargeProgress = 0.7f;
            Fixture.Entities.SetComponentData(Fixture.Hero, Action);
            HeroMoveInput Input = default;
            Input.Defense.Set();
            Fixture.SetInput(Input);
            Fixture.Step();
            DynamicBuffer<CombatProjectileState> Projectiles = Fixture.Entities.GetBuffer<CombatProjectileState>(Fixture.Church);
            Projectiles.Add(new CombatProjectileState
            {
                Position = new float2(0, 7),
                Direction = new float2(0, -1),
                Speed = 180,
                Remaining = 10,
                Damage = 20
            });
            Fixture.World.GetOrCreateSystemManaged<CombatProjectileSystem>().Update();
            Require((Projectiles.Length == 0) == (Model == 1), "The projectile ward was applied to the wrong defense.");
            if (Model == 0)
            {
                for (int Step = 0; Step < 4; Step++)
                {
                    Fixture.World.GetOrCreateSystemManaged<CombatProjectileSystem>().Update();
                }
                Require(Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).Shield == 100 && Fixture.Health(Fixture.Hero) == 100,
                    "Sword defense discarded an incoming arrow without spending its shield.");
            }
        }

        private static void VerifyEnemy(WorldFlags Flags, int Kind, bool bDodge)
        {
            using var Fixture = new CombatFixture(Flags, 0);
            float Distance = 2;
            if (Kind == EnemyCombatConfiguration.Catapult)
            {
                Distance = 10;
            }
            else if (Kind == 2 || Kind == 3)
            {
                Distance = 8;
            }
            Entity Enemy = Fixture.CreateEnemy(float2.zero, Kind);
            if (Kind == EnemyCombatConfiguration.Catapult)
            {
                Fixture.Entities.SetComponentData(Fixture.Hero, LocalTransform.FromPosition(new float3(0, 0, 11)));
                Fixture.Entities.GetBuffer<EnemyAttackIntent>(Enemy).Add(new EnemyAttackIntent { Target = Fixture.Hero });
                Fixture.TickClock();
                Fixture.World.GetOrCreateSystemManaged<EnemyCombatResolutionSystem>().Update();
                Require(Fixture.Entities.GetComponentData<EnemyCombatAttackState>(Enemy).Phase == 0,
                    "Catapult started an attack beyond its reduced range.");
            }
            Fixture.Entities.SetComponentData(Fixture.Hero, LocalTransform.FromPosition(new float3(0, 0, Distance)));
            Fixture.Entities.GetBuffer<EnemyAttackIntent>(Enemy).Add(new EnemyAttackIntent { Target = Fixture.Hero });
            Fixture.TickClock();
            Fixture.World.GetOrCreateSystemManaged<EnemyCombatResolutionSystem>().Update();
            Require(Fixture.Entities.GetComponentData<EnemyCombatAttackState>(Enemy).Phase == 1, "Enemy windup did not start.");
            if (bDodge && Kind != 3)
            {
                Fixture.Entities.SetComponentData(Fixture.Hero, LocalTransform.FromPosition(new float3(5, 0, Distance)));
            }
            EnemyCombatTuning Tuning = Fixture.Entities.GetComponentData<EnemyCombatTuning>(Enemy);
            int WindupSteps = (int)math.ceil(Tuning.WindupSeconds / Fixture.Delta) + 1;
            for (int Step = 0; Step < WindupSteps; Step++)
            {
                Fixture.TickClock();
                Fixture.World.GetOrCreateSystemManaged<EnemyCombatResolutionSystem>().Update();
            }
            if (Kind == 3 || Kind == EnemyCombatConfiguration.Catapult)
            {
                Require(Fixture.Health(Fixture.Hero) == 100 && Fixture.Entities.GetBuffer<CombatProjectileState>(Fixture.Church).Length == (Fixture.World.IsServer() ? 1 : 0),
                    "Ranged enemy dealt instant damage instead of launching a projectile.");
                if (bDodge)
                {
                    Fixture.Entities.SetComponentData(Fixture.Hero, LocalTransform.FromPosition(new float3(5, 0, Distance)));
                }
            }
            for (int Step = 0; Step < 105; Step++)
            {
                Fixture.TickClock();
                Fixture.World.GetOrCreateSystemManaged<EnemyCombatResolutionSystem>().Update();
                Fixture.World.GetOrCreateSystemManaged<CombatProjectileSystem>().Update();
            }
            if (bDodge || Fixture.World.IsClient())
            {
                Require(Fixture.Health(Fixture.Hero) == 100, "An aimed enemy attack followed a dodging hero.");
            }
            else
            {
                Require(math.abs(Fixture.Health(Fixture.Hero) - (100 - Tuning.Damage)) < 0.001f, "Enemy attack missed or repeated its damage.");
            }
        }

        private static void VerifyShield()
        {
            using var Fixture = new CombatFixture(WorldFlags.GameServer, 0);
            Entity Enemy = Fixture.CreateEnemy(new float2(0, 3.4f), EnemyCombatConfiguration.ShieldBearer);
            Fixture.Entities.SetComponentData(Enemy, new EnemyCombatAttackState { Direction = new float2(0, -1), Phase = 1, Remaining = 0.9f });
            HeroMoveInput Input = default;
            Input.Dash.Set();
            Fixture.SetInput(Input);
            Fixture.Step();
            Fixture.SetInput(default);
            for (int Step = 0; Step < 16; Step++)
            {
                Fixture.Step();
            }
            Require(Fixture.Health(Enemy) == 1000 && Fixture.Entities.GetComponentData<CombatHealth>(Enemy).BlockSequence == 1 &&
                Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).PushRemaining == 0 &&
                Fixture.Entities.GetComponentData<EnemyCombatAttackState>(Enemy).Phase == 1 &&
                Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).Combo == 0, "Front dash bypassed the shield or generated combo.");
            CombatDamage.Hit(Fixture.Entities, Enemy, 10, new float2(0, -1), 2, 0.2f, 0, false, Fixture.Feel);
            Require(Fixture.Health(Enemy) == 990 && Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).PushRemaining > 0,
                "Shield blocked a rear hit.");
        }

        private static void VerifyTower(ConstructionOperation Operation)
        {
            using var Fixture = new CombatFixture(WorldFlags.GameServer, 0);
            EntityManager Entities = Fixture.Entities;
            Entity Run = Entities.CreateEntity(typeof(ConstructionEconomyTuning));
            Entities.SetComponentData(Run, new ConstructionEconomyTuning
            {
                MaximumLevel = 3, HealthMultiplier = 1.6f, DamageMultiplier = 1.3f,
                ArmamentCost = new ResourceAmounts(20, 0, 8), InteractionRange = 3
            });
            Entity Tower = Entities.CreateEntity(typeof(StructureInstance), typeof(StructureCombatState), typeof(CombatHealth),
                typeof(LocalTransform), typeof(Simulate));
            Entities.SetComponentData(Tower, LocalTransform.Identity);
            Entities.SetComponentData(Tower, new StructureInstance { StructureId = 7, Kind = StructureKind.Tower, Level = 2 });
            Entities.SetComponentData(Tower, new StructureCombatState { Range = 7, Damage = 15, Interval = 0.8f, Level = 2 });
            Entities.SetComponentData(Tower, new CombatHealth { Current = 200, Maximum = 200 });
            RunEconomyState Balance = new RunEconomyState { Wood = 100, Iron = 16 };
            ConstructionRequest Request = new ConstructionRequest { Operation = ConstructionOperation.Upgrade, TargetStructureId = 7 };
            Require(StructureActionRules.Apply(Entities, Run, Fixture.Hero, Request, default, ref Balance) == ConstructionOutcome.InvalidDefinition,
                "The final upgrade silently picked a branch.");
            Request.Operation = Operation;
            Require(StructureActionRules.Apply(Entities, Run, Fixture.Hero, Request, default, ref Balance) == ConstructionOutcome.Built &&
                StructureActionRules.Apply(Entities, Run, Fixture.Hero, Request, default, ref Balance) != ConstructionOutcome.Built &&
                Balance.Iron == 8 && Balance.Wood == 80, "Tower upgrade was not atomic.");
            Entity First = Fixture.CreateEnemy(new float2(0, 5), 0);
            Entity Second = Fixture.CreateEnemy(new float2(1.4f, 5), 0);
            Fixture.TickClock();
            Fixture.World.GetOrCreateSystemManaged<StructureCombatSystem>().Update();
            StructureCombatState Weapon = Entities.GetComponentData<StructureCombatState>(Tower);
            Require(Entities.GetBuffer<CombatProjectileState>(Fixture.Church).Length == 1 && Fixture.Health(First) == 1000,
                "Tower failed to launch a projectile.");
            for (int Step = 0; Step < 40; Step++)
            {
                Fixture.TickClock();
                Fixture.World.GetOrCreateSystemManaged<CombatProjectileSystem>().Update();
            }
            Require(Fixture.Health(First) < 1000, "Tower missed a stationary target.");
            if (Operation == ConstructionOperation.UpgradeCannon)
            {
                Require(Weapon.Branch == TowerBranch.Cannon && Fixture.Health(Second) < 1000 &&
                    Entities.GetComponentData<CombatImpactState>(Second).PushRemaining > 0, "Cannon splash or impulse is missing.");
            }
            else
            {
                Require(Weapon.Branch == TowerBranch.Archers && Fixture.Health(Second) == 1000 &&
                    Weapon.Remaining < Weapon.Interval, "Archer specialization failed.");
            }
        }

        private static void VerifyUntrustedDirections()
        {
            Require(CombatRules.TryClampMoveDirection(new float2(float.MaxValue, float.MaxValue), out float2 Clamped) &&
                math.all(math.isfinite(Clamped)) && math.abs(math.length(Clamped) - 1) < 0.0001f,
                "Large finite movement command overflowed its speed bound.");
            foreach (float Invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                using var Fixture = new CombatFixture(WorldFlags.GameServer, 0);
                Entity Behind = Fixture.CreateEnemy(new float2(0, -2), 0);
                HeroActionState Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
                Action.GuardRemaining = 1;
                Fixture.Entities.SetComponentData(Fixture.Hero, Action);
                Fixture.SetInput(new HeroMoveInput { Direction = new float2(Invalid, 0), Charging = 255 });
                Fixture.Step();
                Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
                Require(Fixture.Health(Behind) == 1000 && math.all(Action.Facing == new float2(0, 1)) &&
                    math.all(Fixture.Position(Fixture.Hero) == float2.zero) && Action.GuardRemaining < 1,
                    "Invalid movement changed attack geometry, moved the hero or froze server cooldowns.");
            }
        }

        private static void VerifyClientPartialReplay()
        {
            using var Fixture = new CombatFixture(WorldFlags.GameClient, 0);
            Entity Enemy = Fixture.CreateEnemy(new float2(0, 2), 0);
            Fixture.Entities.SetComponentEnabled<Simulate>(Enemy, false);
            HeroActionState Action = Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero);
            HeroCombatStamina Stamina = Fixture.Entities.GetComponentData<HeroCombatStamina>(Fixture.Hero);
            for (int Replay = 0; Replay < 4; Replay++)
            {
                // Restore only the attacker. The victim is not in this rollback batch.
                Fixture.Entities.SetComponentData(Fixture.Hero, Action);
                Fixture.Entities.SetComponentData(Fixture.Hero, Stamina);
                Fixture.World.GetOrCreateSystemManaged<CombatResolutionSystem>().Update();
            }
            Require(Fixture.Entities.GetComponentData<HeroActionState>(Fixture.Hero).AttackSequence > 0,
                "Client no longer predicts its own attack phase.");
            CombatHealth Health = Fixture.Entities.GetComponentData<CombatHealth>(Enemy);
            Require(Health.Current == 1000 && Health.Dead == 0 && Health.HitSequence == 0 &&
                Fixture.Entities.GetComponentData<CombatImpactState>(Enemy).PushRemaining == 0 &&
                Fixture.Entities.GetComponentData<CombatHitState>(Enemy).Attacker == Entity.Null,
                "Partial attacker replay changed confirmed victim state.");
            Require(!CombatDamage.Apply(Fixture.Entities, Enemy, 10000),
                "Client accepted an authoritative damage operation.");
            var Projectiles = Fixture.Entities.GetBuffer<CombatProjectileState>(Fixture.Church);
            Projectiles.Add(new CombatProjectileState
            { Position = new float2(10, 0), Direction = new float2(1, 0), Speed = 2, Remaining = 4, Damage = 100 });
            Fixture.TickClock();
            Fixture.World.GetOrCreateSystemManaged<CombatProjectileSystem>().Update();
            Require(Fixture.Entities.GetBuffer<CombatProjectileState>(Fixture.Church)[0].Position.x > 10,
                "Client stopped predicting replicated projectile travel.");
        }

        private static void Require(bool bCondition, string Message)
        {
            if (!bCondition)
            {
                throw new InvalidOperationException(Message);
            }
        }

        private sealed class CombatFixture : IDisposable
        {
            public readonly World World;
            public readonly EntityManager Entities;
            public readonly Entity Hero;
            public readonly Entity Church;
            public readonly CombatFeelConfiguration Feel = new CombatFeelConfiguration();
            public readonly float Delta = 1f / 60;
            private double _elapsed;

            public CombatFixture(WorldFlags Flags, int Model)
            {
                World = new World("Combat feel verification", Flags);
                Entities = World.EntityManager;
                Entities.CreateEntity(typeof(RunActivityState), typeof(RunSimulationTime));
                Entity Settings = Entities.CreateEntity(typeof(HeroActionTuning), typeof(CombatRunTuning), typeof(EnemyCombatConcurrency));
                Entities.AddComponentObject(Settings, new CombatFeelSettings { Configuration = Feel });
                Entities.SetComponentData(Settings, new HeroActionTuning { DashDistance = 4.2f, DashDuration = 0.3f, DashStaminaCost = 33, ChargeSeconds = 0.7f });
                Entities.SetComponentData(Settings, new CombatRunTuning { StaminaRecoveryPerSecond = 40 });
                Entities.SetComponentData(Settings, new EnemyCombatConcurrency { MaximumSimultaneousWindups = 2 });
                World.GetOrCreateSystemManaged<NavigationFlowSystem>().Initialize(new NavigationGridConfig
                {
                    Width = 41, Height = 41, CellSizeMeters = 1.2f, FlowCellsPerTick = 2048,
                    GoalRefreshSeconds = 0.1f, GoalMoveThresholdMeters = 0.5f, MaximumDynamicObstacles = 128
                }, Array.Empty<float3>());
                Hero = Entities.CreateEntity(typeof(LocalTransform), typeof(CombatHealth), typeof(HeroActionState),
                    typeof(CombatImpactState), typeof(HeroCombatStamina), typeof(HeroMoveInput), typeof(HeroMovementTuning), typeof(PredictedGhost), typeof(Simulate));
                Entities.SetComponentData(Hero, LocalTransform.Identity);
                Entities.SetComponentData(Hero, new CombatHealth { Current = 100, Maximum = 100 });
                Entities.SetComponentData(Hero, new HeroActionState { Facing = new float2(0, 1) });
                Entities.SetComponentData(Hero, new HeroCombatStamina { Current = 100, Maximum = 100 });
                Entities.SetComponentData(Hero, new HeroMovementTuning { WalkSpeedMetersPerSecond = 4.8f, RunSpeedMetersPerSecond = 8.6f });
                WeaponConfiguration Configuration = Array.Find(JsonUtility.FromJson<WeaponInventory>(Resources.Load<TextAsset>("DevelopmentWeapons").text).Configurations,
                    Entry => Entry.ModelIndex == Model && Entry.Rarity == WeaponRarity.Common);
                Entities.AddBuffer<EquippedWeapon>(Hero).Add(new EquippedWeapon
                {
                    ModelIndex = Model, Damage = Configuration.Damage, Interval = Configuration.AttackInterval,
                    Range = Configuration.Range, HalfWidth = Configuration.HalfWidth, TipWidthScale = Configuration.TipWidthScale,
                    DashDamageMultiplier = Configuration.DashDamageMultiplier, DashDistance = Configuration.DashDistance,
                    DashRange = Configuration.DashRange, DashDuration = Configuration.DashDuration,
                    SpecialAbility = Configuration.SpecialAbility, SpecialMultiplier = Configuration.SpecialDamageMultiplier,
                    SpecialRadius = Configuration.SpecialRadius, SpecialDuration = Configuration.SpecialDuration,
                    SpecialCooldown = Configuration.SpecialCooldown, SpecialDistance = Configuration.SpecialDistance,
                    FinishDamageMultiplier = Configuration.FinishDamageMultiplier, FinishRadius = Configuration.FinishRadius,
                    SpecialPush = Configuration.SpecialPush, LaunchHeight = Configuration.LaunchHeight, JumpHeight = Configuration.JumpHeight,
                    DefenseAbility = Configuration.DefenseAbility, DefenseRadius = Configuration.DefenseRadius,
                    DefensePush = Configuration.DefensePush, DefenseDuration = Configuration.DefenseDuration,
                    DefenseShield = Configuration.DefenseShield, DefenseHealing = Configuration.DefenseHealing,
                    DefenseStamina = Configuration.DefenseStamina, DefenseDamageBonus = Configuration.DefenseDamageBonus,
                    DefenseDamageDuration = Configuration.DefenseDamageDuration, DefensePulse = Configuration.DefensePulse
                });
                Church = Entities.CreateEntity(typeof(ChurchTag), typeof(CombatHealth), typeof(LocalTransform), typeof(Simulate));
                Entities.SetComponentData(Church, LocalTransform.FromPosition(new float3(15, 0, 15)));
                Entities.SetComponentData(Church, new CombatHealth { Current = 1000, Maximum = 1000 });
                Entities.AddBuffer<CombatProjectileState>(Church);
            }

            public Entity CreateEnemy(float2 Position, int Kind)
            {
                EnemyCombatConfiguration Profile = EnemyCombatConfiguration.CreateDefaults()[Kind];
                Entity Enemy = Entities.CreateEntity(typeof(CombatTargetTag), typeof(CombatHealth), typeof(CombatImpactState), typeof(CombatHitState),
                    typeof(LocalTransform), typeof(EnemyCombatTuning), typeof(EnemyCombatAttackState), typeof(PersistentTargetId), typeof(PredictedGhost), typeof(Simulate));
                Entities.SetComponentData(Enemy, LocalTransform.FromPosition(new float3(Position.x, 0, Position.y)));
                Entities.SetComponentData(Enemy, new CombatHealth { Current = 1000, Maximum = 1000 });
                Entities.SetComponentData(Enemy, new PersistentTargetId { Value = Enemy.Index });
                Entities.SetComponentData(Enemy, new EnemyCombatTuning
                {
                    Kind = Kind, Damage = Profile.Damage, AttackRadiusMeters = Profile.Range, HalfWidth = Profile.HalfWidth,
                    WindupSeconds = Profile.Windup, RecoverySeconds = Profile.Recovery, DashDistance = Profile.DashDistance,
                    DashDuration = Profile.DashDuration, ThrustLength = Profile.ThrustLength, ProjectileSpeed = Profile.ProjectileSpeed,
                    ShieldCosine = math.cos(math.radians(Feel.ShieldHalfAngleDegrees)), MinimumRange = Profile.MinimumRange
                });
                Entities.AddBuffer<EnemyAttackIntent>(Enemy);
                Entities.AddBuffer<CombatAttackVictim>(Enemy);
                return Enemy;
            }

            public void TickClock()
            {
                _elapsed += Delta;
                World.SetTime(new TimeData(_elapsed, Delta));
                using EntityQuery Query = Entities.CreateEntityQuery(typeof(RunSimulationTime));
                Query.SetSingleton(new RunSimulationTime { DeltaSeconds = Delta, ElapsedSeconds = _elapsed });
            }

            public void Step()
            {
                TickClock();
                World.GetOrCreateSystemManaged<HeroMovementSystem>().Update();
                World.GetOrCreateSystemManaged<CombatImpactSystem>().Update();
                World.GetOrCreateSystemManaged<CombatResolutionSystem>().Update();
            }

            public void SetInput(HeroMoveInput Input)
            {
                Entities.SetComponentData(Hero, Input);
            }

            public float Health(Entity Actor)
            {
                return Entities.GetComponentData<CombatHealth>(Actor).Current;
            }

            public float2 Position(Entity Actor)
            {
                return Entities.GetComponentData<LocalTransform>(Actor).Position.xz;
            }

            public void Dispose()
            {
                World.Dispose();
            }
        }
    }
}
