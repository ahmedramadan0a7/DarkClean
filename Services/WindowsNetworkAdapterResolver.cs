using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace DarkClean.Services;

/// <summary>
/// Resolves the Windows interface currently selected by the IPv4 default route.
/// SRUM stores usage per interface LUID; filtering by this value keeps the 30-day
/// report comparable to Windows Settings' selected network-adapter view.
/// </summary>
public sealed record WindowsNetworkAdapterIdentity(ulong InterfaceLuid, string Name, uint InterfaceIndex);

public static class WindowsNetworkAdapterResolver
{
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetBestInterface(uint destinationAddress, out uint bestInterfaceIndex);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint ConvertInterfaceIndexToLuid(uint interfaceIndex, out ulong interfaceLuid);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint ConvertInterfaceGuidToLuid(ref Guid interfaceGuid, out ulong interfaceLuid);

    public static WindowsNetworkAdapterIdentity? ResolveDefaultRouteAdapter()
    {
        try
        {
            // 1.1.1.1 is used only to ask Windows which local interface owns the default route.
            var destination = BitConverter.ToUInt32(IPAddress.Parse("1.1.1.1").GetAddressBytes(), 0);
            if (GetBestInterface(destination, out var index) == 0 && index != 0
                && ConvertInterfaceIndexToLuid(index, out var luid) == 0)
            {
                var name = FindNameByIndex(index) ?? $"Network adapter {index}";
                return new WindowsNetworkAdapterIdentity(luid, name, index);
            }
        }
        catch
        {
            // Some systems expose only an IPv6 default route or restrict route queries.
        }

        return ResolveGatewayAdapterFallback();
    }

    private static string? FindNameByIndex(uint interfaceIndex)
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                var properties = adapter.GetIPProperties();
                if (properties.GetIPv4Properties()?.Index == interfaceIndex
                    || properties.GetIPv6Properties()?.Index == interfaceIndex)
                    return adapter.Name;
            }
            catch { }
        }
        return null;
    }

    private static WindowsNetworkAdapterIdentity? ResolveGatewayAdapterFallback()
    {
        var candidates = new List<(NetworkInterface Adapter, ulong Luid, long Traffic)>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (adapter.OperationalStatus != OperationalStatus.Up
                    || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                var hasGateway = adapter.GetIPProperties().GatewayAddresses.Any(gateway =>
                    gateway.Address is not null
                    && !IPAddress.IsLoopback(gateway.Address)
                    && !gateway.Address.Equals(IPAddress.Any)
                    && !gateway.Address.Equals(IPAddress.IPv6Any));
                if (!hasGateway) continue;

                if (!Guid.TryParse(adapter.Id, out var guid)
                    || ConvertInterfaceGuidToLuid(ref guid, out var luid) != 0)
                    continue;

                var statistics = adapter.GetIPv4Statistics();
                var traffic = statistics.BytesReceived > long.MaxValue - statistics.BytesSent
                    ? long.MaxValue
                    : statistics.BytesReceived + statistics.BytesSent;
                uint index = 0;
                try { index = (uint)Math.Max(0, adapter.GetIPProperties().GetIPv4Properties()?.Index ?? 0); } catch { }
                candidates.Add((adapter, luid, traffic));
            }
            catch { }
        }

        var selected = candidates.OrderByDescending(candidate => candidate.Traffic).FirstOrDefault();
        return selected.Adapter is null
            ? null
            : new WindowsNetworkAdapterIdentity(selected.Luid, selected.Adapter.Name, 0);
    }
}
