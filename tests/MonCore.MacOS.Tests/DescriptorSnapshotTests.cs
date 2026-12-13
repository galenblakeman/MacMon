using System.Buffers.Binary;
using MonCore.MacOS;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class DescriptorSnapshotTests
{
    private static void Socket(byte[] buffer, int index, int descriptor)
    {
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(index * 8), descriptor);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(index * 8 + 4), 2);
    }

    [Test]
    public void GrowingCensusPublishesOnlyTheFinalCompleteReply()
    {
        var calls = 0;
        var api = new DarwinSocketApi((pid, buffer) =>
        {
            calls++;
            var count = Math.Min(1000, buffer.Length / 8);
            for (var i = 0; i < count; i++) Socket(buffer, i, calls * 10_000 + i);
            return (count * 8, 0);
        });
        var reply = api.ReadDescriptors(7);
        Assert.That(reply.Available, Is.True);
        Assert.That(reply.OpenFileCount, Is.EqualTo(1000));
        Assert.That(reply.SocketDescriptors, Is.EqualTo(Enumerable.Range(30_000, 1000)));
        Assert.That(calls, Is.EqualTo(3));
    }

    [Test]
    public void ReusedStorageAlwaysPublishesFreshRepliesAndDropsOldDescriptors()
    {
        var calls = 0;
        var api = new DarwinSocketApi((pid, buffer) =>
        {
            calls++;
            if (pid == 1) { Socket(buffer, 0, 12); Socket(buffer, 1, 13); return (16, 0); }
            if (pid == 2) { Socket(buffer, 0, 27); return (8, 0); }
            return pid == 3 ? (0, 0) : (0, 13);
        });
        Assert.That(api.ReadDescriptors(1).SocketDescriptors, Is.EqualTo(new[] { 12, 13 }));
        Assert.That(api.ReadDescriptors(2).SocketDescriptors, Is.EqualTo(new[] { 27 }));
        var empty = api.ReadDescriptors(3);
        Assert.That(empty.Available, Is.True);
        Assert.That(empty.OpenFileCount, Is.Zero);
        Assert.That(empty.SocketDescriptors, Is.Empty);
        var denied = api.ReadDescriptors(4);
        Assert.That(denied.Available, Is.False);
        Assert.That(denied.OpenFileCount, Is.Null);
        Assert.That(denied.SocketDescriptors, Is.Empty);
        Assert.That(calls, Is.EqualTo(4), "Ordinary replies need only one native call each");
    }

    [TestCase(-1, 0)]
    [TestCase(7, 0)]
    [TestCase(0, 13)]
    [TestCase(2056, 0)]
    public void MalformedAndUnavailableRepliesNeverPublishAPrefix(int written, int error)
    {
        var api = new DarwinSocketApi((pid, buffer) => { Socket(buffer, 0, 12); return (written, error); });
        var reply = api.ReadDescriptors(7);
        Assert.That(reply.Available, Is.False);
        Assert.That(reply.SocketDescriptors, Is.Empty);
    }

    [Test]
    public void FullMaximumBufferIsBoundedAndNeverPublishedAsComplete()
    {
        var maximumBytes = 0;
        var api = new DarwinSocketApi((pid, buffer) =>
        { maximumBytes = Math.Max(maximumBytes, buffer.Length); return (buffer.Length, 0); });
        var reply = api.ReadDescriptors(7);
        Assert.That(maximumBytes, Is.EqualTo(DarwinSocketApi.MaximumDescriptors * DarwinSocketApi.DescriptorSize));
        Assert.That(reply.Available, Is.False);
        Assert.That(reply.LimitReached, Is.True);
        Assert.That(reply.SocketDescriptors, Is.Empty);
    }
}
