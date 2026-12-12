using System.CommandLine;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal static class IncidentWatchCommand
{
    internal static Command Create(Func<MacMonitor> create, TextWriter output, TextWriter error)
    {
        var command = new Command("watch", "Continuously save bounded native Mac incidents after sustained thresholds; prune only owned completed captures");
        var folder = new Argument<string>("folder"); var monitoring = new MonitoringOptions(command);
        var metric = new Option<string>("--metric") { DefaultValueFactory = _ => "Cpu" };
        var threshold = new Option<double>("--threshold") { Required = true };
        var hold = TerminalCommandSupport.Count("--for", "Consecutive observed seconds", 10, 1, 300);
        var keep = TerminalCommandSupport.Count("--keep", "Newest owned completed incidents to retain", 20, 1, 200);
        var maximum = TerminalCommandSupport.Count("--maximum-seconds", "Run limit; 0 watches until Ctrl+C", 0, 0, 86400);
        var count = TerminalCommandSupport.Count("--max-captures", "Stop after this many captures; 0 has no capture limit", 0, 0, 10000);
        var cooldown = TerminalCommandSupport.Count("--cooldown", "Seconds between completed captures", 30, 0, 3600);
        var before = TerminalCommandSupport.Count("--before", "Pre-trigger seconds", 30, 0, 120); var after = TerminalCommandSupport.Count("--after", "Post-trigger seconds", 15, 0, 120);
        var target = new Option<string?>("--target"); var events = new Option<bool>("--events"); var endpoints = new Option<bool>("--include-endpoints");
        command.Add(folder); command.Add(metric); command.Add(threshold); command.Add(hold); command.Add(keep); command.Add(maximum); command.Add(count); command.Add(cooldown);
        command.Add(before); command.Add(after); command.Add(target); command.Add(events); command.Add(endpoints);
        TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
        {
            var directory = Path.GetFullPath(parsed.GetValue(folder)!);
            if (!Directory.Exists(directory) || new DirectoryInfo(directory).LinkTarget is not null) throw new ArgumentException("Choose an existing real directory.");
            var request = new MacRecordingOptions(Path.Combine(directory, "probe.mmincident"), 3600, parsed.GetValue(metric)!, parsed.GetValue(threshold), parsed.GetValue(hold), parsed.GetValue(before), parsed.GetValue(after), parsed.GetValue(events))
            { Target = parsed.GetValue(target), IncludeEndpoints = parsed.GetValue(endpoints) }.Validated();
            using var retained = new CliIncidentFolder(directory, parsed.GetValue(keep));
            await using var monitor = create(); monitor.Configure(monitoring.Read(parsed));
            using var deadline = new CancellationTokenSource(); if (parsed.GetValue(maximum) > 0) deadline.CancelAfter(TimeSpan.FromSeconds(parsed.GetValue(maximum)));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
            await using var lease = await monitor.Runtime.AcquireAsync(linked.Token);
            request = await monitor.PinRecordingTargetAsync(request, linked.Token);
            return await CaptureLoop(monitor, retained, request, parsed.GetValue(count), parsed.GetValue(cooldown), output, error, token, deadline, linked.Token);
        }, _ => "Incident watch failed; check thresholds, folder access and writer ownership. Existing captures are preserved.");
        return command;
    }
    private static async Task<int> CaptureLoop(MacMonitor monitor, CliIncidentFolder retained, MacRecordingOptions request, int count, int cooldown,
        TextWriter output, TextWriter error, CancellationToken token, CancellationTokenSource deadline, CancellationToken linkedToken)
    {
        var saved = 0;
        try
        {
            while (count == 0 || saved < count)
            {
                linkedToken.ThrowIfCancellationRequested();
                var path = retained.NextPath();
                var result = await monitor.RecordAsync(request with { OutputPath = path }, linkedToken);
                if (result.Status == "notTriggered") continue;
                if (result.Status != "ok") { await error.WriteLineAsync("Incident watch could not acquire complete evidence."); return 1; }
                retained.Retain(path); saved++;
                await output.WriteLineAsync(path);
                if (count > 0 && saved >= count) break;
                if (cooldown > 0) await Task.Delay(TimeSpan.FromSeconds(cooldown), linkedToken);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !token.IsCancellationRequested) { }
        token.ThrowIfCancellationRequested(); return 0;
    }

}

internal sealed class CliIncidentFolder : IDisposable
{
    private readonly string _directory; private readonly int _keep; private readonly FileStream _lock;
    private readonly Queue<(string Path, string Digest)> _owned = []; private long _sequence;
    private const string Prefix = "MacMon-cli-incident-";
    internal CliIncidentFolder(string directory, int keep)
    {
        _directory = directory; _keep = keep;
        var path = Path.Combine(directory, ".macmon-cli-incidents.lock");
        if (new FileInfo(path).LinkTarget is not null) throw new IOException("Invalid incident-watch lock.");
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        _lock = new(path, options);
        try
        {
            var owned = Directory.EnumerateFiles(directory, Prefix + "*.mmincident").Take(10001).ToArray();
            if (owned.Length > 10000) throw new IOException("Incident directory exceeds its scan bound.");
            foreach (var file in owned.Order(StringComparer.Ordinal))
            {
                var match = Regex.Match(Path.GetFileName(file), @"^MacMon-cli-incident-(\d{19})-[0-9a-f]{32}\.mmincident$");
                if (!match.Success || new FileInfo(file).LinkTarget is not null || !long.TryParse(match.Groups[1].Value, out var number)) continue;
                _sequence = Math.Max(_sequence, number); _owned.Enqueue((file, Digest(file)));
            }
        }
        catch { _lock.Dispose(); throw; }
    }
    internal string NextPath() => Path.Combine(_directory, Prefix + checked(++_sequence).ToString("D19", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".mmincident");
    internal void Retain(string path)
    {
        _owned.Enqueue((path, Digest(path)));
        while (_owned.Count > _keep)
        {
            var old = _owned.Dequeue();
            if (new FileInfo(old.Path).LinkTarget is not null || !File.Exists(old.Path) || Digest(old.Path) != old.Digest) continue;
            File.Delete(old.Path);
            var sidecar = old.Path + MacCliEvidence.Suffix;
            if (File.Exists(sidecar) && new FileInfo(sidecar).LinkTarget is null) File.Delete(sidecar);
        }
    }
    private static string Digest(string path)
    {
        using var file = File.OpenRead(path); if (file.Length > 64L << 20) throw new IOException("Incident exceeds its size bound.");
        return Convert.ToHexString(SHA256.HashData(file));
    }
    public void Dispose() => _lock.Dispose();
}
