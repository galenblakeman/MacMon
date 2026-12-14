using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace MacMon.PerformanceTests;

internal static class DiskBenchmark
{
    private const int BlockSize = 1024 * 1024;
    internal static void Run(PerformanceConfiguration configuration, IProgress<PerformanceUpdate> progress, CancellationToken token)
    {
        configuration.Validate();
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("Disk tests require macOS.");
        var directory = configuration.Directory!;
        if (CheckLocal(directory) != 1) throw new IOException("Choose a local writable volume outside cloud storage.");
        var writes = new List<double>(); var reads = new List<double>();
        var buffer = RandomNumberGenerator.GetBytes(BlockSize);
        var start = Stopwatch.GetTimestamp();
        for (var pass = 1; pass <= configuration.Passes; pass++)
        {
            token.ThrowIfCancellationRequested();
            if (AvailableBytes(directory) < configuration.FileBytes + (1L << 30)) throw new IOException("Insufficient free space for the test and reserve.");
            var path = Path.Combine(directory, $".MacMon-DiskTest-{Guid.NewGuid():N}.tmp");
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BlockSize,
                FileOptions.None);
            // Unlink immediately: the descriptor retains the file, and process death frees its storage.
            // No cleanup ever traverses or deletes the selected directory.
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { throw new PerformanceCleanupException(path, ex); }
            var descriptor = file.SafeFileHandle.DangerousGetHandle().ToInt32();
            if (NoCache(descriptor, 48, 1) != 0) throw new IOException("Could not disable file caching.");
            var write = Measure(true); file.Position = 0; var read = Measure(false);
            writes.Add(write); reads.Add(read);
            progress.Report(new("Completed pass", Stopwatch.GetElapsedTime(start).TotalSeconds,
                [new("Read", read, "MB/s"), new("Write", write, "MB/s")], pass, "F_NOCACHE; timed fsync; sequential 1 MiB; queue depth 1."));

            double Measure(bool writing)
            {
                progress.Report(new(writing ? "Write" : "Read", Stopwatch.GetElapsedTime(start).TotalSeconds, [], pass));
                var clock = Stopwatch.StartNew(); var sampleAt = 0d; long sampleBytes = 0;
                for (long offset = 0; offset < configuration.FileBytes; offset += buffer.Length)
                {
                    token.ThrowIfCancellationRequested();
                    if (writing) file.Write(buffer); else file.ReadExactly(buffer);
                    sampleBytes += buffer.Length;
                    if (clock.Elapsed.TotalSeconds - sampleAt < .25) continue;
                    progress.Report(new(writing ? "Write" : "Read", Stopwatch.GetElapsedTime(start).TotalSeconds,
                        [new(writing ? "Write" : "Read", sampleBytes / 1e6 / (clock.Elapsed.TotalSeconds - sampleAt), "MB/s")], pass));
                    sampleAt = clock.Elapsed.TotalSeconds; sampleBytes = 0;
                }
                if (writing) { file.Flush(); if (Sync(descriptor) != 0) throw new IOException("Could not flush test writes."); }
                token.ThrowIfCancellationRequested();
                var rate = configuration.FileBytes / 1e6 / clock.Elapsed.TotalSeconds;
                progress.Report(new(writing ? "Write" : "Read", Stopwatch.GetElapsedTime(start).TotalSeconds,
                    [new(writing ? "Write" : "Read", rate, "MB/s")], pass));
                return rate;
            }
        }
        progress.Report(new("Median", Stopwatch.GetElapsedTime(start).TotalSeconds,
            [new("Read", PerformanceStatistics.Median(reads), "MB/s"), new("Write", PerformanceStatistics.Median(writes), "MB/s")],
            configuration.Passes, "F_NOCACHE; fsync included in write time; filesystem throughput, not raw-media speed."));
    }

    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)] private static extern int NoCache(int fd, int command, int value);
    [DllImport("libc", EntryPoint = "fsync", SetLastError = true)] private static extern int Sync(int fd);
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_local_path")]
    private static extern int CheckLocal([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_available_disk")]
    private static extern long AvailableBytes([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
}

internal sealed class PerformanceCleanupException(string path, Exception inner)
    : IOException("Temporary test file could not be removed.", inner)
{ internal string RemainingPath { get; } = path; }
