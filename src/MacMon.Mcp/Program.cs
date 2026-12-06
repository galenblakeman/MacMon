using System.Diagnostics;
using MacMon.Mcp;
using MacMon.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("MacMon MCP: stdio monitoring and opt-in incident recording. Options: --disk ID|auto --disk2 ID|none --interface ID|auto --gpu ID|auto --sensors --traffic. Configuration is fixed for this server process; no GUI preferences are changed.");
    return 0;
}
MacMonitorOptions options;
try { options = MacMonitorOptions.Parse(args); }
catch (ArgumentException) { Console.Error.WriteLine("Invalid startup options. Use --help."); return 2; }
Trace.Listeners.Clear();
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], DisableDefaults = true });
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
await using var monitor = new MacMonitor(options);
await using var tools = new MacTools(monitor);
builder.Services.AddSingleton(monitor);
builder.Services.AddSingleton(tools);
builder.Services.AddMcpServer().WithStdioServerTransport().WithTools(tools);
await builder.Build().RunAsync();
return 0;
