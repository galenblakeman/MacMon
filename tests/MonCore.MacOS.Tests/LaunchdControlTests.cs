using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class LaunchdControlTests
{
    [Test]
    public async Task StartAndStopRevalidateTheCapturedJobBeforeSendingOneCommand()
    {
        var runner = new Runner(); var reader = new MacLaunchdReader(runner, new Processes());
        var idle = (await reader.Read()).Jobs.Single();
        Assert.That((await reader.Control(idle, LaunchdAction.Start)).Status, Is.EqualTo(LaunchdControlStatus.Requested));
        Assert.That(runner.Controls, Is.EqualTo(new[] { "start:com.example.test" }));
        runner.Running = true;
        var running = (await reader.Read()).Jobs.Single();
        Assert.That((await reader.Control(running, LaunchdAction.Stop)).Accepted, Is.True);
        Assert.That(runner.Controls.Last(), Is.EqualTo("stop:com.example.test"));
    }

    [Test]
    public async Task ChangedContextMissingJobAndChangedLifetimeFailWithoutMutation()
    {
        var runner = new Runner { Running = true }; var processes = new Processes();
        var reader = new MacLaunchdReader(runner, processes);
        var expected = (await reader.Read()).Jobs.Single();
        processes.Token = 200;
        Assert.That((await reader.Control(expected, LaunchdAction.Stop)).Status, Is.EqualTo(LaunchdControlStatus.Changed));
        processes.Token = 100; runner.Manager = "Background";
        Assert.That((await reader.Control(expected, LaunchdAction.Restart)).Status, Is.EqualTo(LaunchdControlStatus.Changed));
        runner.Manager = "Aqua"; runner.Missing = true;
        Assert.That((await reader.Control(expected, LaunchdAction.Stop)).Status, Is.EqualTo(LaunchdControlStatus.Changed));
        Assert.That(runner.Controls, Is.Empty);
    }

    [Test]
    public async Task RestartWaitsForTheOldInstanceAndReportsPartialFailure()
    {
        var runner = new Runner { Running = true }; var reader = new MacLaunchdReader(runner, new Processes());
        var expected = (await reader.Read()).Jobs.Single();
        var result = await reader.Control(expected, LaunchdAction.Restart);
        Assert.That(result.Accepted, Is.True);
        Assert.That(runner.Controls, Is.EqualTo(new[] { "stop:com.example.test", "start:com.example.test" }));
        runner.Controls.Clear(); runner.Running = true; runner.StartExit = 5;
        Assert.That((await reader.Control(expected, LaunchdAction.Restart)).Status, Is.EqualTo(LaunchdControlStatus.RestartIncomplete));
        Assert.That(runner.Controls.Count, Is.EqualTo(2));
    }

    [Test]
    public async Task PolicyRespawnIsNotStartedAgainAndDenialIsNotReportedAsSuccess()
    {
        var runner = new Runner { Running = true }; var processes = new Processes();
        var reader = new MacLaunchdReader(runner, processes);
        var expected = (await reader.Read()).Jobs.Single();
        runner.AfterStop = () => { runner.Running = true; processes.Token = 200; };
        Assert.That((await reader.Control(expected, LaunchdAction.Restart)).Status, Is.EqualTo(LaunchdControlStatus.RestartedByPolicy));
        Assert.That(runner.Controls.Count, Is.EqualTo(1));
        runner.StopExit = 1;
        expected = (await reader.Read()).Jobs.Single();
        Assert.That((await reader.Control(expected, LaunchdAction.Stop)).Status, Is.EqualTo(LaunchdControlStatus.Failed));
    }

    [Test]
    public async Task IneligibleAndUnavailableObservationsNeverSendCommands()
    {
        var runner = new Runner { Running = true }; var reader = new MacLaunchdReader(runner, new Processes());
        var expected = (await reader.Read()).Jobs.Single();
        foreach (var invalid in new[] { expected with { ObservedIdentity = null },
            expected with { ReportedPid = Environment.ProcessId },
            expected with { Id = expected.Id with { Label = "-option" } },
            expected with { Id = expected.Id with { Label = "line\nbreak" } },
            expected with { ObservedIdentity = new(42, 100, ProcessLifetimeDomain.WindowsFileTime) } })
            Assert.That((await reader.Control(invalid, LaunchdAction.Stop)).Status, Is.EqualTo(LaunchdControlStatus.Unavailable));
        Assert.That((await reader.Control(expected, LaunchdAction.Start)).Status, Is.EqualTo(LaunchdControlStatus.Unavailable));
        runner.ReadExit = 5;
        Assert.That((await reader.Control(expected, LaunchdAction.Stop)).Status, Is.EqualTo(LaunchdControlStatus.Unavailable));
        Assert.That(runner.Controls, Is.Empty);
    }

    [Test]
    public async Task CancellationBeforeControlSendsNothing()
    {
        var runner = new Runner(); var reader = new MacLaunchdReader(runner, new Processes());
        var expected = (await reader.Read()).Jobs.Single();
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        Assert.ThrowsAsync(Is.InstanceOf<OperationCanceledException>(), async () => await reader.Control(expected, LaunchdAction.Start, canceled.Token));
        Assert.That(runner.Controls, Is.Empty);
    }

    [TestCase("stop", LaunchdControlStatus.Failed)]
    [TestCase("start", LaunchdControlStatus.RestartIncomplete)]
    public async Task RestartCommandExceptionsRetainPartialFailureAndReleaseControl(string command, LaunchdControlStatus status)
    {
        var runner = new Runner { Running = true, FailingCommand = command };
        var reader = new MacLaunchdReader(runner, new Processes());
        var expected = (await reader.Read()).Jobs.Single();
        var result = await reader.Control(expected, LaunchdAction.Restart);
        Assert.That(result.Status, Is.EqualTo(status));
        Assert.That(result.Error, Is.EqualTo("control unavailable"));
        runner.FailingCommand = null;
        var current = (await reader.Read()).Jobs.Single();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        Assert.That((await reader.Control(current, runner.Running ? LaunchdAction.Stop : LaunchdAction.Start, timeout.Token)).Accepted, Is.True);
    }

    [Test]
    public async Task CancellationAfterAcceptedStopReleasesControlForAnotherRequest()
    {
        using var canceled = new CancellationTokenSource();
        var runner = new Runner { Running = true, AfterStop = canceled.Cancel };
        var reader = new MacLaunchdReader(runner, new Processes());
        var expected = (await reader.Read()).Jobs.Single();
        Assert.ThrowsAsync(Is.InstanceOf<OperationCanceledException>(),
            async () => await reader.Control(expected, LaunchdAction.Restart, canceled.Token));
        Assert.That(runner.Controls, Is.EqualTo(new[] { "stop:com.example.test" }));
        runner.AfterStop = null;
        var idle = (await reader.Read()).Jobs.Single();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        Assert.That((await reader.Control(idle, LaunchdAction.Start, timeout.Token)).Accepted, Is.True);
    }

    private sealed class Runner : ILaunchctlRunner
    {
        public bool Running, Missing;
        public int ReadExit, StartExit, StopExit;
        public string Manager = "Aqua";
        public Action? AfterStop;
        public string? FailingCommand;
        public List<string> Controls { get; } = [];
        public Task<LaunchctlResult> Run(string command, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new LaunchctlResult(ReadExit, command switch
            { "manageruid" => "501", "managername" => Manager,
                _ => "PID\tStatus\tLabel\n" + (Missing ? "" : $"{(Running ? "42" : "-")}\t0\tcom.example.test\n") }));
        }
        public Task<LaunchctlResult> RunJob(string command, string label, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); Controls.Add(command + ":" + label);
            if (command == FailingCommand) throw new IOException("control unavailable");
            if (command == "stop") { Running = false; AfterStop?.Invoke(); }
            return Task.FromResult(new LaunchctlResult(command == "start" ? StartExit : StopExit, ""));
        }
    }
    private sealed class Processes : IMacProcessApi
    {
        public ulong Token = 100;
        public int[] EnumeratePids() => [42];
        public string ReadPath(int pid) => "/test";
        public NativeProcessInfo? ReadInfo(int pid) => ReadIdentity(pid);
        public NativeProcessInfo? ReadIdentity(int pid) => new(pid, 1, Token, 123, "test", null, null, null) { EffectiveUserId = 501 };
    }
}
