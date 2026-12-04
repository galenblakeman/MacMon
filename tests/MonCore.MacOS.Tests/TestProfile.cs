using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

/// <summary>UI fixtures must never inherit or overwrite the developer's saved desktop preferences.</summary>
[SetUpFixture]
public sealed class TestProfile
{
    private string? _previous;
    private string _directory = null!;

    [OneTimeSetUp]
    public void Create()
    {
        _previous = MacPaths.DiagnosticAppSupport;
        _directory = Path.Combine(Path.GetTempPath(), "macmon-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        MacPaths.DiagnosticAppSupport = _directory;
    }

    [OneTimeTearDown]
    public void Remove()
    {
        MacPaths.DiagnosticAppSupport = _previous;
        Directory.Delete(_directory, true);
    }
}
