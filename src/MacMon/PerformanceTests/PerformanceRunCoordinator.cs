using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MacMon.PerformanceTests;

internal interface IPerformanceRunCoordinator
{
    PerformanceRunState State { get; }
    PerformanceConfiguration? Active { get; }
    Guid ActiveRunId { get; }
    DateTimeOffset StartedAt { get; }
    event Action<Guid, PerformanceUpdate>? Updated;
    Task<PerformanceReport> Start(PerformanceConfiguration configuration);
    Task Stop();
}

internal sealed class PerformanceRunCoordinator : IPerformanceRunCoordinator
{
    internal const string WorkerArgument = "--performance-test-worker";
    public PerformanceRunState State { get; private set; } = PerformanceRunState.Ready;
    public PerformanceConfiguration? Active { get; private set; }
    internal Task<PerformanceReport>? Completion { get; private set; }
    public Guid ActiveRunId { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public event Action<Guid, PerformanceUpdate>? Updated;
    private CancellationTokenSource? _stop;

    public Task<PerformanceReport> Start(PerformanceConfiguration configuration)
    {
        configuration.Validate();
        if (_stop is not null) throw new InvalidOperationException("Another performance test is running.");
        _stop = new();
        Active = configuration;
        State = PerformanceRunState.Preparing;
        StartedAt = DateTimeOffset.UtcNow;
        return Completion = Run(configuration, _stop);
    }

    public async Task Stop()
    {
        if (_stop is null) return;
        State = PerformanceRunState.Stopping;
        await _stop.CancelAsync();
        if (Completion is { } completion) await completion;
    }

    private async Task<PerformanceReport> Run(PerformanceConfiguration configuration, CancellationTokenSource stop)
    {
        var id = Guid.NewGuid();
        ActiveRunId = id;
        var started = StartedAt;
        var updates = new List<PerformanceUpdate>();
        var state = PerformanceRunState.Failed;
        var reason = "Worker did not complete.";
        string? cleanupPath = null;
        Process? worker = null;
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(configuration.DeadlineSeconds + 10));
        using var joined = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, lifetime.Token);
        Task? heartbeat = null;
        try
        {
            var info = LaunchInfo();
            worker = Process.Start(info) ?? throw new IOException("Could not start workload process.");
            var input = worker.StandardInput;
            await input.WriteLineAsync(JsonSerializer.Serialize(configuration).AsMemory(), joined.Token);
            await input.FlushAsync(joined.Token);
            heartbeat = Heartbeat(input, lifetime.Token);
            while (await ReadMessage(worker.StandardOutput, joined.Token) is { } message)
            {
                if (message.Version != 1) throw new InvalidDataException("Unsupported worker protocol.");
                if (message.Type == "ready") State = PerformanceRunState.Running;
                if (message.Update is { } update)
                {
                    if (updates.Count >= 10000) throw new InvalidDataException("Too many worker updates.");
                    if (update.Preview is { Valid: false }) throw new InvalidDataException("Invalid performance preview.");
                    updates.Add(update with { Preview = null });
                    Updated?.Invoke(id, update);
                }
                if (message.Type == "result") { state = message.State; reason = message.Reason ?? ""; cleanupPath = message.CleanupPath; break; }
            }
            await worker.WaitForExitAsync(joined.Token);
            if (worker.ExitCode != 0 && state == PerformanceRunState.Completed)
                (state, reason) = (PerformanceRunState.Failed, "Workload process exited unexpectedly.");
        }
        catch (OperationCanceledException)
        { (state, reason) = (PerformanceRunState.Stopped, stop.IsCancellationRequested ? "Stopped by user." : "Worker deadline expired."); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception)
        { reason = ex.Message; }
        finally
        {
            await lifetime.CancelAsync();
            if (heartbeat is not null)
                try { await heartbeat; } catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
            if (worker is not null)
            {
                // EOF requests cooperative cleanup. Bound the wait before forced termination.
                try { worker.StandardInput.Close(); }
                catch (IOException) { /* The worker can retire before its input is closed. */ }
                try { await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (TimeoutException)
                {
                    try { worker.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (worker.HasExited) { }
                    await worker.WaitForExitAsync();
                    reason = "Workload required forced termination.";
                }
                worker.Dispose();
            }
            _stop = null; Active = null; State = state; stop.Dispose();
        }
        return new(id, started, configuration, state, reason, updates.ToArray(),
            $"MacMon {typeof(Program).Assembly.GetName().Version}; {RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture}; {RuntimeInformation.FrameworkDescription}", cleanupPath);
    }

    internal static ProcessStartInfo LaunchInfo()
    {
        var executable = Environment.ProcessPath ?? throw new IOException("Executable unavailable.");
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "MacMon.dll"));
        info.ArgumentList.Add(WorkerArgument);
        return info;
    }

    private static async Task Heartbeat(StreamWriter input, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(token))
        { await input.WriteLineAsync("lease".AsMemory(), token); await input.FlushAsync(token); }
    }

    internal static async Task<WorkerMessage?> ReadMessage(TextReader reader, CancellationToken token)
    {
        var line = await ReadBoundedLine(reader, token);
        return line is null ? null : JsonSerializer.Deserialize<WorkerMessage>(line)
            ?? throw new InvalidDataException("Empty worker message.");
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextReader, LineBuffer> LineBuffers = new();
    private sealed class LineBuffer
    {
        internal readonly char[] Characters = new char[2048];
        internal int Position, Count;
    }
    internal static async Task<string?> ReadBoundedLine(TextReader reader, CancellationToken token)
    {
        // Keep unread characters for the next packet. Preview packets are too large
        // for one asynchronous read per character; allocation stays bounded per pipe.
        var buffer = LineBuffers.GetValue(reader, _ => new());
        var text = new System.Text.StringBuilder();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (buffer.Position == buffer.Count)
            {
                buffer.Count = await reader.ReadAsync(buffer.Characters.AsMemory(), token);
                buffer.Position = 0;
                if (buffer.Count == 0) return text.Length == 0 ? null : throw new InvalidDataException("Truncated worker message.");
            }
            var character = buffer.Characters[buffer.Position++];
            if (character == '\n') return text.ToString();
            if (text.Length >= 65536) throw new InvalidDataException("Worker message exceeds size limit.");
            if (character != '\r') text.Append(character);
        }
    }
}
