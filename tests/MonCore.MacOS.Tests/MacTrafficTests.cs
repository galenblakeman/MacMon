using System.Buffers.Binary;
using System.Diagnostics;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class MacTrafficTests
{
    private static readonly Guid Uuid = Guid.Parse("f4ad61b0-5a4b-43ec-84f3-6b197b8b8042");
    private static MacProcessObservation Process(string path = "/app/a", long token = 100) =>
        new(new(42, token, ProcessLifetimeDomain.UnixMicroseconds), DateTimeOffset.UnixEpoch, "App", path, 1, null, null, null, 1);
    private static MacProcessBatch Batch(params MacProcessObservation[] processes) => new(processes, 0);

    [TestCase(2_000_000_000ul, 24_000_000ul, 48_000_000ul)]
    [TestCase(2_000_000_000ul, 1_000_000_000ul, 2_000_000_000ul)]
    [TestCase(ulong.MaxValue, 24_000_000ul, 442_721_857_769_029_238ul)]
    public void ContinuousNanosecondsUseKernelUnitsWithoutIntermediateOverflow(ulong nanoseconds, ulong frequency, ulong expected)
        => Assert.That(DarwinTrafficTransport.KernelTicks(nanoseconds, frequency), Is.EqualTo(expected));

    [Test]
    public void MissingOrOverflowingKernelClockFailsClosed()
    {
        Assert.Throws<InvalidDataException>(() => DarwinTrafficTransport.KernelTicks(0, 24_000_000));
        Assert.Throws<InvalidDataException>(() => DarwinTrafficTransport.KernelTicks(1, 0));
        Assert.Throws<InvalidDataException>(() => DarwinTrafficTransport.KernelTicks(ulong.MaxValue, ulong.MaxValue));
    }

    [TestCase(2u, 344, 116, 260)]
    [TestCase(3u, 344, 116, 260)]
    [TestCase(4u, 280, 128, 200)]
    [TestCase(5u, 280, 128, 200)]
    [TestCase(8u, 344, 116, 260)]
    public void ProtocolReadsExactCounterAndOwnershipFields(uint provider, int descriptorSize, int pidOffset, int uuidOffset)
    {
        var bytes = Update(1, 123456, 987654, provider: provider);
        Assert.That(bytes.Length, Is.EqualTo(152 + descriptorSize));
        Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(152 + pidOffset)), Is.EqualTo(42));
        Assert.That(new Guid(bytes.AsSpan(152 + uuidOffset, 16)), Is.EqualTo(Uuid));
        var message = DarwinTrafficProtocol.Parse(bytes).Single().Update!;
        Assert.That(message.Received, Is.EqualTo(123456)); Assert.That(message.Sent, Is.EqualTo(987654));
        Assert.That(message.ProcessId, Is.EqualTo(42)); Assert.That(message.UniqueId, Is.EqualTo(11));
        Assert.That(message.ExecutableUuid, Is.EqualTo(Uuid));
        Assert.That(DarwinTrafficProtocol.Parse([.. bytes, .. Success(99)]).Count, Is.EqualTo(2));
        foreach (var invalid in new[] { bytes[..^1], bytes.Concat(new byte[] { 1 }).ToArray(), new byte[15], new byte[16] })
            Assert.Throws<InvalidDataException>(() => DarwinTrafficProtocol.Parse(invalid));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(144), 9);
        Assert.Throws<InvalidDataException>(() => DarwinTrafficProtocol.Parse(bytes));
    }

    [Test]
    public void ExistingFlowsStartAtABaselineAndNewFlowsIncludeObservedInitialBytes()
    {
        var transport = new Transport(); var clock = new Clock();
        transport.Polls.Enqueue([Update(1, 500, 700, started: 100), Update(2, 100, 200)]);
        transport.Polls.Enqueue([Update(1, 800, 900, started: 100), Update(2, 150, 280)]);
        using var reader = new MacTrafficReader(() => transport, new Ownership(), clock);
        var first = reader.Read(Batch(Process()));
        Assert.That(first.Processes.Single().ReceivedBytes, Is.EqualTo(100));
        Assert.That(first.Processes.Single().ReceiveBytesPerSecond, Is.Null);
        clock.Advance(1);
        var next = reader.Read(Batch(Process())).Processes.Single();
        Assert.That(next.ReceivedBytes, Is.EqualTo(450)); Assert.That(next.SentBytes, Is.EqualTo(480));
        Assert.That(next.ReceiveBytesPerSecond, Is.EqualTo(350)); Assert.That(next.SendBytesPerSecond, Is.EqualTo(280));
        Assert.That(transport.Subscriptions, Is.EquivalentTo(new uint[] { 2, 3, 4, 5, 8 }));
    }

    [Test]
    public void ExecKeepsOldExecutableTotalsSeparateEvenWithTheSameLifetime()
    {
        var transport = new Transport(); var clock = new Clock(); var ownership = new Ownership();
        var replacement = Guid.Parse("5b1f787f-014a-4c04-afbb-e9cecd0c4f06");
        transport.Polls.Enqueue([Update(1, 100, 200)]);
        transport.Polls.Enqueue([Update(1, 5000, 7000, uuid: replacement), Update(2, 40, 80, uuid: replacement)]);
        transport.Polls.Enqueue([Update(1, 5010, 7020, uuid: replacement)]);
        using var reader = new MacTrafficReader(() => transport, ownership, clock);
        reader.Read(Batch(Process())); ownership.Uuid = replacement; clock.Advance(1);
        var changed = reader.Read(Batch(Process("/app/b")));
        Assert.That(changed.Processes.Single(p => p.Owner.ImagePath == "/app/a").ReceivedBytes, Is.EqualTo(100));
        Assert.That(changed.Processes.Single(p => p.Owner.ImagePath == "/app/a").ReceiveBytesPerSecond, Is.Null);
        Assert.That(changed.Processes.Single(p => p.Owner.ImagePath == "/app/b").ReceivedBytes, Is.EqualTo(40));
        clock.Advance(1);
        Assert.That(reader.Read(Batch(Process("/app/b"))).Processes.Single(p => p.Owner.ImagePath == "/app/b").ReceivedBytes, Is.EqualTo(50));
    }

    [Test]
    public void ReusedPidsAndUnverifiedOwnershipCannotInheritCounters()
    {
        var transport = new Transport(); var clock = new Clock(); var ownership = new Ownership();
        transport.Polls.Enqueue([Update(1, 100, 100)]);
        transport.Polls.Enqueue([Update(1, 500, 500), Update(2, 20, 30, unique: 12)]);
        using var reader = new MacTrafficReader(() => transport, ownership, clock);
        reader.Read(Batch(Process())); clock.Advance(1); ownership.UniqueId = 12;
        var reused = reader.Read(Batch(Process(token: 200)));
        Assert.That(reused.Processes.Single(p => p.Owner.Identity.StartToken == 100).ReceivedBytes, Is.EqualTo(100));
        Assert.That(reused.Processes.Single(p => p.Owner.Identity.StartToken == 200).ReceivedBytes, Is.EqualTo(20));
        Assert.That(reused.IncompleteReasons.HasFlag(ProcessNetworkIncompleteReason.OwnershipUnavailable), Is.True);
    }

    [Test]
    public void FinalCloseRetainsVerifiedOwnershipAfterExitAndStopsLiveRates()
    {
        var transport = new Transport(); var clock = new Clock();
        transport.Polls.Enqueue([Update(1, 100, 100)]);
        transport.Polls.Enqueue([Update(1, 400, 800, closing: true), Removed(1)]);
        transport.Polls.Enqueue([]);
        using var reader = new MacTrafficReader(() => transport, new Ownership(), clock);
        reader.Read(Batch(Process())); clock.Advance(1);
        var final = reader.Read(Batch()).Processes.Single();
        Assert.That(final.ReceivedBytes, Is.EqualTo(400)); Assert.That(final.ReceiveBytesPerSecond, Is.Null);
        clock.Advance(1);
        var idle = reader.Read(Batch(Process())).Processes.Single();
        Assert.That(idle.ReceivedBytes, Is.EqualTo(400)); Assert.That(idle.ReceiveBytesPerSecond, Is.Zero);
    }

    [Test]
    public void NativeLossRollbackAndWakeGapsPreserveTotalsWithoutInventingRates()
    {
        var transport = new Transport(); var clock = new Clock();
        transport.Polls.Enqueue([Update(1, 100, 100)]);
        transport.Polls.Enqueue([Update(1, 150, 150, lost: true)]);
        transport.Polls.Enqueue([Update(1, 50, 50)]);
        transport.Polls.Enqueue([Update(1, 70, 70)]);
        transport.Polls.Enqueue([Update(1, 90, 90)]);
        using var reader = new MacTrafficReader(() => transport, new Ownership(), clock);
        reader.Read(Batch(Process())); clock.Advance(1);
        var lost = reader.Read(Batch(Process()));
        Assert.That(lost.Processes.Single().ReceiveBytesPerSecond, Is.Null);
        Assert.That(lost.IncompleteReasons.HasFlag(ProcessNetworkIncompleteReason.NativeLoss), Is.True);
        clock.Advance(1);
        Assert.That(reader.Read(Batch(Process())).Processes.Single().ReceivedBytes, Is.EqualTo(150));
        clock.Advance(10);
        var wake = reader.Read(Batch(Process()));
        Assert.That(wake.Processes.Single().ReceiveBytesPerSecond, Is.Null);
        Assert.That(wake.IncompleteReasons.HasFlag(ProcessNetworkIncompleteReason.ClockDiscontinuity), Is.True);
        clock.Advance(1);
        Assert.That(reader.Read(Batch(Process())).Processes.Single().ReceiveBytesPerSecond, Is.EqualTo(20));
    }

    [Test]
    public void ContinuationsBoundsAndUnavailableStatesAreExplicit()
    {
        var transport = new Transport { ContinueOnce = true }; var clock = new Clock();
        transport.Polls.Enqueue([Update(1, 10, 10), Update(2, 20, 20)]);
        using var reader = new MacTrafficReader(() => transport, new Ownership(), clock, maximumSources: 1);
        var snapshot = reader.Read(Batch(Process()));
        Assert.That(snapshot.Quality.HasFlag(ProcessNetworkQuality.CapacityExceeded), Is.True);
        Assert.That(snapshot.Processes.Single().ReceivedBytes, Is.EqualTo(10));
        Assert.That(transport.QuerySends, Is.EqualTo(2));
        clock.Advance(1);
        transport.Polls.Enqueue([new byte[15]]);
        var failed = reader.Read(Batch(Process()));
        Assert.That(failed.Quality.HasFlag(ProcessNetworkQuality.Unavailable), Is.True);
        Assert.That(failed.Processes.Single().ReceivedBytes, Is.EqualTo(10));
        Assert.That(failed.Processes.Single().ReceiveBytesPerSecond, Is.Null);
        Assert.That(transport.Disposed, Is.True);
    }

    [Test]
    public void DeniedOwnershipIsCachedPerPidAndUnknownDescriptorLayoutsFailClosed()
    {
        var transport = new Transport(); var ownership = new Ownership { Denied = true };
        transport.Polls.Enqueue([Update(1, 10, 20), Update(2, 20, 40)]);
        using var reader = new MacTrafficReader(() => transport, ownership, new Clock());
        var snapshot = reader.Read(Batch(Process()));
        Assert.That(snapshot.Processes, Is.Empty); Assert.That(ownership.Calls, Is.EqualTo(1));
        Assert.That(snapshot.IncompleteReasons.HasFlag(ProcessNetworkIncompleteReason.OwnershipUnavailable), Is.True);
    }

    [Test]
    public void LateDiscoveryCanAddSessionBytesWithoutInventingAnIntervalRate()
    {
        var transport = new Transport(); var clock = new Clock();
        transport.Polls.Enqueue([Update(1, 10, 10)]);
        transport.Polls.Enqueue([Update(2, 50, 50)]); // born after subscription but before the previous completed poll
        transport.Polls.Enqueue([Update(2, 70, 70)]);
        using var reader = new MacTrafficReader(() => transport, new Ownership(), clock);
        reader.Read(Batch(Process())); clock.Advance(1);
        var late = reader.Read(Batch(Process())).Processes.Single();
        Assert.That(late.ReceivedBytes, Is.EqualTo(60)); Assert.That(late.ReceiveBytesPerSecond, Is.Null);
        Assert.That(late.IsCurrent, Is.True);
        Assert.That(late.IntervalReceivedBytes, Is.Zero, "Untimed initial bytes cannot enter a recent byte window.");
        clock.Advance(1);
        var adjacent = reader.Read(Batch(Process())).Processes.Single();
        Assert.That(adjacent.ReceiveBytesPerSecond, Is.EqualTo(20));
        Assert.That(adjacent.IntervalReceivedBytes, Is.EqualTo(20));
    }

    [Test]
    public void SourceCapacityCanRecoverWithoutDoubleCountingOrBackdatingARate()
    {
        var transport = new Transport(); var clock = new Clock();
        transport.Polls.Enqueue([Update(1, 10, 10), Update(2, 20, 20)]);
        transport.Polls.Enqueue([Update(1, 20, 20, closing: true), Removed(1), Update(2, 50, 50)]);
        using var reader = new MacTrafficReader(() => transport, new Ownership(), clock, maximumSources: 1);
        reader.Read(Batch(Process())); clock.Advance(1);
        var recovered = reader.Read(Batch(Process()));
        Assert.That(recovered.Quality.HasFlag(ProcessNetworkQuality.CapacityExceeded), Is.True);
        Assert.That(recovered.Processes.Single().ReceivedBytes, Is.EqualTo(70));
        Assert.That(recovered.Processes.Single().ReceiveBytesPerSecond, Is.Null);
    }

    [Test]
    public void ResourceSamplingGapPreservesTotalsAndRequiresANewRateBaseline()
    {
        var transport = new Transport(); var clock = new Clock();
        foreach (var count in new ulong[] { 10, 20, 30, 40 }) transport.Polls.Enqueue([Update(1, count, count)]);
        using var reader = new MacTrafficReader(() => transport, new Ownership(), clock);
        reader.Read(Batch(Process())); clock.Advance(1); reader.Read(Batch(Process()));
        reader.MarkGap(); clock.Advance(1);
        var gap = reader.Read(Batch(Process())).Processes.Single();
        Assert.That(gap.ReceivedBytes, Is.EqualTo(30)); Assert.That(gap.ReceiveBytesPerSecond, Is.Null);
        Assert.That(gap.IntervalReceivedBytes, Is.EqualTo(10));
        clock.Advance(1);
        Assert.That(reader.Read(Batch(Process())).Processes.Single().ReceiveBytesPerSecond, Is.EqualTo(10));
        Assert.That(transport.Disposed, Is.False);
    }

    internal static byte[] Update(ulong source, ulong received, ulong sent, uint provider = 2, ulong started = 1100,
        ulong unique = 11, Guid? uuid = null, bool closing = false, bool lost = false)
    {
        var tcp = provider is 2 or 3 or 8;
        var bytes = Message(0, 10006, 152 + (tcp ? 344 : 280), (ushort)(closing ? 4 : 0));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(16), source);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(24), lost ? 0x80000000 : 0UL);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(40), received);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(56), sent);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(144), provider);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(152), unique);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(168), started);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(176), 2000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(152 + (tcp ? 116 : 128)), 42);
        (uuid ?? Uuid).TryWriteBytes(bytes.AsSpan(152 + (tcp ? 260 : 200), 16));
        return bytes;
    }
    private static byte[] Success(ulong context, ushort flags = 0) => Message(context, 0, 16, flags);
    private static byte[] Removed(ulong source)
    { var bytes = Message(0, 10002, 24); BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(16), source); return bytes; }
    private static byte[] Message(ulong context, uint type, int length, ushort flags = 0)
    {
        var bytes = new byte[length]; BinaryPrimitives.WriteUInt64LittleEndian(bytes, context);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), type);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), (ushort)length);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), flags); return bytes;
    }
    private sealed class Transport : IMacTrafficTransport
    {
        private ulong _continuous = 1000;
        public ulong ContinuousTimestamp => _continuous;
        public Queue<byte[][]> Polls { get; } = [];
        private readonly Queue<byte[]> _messages = [];
        public List<uint> Subscriptions { get; } = [];
        public bool Disposed, ContinueOnce;
        public int QuerySends;
        public void Send(ReadOnlySpan<byte> bytes)
        {
            _continuous = 10000;
            var context = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) == 1002)
            { Subscriptions.Add((uint)context); _messages.Enqueue(Success(context)); }
            else
            {
                QuerySends++;
                if (ContinueOnce) { ContinueOnce = false; _messages.Enqueue(Success(context, 2)); return; }
                foreach (var message in Polls.TryDequeue(out var values) ? values : []) _messages.Enqueue(message);
                _messages.Enqueue(Success(context));
            }
        }
        public int Receive(Span<byte> bytes, int waitMilliseconds)
        { if (!_messages.TryDequeue(out var next)) return 0; next.CopyTo(bytes); return next.Length; }
        public void Dispose() => Disposed = true;
    }
    private sealed class Ownership : IMacTrafficOwnership
    {
        public Guid Uuid = MacTrafficTests.Uuid;
        public ulong UniqueId = 11;
        public bool Denied;
        public int Calls;
        public MacTrafficProcessIdentity? Verify(MacProcessObservation process)
        { Calls++; return Denied ? null : new(UniqueId, Uuid); }
    }
    private sealed class Clock : TimeProvider
    {
        private long _ticks = Stopwatch.Frequency;
        public override long GetTimestamp() => _ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(_ticks / (double)Stopwatch.Frequency);
        public void Advance(int seconds) => _ticks += seconds * Stopwatch.Frequency;
    }
}
