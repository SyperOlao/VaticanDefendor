using System;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;

namespace VaticanDefendor.RunEconomy
{
    [Serializable]
    [InternalBufferCapacity(0)]
    public struct IronChest : IBufferElementData
    {
        public const float SizeFactor = 1f / 1.7f;
        public const float ModelScale = 0.72f * SizeFactor;

        [GhostField(Quantization = 1000)] public float3 Position;
        [GhostField(Quantization = 1000)] public float Rotation;
        [GhostField(Quantization = 1000)] public float OpeningProgress;
        [GhostField(SendData = false)] public int IronAmount;
    }

    public struct IronChestTuning : IComponentData
    {
        public float PickupRadius;
        public float OpeningSeconds;
    }
}
