using MacMon;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class MacPreferenceTests
{
    [Test]
    public void DefaultDiskRequiresOneRecognizedAppleSsd()
    {
        var ssd = new MacDiskChoice("ssd", "disk0 · APPLE SSD AP0512Z Media");
        var image = new MacDiskChoice("image", "disk2 · Apple Disk Image Media");
        Assert.That(MacPreferences.DefaultDisk([image, ssd]), Is.EqualTo("ssd"));
        Assert.That(MacPreferences.DefaultDisk([image]), Is.Null);
        Assert.That(MacPreferences.DefaultDisk([ssd, ssd with { Id = "other" }]), Is.Null);
    }

    [TestCase("{}", true)]
    [TestCase("{\"PrimaryDiskId\":null}", false)]
    [TestCase("{\"PrimaryDiskId\":\"gpt:saved\"}", false)]
    public void DiskDefaultOnlyAppliesWhenNoSelectionWasSaved(string json, bool useDefault)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.That(MacPreferenceStore.Load(path, null).DefaultPrimaryDisk, Is.True);
            File.WriteAllText(path, json);
            Assert.That(MacPreferenceStore.Load(path, null).DefaultPrimaryDisk, Is.EqualTo(useDefault));
        }
        finally { File.Delete(path); }
    }

    [TestCase(0, 3, 1, 3)]
    [TestCase(1, 3, 3, 5)]
    [TestCase(2, 4, 0, 6)]
    [TestCase(3, 3, 1, 5)]
    [TestCase(4, 3, 1, 5)]
    public void TrafficLayoutMigratesOldPeriodsAndSortsOnce(int oldDisplay, int oldSort, int display, int sort)
    {
        var migrated = new MacPreferences { ConnectionTrafficDisplay = oldDisplay, ConnectionSort = oldSort }.Normalized(null);
        Assert.That(migrated.ConnectionTrafficDisplay, Is.EqualTo(display));
        Assert.That(migrated.ConnectionSort, Is.EqualTo(sort));
        Assert.That(migrated.Normalized(null).ConnectionTrafficDisplay, Is.EqualTo(display));
        Assert.That(migrated.Normalized(null).ConnectionSort, Is.EqualTo(sort));
    }

    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(2, 1)]
    [TestCase(3, 2)]
    [TestCase(4, 3)]
    public void TrafficPeriodMigrationPreservesSupportedDurationsAndDefaultsTenMinutesToFive(int oldDisplay, int display)
    {
        var migrated = new MacPreferences { ConnectionTrafficDisplay = oldDisplay, ConnectionTrafficLayoutVersion = 1 }.Normalized(null);
        Assert.That(migrated.ConnectionTrafficDisplay, Is.EqualTo(display));
        Assert.That(migrated.ConnectionTrafficLayoutVersion, Is.EqualTo(2));
        Assert.That(migrated.Normalized(null).ConnectionTrafficDisplay, Is.EqualTo(display));
    }

    [Test]
    public void JobPinsAreBoundedValidatedAndRoundTripAsPreferences()
    {
        var pin = new SavedLaunchdPin(501, "Aqua", "com.example.job");
        var normalized = new MacPreferences { JobPins = [pin, pin, new(0, "Aqua", "job"), new(501, "Aqua", "bad\nlabel")], JobPinnedOnly = true, JobIncludeWorkers = true }.Normalized(null);
        Assert.That(normalized.JobPins, Is.EqualTo(new[] { pin }));
        Assert.That(normalized.JobPinnedOnly, Is.True);
        var restored = System.Text.Json.JsonSerializer.Deserialize<MacPreferences>(System.Text.Json.JsonSerializer.Serialize(normalized))!.Normalized(null);
        Assert.That(restored.JobPins, Is.EqualTo(normalized.JobPins));
        Assert.That(restored.JobPinnedOnly, Is.True);
        Assert.That(restored.JobIncludeWorkers, Is.True);
    }

    [Test]
    public void PinsRestoreOnlyWithinTheSameBootWhileExecutablePinsSurviveReboot()
    {
        var pins = new ProcessPins(MacFrameSource.IdentityPolicy);
        var process = new ProcessUsage(12, 345, "worker", 0)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/App" };
        pins.Toggle(process, false); pins.Toggle(process, true);
        var settings = new MacPreferences { BootId = "boot-a", Pins = pins.Snapshot() };
        Assert.That(settings.Normalized("boot-a").Pins, Has.Length.EqualTo(2));
        Assert.That(settings.Normalized("boot-b").Pins.Single().Grouped, Is.True);
        Assert.That(settings.Normalized(null).Pins.Single().Grouped, Is.True);
    }

    [Test]
    public void PreferencesRoundTripAndMalformedFilesArePreserved()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"macmon-settings-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "settings.json");
        try
        {
            MacPreferenceStore.Save(path, new MacPreferences { BootId = "boot", Grouped = true, PinnedOnly = true,
                DataTab = 2, JobSort = 1, JobFilter = 2, Width = 1200, Height = 900, NetworkId = "en1", AlwaysOnTop = true, HistoryRange = 2,
                Captures = MacCaptureOptions.Default with { Enabled = true } });
            var loaded = MacPreferenceStore.Load(path, "boot");
            Assert.Multiple(() =>
            {
                Assert.That(loaded.Error, Is.Null);
                Assert.That(loaded.Preferences.Grouped, Is.True);
                Assert.That(loaded.Preferences.DashboardRatio, Is.EqualTo(1.15));
                Assert.That(loaded.Preferences.DataTab, Is.EqualTo(2));
                Assert.That(loaded.Preferences.JobSort, Is.EqualTo(1));
                Assert.That(loaded.Preferences.JobFilter, Is.EqualTo(2));
                Assert.That(loaded.Preferences.NetworkId, Is.EqualTo("en1"));
                Assert.That(loaded.Preferences.Captures.Enabled, Is.True);
                Assert.That(loaded.Preferences.Width, Is.EqualTo(1200));
                Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
            });
            File.WriteAllText(path, "{broken");
            var fallback = MacPreferenceStore.Load(path, "boot");
            Assert.That(fallback.Error, Does.Contain("preserved"));
            Assert.That(File.ReadAllText(Directory.GetFiles(directory, "*.invalid-*").Single()), Is.EqualTo("{broken"));
            File.WriteAllText(path, "{\"Version\":999}");
            var unknown = MacPreferenceStore.Load(path, "boot");
            Assert.That(unknown.CanSave, Is.False);
            Assert.That(File.ReadAllText(path), Is.EqualTo("{\"Version\":999}"));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Test]
    public void InvalidDimensionsAndIndicesNormalizeBeforeTheyReachControls()
    {
        var normalized = new MacPreferences { Width = double.NaN, Height = 1, DashboardRatio = double.PositiveInfinity,
            ProcessSort = 999, UsageSort = -1, HistoryRange = 99, DataTab = 99, JobSort = -1, JobFilter = 99 }.Normalized("boot");
        Assert.Multiple(() =>
        {
            Assert.That(normalized.Width, Is.EqualTo(1000));
            Assert.That(normalized.Height, Is.EqualTo(760));
            Assert.That(normalized.DashboardRatio, Is.EqualTo(1.15));
            Assert.That(normalized.ProcessSort, Is.EqualTo(5));
            Assert.That(normalized.UsageSort, Is.Zero);
            Assert.That(normalized.HistoryRange, Is.EqualTo(3));
            Assert.That(normalized.DataTab, Is.EqualTo(3));
            Assert.That(normalized.JobSort, Is.Zero);
            Assert.That(normalized.JobFilter, Is.EqualTo(2));
        });
    }

    [Test]
    public void LegacyTabOrderMigratesOnceAndBarStyleKeepsItsMeaning()
    {
        var root = Path.Combine(Path.GetTempPath(), "macmon-tabs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "settings.json");
            File.WriteAllText(path, "{\"DataTab\":1,\"GaugeStyle\":\"Bar\",\"Grouped\":true,\"DashboardRatio\":2}");
            var loaded = MacPreferenceStore.Load(path, null);
            Assert.That(loaded.Preferences.DataTab, Is.EqualTo(3), "Old Usage remains Usage");
            Assert.That(loaded.Preferences.GaugeStyle, Is.EqualTo("BottomBar"));
            Assert.That(loaded.Preferences.DashboardRatio, Is.EqualTo(1.15));
            Assert.That(loaded.Preferences.Grouped, Is.True);
            MacPreferenceStore.Save(path, loaded.Preferences);
            Assert.That(MacPreferenceStore.Load(path, null).Preferences.DataTab, Is.EqualTo(3), "Migration is not repeated");
            File.WriteAllText(path, "{\"DataTab\":2}");
            Assert.That(MacPreferenceStore.Load(path, null).Preferences.DataTab, Is.EqualTo(1), "Old Jobs remains Jobs");
            File.WriteAllText(path, "{\"TabOrderVersion\":1,\"DataTab\":2}");
            var usage = MacPreferenceStore.Load(path, null).Preferences;
            Assert.That(usage.DataTab, Is.EqualTo(3));
            MacPreferenceStore.Save(path, usage);
            Assert.That(MacPreferenceStore.Load(path, null).Preferences.DataTab, Is.EqualTo(3));
            File.WriteAllText(path, "{\"TabOrderVersion\":1,\"DataTab\":3}");
            Assert.That(MacPreferenceStore.Load(path, null).Preferences.DataTab, Is.EqualTo(2));
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public void NativeBootIdentityIsAUuid()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("macOS integration test");
        Assert.That(Guid.TryParse(MacBootIdentity.Read(), out _), Is.True);
    }

    [Test]
    public void DetailsNameMeasurementSemanticsAndHistoricalState()
    {
        var process = new ProcessUsage(12, 345, "worker", 2, 1024, 4096)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, MemberIds = [12, 13] };
        var text = ProcessDetails.Text(new(process, PinnedProcessState.Present),
            new(DateTimeOffset.UnixEpoch, 10, [process], 0), true, true);
        Assert.That(text, Does.Contain("Historical retained observations"));
        Assert.That(text, Does.Contain("five-second average; excludes network"));
        Assert.That(text, Does.Contain("shared pages"));
        Assert.That(text, Does.Contain("12, 13"));
    }
}
