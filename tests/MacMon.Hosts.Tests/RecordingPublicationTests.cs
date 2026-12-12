using System.Security.Cryptography;
using MacMon.Runtime;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

public sealed class RecordingPublicationTests
{
    private string _folder = null!;
    private string Destination => Path.Combine(_folder, "recording.mmincident");
    [SetUp] public void Setup() => _folder = Directory.CreateTempSubdirectory("MacMon-publication-").FullName;
    [TearDown] public void Cleanup() => Directory.Delete(_folder, true);

    private void AssertNoStaging() => Assert.That(Directory.GetDirectories(_folder), Is.Empty);

    [Test]
    public async Task PublicationReplacesOnlyTheExpectedRevisionAndReturnsThePublishedDigest()
    {
        File.WriteAllText(Destination, "old evidence");
        var previous = MacRecordingFiles.Revision(Destination);
        var bytes = new byte[] { 1, 2, 3, 4 };
        var revision = await MacRecordingFiles.CommitAsync(Destination, true,
            path => File.WriteAllBytesAsync(path, bytes), default, previous, checkRevision: true);
        Assert.That(File.ReadAllBytes(Destination), Is.EqualTo(bytes));
        Assert.That(revision, Is.EqualTo(Convert.ToHexString(SHA256.HashData(bytes))));
        Assert.That(MacRecordingFiles.Revision(Destination), Is.EqualTo(revision));
        if (!OperatingSystem.IsWindows())
            Assert.That(File.GetUnixFileMode(Destination), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        AssertNoStaging();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ConcurrentCreationOrReplacementPreservesIndependentEvidence(bool initiallyExists)
    {
        if (initiallyExists) File.WriteAllText(Destination, "initial");
        var expected = MacRecordingFiles.Revision(Destination);
        Assert.ThrowsAsync<IOException>(() => MacRecordingFiles.CommitAsync(Destination, true, async path =>
        {
            await File.WriteAllTextAsync(path, "encoded");
            await File.WriteAllTextAsync(Destination, "independent evidence");
        }, default, expected, checkRevision: true));
        Assert.That(File.ReadAllText(Destination), Is.EqualTo("independent evidence"));
        AssertNoStaging();
    }

    [Test]
    public void WithoutOverwriteAnExistingDestinationSurvivesEncoding()
    {
        File.WriteAllText(Destination, "keep");
        Assert.ThrowsAsync<IOException>(() => MacRecordingFiles.CommitAsync(Destination, false,
            path => File.WriteAllTextAsync(path, "replacement"), default));
        Assert.That(File.ReadAllText(Destination), Is.EqualTo("keep"));
        AssertNoStaging();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CancellationBeforeOrAfterEncodingNeverPublishesPartialEvidence(bool afterEncoding)
    {
        File.WriteAllText(Destination, "keep");
        using var cancellation = new CancellationTokenSource();
        var encodes = 0;
        if (!afterEncoding) cancellation.Cancel();
        Assert.CatchAsync<OperationCanceledException>(() => MacRecordingFiles.CommitAsync(Destination, true, async path =>
        {
            encodes++;
            await File.WriteAllTextAsync(path, "partial");
            cancellation.Cancel();
        }, cancellation.Token));
        Assert.That(encodes, Is.EqualTo(afterEncoding ? 1 : 0));
        Assert.That(File.ReadAllText(Destination), Is.EqualTo("keep"));
        AssertNoStaging();
    }

    [Test]
    public void EncoderFailureRemovesItsPrivateStagingAndPreservesTheOriginal()
    {
        File.WriteAllText(Destination, "keep");
        Assert.ThrowsAsync<InvalidDataException>(() => MacRecordingFiles.CommitAsync(Destination, true, async path =>
        {
            await File.WriteAllTextAsync(path, "partial");
            throw new InvalidDataException("Encoding failed");
        }, default));
        Assert.That(File.ReadAllText(Destination), Is.EqualTo("keep"));
        AssertNoStaging();
    }

    [Test]
    public void SymbolicLinkDestinationsAndLocksCannotModifyTheirTargets()
    {
        var target = Path.Combine(_folder, "original");
        File.WriteAllText(target, "keep");
        File.CreateSymbolicLink(Destination, target);
        Assert.ThrowsAsync<IOException>(() => MacRecordingFiles.CommitAsync(Destination, true,
            path => File.WriteAllTextAsync(path, "replacement"), default));
        Assert.That(File.ReadAllText(target), Is.EqualTo("keep"));
        var lockPath = Destination + ".lock";
        File.CreateSymbolicLink(lockPath, target);
        Assert.Throws<IOException>(() => MacRecordingFiles.Lock(lockPath));
        Assert.That(File.ReadAllText(target), Is.EqualTo("keep"));
        AssertNoStaging();
    }

    [Test]
    public void OversizedEvidenceIsRejectedWithoutReadingOrChangingItsContents()
    {
        using (var file = new FileStream(Destination, FileMode.CreateNew)) file.SetLength(64L * 1024 * 1024 + 1);
        Assert.Throws<InvalidDataException>(() => MacRecordingFiles.Revision(Destination));
        Assert.That(new FileInfo(Destination).Length, Is.EqualTo(64L * 1024 * 1024 + 1));
    }
}
