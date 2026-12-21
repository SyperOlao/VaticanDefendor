using System;
using Unity.Entities;
using Unity.NetCode;
using Unity.Networking.Transport;
using Unity.Networking.Transport.TLS;

namespace VaticanDefendor.Bootstrap
{
    internal sealed class WebSocketGameDriver : INetworkStreamDriverConstructor
    {
        private readonly Uri ServerAddress;

        public WebSocketGameDriver(string Address)
        {
            ServerAddress = new Uri(Address);
        }

        public void CreateClientDriver(World World, ref NetworkDriverStore Store, NetDebug Debug)
        {
            NetworkSettings Settings = DefaultDriverBuilder.GetNetworkClientSettings();
            try
            {
                Settings.WithWebSocketParameters(path: ServerAddress.AbsolutePath);
                if (ServerAddress.Scheme == "wss")
                {
                    Settings.WithSecureClientParameters(serverName: ServerAddress.DnsSafeHost);
                }
                DefaultDriverBuilder.RegisterClientWebSocketDriver(World, ref Store, Debug, Settings);
            }
            finally
            {
                Settings.Dispose();
            }
        }

        public void CreateServerDriver(World World, ref NetworkDriverStore Store, NetDebug Debug)
        {
            throw new InvalidOperationException("The browser driver is client-only.");
        }
    }
}
