namespace MacMon.Runtime;

public sealed record MacDevice(string Id, string Name);
public sealed record MacDevices(MacMonitorOptions Requested, string PrimaryMode, string SecondaryMode,
    bool PrimaryPresent, bool SecondaryPresent, bool InterfacePresent, bool GpuPresent,
    string? ObservedInterfaceId, string? ObservedGpuId, IReadOnlyList<MacDevice> Disks,
    IReadOnlyList<MacDevice> Interfaces, IReadOnlyList<MacDevice> Gpus, bool Truncated);

public sealed record MacTemperature(string Id, string Name, double Celsius, string Source);
public sealed record MacFan(string Id, string Name, double Rpm);
public sealed record MacDiskTemperature(string Status, string? DeviceId, double? Celsius, DateTimeOffset? ObservedAtUtc);
public sealed record MacSensors(string Status, Guid Generation, DateTimeOffset? ObservedAtUtc, bool Fresh,
    MacTemperature? Cpu, MacTemperature? Gpu, string GpuAssociation, int? FanCount, bool? Fanless,
    IReadOnlyList<MacFan> Fans, MacDiskTemperature PrimaryDisk, MacDiskTemperature SecondaryDisk);

public sealed record MacTrafficEntry(MacIdentity Identity, string SegmentId, string Name, bool IsCurrent,
    long ReceivedBytes, long SentBytes, double? ReceiveBytesPerSecond, double? SendBytesPerSecond);
public sealed record MacTraffic(Guid SessionId, bool Fresh, double? AgeSeconds, string Quality, string IncompleteReasons, string Scope,
    IReadOnlyList<MacTrafficEntry> Processes);
