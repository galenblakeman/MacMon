using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Threading;
using MonCore.MacOS;

namespace MacMon;

public sealed record FanChannelChoice(string? Id, string Label)
{ public override string ToString() => Label; }

public sealed partial class SettingsWindow
{
    private Dictionary<string, string> _gpuFanDraft = new(StringComparer.Ordinal);
    private string? _fanGpuTarget;
    private bool _refreshingFans;
    private void InitializeDeviceSelections(MacPreferences preferences, IReadOnlyList<MacGpuChoice> gpus,
        string? activeGpuId, Func<MacSensorSnapshot>? sensors)
    {
        _gpuFanDraft = MacPreferences.FanChannels(preferences.GpuFanChannels);
        var choices = new[] { new MacGpuChoice("", UiText.Get("Automatic · busiest readable GPU")) }.Concat(gpus).ToList();
        if (preferences.GpuId is { } missing && choices.All(g => g.Id != missing))
            choices.Add(new(missing, missing + " · " + UiText.Get("Unavailable")));
        GpuChoice.ItemsSource = choices;
        GpuChoice.ItemTemplate = new FuncDataTemplate<MacGpuChoice>((choice, _) => new TextBlock
            { Text = choice?.Name, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
        GpuChoice.SelectedItem = choices.First(c => c.Id == (preferences.GpuId ?? ""));
        CpuFanChoice.ItemTemplate = GpuFanChoice.ItemTemplate = new FuncDataTemplate<FanChannelChoice>((choice, _) =>
            new TextBlock { Text = choice?.Label, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
        string? Target() => (GpuChoice.SelectedItem as MacGpuChoice)?.Id is { Length: > 0 } id ? id :
            activeGpuId ?? (gpus.Count == 1 ? gpus[0].Id : null);
        void Refresh()
        {
            if (CpuFanChoice.IsDropDownOpen || GpuFanChoice.IsDropDownOpen) return;
            var selectedCpu = CpuFanChoice.Items.Count == 0 ? preferences.CpuFanId : (CpuFanChoice.SelectedItem as FanChannelChoice)?.Id;
            var selectedGpu = (GpuFanChoice.SelectedItem as FanChannelChoice)?.Id;
            var snapshot = sensors?.Invoke() ?? MacSensorSnapshot.Off;
            var fans = snapshot.IsFresh(System.Diagnostics.Stopwatch.GetTimestamp()) ? snapshot.Fans : [];
            var target = Target();
            if (_fanGpuTarget != target) selectedGpu = target is null ? null : _gpuFanDraft.GetValueOrDefault(target);
            _fanGpuTarget = target;
            _refreshingFans = true;
            try
            {
                Populate(CpuFanChoice, fans, selectedCpu, "Automatic · highest fan speed");
                Populate(GpuFanChoice, fans, selectedGpu, "Automatic · unavailable");
                GpuFanChoice.IsEnabled = target is { Length: > 0 } && gpus.Any(g => g.Id == target);
            }
            finally { _refreshingFans = false; }
            var name = gpus.FirstOrDefault(g => g.Id == target)?.Name ?? UiText.Get("Unavailable");
            FanChoiceStatus.Text = UiText.Format("GPU fan channel: {0}", name);
            GpuChoiceStatus.Text = gpus.Any(g => g.Id == target) ? name : UiText.Get("GPU readings are unavailable for this selection.");
        }
        GpuChoice.SelectionChanged += (_, _) => Refresh();
        GpuFanChoice.SelectionChanged += (_, _) =>
        {
            if (_refreshingFans || _fanGpuTarget is null) return;
            if ((GpuFanChoice.SelectedItem as FanChannelChoice)?.Id is { } id) _gpuFanDraft[_fanGpuTarget] = id;
            else _gpuFanDraft.Remove(_fanGpuTarget);
        };
        Refresh();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        Opened += (_, _) => timer.Start(); Closed += (_, _) => timer.Stop();
    }
    private static void Populate(ComboBox box, IReadOnlyList<MacSensorFan> fans, string? selected, string automatic)
    {
        var choices = new[] { new FanChannelChoice(null, UiText.Get(automatic)) }
            .Concat(fans.GroupBy(f => f.Id).Where(g => g.Count() == 1).Select(g => new FanChannelChoice(g.Key, g.Single().Name))).ToList();
        if (selected is not null && choices.All(c => c.Id != selected)) choices.Add(new(selected, selected + " · " + UiText.Get("Unavailable")));
        // Avoid replacing items every second while their identity and names are unchanged.
        if (box.Items.OfType<FanChannelChoice>().SequenceEqual(choices))
        { box.SelectedItem = box.Items.OfType<FanChannelChoice>().First(c => c.Id == selected); return; }
        box.ItemsSource = choices; box.SelectedItem = choices.First(c => c.Id == selected);
    }
    private Dictionary<string, string> SelectedGpuFanChannels() => MacPreferences.FanChannels(_gpuFanDraft);
}
