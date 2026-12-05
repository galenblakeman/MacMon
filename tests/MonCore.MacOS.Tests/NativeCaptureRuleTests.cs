using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Headless.NUnit;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class NativeCaptureRuleTests
{
    private static ProcessUsage Process(int pid = 42, string path = "/App", long token = 100) => new(pid, token, "worker", 10)
    { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = path, WorkingSetBytes = 256UL * 1024 * 1024,
        PrivateBytes = 900UL * 1024 * 1024 };
    private static MonitorSample Sample(params ProcessUsage[] rows) => new(DateTimeOffset.UtcNow, 50, rows, 0);
    private static CaptureRuleSetting Rule(CaptureMetric metric, string target = "/App") => new(metric, true, 1, 1) { Target = target };
    private static double? Read(CaptureRuleSetting rule, MonitorSample sample, ProcessNetworkFrame? network = null,
        LaunchdSnapshot? jobs = null, bool fresh = true) => NativeCaptureValues.Read(rule, sample, network, jobs, fresh, 4);

    [Test]
    public void ExecutableRulesUseExactPathsResidentMemoryAndCompleteMemberReadings()
    {
        var first = Process(); var second = Process(43);
        var sample = Sample(first, second, Process(44, "/app"));
        Assert.That(Read(Rule(CaptureMetric.ApplicationCpu), sample), Is.EqualTo(80));
        Assert.That(Read(Rule(CaptureMetric.ApplicationMemory), sample), Is.EqualTo(512), "Native memory is resident MiB, not private commit.");
        Assert.That(Read(Rule(CaptureMetric.ApplicationMemory), Sample(first, second with { WorkingSetBytes = null })), Is.Null);
        Assert.That(Read(Rule(CaptureMetric.ApplicationCpu), Sample(first, second with { CpuAvailable = false })), Is.Null);
        Assert.That(Read(Rule(CaptureMetric.ApplicationCpu, "worker"), sample), Is.Null);
    }

    [Test]
    public void JobRulesRejectStaleSharedOrReusedHostsAndDoNotCountWorkers()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua"); var host = Process();
        var job = new LaunchdJob(new(context, "native.job"), host.ProcessId, 0, host.Identity);
        var snapshot = new LaunchdSnapshot(DateTimeOffset.Now, context, [job]);
        var worker = Process(43) with { ParentProcessId = host.ProcessId };
        var sample = Sample(host, worker);
        var rule = Rule(CaptureMetric.ServiceCpu, "native.job");
        Assert.That(Read(rule, sample, jobs: snapshot), Is.EqualTo(40));
        Assert.That(Read(rule, sample, jobs: snapshot, fresh: false), Is.Null);
        Assert.That(Read(rule, sample, jobs: snapshot with { ObservedAt = sample.Timestamp.AddSeconds(1) }), Is.Null);
        Assert.That(Read(rule, sample, jobs: snapshot with { ObservedAt = sample.Timestamp.AddSeconds(-16) }), Is.Null);
        Assert.That(Read(rule, Sample(host with { CreationTicks = 101 }), jobs: snapshot), Is.Null);
        Assert.That(Read(rule, sample, jobs: snapshot with { Jobs = [job, job with { Id = new(context, "other.job") }] }), Is.Null);
        Assert.That(Read(rule with { Target = "NATIVE.JOB" }, sample, jobs: snapshot), Is.Null);
        Assert.That(Read(Rule(CaptureMetric.ServiceMemory, "native.job"), sample, jobs: snapshot), Is.EqualTo(256));
    }

    [Test]
    public void NetworkRuleRequiresCurrentPathAndEveryMemberRateAndKeepsUnknownAsUnknown()
    {
        var owner = Process();
        var old = new ProcessNetworkReading(42, 100, 100, 100, 100_000_000, 100_000_000)
        { LifetimeDomain = owner.LifetimeDomain, ImagePath = "/old", IsCurrent = false };
        var current = old with { ImagePath = owner.ImagePath, IsCurrent = true, ReceiveBytesPerSecond = 1_000_000, SendBytesPerSecond = 0 };
        var network = new ProcessNetworkFrame(1, 1, ProcessNetworkQuality.Incomplete, [old, current]) { ObservationSessionId = Guid.NewGuid() };
        var rule = Rule(CaptureMetric.ApplicationNetwork);
        Assert.That(Read(rule, Sample(owner), network), Is.EqualTo(8));
        Assert.That(Read(rule, Sample(owner, Process(43)), network), Is.Null);
        Assert.That(Read(rule, Sample(owner), network with { Quality = ProcessNetworkQuality.WarmingUp }), Is.Null);
        Assert.That(Read(rule, Sample(owner), network with { Processes = [current with { LifetimeDomain = ProcessLifetimeDomain.WindowsFileTime }] }), Is.Null);
        Assert.That(Read(rule, Sample(owner), network with { Processes = [current with { ReceiveBytesPerSecond = null }] }), Is.Null);
    }

    [AvaloniaTest]
    public async Task JobRuleMonitoringReadsWhileTheJobsViewIsInactiveAndStopsCleanly()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua"); var reads = 0;
        var view = new LaunchdView(_ => { reads++; return Task.FromResult(new LaunchdSnapshot(DateTimeOffset.Now, context, [])); });
        view.SetActive(false);
        try
        {
            view.SetRuleMonitoring(true); await view.Refresh();
            Assert.That(reads, Is.GreaterThanOrEqualTo(1));
            Assert.That(view.RuleSnapshot, Is.Not.Null);
        }
        finally { await view.Stop(); }
        var stoppedAt = reads;
        view.SetRuleMonitoring(false); view.SetRuleMonitoring(true);
        Assert.That(reads, Is.EqualTo(stoppedAt));
    }

    [AvaloniaTest]
    public void ScopedEditorRoundTripsTargetsAndUnitsAndRejectsMissingTargets()
    {
        var editor = new CaptureSettingsEditor();
        var options = MacCaptureOptions.Default with { Enabled = true,
            Rules = MacCaptureOptions.Default.Rules.Select(rule => rule.Metric == CaptureMetric.ApplicationNetwork
                ? rule with { Enabled = true, Threshold = 80, Target = "/Applications/Example.app/Contents/MacOS/Example" }
                : rule.Metric == CaptureMetric.ServiceMemory ? rule with { Enabled = true, Threshold = 512, Target = "native.job" } : rule).ToArray() };
        editor.Load(options);
        Assert.That(editor.ValidationError, Is.Null);
        Assert.That(editor.Value.Rules, Is.EqualTo(options.Normalized().Rules));
        editor.PrepareTarget(new(false, "/NewApp"));
        Assert.That(editor.ValidationError, Does.Contain("open rule"));
        var targets = editor.FindControl<TargetCaptureEditor>("TargetEditor")!;
        targets.FindControl<Button>("DiscardRuleButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.That(editor.ValidationError, Is.Null);
        var memory = editor.Value.Rules.Single(rule => rule.Metric == CaptureMetric.ServiceMemory);
        var sample = Sample(Process());
        var report = MacCaptureReports.Create(new(memory, sample, sample, 600, [600]), Path.GetTempPath());
        Assert.That(report.Label, Does.Contain("MiB"));
    }
    [AvaloniaTest]
    public void TargetedCaptureControlsRemainReachableInAllLanguagesAndThemes()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var editor = new CaptureSettingsEditor();
                editor.PrepareTarget(new(false, "/Applications/Example.app/Contents/MacOS/Example"));
                var scroller = new ScrollViewer { Content = editor, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                var window = new Window { Width = 680, Height = 640, Content = scroller };
                window.Show(); Dispatcher.UIThread.RunJobs();
                try
                {
                    var targets = editor.FindControl<TargetCaptureEditor>("TargetEditor")!;
                    var apply = targets.FindControl<Button>("ApplyRuleButton")!;
                    apply.BringIntoView(); Dispatcher.UIThread.RunJobs();
                    var bottom = apply.TranslatePoint(new Point(0, apply.Bounds.Height), scroller)!.Value.Y;
                    Assert.That(bottom, Is.LessThanOrEqualTo(scroller.Viewport.Height + 1));
                    Assert.That(targets.FindControl<TextBox>("TargetName")!.Bounds.Width, Is.GreaterThan(250));
                    Assert.That(targets.FindControl<NumericUpDown>("TargetThreshold")!.Bounds.Width, Is.GreaterThan(60));
                    if (output is not null)
                    {
                        using var bitmap = new RenderTargetBitmap(new PixelSize(680, 640));
                        bitmap.Render(window); bitmap.Save(Path.Combine(output, $"targeted-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
                finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }

}
