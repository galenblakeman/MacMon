using System.Diagnostics;
using MacMon.Mcp;
using MacMon.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

if (args.Length > 0)
{
    if (args is ["--help"] or ["-h"])
    {
        Console.WriteLine("MacMon MCP: read-only macOS monitoring over stdio. Run without arguments.");
        return 0;
    }
    Console.Error.WriteLine("Unsupported arguments. Use --help, or run without arguments for stdio MCP.");
    return 2;
}
Trace.Listeners.Clear();
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], DisableDefaults = true });
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddSingleton<MacMonitor>();
builder.Services.AddSingleton<MacTools>();
builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<MacTools>();
await builder.Build().RunAsync();
return 0;
