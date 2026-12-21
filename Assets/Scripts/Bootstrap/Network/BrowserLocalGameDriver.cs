#if UNITY_WEBGL
using Unity.Entities;
using Unity.NetCode;
using Unity.Networking.Transport;

namespace VaticanDefendor.Bootstrap
{
    internal sealed class BrowserLocalGameDriver : INetworkStreamDriverConstructor
    {
        public void CreateClientDriver(World World, ref NetworkDriverStore Store, NetDebug Debug)
        {
            using NetworkSettings Settings = DefaultDriverBuilder.GetNetworkClientSettings();
            DefaultDriverBuilder.RegisterClientIpcDriver(World, ref Store, Debug, Settings);
        }

        public void CreateServerDriver(World World, ref NetworkDriverStore Store, NetDebug Debug)
        {
            using NetworkSettings Settings = DefaultDriverBuilder.GetNetworkServerSettings();
            DefaultDriverBuilder.RegisterServerIpcDriver(World, ref Store, Debug, Settings);
        }
    }
}
#endif
