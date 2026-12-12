using System.Diagnostics;
using MacMon.Cli;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

public sealed class IncidentWatchWorkflowTests
{
    private string _folder = null!;
    [SetUp] public void Setup() => _folder = Directory.CreateTempSubdirectory("MacMon-incident-watch-").FullName;
    [TearDown] public void Cleanup() => Directory.Delete(_folder, true);
    private sealed class Source : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options) => new(new MonitorSample(DateTimeOffset.UtcNow, 20, [], 0,
            MonotonicTimestamp: Stopwatch.GetTimestamp()) { IntervalSeconds = 0.02 });
        public void Reset() { }
        public void Dispose() { }
    }
    private static MacMonitor Monitor() => new(() => new Source(), _ => throw new NotSupportedException(),
        _ => throw new NotSupportedException(), TimeSpan.FromMilliseconds(20));

    [Test]
    public async Task CaptureLimitStopsTheWatchAndRetentionPrunesOnlyOwnedCompletedEvidence()
    {
        var unrelated = Path.Combine(_folder, "manual.mmincident");
        File.WriteAllText(unrelated, "unrelated evidence");
        var output = new StringWriter(); var error = new StringWriter();
        var result = await CliCommand.Create(Monitor, output, error).Parse(["incident", "watch", _folder,
            "--threshold", "0", "--for", "1", "--before", "0", "--after", "0", "--cooldown", "0",
            "--max-captures", "2", "--maximum-seconds", "15", "--keep", "1"]).InvokeAsync();
        Assert.That(result, Is.Zero, error.ToString());
        var paths = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.That(paths, Has.Length.EqualTo(2));
        Assert.That(File.Exists(paths[0]), Is.False);
        Assert.That(File.Exists(paths[0] + MacCliEvidence.Suffix), Is.False);
        Assert.That(File.Exists(paths[1]), Is.True);
        Assert.That(File.Exists(paths[1] + MacCliEvidence.Suffix), Is.True);
        Assert.That(IncidentRecording.Load(paths[1]).Trigger!.Metric, Is.EqualTo(CaptureMetric.Cpu));
        Assert.That(File.ReadAllText(unrelated), Is.EqualTo("unrelated evidence"));
        Assert.That(Directory.GetDirectories(_folder), Is.Empty);
    }

    [Test]
    public async Task DeadlineStopsAnUntriggeredWatchWithoutPublishingEvidence()
    {
        var output = new StringWriter(); var error = new StringWriter();
        var result = await CliCommand.Create(Monitor, output, error).Parse(["incident", "watch", _folder,
            "--threshold", "100", "--for", "1", "--maximum-seconds", "1"]).InvokeAsync();
        Assert.That(result, Is.Zero, error.ToString());
        Assert.That(output.ToString(), Is.Empty);
        Assert.That(Directory.GetFiles(_folder, "*.mmincident"), Is.Empty);
        Assert.That(Directory.GetFiles(_folder, "*" + MacCliEvidence.Suffix), Is.Empty);
        Assert.That(Directory.GetDirectories(_folder), Is.Empty);
        using var reopened = new CliIncidentFolder(_folder, 1);
    }

    [Test]
    public async Task SymbolicLinkFoldersAreRejectedBeforeACollectorIsCreated()
    {
        var link = Path.Combine(_folder, "alias");
        Directory.CreateSymbolicLink(link, _folder);
        var created = false;
        var result = await CliCommand.Create(() => { created = true; throw new InvalidOperationException(); },
            new StringWriter(), new StringWriter()).Parse(["incident", "watch", link, "--threshold", "10"]).InvokeAsync();
        Assert.That(result, Is.Not.Zero);
        Assert.That(created, Is.False);
        Assert.That(Directory.GetFiles(_folder), Is.Empty);
    }
}
