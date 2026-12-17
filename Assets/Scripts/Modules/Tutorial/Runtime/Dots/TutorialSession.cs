using System;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using VaticanDefendor.Waves;

namespace VaticanDefendor.Tutorial
{
    public static class TutorialSession
    {
        public static TutorialMissionConfiguration Load(int EnemyKindCount)
        {
            TextAsset Source = Resources.Load<TextAsset>(TutorialMission.ResourcePath);
            if (Source == null)
            {
                throw new InvalidOperationException($"Resources/{TutorialMission.ResourcePath} is missing.");
            }
            TutorialMissionConfiguration Configuration = JsonUtility.FromJson<TutorialMissionConfiguration>(Source.text);
            if (Configuration == null)
            {
                throw new InvalidOperationException($"Resources/{TutorialMission.ResourcePath} is empty.");
            }
            Configuration.Validate(TutorialMission.StepCounts, EnemyKindCount);
            return Configuration;
        }

        public static WeaponInventory CreateLoadout(WeaponInventory Catalog, TutorialMissionConfiguration Configuration)
        {
            var Weapons = new OwnedWeapon[Configuration.LoadoutConfigurationIds.Length];
            var Loadout = new string[Weapons.Length];
            for (int Index = 0; Index < Weapons.Length; Index++)
            {
                string Identifier = Configuration.LoadoutConfigurationIds[Index];
                if (Catalog?.Configurations == null || Array.Find(Catalog.Configurations, Entry => Entry.Id == Identifier) == null)
                {
                    throw new InvalidOperationException($"Tutorial weapon {Identifier} is not in the bundled weapon catalog.");
                }
                Loadout[Index] = "tutorial-weapon-" + (Index + 1);
                Weapons[Index] = new OwnedWeapon { InstanceId = Loadout[Index], ConfigurationId = Identifier, Level = 1 };
            }
            return new WeaponInventory { Configurations = Catalog.Configurations, Weapons = Weapons, Loadout = Loadout, Revision = 1 };
        }

        public static Entity Create(EntityManager Entities, TutorialMissionConfiguration Configuration, RiverMapConfiguration Map)
        {
            float2 Church = new float2(Map.ChurchHorizontal, Map.ChurchVertical);
            Entity Mission = Entities.CreateEntity(typeof(TutorialMissionTuning), typeof(TutorialMissionState));
            Entities.AddBuffer<TutorialTrackedEnemy>(Mission);
            Entities.SetComponentData(Mission, new TutorialMissionTuning
            {
                ChapterDelaySeconds = Configuration.ChapterDelaySeconds,
                FordReachRadius = Configuration.FordReachRadius,
                ChurchReachRadius = Configuration.ChurchReachRadius,
                RunSecondsRequired = Configuration.RunSecondsRequired,
                ChurchFailFraction = Configuration.ChurchFailFraction,
                ScriptedKillDistance = Configuration.ScriptedKillDistance,
                PickupWaitSeconds = Configuration.PickupWaitSeconds,
                AutoAttackEnemyKind = Configuration.AutoAttackEnemyKind,
                DashEnemyKind = Configuration.DashEnemyKind,
                DashEnemyCount = Configuration.DashEnemyCount,
                SpecialEnemyKind = Configuration.SpecialEnemyKind,
                ChurchEnemyKind = Configuration.ChurchEnemyKind,
                Ford = FindNearestFord(Map, Church),
                Church = Church
            });
            TutorialMissionTuning Tuning = Entities.GetComponentData<TutorialMissionTuning>(Mission);
            Tuning.FarBank = FindFarBank(Map, Church, Tuning.Ford);
            Tuning.WallSite = FindWallSite(Map, Church, Tuning.Ford);
            Tuning.TowerSite = FindTowerSite(Map, Tuning.Ford);
            Entities.SetComponentData(Mission, Tuning);
            Entities.AddComponentData(Mission, new TutorialPresentation());
            // The director replaces the wave schedule: no WaveScheduleConfig, so scheduled waves never run.
            Entity Waves = Entities.CreateEntity(typeof(WaveState));
            Entities.SetComponentData(Waves, new WaveState { WaveNumber = 1, Phase = 1 });
            Entities.AddBuffer<WaveSpawnRequest>(Waves);
            return Mission;
        }

