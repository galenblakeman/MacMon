using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace MacMon;

[JsonConverter(typeof(JsonStringEnumConverter<DiagnosticEvent>))]
public enum DiagnosticEvent
{
    Started, WindowReady, SamplingStarted, FirstHealthySample, SamplingUnavailable, SamplingRecovered,
    PreferencesRecovered, HistoryRecovered, CaptureFailed, SaveFailed,
    TraceWarning, TraceError, UnobservedTask, UnhandledException, Stopped, DroppedEntries
}

/// <summary>Local, bounded metadata-only diagnostics. No caller-provided message or path is serialized.</summary>
public sealed class DiagnosticLog : IDisposable
{
    public const int MaximumFileBytes = 2 * 1024 * 1024;
    public const int FileCount = 5;
    public const int QueueCapacity = 512;
    private readonly Channel<Record> _queue;
    private readonly Task _writer;
    private readonly Guid _session = Guid.NewGuid();
    private readonly Dictionary<(DiagnosticEvent, string?, int?), (long At, long Repeats)> _repeats = [];
    private readonly object _gate = new();
    private FileStream? _lease;
    private long _dropped;
    private int _disposed;
    public string? DirectoryPath { get; }
    internal long PendingLosses => Interlocked.Read(ref _dropped);
    public bool Available => DirectoryPath is not null;
    private static readonly JsonSerializerOptions Json = new()
    { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public DiagnosticLog(string directory)
    {
        _queue = Channel.CreateBounded<Record>(new BoundedChannelOptions(QueueCapacity)
        { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest }, _ => Interlocked.Increment(ref _dropped));
        try
        {
            if (new DirectoryInfo(directory).LinkTarget is not null) throw new IOException("Log directory cannot be a link.");
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
                Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            else Directory.CreateDirectory(directory);
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
            {
                var mode = File.GetUnixFileMode(directory);
                if ((mode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0)
                    throw new IOException("Log directory must be private.");
            }
            var lease = Path.Combine(directory, ".writer-lease");
            if (new FileInfo(lease).LinkTarget is not null) throw new IOException("Writer lease cannot be a link.");
            _lease = Open(lease, FileShare.None);
            using (Open(Path.Combine(directory, "MacMon.log"), FileShare.Read)) { }
            DirectoryPath = directory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        { _lease?.Dispose(); _lease = null; }
        _writer = Available ? Task.Run(WriteLoop) : Task.CompletedTask;
    }
    private static FileStream Open(string path, FileShare share)
    {
        if (new FileInfo(path).LinkTarget is not null) throw new IOException("Log file cannot be a link.");
        if (File.Exists(path) && (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) &&
            (File.GetUnixFileMode(path) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0)
            throw new IOException("Log file must be private.");
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate,
            Access = FileAccess.ReadWrite, Share = share, BufferSize = 16384 };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }
    public void Write(DiagnosticEvent kind, Exception? exception = null)
    {
        if (!Available || Volatile.Read(ref _disposed) != 0 || !Enum.IsDefined(kind)) return;
        var error = exception is null ? null : Error.Of(exception);
        if (RepeatCount(kind, error) is not { } repeats) return;
        _queue.Writer.TryWrite(new(DateTimeOffset.UtcNow, _session, kind, error, repeats, null, kind == DiagnosticEvent.Started ? new(
            typeof(DiagnosticLog).Assembly.GetName().Version?.ToString() ?? "0", Environment.Version.ToString(),
            Environment.OSVersion.Version.ToString(), System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture) : null));
    }
    private long? RepeatCount(DiagnosticEvent kind, Error? error)
    {
        long repeats = 0;
        if (kind is DiagnosticEvent.TraceError or DiagnosticEvent.TraceWarning or DiagnosticEvent.SamplingUnavailable or DiagnosticEvent.SaveFailed or DiagnosticEvent.CaptureFailed)
        {
            lock (_gate)
            {
                var key = (kind, error?.Type, error?.HResult); var now = Stopwatch.GetTimestamp();
                if (_repeats.TryGetValue(key, out var previous))
                {
                    if (Stopwatch.GetElapsedTime(previous.At, now).TotalMinutes < 1)
                    { _repeats[key] = (previous.At, previous.Repeats + 1); return null; }
                    repeats = previous.Repeats;
                }
                if (_repeats.Count >= 128 && !_repeats.ContainsKey(key)) _repeats.Remove(_repeats.Keys.First());
                _repeats[key] = (now, 0);
            }
        }
        return repeats;
    }
    private async Task WriteLoop()
    {
        FileStream? file = null;
        try
        {
            await foreach (var record in _queue.Reader.ReadAllAsync())
            {
                var lost = Interlocked.Exchange(ref _dropped, 0);
                try
                {
                    if (lost > 0) WriteRecord(new(DateTimeOffset.UtcNow, _session, DiagnosticEvent.DroppedEntries, null, 0, lost));
                    WriteRecord(record);
                    file!.Flush();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { try { file?.Dispose(); } catch (IOException) { } file = null; Interlocked.Add(ref _dropped, lost + 1); }
            }
        }
        finally { try { file?.Dispose(); } catch (IOException) { } finally { _lease?.Dispose(); _lease = null; } }
        void WriteRecord(Record record)
        {
            var line = JsonSerializer.Serialize(record, Json);
            if (line.Length > 4000) line = JsonSerializer.Serialize(record with { Error = record.Error is { } error ? error with { Methods = [] } : null }, Json);
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            var path = Path.Combine(DirectoryPath!, "MacMon.log");
            file ??= Open(path, FileShare.Read);
            if (file.Length + bytes.Length > MaximumFileBytes)
            {
                file.Dispose(); file = null;
                File.Delete(Path.Combine(DirectoryPath!, $"MacMon.{FileCount - 1}.log"));
                for (var i = FileCount - 2; i >= 0; i--)
                {
                    var source = Path.Combine(DirectoryPath!, i == 0 ? "MacMon.log" : $"MacMon.{i}.log");
                    if (File.Exists(source)) File.Move(source, Path.Combine(DirectoryPath!, $"MacMon.{i + 1}.log"), true);
                }
                file = Open(path, FileShare.Read);
            }
            file.Seek(0, SeekOrigin.End); file.Write(bytes);
        }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (!Available) return;
        _queue.Writer.TryWrite(new(DateTimeOffset.UtcNow, _session, DiagnosticEvent.Stopped, null, 0, null));
        _queue.Writer.TryComplete();
        try { _writer.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
    }
    private sealed record Platform(string ApplicationVersion, string RuntimeVersion, string OsVersion, System.Runtime.InteropServices.Architecture Architecture);
    private sealed record Record(DateTimeOffset Utc, Guid Session, DiagnosticEvent Event, Error? Error, long Repeats, long? Dropped, Platform? Platform = null);
    private sealed record Error(string Type, int HResult, int? NativeCode, string[] InnerTypes, string[] Methods)
    {
        public static Error Of(Exception exception)
        {
            static string Safe(string? text, int limit) => new((text ?? "").Where(character => char.IsAsciiLetterOrDigit(character) || "._+<>`".Contains(character)).Take(limit).ToArray());
            var inner = new List<string>(); var next = exception.InnerException;
            while (next is not null && inner.Count < 8) { inner.Add(Safe(next.GetType().FullName, 128)); next = next.InnerException; }
            var methods = new StackTrace(exception, false).GetFrames().Take(24).Select(frame => frame.GetMethod())
                .Where(method => method is not null).Select(method => Safe(method!.DeclaringType?.FullName + "." + method.Name, 64)).ToArray();
            return new(Safe(exception.GetType().FullName, 128), exception.HResult,
                exception is System.ComponentModel.Win32Exception native ? native.NativeErrorCode : null, inner.ToArray(), methods);
        }
    }
}

public static class LocalDiagnostics
{
    public static DiagnosticLog? Current { get; private set; }
    public static IDisposable Start(string directory)
    {
        var log = new DiagnosticLog(directory); Current = log;
        var trace = new SafeTraceListener(log); Trace.Listeners.Add(trace);
        UnhandledExceptionEventHandler unhandled = (_, args) =>
        { log.Write(DiagnosticEvent.UnhandledException, args.ExceptionObject as Exception); log.Dispose(); };
        EventHandler<UnobservedTaskExceptionEventArgs> unobserved = (_, args) => log.Write(DiagnosticEvent.UnobservedTask, args.Exception);
        AppDomain.CurrentDomain.UnhandledException += unhandled; TaskScheduler.UnobservedTaskException += unobserved;
        log.Write(DiagnosticEvent.Started);
        return new Session(() =>
        {
            AppDomain.CurrentDomain.UnhandledException -= unhandled; TaskScheduler.UnobservedTaskException -= unobserved;
            Trace.Listeners.Remove(trace); trace.Dispose(); log.Dispose(); if (ReferenceEquals(Current, log)) Current = null;
        });
    }
    private sealed class Session(Action close) : IDisposable { public void Dispose() => close(); }
    private sealed class SafeTraceListener(DiagnosticLog log) : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message) { }
        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) => Emit(eventType);
        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) => Emit(eventType, args?.OfType<Exception>().FirstOrDefault());
        private void Emit(TraceEventType type, Exception? error = null)
        { if (type is TraceEventType.Error or TraceEventType.Critical) log.Write(DiagnosticEvent.TraceError, error); else if (type == TraceEventType.Warning) log.Write(DiagnosticEvent.TraceWarning, error); }
    }
}
