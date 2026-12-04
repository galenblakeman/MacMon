using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class DiagnosticLogTests
{
    private string _root = null!;
    [SetUp] public void Setup() => _root = Path.Combine(Path.GetTempPath(), "macmon-log-test-" + Guid.NewGuid().ToString("N"));
    [TearDown] public void Cleanup() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
    private string Folder => Path.Combine(_root, "logs");
    private string[] Lines() => Directory.GetFiles(Folder, "*.log").SelectMany(File.ReadAllLines).Where(line => line.Length > 0).ToArray();

    [Test]
    public void ExceptionAndTracePrivacyOmitMessagesPathsAndArguments()
    {
        using (LocalDiagnostics.Start(Folder))
        {
            Exception error;
            try { throw new IOException("private-user /Users/private/App.app 10.1.2.3 secret-token", new ArgumentException("private-inner")); }
            catch (IOException ex) { error = ex; }
            LocalDiagnostics.Current!.Write(DiagnosticEvent.SaveFailed, error);
            Trace.TraceError("private-user {0}", "secret-token");
            Trace.TraceError("private-user {0}", new InvalidOperationException("secret-token")); Trace.WriteLine("private-raw-payload");
        }
        var lines = Lines(); var text = string.Join('\n', lines);
        foreach (var secret in new[] { "private-user", "/Users/private", "10.1.2.3", "secret-token", "private-inner", "private-raw-payload" })
            Assert.That(text, Does.Not.Contain(secret));
        Assert.That(text, Does.Contain("System.IO.IOException")); Assert.That(text, Does.Contain("HResult"));
        Assert.That(text, Does.Contain("TraceError").And.Contain("System.InvalidOperationException")); Assert.That(text, Does.Contain("RuntimeVersion"));
        Assert.That(lines.All(line => line.Length <= 4000), Is.True);
        foreach (var line in lines) using (JsonDocument.Parse(line)) { }
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
            Assert.That(File.GetUnixFileMode(Path.Combine(Folder, "MacMon.log")) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite), Is.EqualTo((UnixFileMode)0));
    }

    [Test]
    public void RepeatedWarningsAreCoalescedAndOverflowIsCounted()
    {
        using (var log = new DiagnosticLog(Folder))
        {
            Assert.That(log.Available, Is.True);
            for (var i = 0; i < 10000; i++) log.Write(DiagnosticEvent.TraceWarning);
            for (var i = 0; i < 20000; i++) log.Write(DiagnosticEvent.WindowReady);
        }
        var records = Lines().Select(line => JsonDocument.Parse(line)).ToArray();
        try
        {
            Assert.That(records.Count(record => record.RootElement.GetProperty("Event").GetString() == "TraceWarning"), Is.LessThanOrEqualTo(1));
            Assert.That(records.Where(record => record.RootElement.GetProperty("Event").GetString() == "DroppedEntries")
                .Sum(record => record.RootElement.GetProperty("Dropped").GetInt64()), Is.GreaterThan(0));
        }
        finally { foreach (var record in records) record.Dispose(); }
    }

    [Test]
    public void RotationIsBoundedAndASecondWriterCannotShareTheLease()
    {
        using (var first = new DiagnosticLog(Folder))
        {
            using var second = new DiagnosticLog(Folder);
            Assert.That(first.Available, Is.True); Assert.That(second.Available, Is.False);
        }
        for (var i = 0; i < DiagnosticLog.FileCount; i++)
        {
            var path = Path.Combine(Folder, i == 0 ? "MacMon.log" : $"MacMon.{i}.log");
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
            file.SetLength(DiagnosticLog.MaximumFileBytes - 10);
        }
        using (var log = new DiagnosticLog(Folder)) log.Write(DiagnosticEvent.Started);
        var files = Directory.GetFiles(Folder, "*.log");
        Assert.That(files.Length, Is.EqualTo(DiagnosticLog.FileCount));
        Assert.That(files.All(path => new FileInfo(path).Length <= DiagnosticLog.MaximumFileBytes), Is.True);
        Assert.That(files.Sum(path => new FileInfo(path).Length), Is.LessThanOrEqualTo((long)DiagnosticLog.FileCount * DiagnosticLog.MaximumFileBytes));
        Assert.That(File.ReadAllText(Path.Combine(Folder, "MacMon.log")), Does.Contain("Started"));
    }

    [Test]
    public void StorageFailureReportsLostRecordsAfterTheSameFolderRecovers()
    {
        using (var log = new DiagnosticLog(Folder))
        {
            var file = Path.Combine(Folder, "MacMon.log"); File.Delete(file); Directory.CreateDirectory(file);
            log.Write(DiagnosticEvent.WindowReady);
            Assert.That(SpinWait.SpinUntil(() => log.PendingLosses > 0, TimeSpan.FromSeconds(2)), Is.True);
            Directory.Delete(file);
            log.Write(DiagnosticEvent.FirstHealthySample);
        }
        var text = string.Join('\n', Lines());
        Assert.That(text, Does.Contain("DroppedEntries").And.Contain("FirstHealthySample"));
        foreach (var line in Lines()) using (JsonDocument.Parse(line)) { }
    }

    [Test]
    public void LinkedOrPublicDirectoriesDisableLoggingWithoutTouchingTheirContents()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux()) { Assert.Ignore("Unix privacy policy test."); return; }
        Directory.CreateDirectory(_root);
        var target = Path.Combine(_root, "target"); Directory.CreateDirectory(target);
        var link = Path.Combine(_root, "link"); Directory.CreateSymbolicLink(link, target);
        using (var log = new DiagnosticLog(link)) Assert.That(log.Available, Is.False);
        Assert.That(Directory.GetFiles(target), Is.Empty);
        foreach (var permission in new[] { UnixFileMode.OtherRead, UnixFileMode.OtherExecute, UnixFileMode.GroupExecute })
        {
            File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | permission);
            using (var log = new DiagnosticLog(target)) Assert.That(log.Available, Is.False);
            Assert.That(Directory.GetFiles(target), Is.Empty);
        }
        Directory.Delete(link);
    }
}
