namespace MacMon.Mcp;

// MCP host limits are stricter than the shared recorder's general-purpose limits.
internal static class McpCapturePolicy
{
    internal static void Validate(string filePath, int duration, bool threshold, int hold)
    {
        ValidateAbsolutePath(filePath);
        ValidateDuration(duration, threshold);
        ValidateHold(hold, duration);
        if (!threshold && hold != 1) throw new ArgumentException("A timed recording requires the default hold.");
    }

    private static void ValidateAbsolutePath(string path)
    {
        if (path is null || !Path.IsPathFullyQualified(path)) throw new ArgumentException("Choose an absolute local path.");
    }

    private static void ValidateDuration(int duration, bool threshold)
    {
        var maximum = threshold ? 3600 : 300;
        if (duration < 1 || duration > maximum) throw new ArgumentException("Invalid recording duration.");
    }

    private static void ValidateHold(int hold, int duration)
    {
        if (hold is < 1 or > 300 || hold > duration) throw new ArgumentException("Invalid recording hold.");
    }

    internal static void ValidateWatchRequest(string folder, int maxCaptures)
    {
        ValidateAbsolutePath(folder);
        if (maxCaptures is < 1 or > 20) throw new ArgumentException("Invalid watch capture count.");
        if (folder.Length > 4096 || folder.Any(char.IsControl)) throw new ArgumentException("Invalid watch folder.");
    }
}
