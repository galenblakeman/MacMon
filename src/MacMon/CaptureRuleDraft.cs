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
        var rules = options.Rules.Where(rule => rule.Metric != Metric || rule.Enabled || rule.Target.Length > 0).ToList();
        if (rules.Any(rule => rule.Metric == Metric && rule.Target == Target)) return options;
        if (rules.Count(rule => rule.Metric == Metric) >= MacCaptureOptions.MaximumTargetsPerMetric)
            throw new InvalidOperationException("Target rule limit reached.");
        rules.Add(CaptureRuleSetting.Defaults.First(rule => rule.Metric == Metric) with { Target = Target, Enabled = true });
        return (options with { Rules = rules }).Normalized();
    }
}
