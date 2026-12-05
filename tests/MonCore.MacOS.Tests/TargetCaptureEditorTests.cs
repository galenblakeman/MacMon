using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class TargetCaptureEditorTests
{
    private static T Get<T>(Control view, string name) where T : Control => view.FindControl<T>(name)!;
    private static void Click(Control view, string name) => Get<Button>(view, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaTest]
    public void TargetListAddsEditsDisablesRemovesAndDiscardsWithoutOverwritingOtherRules()
    {
        var editor = new CaptureSettingsEditor();
        var targets = Get<TargetCaptureEditor>(editor, "TargetEditor");
        var window = new Window { Content = editor, Width = 800, Height = 700 };
        window.Show();
        try
        {
            editor.PrepareTarget(new(false, "/AppOne"));
            Assert.That(editor.Value.Rules.Any(r => r.Target == "/AppOne"), Is.False, "A context action only opens a draft");
            Assert.That(editor.ValidationError, Is.Not.Null);
            Get<NumericUpDown>(targets, "TargetThreshold").Value = 15;
            Click(targets, "ApplyRuleButton");
            editor.PrepareTarget(new(false, "/AppTwo"));
            Click(targets, "ApplyRuleButton");
            Assert.That(editor.Value.Rules.Count(r => r.Metric == CaptureMetric.ApplicationCpu), Is.EqualTo(2));
            editor.PrepareTarget(new(true, "example.job"));
            Get<ComboBox>(targets, "TargetMetric").SelectedIndex = 2;
            Get<NumericUpDown>(targets, "TargetThreshold").Value = 12.5m;
            Click(targets, "ApplyRuleButton");
            Assert.That(editor.Value.Rules.Single(r => r.Target == "example.job").Threshold, Is.EqualTo(100), "MB/s is stored as Mbps");
            editor.PrepareTarget(new(false, "/Discarded"));
            Click(targets, "DiscardRuleButton");
            Assert.That(editor.Value.Rules.Any(r => r.Target == "/Discarded"), Is.False);
            Dispatcher.UIThread.RunJobs();
            var list = Get<ItemsControl>(targets, "TargetRulesList");
            var edit = list.GetVisualDescendants().OfType<Button>().First(b => b is not CheckBox);
            edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Get<NumericUpDown>(targets, "TargetThreshold").Value = 35;
            Click(targets, "ApplyRuleButton");
            Assert.That(editor.Value.Rules.Single(r => r.Target == "/AppOne").Threshold, Is.EqualTo(35));
            Dispatcher.UIThread.RunJobs();
            var enabled = list.GetVisualDescendants().OfType<CheckBox>().First();
            enabled.IsChecked = false;
            Assert.That(editor.Value.Rules.Single(r => r.Target == "/AppOne").Enabled, Is.False);
            list.GetVisualDescendants().OfType<Button>().First(b => b is not CheckBox).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click(targets, "RemoveRuleButton");
            Assert.That(editor.Value.Rules.Any(r => r.Target == "/AppOne"), Is.False);
            Assert.That(editor.Value.Rules.Single(r => r.Target == "/AppTwo").Enabled, Is.True);
            Assert.That(editor.ValidationError, Is.Null);
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void DuplicateInvalidAndOverLimitTargetsStayInTheEditor()
    {
        var editor = new TargetCaptureEditor();
        var rules = Enumerable.Range(0, 8).Select(i => new CaptureRuleSetting(CaptureMetric.ApplicationCpu, true, 50, 1) { Target = "/App" + i }).ToArray();
        editor.Load(rules);
        editor.StartTargetRule(new(false, "/App0")); Click(editor, "ApplyRuleButton");
        Assert.That(Get<TextBlock>(editor, "EditorError").Text, Does.Contain("already"));
        Get<TextBox>(editor, "TargetName").Text = "relative"; Click(editor, "ApplyRuleButton");
        Assert.That(Get<TextBlock>(editor, "EditorError").Text, Does.Contain("exact executable path"));
        Get<TextBox>(editor, "TargetName").Text = "/App9"; Click(editor, "ApplyRuleButton");
        Assert.That(Get<TextBlock>(editor, "EditorError").Text, Does.Contain("8"));
        Assert.That(editor.Rules, Has.Count.EqualTo(8));
        Assert.That(editor.ValidationError, Is.Not.Null);
        Click(editor, "DiscardRuleButton");
        Assert.That(editor.ValidationError, Is.Null);
    }

    [Test]
    public void MultipleTargetsRoundTripAndFireIndependentlyWithMacCaseSensitivity()
    {
        var folder = Directory.CreateTempSubdirectory("macmon-targets-");
        try
        {
            var options = MacCaptureOptions.Default;
            options = new CaptureRuleTarget(false, "/App").Apply(options);
            options = new CaptureRuleTarget(false, "/app").Apply(options);
            options = new CaptureRuleTarget(true, "example.job").Apply(options);
            var path = Path.Combine(folder.FullName, "settings.json");
            MacPreferenceStore.Save(path, new MacPreferences { Captures = options });
            var loaded = MacPreferenceStore.Load(path, "boot").Preferences.Captures;
            Assert.That(loaded.Rules.Where(r => r.IsTargeted && r.Enabled).Select(r => r.Target), Is.EquivalentTo(new[] { "/App", "/app", "example.job" }));
            var rules = new CaptureRules(loaded.Rules.Where(r => r.IsTargeted).Select(r => r with { Seconds = 1 }).ToArray(), TimeSpan.Zero, 4,
                scopedValue: (rule, _, _) => rule.Target == "/app" ? 99 : 0);
            var sample = new MonitorSample(DateTimeOffset.UtcNow, 5, [], 0, MonotonicTimestamp: Stopwatch.GetTimestamp());
            Assert.That(rules.Observe(sample).Select(r => r.Rule.Target), Is.EqualTo(new[] { "/app" }));
            var duplicate = new CaptureRuleTarget(false, "/App").Apply(loaded);
            Assert.That(duplicate.Rules.Count(r => r.Target == "/App"), Is.EqualTo(1));
        }
        finally { folder.Delete(true); }
    }
}
