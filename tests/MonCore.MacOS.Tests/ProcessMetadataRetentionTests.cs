using MonCore.MacOS;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ProcessMetadataRetentionTests
{
    [Test]
    public void EqualMetadataSharesStringsButEveryObservationStillReadsFreshCountersAndIdentity()
    {
        var api = new Api();
        using var reader = new MacProcessReader(api);
        var first = reader.Read().Processes.Single();
        api.Cpu = 200; api.Resident = 300;
        var second = reader.Read().Processes.Single();
        Assert.That(second.Name, Is.SameAs(first.Name));
        Assert.That(second.ImagePath, Is.SameAs(first.ImagePath));
        Assert.That(second.CpuNanoseconds, Is.EqualTo(200));
        Assert.That(second.ResidentBytes, Is.EqualTo(300));
        Assert.That(api.InfoReads, Is.EqualTo(2));
        Assert.That(api.PathReads, Is.EqualTo(2));
        Assert.That(api.IdentityReads, Is.EqualTo(2));
    }

    [Test]
    public void NamesAndCaseSensitiveExecutableChangesRemainFreshWithoutChangingOldObservations()
    {
        var api = new Api();
        using var reader = new MacProcessReader(api);
        var first = reader.Read().Processes.Single();
        api.Name = "renamed"; api.Path = "/applications/worker";
        var second = reader.Read().Processes.Single();
        Assert.That(second.Name, Is.EqualTo("renamed"));
        Assert.That(second.ImagePath, Is.EqualTo("/applications/worker"));
        Assert.That(first.Name, Is.EqualTo("worker"));
        Assert.That(first.ImagePath, Is.EqualTo("/Applications/Worker"));
        api.Verified = false;
        Assert.That(reader.Read().Processes, Is.Empty, "Metadata reuse cannot bypass final lifetime verification");
    }

    [TestCase("exit")]
    [TestCase("enumeration failure")]
    [TestCase("verification failure")]
    [TestCase("reuse")]
    public void MetadataCacheDoesNotRetainExitedFailedOrReusedLifetimes(string reason)
    {
        var api = new Api();
        using var reader = new MacProcessReader(api);
        var first = reader.Read().Processes.Single();
        if (reason == "reuse") api.StartSeconds++;
        else
        {
            api.Present = reason != "exit";
            api.Enumerated = reason != "enumeration failure";
            api.Verified = reason != "verification failure";
            Assert.That(reader.Read().Processes, Is.Empty);
            api.Present = api.Enumerated = api.Verified = true;
        }
        var current = reader.Read().Processes.Single();
        Assert.That(current.Name, Is.Not.SameAs(first.Name));
        Assert.That(current.ImagePath, Is.Not.SameAs(first.ImagePath));
    }

    private sealed class Api : IMacProcessApi
    {
        internal string Name = "worker", Path = "/Applications/Worker";
        internal bool Present = true, Enumerated = true, Verified = true;
        internal ulong StartSeconds = 100, Cpu = 100, Resident = 100;
        internal int InfoReads, PathReads, IdentityReads;
        public int[]? EnumeratePids() => !Enumerated ? null : Present ? [123] : [];
        private NativeProcessInfo Info() => new(123, 1, StartSeconds, 456, new string(Name.ToCharArray()), Cpu, Resident, 2);
        public NativeProcessInfo? ReadInfo(int pid) { InfoReads++; return Info(); }
        public string ReadPath(int pid) { PathReads++; return new string(Path.ToCharArray()); }
        public NativeProcessInfo? ReadIdentity(int pid) { IdentityReads++; return Verified ? Info() : null; }
    }
}
