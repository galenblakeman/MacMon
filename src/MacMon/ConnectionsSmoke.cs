using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

internal static class ConnectionsSmoke
{
    public static int Run()
    {
        if (!OperatingSystem.IsMacOS()) return 1;
        using var source = new MacFrameSource();
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            using var listener = new TcpListener(address, 0); listener.Start();
            using var client = new TcpClient(address.AddressFamily); client.Connect((IPEndPoint)listener.LocalEndpoint);
            using var accepted = listener.AcceptTcpClient();
            using var udp = new UdpClient(new IPEndPoint(address, 0));
            var started = Stopwatch.GetTimestamp();
            var sample = source.Capture(new SamplingOptions());
            var endpoints = sample.Connections?.Connections ?? [];
            var self = sample.Full.Processes.FirstOrDefault(process => process.ProcessId == Environment.ProcessId);
            var own = endpoints.Where(endpoint => endpoint.Identity == self?.Identity).ToArray();
            var listening = own.Any(endpoint => endpoint.Protocol == TransportProtocol.Tcp && endpoint.LocalEndpoint.Equals(listener.LocalEndpoint) && endpoint.State == TcpState.Listen);
            var established = own.Any(endpoint => endpoint.State == TcpState.Established && endpoint.LocalEndpoint.Equals(client.Client.LocalEndPoint) && endpoint.RemoteEndpoint?.Equals(client.Client.RemoteEndPoint) == true);
            var datagram = own.Any(endpoint => endpoint.Protocol == TransportProtocol.Udp && endpoint.LocalEndpoint.Equals(udp.Client.LocalEndPoint) && endpoint.RemoteEndpoint is null && endpoint.State is null);
            Console.WriteLine($"Connections {address.AddressFamily}: available={sample.Connections?.Available}; partial={sample.Connections?.PartiallyAvailable}; " +
                $"TCP={endpoints.Count(endpoint => endpoint.Protocol == TransportProtocol.Tcp)}; UDP={endpoints.Count(endpoint => endpoint.Protocol == TransportProtocol.Udp)}; " +
                $"unavailable processes={sample.Connections?.UnavailableProcesses}; unavailable sockets={sample.Connections?.UnavailableSockets}; " +
                $"limited={sample.Connections?.LimitReached}; verified self listen/established/UDP={listening}/{established}/{datagram}; {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
            if (!listening || !established || !datagram || self?.LifetimeDomain != ProcessLifetimeIdentity.UnixMicroseconds) return 1;
        }
        return 0;
    }
}
