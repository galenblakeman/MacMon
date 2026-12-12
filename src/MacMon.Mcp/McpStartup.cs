using MacMon.Runtime;

namespace MacMon.Mcp;

internal static class McpStartup
{
    internal static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error,
        Func<MacMonitorOptions, Task> runServer)
    {
        if (args is ["--help"] or ["-h"])
        {
            output.WriteLine("MacMon MCP: stdio monitoring and opt-in incident recording. Options: --disk ID|auto --disk2 ID|none --interface ID|auto --gpu ID|auto --sensors --traffic. Configuration is fixed for this server process; no GUI preferences are changed.");
            return 0;
        }
        MacMonitorOptions options;
        try { options = MacMonitorOptions.Parse(args); }
        catch (ArgumentException) { error.WriteLine("Invalid startup options. Use --help."); return 2; }
        await runServer(options);
        return 0;
    }
}
