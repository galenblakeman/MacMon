using System.Diagnostics;
using MonCore.MacOS;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class LaunchdControlNativeTests
{
    [Test]
    public async Task DisposableUserJobStartsRestartsAndStopsWithoutElevation()
    {
        if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("MACMON_LAUNCHD_CONTROL_SMOKE") != "1")
            Assert.Ignore("Opt in with MACMON_LAUNCHD_CONTROL_SMOKE=1; creates and removes one disposable user job.");
        var reader = new MacLaunchdReader(); var inventory = await reader.Read();
        Assert.That(inventory.Available, Is.True);
        if (inventory.Context!.Manager != "Aqua") Assert.Ignore("Requires the test user's GUI bootstrap context.");
        var label = "org.macmon.control-smoke." + Guid.NewGuid().ToString("N");
        var domain = "gui/" + inventory.Context.UserId;
        var path = Path.Combine(Path.GetTempPath(), label + ".plist");
        await File.WriteAllTextAsync(path, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0"><dict><key>Label</key><string>{label}</string>
            <key>ProgramArguments</key><array><string>/bin/sleep</string><string>300</string></array>
            <key>RunAtLoad</key><false/><key>KeepAlive</key><false/>
            <key>ThrottleInterval</key><integer>0</integer></dict></plist>
            """);
        var loaded = false;
        try
        {
            Assert.That(await Launchctl("bootstrap", domain, path), Is.Zero);
            loaded = true;
            var idle = await WaitFor(reader, label, job => job.ReportedPid is null);
            Assert.That((await reader.Control(idle, LaunchdAction.Start)).Accepted, Is.True);
            var first = await WaitFor(reader, label, job => job.ObservedIdentity is not null);
            Assert.That((await reader.Control(first, LaunchdAction.Restart)).Accepted, Is.True);
            var second = await WaitFor(reader, label, job => job.ObservedIdentity is not null && job.ObservedIdentity != first.ObservedIdentity);
            Assert.That((await reader.Control(second, LaunchdAction.Stop)).Accepted, Is.True);
            await WaitFor(reader, label, job => job.ReportedPid is null);
        }
        finally
        {
            var exit = await Launchctl("bootout", domain + "/" + label);
            File.Delete(path);
            if (loaded) Assert.That(exit, Is.Zero, "Disposable job must be removed even when assertions fail.");
        }
    }

    private static async Task<LaunchdJob> WaitFor(MacLaunchdReader reader, string label, Func<LaunchdJob, bool> matches)
    {
        var began = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(began).TotalSeconds < 10)
        {
            var snapshot = await reader.Read();
            var job = snapshot.Jobs.SingleOrDefault(job => job.Id.Label == label);
            if (job is not null && matches(job)) return job;
            await Task.Delay(100);
        }
        throw new AssertionException("Disposable launchd job did not reach the expected state.");
    }

    private static async Task<int> Launchctl(params string[] arguments)
    {
        using var process = new Process { StartInfo = new("/bin/launchctl") { UseShellExecute = false } };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        process.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try { await process.WaitForExitAsync(timeout.Token); return process.ExitCode; }
        finally { if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); } }
    }
}
