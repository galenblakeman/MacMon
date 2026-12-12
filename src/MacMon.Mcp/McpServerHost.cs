using System.Diagnostics;
using MacMon.Mcp;
using MacMon.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MacMon.Mcp;

internal static class McpServerHost
{
    internal static async Task RunAsync(MacMonitor monitor, CancellationToken cancellationToken = default)
    {
        Trace.Listeners.Clear();
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], DisableDefaults = true });
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        await using var ownedMonitor = monitor;
        await using var tools = new MacTools(monitor);
        builder.Services.AddSingleton(monitor);
        builder.Services.AddSingleton(tools);
        builder.Services.AddMcpServer().WithStdioServerTransport().WithTools(tools);
        await builder.Build().RunAsync(cancellationToken);
    }
}
