using Avalonia.Controls;
using Avalonia.Interactivity;
using MonCore.Monitoring;

namespace MacMon;

public sealed record TargetCaptureRow(int Index, string Name, string Summary)
{
    public bool Enabled { get; set; }
}

public sealed partial class TargetCaptureEditor : UserControl
{
    private readonly List<CaptureRuleSetting> _rules = [];
    private int? _editingIndex;
    private bool _loading;
    public TargetCaptureEditor()
    {
        InitializeComponent();
        TargetType.ItemsSource = new[] { UiText.Get("Application"), UiText.Get("Job") };
        TargetMetric.ItemsSource = new[] { UiText.Get("CPU"), UiText.Get("Memory"), UiText.Get("Network") };
        TargetType.SelectedIndex = TargetMetric.SelectedIndex = 0;
        TargetType.SelectionChanged += (_, _) => SetCondition(false);
        TargetMetric.SelectionChanged += (_, _) => SetCondition(true);
        AddRuleButton.Click += (_, _) => OpenEditor();
        DiscardRuleButton.Click += (_, _) => CloseEditor();
        ApplyRuleButton.Click += (_, _) => ApplyRule();
        RemoveRuleButton.Click += (_, _) =>
        {
            if (_editingIndex is { } index) _rules.RemoveAt(index);
            CloseEditor();
        };
        RefreshRows();
    }
    internal IReadOnlyList<CaptureRuleSetting> Rules => _rules.ToArray();
    internal CaptureMetric CurrentMetric => SelectedMetric;
    private CaptureMetric SelectedMetric => (TargetType.SelectedIndex == 1, TargetMetric.SelectedIndex) switch
    {
        (true, 1) => CaptureMetric.ServiceMemory, (true, 2) => CaptureMetric.ServiceNetwork,
        (true, _) => CaptureMetric.ServiceCpu, (false, 1) => CaptureMetric.ApplicationMemory,
        (false, 2) => CaptureMetric.ApplicationNetwork, _ => CaptureMetric.ApplicationCpu
    };
    internal void Load(IEnumerable<CaptureRuleSetting> rules)
    {
        _rules.Clear();
        _rules.AddRange(rules.Where(r => r.IsTargeted && (r.Enabled || !string.IsNullOrWhiteSpace(r.Target))));
        CloseEditor();
    }
    internal void StartTargetRule(CaptureRuleTarget target)
    {
        if (!target.Valid) throw new ArgumentException("Invalid capture target.", nameof(target));
        OpenEditor(seed: target);
    }
    internal string? ValidationError
    {
        get
        {
            if (RuleEditor.IsVisible) return UiText.Get("Add, update, or discard the open rule before saving Preferences.");
            var index = _rules.FindIndex(rule => rule.Enabled && !NativeCaptureValues.ValidTarget(rule));
            if (index < 0) return null;
            OpenEditor(index);
            return UiText.Get("Choose an exact executable path or a job label for each enabled targeted rule.");
        }
    }
    private void RefreshRows()
    {
        TargetRulesList.ItemsSource = _rules.Select((rule, index) => new TargetCaptureRow(index, rule.Target,
            UiText.Get(rule.IsService ? "Job" : "Application") + " · " + UiText.Format("{0} above {1} {2} for {3} s",
                UiText.Get(rule.IsMemory ? "Memory" : rule.IsNetwork ? "Network" : "CPU"),
                (rule.Threshold / (rule.IsNetwork ? 8 : 1)).ToString("G", System.Globalization.CultureInfo.CurrentCulture),
                UiText.Get(rule.IsMemory ? "MiB" : rule.IsNetwork ? "MB/s" : "% of one core"), rule.Seconds)) { Enabled = rule.Enabled }).ToArray();
        NoTargetRules.IsVisible = _rules.Count == 0;
    }
    private void TargetEnabledChanged(object? sender, RoutedEventArgs args)
    {
        if (sender is not CheckBox { DataContext: TargetCaptureRow row } box || row.Enabled == (box.IsChecked == true)) return;
        // Recycled containers may still carry the previous list's row.
        if (!TargetRulesList.Items.Contains(row)) return;
        row.Enabled = box.IsChecked == true;
        _rules[row.Index] = _rules[row.Index] with { Enabled = row.Enabled };
    }
    private void EditRuleClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: TargetCaptureRow row }) OpenEditor(row.Index);
    }
    private void OpenEditor(int? index = null, CaptureRuleTarget? seed = null)
    {
        _editingIndex = index;
        var rule = index is { } existing ? _rules[existing] : null;
        _loading = true;
        TargetType.SelectedIndex = (rule?.IsService ?? seed?.Job) == true ? 1 : 0;
        TargetMetric.SelectedIndex = rule?.IsNetwork == true ? 2 : rule?.IsMemory == true ? 1 : 0;
        TargetName.Text = rule?.Target ?? seed?.Target ?? "";
        _loading = false;
        SetCondition(true, rule);
        EditorHeading.Text = UiText.Get(index.HasValue ? "Edit rule" : "New rule");
        ApplyRuleButton.Content = UiText.Get(index.HasValue ? "Update rule" : "Add to list");
        RemoveRuleButton.IsVisible = index.HasValue;
        EditorError.IsVisible = false;
        AddRuleButton.IsEnabled = TargetRulesList.IsEnabled = false;
        RuleEditor.IsVisible = true;
        RuleEditor.BringIntoView(); TargetName.Focus();
    }
    private void SetCondition(bool reset, CaptureRuleSetting? rule = null)
    {
        if (_loading) return;
        rule ??= CaptureRuleSetting.Defaults.First(r => r.Metric == SelectedMetric);
        TargetNameLabel.Text = UiText.Get(rule.IsService ? "Job label" : "Executable path");
        ThresholdUnit.Text = UiText.Get(rule.IsMemory ? "MiB" : rule.IsNetwork ? "MB/s" : "% of one core");
        TargetThreshold.Minimum = rule.IsNetwork ? 0.0125m : 1;
        TargetThreshold.Maximum = (decimal)(CaptureRuleSetting.MaximumThreshold(rule.Metric) / (rule.IsNetwork ? 8 : 1));
        TargetThreshold.Increment = rule.IsNetwork ? 0.125m : 1;
        TargetThreshold.FormatString = rule.IsNetwork ? "0.####" : "0.0";
        if (!reset) return;
        TargetThreshold.Value = (decimal)(rule.Threshold / (rule.IsNetwork ? 8 : 1));
        TargetDuration.Value = rule.Seconds;
    }
    private void ApplyRule()
    {
        if (TargetThreshold.Value is not { } threshold || TargetDuration.Value is not { } seconds ||
            !ValidThreshold(threshold, seconds))
        { Reject("Enter a valid threshold and a whole number of seconds from 1 to 300.", TargetThreshold); return; }
        var rule = new CaptureRuleSetting(SelectedMetric, _editingIndex is not { } index || _rules[index].Enabled,
            (double)threshold * (SelectedMetric is CaptureMetric.ApplicationNetwork or CaptureMetric.ServiceNetwork ? 8 : 1), (int)seconds)
            { Target = (TargetName.Text ?? "").Trim() };
        if (!NativeCaptureValues.ValidTarget(rule))
        { Reject("Choose an exact executable path or a job label for each enabled targeted rule.", TargetName); return; }
        var others = _rules.Where((r, i) => i != _editingIndex && r.Metric == rule.Metric).ToArray();
        if (others.Any(r => string.Equals(r.Target, rule.Target, StringComparison.Ordinal)))
        { Reject("This metric already has a rule for that target.", TargetName); return; }
        if (others.Length >= MacCaptureOptions.MaximumTargetsPerMetric)
        { EditorError.Text = UiText.Format("Up to {0} targets per metric.", MacCaptureOptions.MaximumTargetsPerMetric); EditorError.IsVisible = true; return; }
        if (_editingIndex is { } existing) _rules[existing] = rule; else _rules.Add(rule);
        CloseEditor();
    }
    private bool ValidThreshold(decimal threshold, decimal seconds) =>
        threshold >= TargetThreshold.Minimum && threshold <= TargetThreshold.Maximum &&
        seconds >= 1 && seconds <= 300 && seconds == decimal.Truncate(seconds);
    private void Reject(string message, Control field)
    { EditorError.Text = UiText.Get(message); EditorError.IsVisible = true; field.BringIntoView(); field.Focus(); }
    private void CloseEditor()
    {
        _editingIndex = null; RuleEditor.IsVisible = false;
        AddRuleButton.IsEnabled = TargetRulesList.IsEnabled = true;
        RefreshRows(); AddRuleButton.Focus();
    }
}
