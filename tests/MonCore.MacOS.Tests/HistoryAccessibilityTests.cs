using Avalonia.Headless.NUnit;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class HistoryAccessibilityTests
{
    [AvaloniaTest]
    public void NamesRetainLabelsUnitsCoverageAndUnavailableWithoutRecordInternals()
    {
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            {
                UiText.Apply(language);
                var comparison = new HistoryComparisonRow("worker", 42, "/Users/private/worker",
                    "5.0% (3 readings)", "10.0% (2 readings)", "—", "+5.0%");
                var moment = new HistoryMomentRow("worker", 42, "/Users/private/worker",
                    "0.0%", "12 MiB", "3 MB/s", "—", "≈ 2 KB/s");
                Assert.That(comparison.AccessibilityName, Is.EqualTo($"worker · {UiText.Format("PID {0}", 42)} · {UiText.Get("Before")}: 5.0% (3 readings) · {UiText.Get("During")}: 10.0% (2 readings) · {UiText.Get("After")}: {UiText.Get("Unavailable")} · {UiText.Get("Change")}: +5.0%"));
                Assert.That(moment.AccessibilityName, Does.Contain(UiText.Get("GPU") + ": " + UiText.Get("Unavailable")));
                foreach (var value in new[] { "0.0%", "12 MiB", "3 MB/s", "≈ 2 KB/s" })
                    Assert.That(moment.AccessibilityName, Does.Contain(value));
                foreach (var name in new[] { comparison.ToString(), moment.ToString() })
                foreach (var excluded in new[] { "/Users/", "Path =", "HistoryComparisonRow", "HistoryMomentRow", "ProcessUsage", "Process =" })
                    Assert.That(name, Does.Not.Contain(excluded));
                Assert.That(comparison.ToString(), Is.EqualTo(comparison.AccessibilityName));
                Assert.That(moment.ToString(), Is.EqualTo(moment.AccessibilityName));
            }
        }
        finally { UiText.Apply("en"); }
    }
}
