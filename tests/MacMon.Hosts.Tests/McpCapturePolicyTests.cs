using MacMon.Mcp;
using MacMon.Runtime;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

public sealed class McpCapturePolicyTests
{
    [TestCase(0, false, 1)]
    [TestCase(301, false, 1)]
    [TestCase(3601, true, 1)]
    [TestCase(1, true, 0)]
    [TestCase(3600, true, 301)]
    [TestCase(1, true, 2)]
    [TestCase(10, false, 2)]
    public void InvalidCaptureWindowsAreRejected(int duration, bool threshold, int hold) =>
        Assert.Throws<ArgumentException>(() => McpCapturePolicy.Validate("/tmp/capture.mmincident", duration, threshold, hold));

    [TestCase(1, false, 1)]
    [TestCase(300, false, 1)]
    [TestCase(1, true, 1)]
    [TestCase(3600, true, 300)]
    public void BoundaryCaptureWindowsAreAccepted(int duration, bool threshold, int hold) =>
        Assert.DoesNotThrow(() => McpCapturePolicy.Validate("/tmp/capture.mmincident", duration, threshold, hold));

    [TestCase(null)]
    [TestCase("relative.mmincident")]
    public void CaptureRequiresAnAbsolutePath(string path) =>
        Assert.Throws<ArgumentException>(() => McpCapturePolicy.Validate(path, 1, false, 1));

    [TestCase(0)]
    [TestCase(21)]
    public void WatchCaptureCountIsBounded(int count) =>
        Assert.Throws<ArgumentException>(() => McpCapturePolicy.ValidateWatchRequest("/tmp", count));

    [TestCase(1)]
    [TestCase(20)]
    public void WatchCaptureCountBoundariesAreAccepted(int count) =>
        Assert.DoesNotThrow(() => McpCapturePolicy.ValidateWatchRequest("/tmp", count));

    [Test]
    public void WatchRejectsControlCharactersAndExcessiveFolderLength()
    {
        Assert.Throws<ArgumentException>(() => McpCapturePolicy.ValidateWatchRequest("/tmp/a\nb", 1));
        Assert.Throws<ArgumentException>(() => McpCapturePolicy.ValidateWatchRequest("/" + new string('a', 4096), 1));
    }

    [Test]
    public async Task DisposedWatchAndSymlinkFolderDoNotCreateACollector()
    {
        var folder = Directory.CreateTempSubdirectory("MacMon-MCP-policy-").FullName;
        var link = folder + "-link";
        var created = 0;
        try
        {
            await using var monitor = new MacMonitor(() => { created++; throw new InvalidOperationException(); },
                _ => throw new NotSupportedException(), _ => throw new NotSupportedException());
            await using var tools = new MacTools(monitor);
            await tools.DisposeAsync();
            var disposed = await tools.StartIncidentWatch(folder, "Cpu", 50);
            Assert.That(disposed.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("unavailable"));
            Directory.CreateSymbolicLink(link, folder);
            var symlink = await tools.StartIncidentWatch(link, "Cpu", 50);
            Assert.That(symlink.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
            Assert.That(created, Is.Zero);
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(folder, true);
        }
    }
}
