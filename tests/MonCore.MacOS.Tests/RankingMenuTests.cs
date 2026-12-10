using Avalonia.Controls;
using Avalonia.Interactivity;
using System.Reflection;
using MonCore.Monitoring;
using Avalonia.Headless.NUnit;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class RankingMenuTests
{
    [AvaloniaTest]
    public void GpuHeaderFollowsCpuAndSelectsPersistentGpuSort()
    {
        var main = new MainWindow();
        var cpu = main.FindControl<Button>("ProcessCpuHeader")!;
        var gpu = main.FindControl<Button>("ProcessGpuHeader")!;
        var combo = main.FindControl<ComboBox>("ProcessSortBox")!;
        Assert.That(Grid.GetColumn(gpu), Is.EqualTo(Grid.GetColumn(cpu) + 1));
        gpu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That((combo.SelectedItem as ComboBoxItem)?.Content, Is.EqualTo("GPU"));
        Assert.That(gpu.Content?.ToString(), Is.EqualTo("GPU % ▾"));
        Assert.That(cpu.Classes.Contains("sorted"), Is.False);
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        Assert.That(typeof(MainWindow).GetProperty("Sort", flags)!.GetValue(main), Is.EqualTo(ProcessSort.Gpu));
        var saved = (MacPreferences)typeof(MainWindow).GetMethod("PreferencesSnapshot", flags)!.Invoke(main, null)!;
        Assert.That(saved.Normalized(null).ProcessSort, Is.EqualTo(6));
    }

    [AvaloniaTest]
    public void RankingChoicesUseRequestedOrderAndNameOnlyWithAllRows()
    {
        var main = new MainWindow();
        var limit = main.FindControl<ComboBox>("ProcessLimitBox")!;
        var process = main.FindControl<ComboBox>("ProcessSortBox")!;
        var jobs = main.FindControl<LaunchdView>("JobsView")!;
        string[] Labels(ComboBox box) => box.Items.OfType<ComboBoxItem>().Select(c => c.Content!.ToString()!).ToArray();
        limit.SelectedIndex = Array.IndexOf(TablePresentation.Limits, 0); jobs.RowLimit = 0;
        Assert.That(Labels(process), Is.EqualTo(new[] { "CPU", "GPU", "Memory", "I/O", "Threads", "Name" }));
        Assert.That(Labels(jobs.FindControl<ComboBox>("JobSort")!), Is.EqualTo(new[] { "CPU", "Memory", "I/O", "Name" }));
        Assert.That(Labels(main.FindControl<ComboBox>("UsageSortBox")!), Is.EqualTo(new[] { "CPU time", "GPU %", "I/O", "Processes", "Last active" }));
        process.SelectedIndex = 5; jobs.SortIndex = 0;
        limit.SelectedIndex = Array.IndexOf(TablePresentation.Limits, 5); jobs.RowLimit = 5;
        Assert.That(Labels(process), Does.Not.Contain("Name"));
        Assert.That(Labels(jobs.FindControl<ComboBox>("JobSort")!), Does.Not.Contain("Name"));
        Assert.That(process.SelectedIndex, Is.Zero);
        Assert.That(jobs.SortIndex, Is.EqualTo(3));

    }
}
