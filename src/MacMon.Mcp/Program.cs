using MacMon.Mcp;
using MacMon.Runtime;

return await McpStartup.RunAsync(args, Console.Out, Console.Error,
    options => McpServerHost.RunAsync(new MacMonitor(options)));
