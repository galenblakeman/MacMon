using MonCore.Monitoring;

namespace MacMon;

public sealed record CaptureRuleTarget(bool Job, string Target)
{
    public CaptureMetric Metric => Job ? CaptureMetric.ServiceCpu : CaptureMetric.ApplicationCpu;
    public bool Valid => NativeCaptureValues.ValidTarget(new(Metric, true, 90, 10) { Target = Target });
    public MacCaptureOptions Apply(MacCaptureOptions options)
    {
        if (!Valid) throw new ArgumentException("Invalid capture target.", nameof(Target));
        options = options.Normalized();
        return options with { Rules = options.Rules.Select(rule => rule.Metric == Metric
            ? rule with { Target = Target, Enabled = true } : rule).ToArray() };
    }
}
