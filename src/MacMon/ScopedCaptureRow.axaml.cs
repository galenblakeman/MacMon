using Avalonia.Automation;
using Avalonia.Controls;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class ScopedCaptureRow : UserControl
{
    private CaptureMetric _metric = CaptureMetric.ApplicationCpu;
    public CaptureMetric Metric
    {
        get => _metric;
        set
        {
            _metric = value;
            RuleLabel.Bind(TextBlock.TextProperty, UiText.Bind(value switch
            {
                CaptureMetric.ApplicationCpu => "Application CPU", CaptureMetric.ApplicationMemory => "Application memory",
                CaptureMetric.ApplicationNetwork => "Application network", CaptureMetric.ServiceCpu => "Job CPU",
                CaptureMetric.ServiceMemory => "Job memory", CaptureMetric.ServiceNetwork => "Job network", _ => "CPU"
            }));
            var rule = CaptureRuleSetting.Defaults.First(item => item.Metric == value);
            Threshold.FormatString = rule.IsNetwork ? "0.####" : "0.0";
            Threshold.Minimum = rule.IsNetwork ? 0.0125m : 1;
            Threshold.Maximum = (decimal)(CaptureRuleSetting.MaximumThreshold(value) / (rule.IsNetwork ? 8 : 1));
            Threshold.Increment = rule.IsNetwork ? 0.125m : 1;
            UnitLabel.Bind(TextBlock.TextProperty, UiText.Bind(rule.IsNetwork ? "MB/s" : rule.IsMemory ? "MiB" : "% of one core"));
            TargetPath.Bind(TextBox.PlaceholderTextProperty, UiText.Bind(rule.IsService ? "Job label" : "Executable path"));
            AutomationProperties.SetName(EnabledRule, RuleLabel.Text);
            AutomationProperties.SetName(Threshold, UiText.Format("{0} threshold", RuleLabel.Text));
            AutomationProperties.SetName(Duration, UiText.Format("{0} duration seconds", RuleLabel.Text));
            AutomationProperties.SetName(TargetPath, UiText.Format("{0} target", RuleLabel.Text));
        }
    }
    public ScopedCaptureRow() { InitializeComponent(); Metric = _metric; }
    internal void FocusTarget() => TargetPath.Focus();
    internal bool TargetIsValid => EnabledRule.IsChecked != true || NativeCaptureValues.ValidTarget(Value);
    internal void Load(CaptureRuleSetting rule)
    {
        Metric = rule.Metric;
        EnabledRule.IsChecked = rule.Enabled; TargetPath.Text = rule.Target;
        Threshold.Value = (decimal)(rule.Threshold / (rule.IsNetwork ? 8 : 1)); Duration.Value = rule.Seconds;
    }
    internal CaptureRuleSetting Value => new CaptureRuleSetting(Metric, EnabledRule.IsChecked == true,
        (double)(Threshold.Value ?? 1) * (Metric is CaptureMetric.ApplicationNetwork or CaptureMetric.ServiceNetwork ? 8 : 1),
        (int)(Duration.Value ?? 1)) { Target = TargetPath.Text ?? "" }.Normalized();
}