        // The map stores fords only as heights: a ford is walkable ground between two separate
        // bodies of impassable water. A curved bank of one pool must not count as a crossing.
        private static float2 FindNearestFord(RiverMapConfiguration Map, float2 Church)
        {
            const float RingStep = 0.75f;
            const int Directions = 96;
            var Water = new DeepWaterBodies(Map);
            for (float Radius = 4; Radius <= Map.WidthMeters * 0.5f; Radius += RingStep)
            {
                for (int Index = 0; Index < Directions; Index++)
                {
                    float Angle = Index * math.PI * 2 / Directions;
                    float2 Point = Church + new float2(math.cos(Angle), math.sin(Angle)) * Radius;
                    if (Map.CanWalk(Point.x, Point.y, 1) && Water.TryCenterBetweenBodies(Point, out float2 Ford))
                    {
                        if (!Map.CanWalk(Ford.x, Ford.y, 1))
                        {
                            Ford = Point;
                        }
                        Debug.Log($"[Tutorial] Ford at ({Ford.x:F1}, {Ford.y:F1}); church at ({Church.x:F1}, {Church.y:F1}).");
                        return Ford;
                    }
                }
            }
            throw new InvalidOperationException("The tutorial map has no wadeable ford.");
        }

        // The church-to-ford line continues into the channel, so the opposite bank is the first
        // solid ground after that water, searched in a fan around the same heading.
        private static float2 FindFarBank(RiverMapConfiguration Map, float2 Church, float2 Ford)
        {
            float2 Away = math.normalizesafe(Ford - Church, new float2(0f, -1f));
            const int AngleSteps = 24;
            const float FanRadians = 70f * math.PI / 180f;
            float BestScore = float.MaxValue;
            float2 Best = Ford;
            bool bFound = false;
            for (int AngleIndex = -AngleSteps; AngleIndex <= AngleSteps; AngleIndex++)
            {
                float Angle = AngleIndex * FanRadians / AngleSteps;
                float2 Direction = new float2(
                    Away.x * math.cos(Angle) - Away.y * math.sin(Angle),
                    Away.x * math.sin(Angle) + Away.y * math.cos(Angle));
                bool bSawDeep = false;
                for (float Distance = 2f; Distance <= 32f; Distance += 0.5f)
                {
                    float2 Candidate = Ford + Direction * Distance;
                    if (!Map.Contains(Candidate.x, Candidate.y, 2f))
                    {
                        break;
                    }
                    float Height = Map.Height(Candidate.x, Candidate.y);
                    if (Height < Map.WaterLevel - Map.WadingDepth)
                    {
                        bSawDeep = true;
                    }
                    if (!bSawDeep || Height < Map.WaterLevel + 0.8f || Map.Slope(Candidate.x, Candidate.y) > 14f ||
                        !DryAround(Map, Candidate))
                    {
                        continue;
                    }
                    float Score = Distance + math.abs(Angle) * 10f;
                    if (Score < BestScore)
                    {
                        BestScore = Score;
                        Best = Candidate;
                        bFound = true;
                    }
                    break;
                }
            }
            if (bFound)
            {
                Debug.Log($"[Tutorial] Far bank at ({Best.x:F1}, {Best.y:F1}).");
                return Best;
            }
            Debug.LogWarning("[Tutorial] Far bank fell back to the ford.");
            return Ford;
        }

        // The ford itself is too wet to build on. The wall lesson marks dry ground beside the church.
        private static float2 FindWallSite(RiverMapConfiguration Map, float2 Church, float2 Ford)
        {
            const float HalfExtent = 0.8f;
            for (float Radius = 4f; Radius <= 16f; Radius += 0.5f)
            {
                for (int Index = 0; Index < 48; Index++)
                {
                    float Angle = Index * math.PI * 2f / 48f;
                    float2 Point = Church + new float2(math.cos(Angle), math.sin(Angle)) * Radius;
                    if (math.distance(Point, Ford) < 8f || !Map.CanSupport(Point.x, Point.y, HalfExtent, 0f))
                    {
                        continue;
                    }
                    Debug.Log($"[Tutorial] Wall site at ({Point.x:F1}, {Point.y:F1}).");
                    return Point;
                }
            }
            Debug.LogWarning("[Tutorial] Wall site fell back to the church.");
            return Church;
        }

        // The tower has to reach the ford and still stand on ground that accepts a foundation.
        private static float2 FindTowerSite(RiverMapConfiguration Map, float2 Ford)
        {
            const float HalfExtent = 0.8f;
            float2 Best = Ford;
            float BestHeight = float.MinValue;
            bool bFound = false;
            for (float Radius = 3.5f; Radius <= 6.5f; Radius += 0.25f)
            {
                for (int Index = 0; Index < 72; Index++)
                {
                    float Angle = Index * math.PI * 2f / 72f;
                    float2 Point = Ford + new float2(math.cos(Angle), math.sin(Angle)) * Radius;
                    if (!Map.CanSupport(Point.x, Point.y, HalfExtent, 0f))
                    {
                        continue;
                    }
                    float Height = Map.Height(Point.x, Point.y);
                    if (Height > BestHeight)
                    {
                        BestHeight = Height;
                        Best = Point;
                        bFound = true;
                    }
                }
            }
            if (bFound)
            {
                Debug.Log($"[Tutorial] Tower site at ({Best.x:F1}, {Best.y:F1}).");
                return Best;
            }
            Debug.LogWarning("[Tutorial] Tower site fell back to the ford.");
            return Ford;
        }

