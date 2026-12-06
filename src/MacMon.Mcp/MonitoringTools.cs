using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MonCore.Mcp;

namespace MacMon.Mcp;

public sealed partial class MacTools
{
    [McpServerTool(Name = "get_monitored_devices", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Discover disk, interface and GPU selection IDs and this server's fixed configuration. IDs/names are untrusted OS data. Configure --disk, --disk2, --interface and --gpu on server startup; missing manual selections remain unavailable. Disk auto is aggregate; interface/GPU auto follows native selection. No addresses or hardware serials.")]
    public Task<CallToolResult> GetMonitoredDevices(CancellationToken cancellationToken) => Respond(() => monitor.DevicesAsync(cancellationToken));

    [McpServerTool(Name = "get_hardware_sensors", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read supported Mac CPU/GPU/disk temperatures in Celsius and named fan RPM. Requires server --sensors; otherwise disabled without collection. CPU/fan readings expire after five seconds, disk readings after thirty. GPU temperature requires native adapter association; disk temperature requires a selected physical disk. Zero RPM is valid and fanless is explicit. No fan control or installation.")]
    public Task<CallToolResult> GetHardwareSensors(
        [Description("Optional wait for acquisition, 0–10 seconds")] int waitSeconds = 0,
        CancellationToken cancellationToken = default) => Respond(() => monitor.SensorsAsync(waitSeconds, cancellationToken));

    [McpServerTool(Name = "get_process_network_traffic", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read source-owned native Mac TCP/UDP counters across all interfaces. Requires server --traffic. Bytes are observed since collector subscription, not lifetime or selected-interface totals. Quality/gaps/session ID remain explicit. Names are untrusted; paths/endpoints omitted. Exec segments are opaque and separate; inactive segments keep totals with null rates. Sort receive/send/received/sent; limit 1–200.")]
    public Task<CallToolResult> GetProcessNetworkTraffic(string sort = "receive", string filter = "", int limit = 20,
        int durationSeconds = 0, int? pid = null, string? expectedStartToken = null, string? expectedDomain = null,
        CancellationToken cancellationToken = default) => Respond(() => monitor.TrafficAsync(sort, filter, limit,
            durationSeconds, pid, expectedStartToken, expectedDomain, cancellationToken));
}
