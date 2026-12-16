#if !UNITY_SERVER || UNITY_EDITOR
using Unity.Entities;
using Unity.NetCode;
using UnityEngine;
using VaticanDefendor.Client.Shell;
using VaticanDefendor.Content;

namespace VaticanDefendor.Client.Presentation
{
    internal static class ClientShellComposition
    {
        public static void Initialize(ClientShellView View, CombatRenderCatalog Catalog, ClientPresentationDefinition Presentation)
        {
            World ClientWorld = World.DefaultGameObjectInjectionWorld;
            if (ClientWorld == null || !ClientWorld.IsCreated || !ClientWorld.IsClient())
            {
                Debug.LogError("[ClientShell] A client world is required.", View);
                View.enabled = false;
                return;
            }

            var WorldPresentation = ClientWorld.GetOrCreateSystemManaged<EcsWorldPresentationSystem>();
            WorldPresentation.Initialize(Catalog, Presentation);
            ClientWorld.GetOrCreateSystemManaged<ResourcePickupPresentationSystem>().Initialize(Presentation);
            ClientWorld.GetOrCreateSystemManaged<IronChestPresentationSystem>().Initialize(Presentation);
            View.Initialize(new NetcodeClientSessionPort(ClientWorld), WorldPresentation);
        }
    }
}
#endif
