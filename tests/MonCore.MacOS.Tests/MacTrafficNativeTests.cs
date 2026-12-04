using System.Net;
using System.Net.Sockets;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class MacTrafficNativeTests
{
    [Test]
    public async Task NativeTcpAndUdpTrafficMatchesControlledLoopbackTransfers()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("Native macOS traffic statistics only.");
        TestContext.Out.WriteLine($"Traffic test runtime: {Environment.Version}");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var processes = new MacProcessReader();
        using var traffic = new MacTrafficReader();
        var warmup = traffic.Read(processes.Read());
        Assert.That(warmup.Error, Is.Null);
        using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Loopback, 0)); listener.Listen(1);
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync(listener.LocalEndPoint!, timeout.Token);
        using var server = await listener.AcceptAsync(timeout.Token);
        var baseline = traffic.Read(processes.Read());
        Assert.That(baseline.Error, Is.Null);
        var before = Self(baseline);
        const int tcpBytes = 131072, udpBytes = 8192;
        var tcp = new byte[tcpBytes]; Random.Shared.NextBytes(tcp);
        var received = new byte[tcpBytes];
        var sender = Task.Run(async () =>
        {
            var sent = 0;
            while (sent < tcp.Length) sent += await client.SendAsync(tcp.AsMemory(sent), SocketFlags.None, timeout.Token);
        }, timeout.Token);
        var read = 0;
        while (read < received.Length) read += await server.ReceiveAsync(received.AsMemory(read), SocketFlags.None, timeout.Token);
        await sender;
        Assert.That(received, Is.EqualTo(tcp));
        using var udpServer = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        udpServer.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        using var udpClient = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        udpClient.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var udp = new byte[udpBytes];
        Assert.That(await udpClient.SendToAsync(udp, SocketFlags.None, udpServer.LocalEndPoint!, timeout.Token), Is.EqualTo(udpBytes));
        Assert.That((await udpServer.ReceiveFromAsync(new byte[udpBytes], SocketFlags.None,
            new IPEndPoint(IPAddress.Any, 0), timeout.Token)).ReceivedBytes, Is.EqualTo(udpBytes));
        await Task.Delay(200, timeout.Token);
        var observed = traffic.Read(processes.Read());
        TestContext.Out.WriteLine($"Native traffic: error={observed.Error ?? "none"}; owners={observed.Processes.Count}; quality={observed.Quality}; reasons={observed.IncompleteReasons}");
        Assert.That(observed.Error, Is.Null);
        var after = Self(observed) ?? throw new AssertionException("No verified traffic owner for the test process.");
        var rx = after.ReceivedBytes - (before?.ReceivedBytes ?? 0);
        var tx = after.SentBytes - (before?.SentBytes ?? 0);
        TestContext.Out.WriteLine($"Controlled TCP={tcpBytes}; UDP={udpBytes}; observed process delta Rx={rx}; Tx={tx}; rates={after.ReceiveBytesPerSecond}/{after.SendBytesPerSecond}");
        // TCP acknowledgments and the test runner's existing IPC can add a small amount of traffic.
        Assert.That(rx, Is.InRange((long)tcpBytes + udpBytes, (long)tcpBytes + udpBytes + 65536));
        Assert.That(tx, Is.InRange((long)tcpBytes + udpBytes, (long)tcpBytes + udpBytes + 65536));
        Assert.That(after.ReceiveBytesPerSecond, Is.GreaterThan(0));
        Assert.That(after.SendBytesPerSecond, Is.GreaterThan(0));
        Assert.That(after.Owner.Identity.Domain, Is.EqualTo(ProcessLifetimeDomain.UnixMicroseconds));
        Assert.That(after.Owner.ImagePath, Is.EqualTo(Environment.ProcessPath));
    }

    private static MacTrafficReading? Self(MacTrafficSnapshot snapshot) =>
        snapshot.Processes.SingleOrDefault(reading => reading.Owner.Identity.ProcessId == Environment.ProcessId);
}
