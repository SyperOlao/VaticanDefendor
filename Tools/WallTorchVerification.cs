using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.Content;

public static class WallTorchVerification
{
    private const int FirstStructureId = 900000;
    private const int WallCount = 9;

    public static async Task<object> Run()
    {
        World Server = (World)typeof(RiverNetworkPlayVerification)
            .GetField("_server", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        World Client = World.DefaultGameObjectInjectionWorld;
        EcsWorldPresentationSystem PresentationSystem = Client.GetExistingSystemManaged<EcsWorldPresentationSystem>();
        var Lanterns = (Dictionary<Entity, Light>)typeof(EcsWorldPresentationSystem)
            .GetField("_lanterns", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(PresentationSystem);
        var Presentation = AssetDatabase.LoadAssetAtPath<ClientPresentationDefinition>("Assets/ActiveCombat/Content/ClientPresentation.asset");
        FieldInfo Interval = typeof(ClientPresentationDefinition)
            .GetField("WallTorchSegmentInterval", BindingFlags.NonPublic | BindingFlags.Instance);
        int OriginalInterval = Presentation.WallTorchInterval;
        var ServerWalls = new List<Entity>();
        try
        {
            using EntityQuery Prefabs = Server.EntityManager.CreateEntityQuery(typeof(StructureGhostPrefab));
            Entity Prefab = Prefabs.GetSingleton<StructureGhostPrefab>().Value;
            for (int Index = 0; Index < WallCount; Index++)
            {
                Entity Wall = Server.EntityManager.Instantiate(Prefab);
                ServerWalls.Add(Wall);
                float3 Position = new float3(-6.4f + Index * 1.6f, 0, -14);
                Server.EntityManager.SetComponentData(Wall, LocalTransform.FromPosition(Position));
                Server.EntityManager.SetComponentData(Wall, new StructureInstance
                {
                    StructureId = FirstStructureId + Index, DefinitionId = "structure.wall.default",
                    Kind = StructureKind.Wall, HalfExtent = 0.8f, Level = 1,
                    PlacementHorizontal = Position.x, PlacementVertical = Position.z
                });
                Server.EntityManager.SetComponentData(Wall, new CombatHealth { Current = 160, Maximum = 160 });
                Server.EntityManager.SetComponentData(Wall, new StructureCombatState { Level = 1 });
            }
            await WaitFor(() => ClientWalls(Client).Count == WallCount, "The client did not receive nine verification walls.");
            Dictionary<int, Entity> Walls = ClientWalls(Client);
            await WaitFor(() => LanternCount(Walls, Lanterns) == 3, "Nine walls must spawn three torches at interval three.");
            var OriginalLanterns = new Dictionary<Entity, Light>();
            foreach (Entity Wall in Walls.Values)
            {
                if (Lanterns.TryGetValue(Wall, out Light Lantern))
                {
                    OriginalLanterns.Add(Wall, Lantern);
                }
            }
            Interval.SetValue(Presentation, 1);
            await WaitFor(() => LanternCount(Walls, Lanterns) == 9, "Interval one must spawn a torch on every wall.");
            Interval.SetValue(Presentation, 3);
            await WaitFor(() => LanternCount(Walls, Lanterns) == 3, "Returning to interval three must remove extra torches.");
            foreach (var Pair in OriginalLanterns)
            {
                Require(Lanterns[Pair.Key] == Pair.Value, "Changing the interval replaced an unchanged torch.");
            }
            StructureInstance Upgrade = Server.EntityManager.GetComponentData<StructureInstance>(ServerWalls[0]);
            Upgrade.Level = 2;
            Server.EntityManager.SetComponentData(ServerWalls[0], Upgrade);
            Light UpgradedLantern = Lanterns[Walls[FirstStructureId]];
            await WaitFor(() => Mathf.Approximately(UpgradedLantern.range, Presentation.WallTorch.range * 1.1f),
                "Wall upgrade did not update the existing torch range.");
            Require(LanternCount(Walls, Lanterns) == 3, "Wall upgrade changed the torch count.");
            Server.EntityManager.DestroyEntity(ServerWalls[0]);
            await WaitFor(() => LanternCount(Walls, Lanterns) == 2, "Destroying a wall did not remove its torch.");
            foreach (var Pair in OriginalLanterns)
            {
                if (Pair.Key != Walls[FirstStructureId])
                {
                    Require(Lanterns[Pair.Key] == Pair.Value, "Destroying one wall moved a neighboring torch.");
                }
            }
            return new { Passed = true, Walls = WallCount, Torches = 3, DenseTorches = 9, AfterDestruction = 2,
                UpgradePreserved = true, NeighboringTorchesPreserved = true };
        }
        finally
        {
            Interval.SetValue(Presentation, OriginalInterval);
            foreach (Entity Wall in ServerWalls)
            {
                if (Server.EntityManager.Exists(Wall))
                {
                    Server.EntityManager.DestroyEntity(Wall);
                }
            }
        }
    }

    private static Dictionary<int, Entity> ClientWalls(World Client)
    {
        var Walls = new Dictionary<int, Entity>();
        using EntityQuery Query = Client.EntityManager.CreateEntityQuery(typeof(StructureInstance));
        using NativeArray<Entity> Structures = Query.ToEntityArray(Allocator.Temp);
        foreach (Entity Structure in Structures)
        {
            int Identifier = Client.EntityManager.GetComponentData<StructureInstance>(Structure).StructureId;
            if (Identifier >= FirstStructureId && Identifier < FirstStructureId + WallCount)
            {
                Walls.Add(Identifier, Structure);
            }
        }
        return Walls;
    }

    private static int LanternCount(Dictionary<int, Entity> Walls, Dictionary<Entity, Light> Lanterns)
    {
        int Count = 0;
        foreach (Entity Wall in Walls.Values)
        {
            if (Lanterns.ContainsKey(Wall))
            {
                Count++;
            }
        }
        return Count;
    }

    private static async Task WaitFor(Func<bool> Condition, string Message)
    {
        float Deadline = Time.realtimeSinceStartup + 5;
        while (!Condition() && Time.realtimeSinceStartup < Deadline)
        {
            await Task.Delay(100);
        }
        Require(Condition(), Message);
    }

    private static void Require(bool Condition, string Message)
    {
        if (!Condition)
        {
            throw new InvalidOperationException(Message);
        }
    }
}
