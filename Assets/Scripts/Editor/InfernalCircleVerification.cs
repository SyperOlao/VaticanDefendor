using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using VaticanDefendor.Content;
using VaticanDefendor.Maps;
using VaticanDefendor.Navigation;

namespace VaticanDefendor.Editor
{
    public static class InfernalCircleVerification
    {
        private const int Width = 129;
        private const float CellSize = 0.75f;

        public static string Run()
        {
            RiverMapConfiguration template = JsonUtility.FromJson<RiverMapConfiguration>(
                AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/ActiveCombat/Content/RiverMap.json").text);
            float ChurchHalfExtent = Resources.Load<ContentSelection>("NetworkContent").Release.GetGameplay().ChurchHalfExtentMeters;
            Guid account = Guid.Parse("df88aca6-cfe7-4774-abc2-b745dbd109bc");
            var seeds = new HashSet<int>();
            var layouts = new HashSet<(float, float)>();
            for (int stage = 1; stage <= InfernalCircles.CirclesPerCycle * 2; stage++)
            {
                int seed = InfernalCircles.Seed(account, stage);
                RiverMapConfiguration map = template.Generate(seed, ChurchHalfExtent);
                RiverMapConfiguration repeat = template.Generate(seed, ChurchHalfExtent);
                if (!seeds.Add(seed) || !layouts.Add((map.ChurchHorizontal, map.ChurchVertical)) ||
                    !string.Equals(JsonUtility.ToJson(map), JsonUtility.ToJson(repeat), StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Unexpected layout at stage {stage}, seed {seed}.");
                }
                if (!map.CanSupport(map.ChurchHorizontal, map.ChurchVertical, ChurchHalfExtent, 0))
                {
                    throw new InvalidOperationException($"Church foundation is unsupported for seed {seed}.");
                }
                VerifyRoutes(map);
            }
            if (InfernalCircles.Circle(100) != 100 || InfernalCircles.Circle(101) != 1 || InfernalCircles.Cycle(101) != 2)
            {
                throw new InvalidOperationException("The next cycle did not begin at circle one.");
            }
            return $"Verified {seeds.Count} deterministic circles with reachable entries and deposits.";
        }

        private static void VerifyRoutes(RiverMapConfiguration map)
        {
            using var world = new World("Infernal circle route verification", WorldFlags.GameServer);
            RiverMapAccess.Install(world.EntityManager, map);
            NavigationFlowSystem navigation = world.GetOrCreateSystemManaged<NavigationFlowSystem>();
            navigation.Initialize(default, Array.Empty<float3>());
            var reached = new bool[Width * Width];
            var pending = new Queue<int>();
            int church = Cell(map.ChurchHorizontal, map.ChurchVertical);
            if (!navigation.IsStaticWalkable(new float2(map.ChurchHorizontal, map.ChurchVertical)))
            {
                throw new InvalidOperationException($"Church is not walkable for seed {map.Seed}.");
            }
            reached[church] = true;
            pending.Enqueue(church);
            while (pending.TryDequeue(out int current))
            {
                int column = current % Width;
                int row = current / Width;
                Visit(column + 1, row);
                Visit(column - 1, row);
                Visit(column, row + 1);
                Visit(column, row - 1);
            }
            foreach (RiverMapPoint entry in map.Entries)
            {
                if (!reached[Cell(entry.Horizontal, entry.Vertical)])
                {
                    throw new InvalidOperationException($"Entry {entry.Horizontal}, {entry.Vertical} is disconnected for seed {map.Seed}.");
                }
            }
            foreach (RiverMapResource resource in map.Resources)
            {
                if (!reached[Cell(resource.Horizontal, resource.Vertical)])
                {
                    throw new InvalidOperationException($"Deposit is disconnected for seed {map.Seed}.");
                }
            }

            void Visit(int column, int row)
            {
                if ((uint)column >= Width || (uint)row >= Width)
                {
                    return;
                }
                int index = column + row * Width;
                if (!reached[index] && navigation.IsStaticWalkable(
                    new float2(column - Width / 2, row - Width / 2) * CellSize))
                {
                    reached[index] = true;
                    pending.Enqueue(index);
                }
            }
        }

        private static int Cell(float horizontal, float vertical)
        {
            return (int)math.round(horizontal / CellSize) + Width / 2 +
                ((int)math.round(vertical / CellSize) + Width / 2) * Width;
        }
    }
}
