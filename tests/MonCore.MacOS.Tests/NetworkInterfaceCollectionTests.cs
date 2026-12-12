using System.Net.NetworkInformation;
using MonCore.MacOS;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class NetworkInterfaceCollectionTests
{
    [Test]
    public void FreshSnapshotsPreserveSelectionFailoverAndMissingCounters()
    {
        MacNetworkInterfaceObservation[] snapshot =
        [new("lo0", true, NetworkInterfaceType.Loopback, 1, 1, null),
         new("en0", false, NetworkInterfaceType.Ethernet, 10, 20, 1000),
         new("en1", true, NetworkInterfaceType.Wireless80211, 1UL << 40, 2UL << 40, 1_000_000_000),
         new("utun0", true, NetworkInterfaceType.Tunnel, 30, 40, null)];
        var reader = new MacActivityReader(() => snapshot);
        var initial = reader.Read(null);
        Assert.That(initial.NetworkId, Is.EqualTo("en1"));
        Assert.That(initial.Received, Is.EqualTo(1UL << 40));
        Assert.That(initial.LinkBitsPerSecond, Is.EqualTo(1_000_000_000));
        Assert.That(initial.Interfaces.Select(choice => choice.Id), Is.EqualTo(new[] { "en0", "en1", "utun0" }));
        Assert.That(reader.Read("utun0").NetworkId, Is.EqualTo("utun0"));
        Assert.That(reader.Read("missing").Received, Is.Null);
        Assert.That(reader.Read("en0").NetworkId, Is.Empty);
        snapshot[1] = snapshot[1] with { Up = true };
        snapshot[2] = snapshot[2] with { Received = null, Sent = null };
        var retained = reader.Read(null);
        Assert.That(retained.NetworkId, Is.EqualTo("en1"), "A newly active adapter does not replace the current adapter");
        Assert.That(retained.Received, Is.Null, "Unknown counters do not reuse the previous snapshot");
        snapshot[2] = snapshot[2] with { Up = false };
        Assert.That(reader.Read(null).NetworkId, Is.EqualTo("en0"));
        snapshot = [];
        Assert.That(reader.Read(null).Interfaces, Is.Empty);
        Assert.That(reader.Read(null).Received, Is.Null);
    }

    [Test]
    public void NativeSnapshotMatchesManagedInterfaceIdentityStatusAndCounterBounds()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("macOS integration");
        var managed = NetworkInterface.GetAllNetworkInterfaces();
        var before = managed.ToDictionary(adapter => adapter.Id, adapter => adapter.GetIPStatistics());
        var native = DarwinNetworkInterfaces.Read();
        Assert.That(native, Is.Not.Null, "Exercise the native path without the managed fallback");
        Assert.That(native!.Select(adapter => adapter.Id), Is.EquivalentTo(managed.Select(adapter => adapter.Id)));
        foreach (var adapter in managed)
        {
            var observed = native!.Single(item => item.Id == adapter.Id);
            var after = adapter.GetIPStatistics();
            Assert.That(observed.Type, Is.EqualTo(adapter.NetworkInterfaceType), adapter.Id);
            Assert.That(observed.Up, Is.EqualTo(adapter.OperationalStatus == OperationalStatus.Up), adapter.Id);
            Assert.That(observed.Speed, Is.EqualTo(adapter.Speed > 0 ? (long?)adapter.Speed : null), adapter.Id);
            Assert.That(observed.Received, Is.InRange((ulong)before[adapter.Id].BytesReceived, (ulong)after.BytesReceived), adapter.Id);
            Assert.That(observed.Sent, Is.InRange((ulong)before[adapter.Id].BytesSent, (ulong)after.BytesSent), adapter.Id);
        }
    }
}
