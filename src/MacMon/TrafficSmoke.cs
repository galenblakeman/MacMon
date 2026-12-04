using System.Net;
using System.Net.Sockets;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

internal static class TrafficSmoke
{
    internal static int Run() => Check().GetAwaiter().GetResult();
    private static async Task<int> Check()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var source = new MacFrameSource { PerAppTrafficEnabled = true };
        if (source.Capture(new()).ObservedNetwork is not { } first || first.Quality.HasFlag(ProcessNetworkQuality.Unavailable)) return 1;
        foreach (var family in new[] { AddressFamily.InterNetwork, AddressFamily.InterNetworkV6 })
        {
            var loopback = family == AddressFamily.InterNetwork ? IPAddress.Loopback : IPAddress.IPv6Loopback;
            using var listener = new Socket(family, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(loopback, 0)); listener.Listen(1);
            using var client = new Socket(family, SocketType.Stream, ProtocolType.Tcp);
            await client.ConnectAsync(listener.LocalEndPoint!, deadline.Token);
            using var server = await listener.AcceptAsync(deadline.Token);
            var before = Self(source.Capture(new()).ObservedNetwork);
            var payload = new byte[131072];
            var sender = Task.Run(async () =>
            {
                var sent = 0;
                while (sent < payload.Length) sent += await client.SendAsync(payload.AsMemory(sent), SocketFlags.None, deadline.Token);
            }, deadline.Token);
            var received = 0; var buffer = new byte[payload.Length];
            while (received < buffer.Length)
            {
                var count = await server.ReceiveAsync(buffer.AsMemory(received), SocketFlags.None, deadline.Token);
                if (count == 0) return 1;
                received += count;
            }
            await sender;
            using var udpServer = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
            udpServer.Bind(new IPEndPoint(loopback, 0));
            using var udpClient = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
            udpClient.Bind(new IPEndPoint(loopback, 0));
            var datagram = new byte[8192];
            if (await udpClient.SendToAsync(datagram, SocketFlags.None, udpServer.LocalEndPoint!, deadline.Token) != datagram.Length) return 1;
            var endpoint = new IPEndPoint(loopback, 0);
            if ((await udpServer.ReceiveFromAsync(new byte[datagram.Length], SocketFlags.None, endpoint, deadline.Token)).ReceivedBytes != datagram.Length) return 1;
            await Task.Delay(150, deadline.Token);
            var frame = source.Capture(new()).ObservedNetwork;
            var after = Self(frame);
            var expected = payload.Length + datagram.Length;
            var rx = after.Received - before.Received; var tx = after.Sent - before.Sent;
            Console.WriteLine($"Traffic {family}: controlled={expected}; received={rx}; sent={tx}; quality={frame?.Quality}; attribution paths={frame?.Processes.Count(reading => reading.ProcessId == Environment.ProcessId)}");
            if (frame is null || frame.Quality.HasFlag(ProcessNetworkQuality.Unavailable) || rx != expected || tx != expected ||
                !frame.Processes.Any(reading => reading.ProcessId == Environment.ProcessId && reading.ReceiveBytesPerSecond > 0 && reading.SendBytesPerSecond > 0)) return 1;
        }
        return 0;
    }
    private static (long Received, long Sent) Self(ProcessNetworkFrame? frame)
    {
        var readings = frame?.Processes.Where(reading => reading.ProcessId == Environment.ProcessId).ToArray() ?? [];
        return (readings.Sum(reading => reading.ReceivedBytes), readings.Sum(reading => reading.SentBytes));
    }
}