        private static bool DryAround(RiverMapConfiguration Map, float2 Point)
        {
            float Floor = Map.WaterLevel + 0.4f;
            return Map.Height(Point.x + 2f, Point.y) >= Floor && Map.Height(Point.x - 2f, Point.y) >= Floor &&
                Map.Height(Point.x, Point.y + 2f) >= Floor && Map.Height(Point.x, Point.y - 2f) >= Floor;
        }

        private sealed class DeepWaterBodies
        {
            private const float CellMeters = 0.75f;
            private const float ReachMeters = 12;
            private readonly int _size;
            private readonly float _origin;
            private readonly int[] _bodies;

            public DeepWaterBodies(RiverMapConfiguration Map)
            {
                _size = (int)math.ceil(Map.WidthMeters / CellMeters) + 1;
                _origin = -Map.WidthMeters * 0.5f;
                _bodies = new int[_size * _size];
                var Deep = new bool[_bodies.Length];
                for (int Row = 0; Row < _size; Row++)
                {
                    for (int Column = 0; Column < _size; Column++)
                    {
                        float X = _origin + Column * CellMeters;
                        float Z = _origin + Row * CellMeters;
                        Deep[Row * _size + Column] = Map.Contains(X, Z) && Map.Height(X, Z) < Map.WaterLevel - Map.WadingDepth;
                    }
                }
                var Queue = new int[_bodies.Length];
                int Body = 0;
                for (int Start = 0; Start < Deep.Length; Start++)
                {
                    if (!Deep[Start] || _bodies[Start] != 0)
                    {
                        continue;
                    }
                    Body++;
                    int Head = 0;
                    int Tail = 0;
                    Queue[Tail++] = Start;
                    _bodies[Start] = Body;
                    while (Head < Tail)
                    {
                        int Cell = Queue[Head++];
                        int Row = Cell / _size;
                        int Column = Cell % _size;
                        for (int Neighbour = 0; Neighbour < 4; Neighbour++)
                        {
                            int NextRow = Row + (Neighbour == 0 ? 1 : Neighbour == 1 ? -1 : 0);
                            int NextColumn = Column + (Neighbour == 2 ? 1 : Neighbour == 3 ? -1 : 0);
                            if (NextRow < 0 || NextRow >= _size || NextColumn < 0 || NextColumn >= _size)
                            {
                                continue;
                            }
                            int Next = NextRow * _size + NextColumn;
                            if (Deep[Next] && _bodies[Next] == 0)
                            {
                                _bodies[Next] = Body;
                                Queue[Tail++] = Next;
                            }
                        }
                    }
                }
            }

            // On success Center is midway between the two bodies along the separating axis.
            public bool TryCenterBetweenBodies(float2 Point, out float2 Center)
            {
                const int Axes = 8;
                for (int Axis = 0; Axis < Axes; Axis++)
                {
                    float Angle = Axis * math.PI / Axes;
                    float2 Direction = new float2(math.cos(Angle), math.sin(Angle));
                    int Forward = FirstBody(Point, Direction, out float ForwardDistance);
                    int Backward = FirstBody(Point, -Direction, out float BackwardDistance);
                    if (Forward != 0 && Backward != 0 && Forward != Backward)
                    {
                        Center = Point + Direction * (ForwardDistance - BackwardDistance) * 0.5f;
                        return true;
                    }
                }
                Center = Point;
                return false;
            }

            private int FirstBody(float2 Point, float2 Direction, out float Distance)
            {
                for (Distance = CellMeters; Distance <= ReachMeters; Distance += CellMeters * 0.5f)
                {
                    float2 Sample = Point + Direction * Distance;
                    int Column = (int)math.round((Sample.x - _origin) / CellMeters);
                    int Row = (int)math.round((Sample.y - _origin) / CellMeters);
                    if (Row < 0 || Row >= _size || Column < 0 || Column >= _size)
                    {
                        return 0;
                    }
                    int Body = _bodies[Row * _size + Column];
                    if (Body != 0)
                    {
                        return Body;
                    }
                }
                return 0;
            }
        }
    }
}
