using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace TerrariaWorldSwitcher;

public sealed record LocalAddress(string Address, string Adapter, bool HasGateway);

public static class NetworkInfo
{
    //The addresses a friend could use to reach this machine. The old way (first IPv4 of the host name)
    //often returned a VPN or virtual adapter, so we list them all, real network first.
    public static List<LocalAddress> GetLocalAddresses()
    {
        var result = new List<LocalAddress>();

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                var props = nic.GetIPProperties();
                bool hasGateway = props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !g.Address.Equals(System.Net.IPAddress.Any));

                foreach (var unicast in props.UnicastAddresses)
                {
                    var ip = unicast.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork) continue;

                    var bytes = ip.GetAddressBytes();
                    if (bytes[0] == 127) continue;                     //loopback
                    if (bytes[0] == 169 && bytes[1] == 254) continue;  //self assigned, nobody can reach it

                    result.Add(new LocalAddress(ip.ToString(), nic.Name, hasGateway));
                }
            }
        }
        catch (NetworkInformationException)
        {
            //no list is better than a crash, the UI tells the user to look it up
        }

        return result.OrderByDescending(a => a.HasGateway).ToList();
    }
}
