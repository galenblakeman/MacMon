using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon.Runtime;

internal sealed record MacCollectorMetadata(IReadOnlyList<MacDiskChoice> Disks, IReadOnlyList<MacNetworkChoice> Interfaces,
    IReadOnlyList<MacGpuChoice> Gpus, MacSensorSnapshot Sensors, MacDiskSensorSnapshot DiskSensors);

internal interface IMacHostSource : IFrameSource
{
    void Configure(MacMonitorOptions options);
    MacCollectorMetadata Metadata { get; }
}

/// <summary>Publishes side metadata on the same collector pass as its frame; never read a live collector from a request.</summary>
internal sealed class MacConfiguredSource : IFrameSource
{
    private readonly IFrameSource _source;
    private readonly Func<MacMonitorOptions>? _currentOptions;
    private MacMonitorOptions _applied;
    private readonly Action<CapturedFrame, MacCollectorMetadata> _publish;
    internal MacConfiguredSource(IFrameSource source, MacMonitorOptions options, Action<CapturedFrame, MacCollectorMetadata> publish, Func<MacMonitorOptions>? currentOptions = null)
    {
        _source = source; _publish = publish; _applied = options; _currentOptions = currentOptions;
        try
        {
            if (source is MacFrameSource mac)
            {
                mac.PrimaryDiskId = options.DiskId; mac.SecondaryDiskId = options.SecondaryDiskId;
                mac.NetworkInterfaceId = options.InterfaceId; mac.GpuId = options.GpuId;
                mac.HardwareSensorsEnabled = options.Sensors; mac.PerAppTrafficEnabled = options.Traffic;
            }
            else if (source is IMacHostSource host) host.Configure(options);
        }
        catch { source.Dispose(); throw; }
    }
    public CapturedFrame Capture(SamplingOptions options)
    {
        if (_currentOptions?.Invoke() is { } requested && requested != _applied)
        {
            if (_source is MacFrameSource macSource) macSource.PerAppTrafficEnabled = requested.Traffic;
            else if (_source is IMacHostSource hostSource) hostSource.Configure(requested);
            _applied = requested;
        }
        var frame = _source.Capture(options) with { };
        var metadata = _source switch
        {
            MacFrameSource mac => new MacCollectorMetadata(mac.DiskChoices.ToArray(), mac.NetworkInterfaces.ToArray(),
                mac.GpuChoices.ToArray(), mac.Sensors, mac.DiskSensors),
            IMacHostSource host => host.Metadata,
            _ => null
        };
        if (metadata is not null) _publish(frame, metadata);
        return frame;
    }
    public void Reset() => _source.Reset();
    public void Dispose() => _source.Dispose();
}
