using MonCore.Monitoring;

namespace MonCore.MacOS;

/// <summary>System resources without process, connection, traffic, probe or sensor collection.</summary>
public sealed class MacResourceTrendSampler : IDisposable
{
    private readonly MacFrameSource _source = new(new DarwinSystemReader(resourcesOnly: true), maximumInterval: 5);
    public MonitorSample Sample()
    {
        try
        {
            var sample = _source.Capture(new SamplingOptions()).Full;
            return sample with { ResourceOnly = true, Resources = sample.Resources with { ProcessCount = null } };
        }
        catch { _source.Reset(); throw; }
    }
    public void Reset() => _source.Reset();
    public void Dispose() => _source.Dispose();
}
