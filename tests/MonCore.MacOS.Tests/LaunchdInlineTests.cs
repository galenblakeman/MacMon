using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class LaunchdInlineTests
{
    private static readonly LaunchdContext Context = new(Guid.NewGuid(), 501, "Aqua");
    private static ProcessUsage Process(int pid, long start, int parent = 0) => new(pid, start, "Worker " + pid, 3, 1024, 40)
    { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ParentProcessId = parent, ImagePath = "/example/" + pid };
    private static MonitorSample Sample(params ProcessUsage[] processes) => new(DateTimeOffset.UnixEpoch, 6, processes, 0,
        MonotonicTimestamp: Stopwatch.GetTimestamp());
    private static LaunchdJob Job(ProcessUsage process, string label = "org.example.inline") => new(new(Context, label), process.ProcessId, 0, process.Identity);

    [Test]
    public void InlineRowsRespectJobBoundariesExactLifetimesAndDoNotAffectJobRanking()
    {
        var root = Process(42, 100); var child = Process(43, 200, 42); var other = Process(44, 300, 42);
        var job = Job(root); var snapshot = new LaunchdSnapshot(DateTimeOffset.UnixEpoch, Context, [job, Job(other, "other")]);
        var sample = Sample(root, child, other, Process(45, 400, 44), Process(46, 50, 42));
        var rows = LaunchdPresentation.Rows(snapshot, sample, true, "", 0, 3);
        var expanded = LaunchdInlineWorkers.Apply(rows, snapshot, sample, true, new HashSet<LaunchdJobId> { job.Id }, [sample], 3);
        Assert.That(expanded.Select(row => row.Job), Is.EqualTo(rows.Select(row => row.Job)));
        var inline = expanded.Single(row => row.Job.Id == job.Id);
        Assert.That(inline.InlineWorkers.Select(worker => worker.Process.ProcessId), Is.EqualTo(new[] { 42, 43 }));
        Assert.That(inline.InlineWorkers[0].IsHost, Is.True); Assert.That(inline.InlineWorkers[1].Depth, Is.EqualTo(1));
        Assert.That(inline.InlineWorkers[1].Trail.Values, Is.EqualTo(new double?[] { 3 }));
        var reused = sample with { Processes = [root, child with { CreationTicks = 999 }] };
        var updatedRows = LaunchdPresentation.Rows(snapshot, reused, true, "", 0, 3);
        var changed = LaunchdInlineWorkers.Apply(updatedRows, snapshot, reused, true, new HashSet<LaunchdJobId> { job.Id }, [sample], 3);
        Assert.That(changed.Single(row => row.Job.Id == job.Id).InlineWorkers[1].Trail.Values, Is.EqualTo(new double?[] { null }));
        Assert.That(LaunchdInlineWorkers.Apply(rows, snapshot, sample, false, new HashSet<LaunchdJobId> { job.Id }, [], 3).All(row => !row.Expanded), Is.True);
        Assert.That(LaunchdInlineWorkers.Apply(rows, snapshot, sample, true, new HashSet<LaunchdJobId>(), [], 3).All(row => !row.Expanded), Is.True);
        Assert.That(LaunchdInlineWorkers.Apply(rows, snapshot, sample, true, new HashSet<LaunchdJobId> { job.Id }, [], 4).Single(row => row.Job.Id == job.Id).InlineWorkers[0].Trail.Values, Is.Empty);
    }

    [Test]
    public void InlineWorkersHaveAVisibleBudgetAcrossMultipleExpandedJobs()
    {
        var hosts = Enumerable.Range(1, 6).Select(i => Process(i + 40, 100)).ToArray();
        var jobs = hosts.Select((host, i) => Job(host, "job" + i)).ToArray();
        var children = hosts.SelectMany((host, index) => Enumerable.Range(0, 600).Select(i => Process(1000 + index * 600 + i, 200, host.ProcessId))).ToArray();
        var sample = Sample([.. hosts, .. children]); var snapshot = new LaunchdSnapshot(sample.Timestamp, Context, jobs);
        var rows = LaunchdPresentation.Rows(snapshot, sample, true, "", 0, 0);
        var expanded = LaunchdInlineWorkers.Apply(rows, snapshot, sample, true, jobs.Select(job => job.Id).ToHashSet(), [], 3);
        Assert.That(expanded.Sum(row => row.InlineWorkers.Count), Is.EqualTo(LaunchdInlineWorkers.MaximumVisibleWorkers));
        Assert.That(expanded.All(row => row.WorkersTruncated), Is.True);
    }

    [AvaloniaTest]
    public async Task SelectedJobWorkerScopeKeepsOtherLoadedHostsAsBoundaries()
    {
        var root = Process(42, 100); var child = Process(43, 200, 42); var other = Process(44, 300, 42);
        var job = Job(root); var snapshot = new LaunchdSnapshot(DateTimeOffset.Now, Context, [job, Job(other, "other")]);
        var view = new LaunchdView(_ => Task.FromResult(snapshot));
        try
        {
            view.IncludeWorkers = true; view.ObserveLiveSample(Sample(root, child, other, Process(45, 400, 44)));
            await view.Refresh();
            var list = view.FindControl<ListBox>("JobList")!;
            list.SelectedItem = ((IEnumerable<LaunchdRow>)list.ItemsSource!).Single(row => row.Job.Id == job.Id);
            Assert.That(view.FindControl<TextBlock>("JobScope")!.Text, Does.Contain("1 observed workers"));
        }
        finally { await view.Stop(); }
    }

    [AvaloniaTest]
    public async Task WorkerRefreshKeepsUnchangedVisualsAndReplacesReusedLifetimes()
    {
        var root = Process(42, 100); var child = Process(43, 200, 42); var job = Job(root);
        var snapshot = new LaunchdSnapshot(DateTimeOffset.Now, Context, [job]);
        var view = new LaunchdView(_ => Task.FromResult(snapshot));
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            window.Show(); view.ObserveLiveSample(Sample(root, child)); await view.Refresh();
            view.SetActive(true); view.SetExpanded(job.Id, true); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            var list = view.FindControl<ListBox>("JobList")!;
            LaunchdRow Row() => ((IEnumerable<LaunchdRow>)list.ItemsSource!).Single();
            var workers = Row().InlineWorkers;
            var host = workers[0]; var originalChild = workers[1];
            var hostBorder = view.GetVisualDescendants().OfType<Border>().Single(b => b.Focusable && b.DataContext == host);
            var border = view.GetVisualDescendants().OfType<Border>().Single(b => b.Focusable && b.DataContext == workers[1]);
            view.ObserveLiveSample(Sample(root, child with { CpuPercent = 17 }));
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            Assert.That(Row().InlineWorkers, Is.SameAs(workers));
            Assert.That(workers[1].Cpu, Is.EqualTo("17.0%"));
            Assert.That(view.GetVisualDescendants().OfType<Border>().Single(b => b.Focusable && b.DataContext == workers[1]), Is.SameAs(border));
            Assert.That(border.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "17.0%"), Is.True);
            view.ObserveLiveSample(Sample(root, child with { CreationTicks = 201 }));
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            Assert.That(Row().InlineWorkers, Is.SameAs(workers));
            Assert.That(workers[1], Is.Not.SameAs(originalChild), "A reused PID must replace the old worker binding.");
            Assert.That(workers[1].Process.CreationTicks, Is.EqualTo(201));
            Assert.That(view.GetVisualDescendants().OfType<Border>().Single(b => b.Focusable && b.DataContext == host), Is.SameAs(hostBorder));
        }
        finally { await view.Stop(); window.Close(); }
    }

    [AvaloniaTest]
    public async Task RepeatedExpandedWorkerRefreshReleasesCollapsedVisuals()
    {
        var root = Process(42, 100);
        var processes = new[] { root }.Concat(Enumerable.Range(43, 40).Select(pid => Process(pid, 200, 42))).ToArray();
        var job = Job(root);
        var snapshot = new LaunchdSnapshot(DateTimeOffset.Now, Context, [job]);
        var view = new LaunchdView(_ => Task.FromResult(snapshot)) { IncludeWorkers = true };
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            window.Show(); view.ObserveLiveSample(Sample(processes)); await view.Refresh();
            view.SetActive(true); view.SetExpanded(job.Id, true);
            var replaced = new List<WeakReference>();
            for (var i = 0; i < 120; i++)
            {
                RefreshAndRemember(view, processes, replaced, i < 10);
            }
            view.SetExpanded(job.Id, false); Dispatcher.UIThread.RunJobs();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            TestContext.WriteLine($"Replaced objects retained: {replaced.Count(reference => reference.IsAlive)} / {replaced.Count}; heap {GC.GetTotalMemory(true)}");
            Assert.That(replaced.Count(reference => reference.IsAlive), Is.Zero,
                "Collapsed worker visual trees must be collectible while Jobs remains open.");
        }
        finally { await view.Stop(); window.Close(); }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void RefreshAndRemember(LaunchdView view, ProcessUsage[] processes, List<WeakReference> replaced, bool remember)
    {
        if (remember)
        {
            foreach (var border in view.GetVisualDescendants().OfType<Border>().Where(border => border.DataContext is InlineJobWorker && border.Focusable))
                replaced.Add(new(border));
        }
        view.ObserveLiveSample(Sample(processes)); Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
    }

    [AvaloniaTest]
    public async Task InlineExpansionKeepsWorkerMenusReadOnlyAndRendersInBothLanguages()
    {
        var root = Process(42, 100); var child = Process(43, 200, 42); var job = Job(root);
        var snapshot = new LaunchdSnapshot(DateTimeOffset.Now, Context, [job]); var controls = 0;
        foreach (var language in LocalizationTests.SupportedLanguages)
        {
            UiText.Apply(language);
            var view = new LaunchdView(_ => Task.FromResult(snapshot), (_, _, _) =>
            { controls++; return Task.FromResult(new LaunchdControlResult(LaunchdControlStatus.Requested)); });
            var window = new Window { Content = view, Width = 800, Height = 520 };
            try
            {
                window.Show(); view.ObserveLiveSample(Sample(root, child)); await view.Refresh();
                var list = view.FindControl<ListBox>("JobList")!;
                var row = ((IEnumerable<LaunchdRow>)list.ItemsSource!).Single(); list.SelectedItem = row; Dispatcher.UIThread.RunJobs();
                var expander = view.GetVisualDescendants().OfType<Button>().Single(button => button.DataContext is LaunchdRow && button.Content?.ToString() == "▸");
                Assert.That(ButtonIcon.GetKind(expander), Is.Null);
                expander.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                row = ((IEnumerable<LaunchdRow>)list.ItemsSource!).Single(); Assert.That(row.Expanded, Is.True);
                Assert.That(row.InlineWorkers.Count, Is.EqualTo(2));
                var workerBorder = view.GetVisualDescendants().OfType<Border>().First(border => border.DataContext is InlineJobWorker && border.Focusable);
                workerBorder.RaiseEvent(new Avalonia.Input.ContextRequestedEventArgs()); Dispatcher.UIThread.RunJobs();
                Assert.That(workerBorder.ContextMenu!.Items.OfType<MenuItem>().Select(item => item.Header),
                    Is.EqualTo(new[] { UiText.Get("Properties"), UiText.Get("Copy details") }));
                workerBorder.ContextMenu.Close();
                Assert.That(controls, Is.Zero); Assert.That(view.FindControl<Button>("StopJob")!.IsEnabled, Is.True);
                var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
                if (output is not null)
                {
                    Directory.CreateDirectory(output); using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, "inline-workers-" + language + ".png"), PngBitmapEncoderOptions.Default);
                }
                view.SetExpanded(job.Id, false); Assert.That(((IEnumerable<LaunchdRow>)list.ItemsSource!).Single().InlineWorkers, Is.Empty);
            }
            finally { await view.Stop(); window.Close(); UiText.Apply("en"); }
        }
    }
}
