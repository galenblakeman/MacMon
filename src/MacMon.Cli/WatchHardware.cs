using System.Text.Json;
using System.Text.RegularExpressions;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

public static partial class InteractiveWatch
{
    internal static TerminalTable HardwareTable(MacHardware hardware)
    {
        static int Count(object value) => JsonSerializer.SerializeToElement(value).GetArrayLength();
        return new(["Specification", "Summary"], [
            new("system", ["System", hardware.Model ?? "—"], $"Model: {hardware.Model}\nModel identifier: {hardware.ModelIdentifier}\nmacOS: {hardware.OsVersion} ({hardware.OsBuild})"),
            new("cpu", ["Processor", hardware.Processor ?? "—"], $"Processor: {hardware.Processor}\nPhysical cores: {hardware.PhysicalCores}\nLogical cores: {hardware.LogicalCores}"),
            new("memory", ["Memory", TerminalAppearance.Bytes(hardware.MemoryBytes)], HardwareDetails(hardware.MemoryModules)),
            new("gpu", ["Graphics adapters", Count(hardware.Graphics).ToString() + " · " + HardwareSummary(hardware.Graphics)], HardwareDetails(hardware.Graphics)),
            new("disks", ["Whole disks", Count(hardware.Disks).ToString() + " · " + HardwareSummary(hardware.Disks)], HardwareDetails(hardware.Disks)),
            new("volumes", ["Mounted volumes", Count(hardware.Volumes).ToString() + " · " + HardwareSummary(hardware.Volumes)], HardwareDetails(hardware.Volumes)),
            new("networks", ["Network interfaces", Count(hardware.Networks).ToString() + " · " + HardwareSummary(hardware.Networks)], HardwareDetails(hardware.Networks))
        ], $"Observed {hardware.ObservedAtUtc.ToLocalTime():T} · R refresh · unavailable: {string.Join(", ", hardware.UnavailableSections)} · identifiers omitted");
    }
    private static string HardwareSummary(object value) => string.Join(" · ", JsonSerializer.SerializeToElement(value).EnumerateArray().Take(3)
        .Select(item => item.EnumerateObject().FirstOrDefault(p => p.Name is "Model" or "Name" or "FileSystem" or "Type").Value)
        .Select(item => item.ValueKind == JsonValueKind.String ? MacText.Safe(item.GetString()) : "—"));
    internal static string HardwareDetails(object value)
    {
        var rows = JsonSerializer.SerializeToElement(value).EnumerateArray().Select((item, index) =>
            $"{index + 1}\n" + string.Join('\n', item.EnumerateObject().Select(property =>
            {
                var label = Regex.Replace(property.Name, "([a-z])([A-Z])", "$1 $2");
                var text = property.Value.ValueKind switch
                {
                    JsonValueKind.Null => "—",
                    JsonValueKind.True => CliText.Get("Yes"), JsonValueKind.False => CliText.Get("No"),
                    JsonValueKind.Number when property.Name is "Capacity" or "Available" => TerminalAppearance.Bytes(property.Value.GetDouble()),
                    JsonValueKind.Number when property.Name == "LinkSpeed" => TerminalAppearance.Bytes(property.Value.GetDouble(), false).Replace("B", "bit", StringComparison.Ordinal) + "/s",
                    JsonValueKind.Number => property.Value.GetDouble().ToString("N0", System.Globalization.CultureInfo.CurrentCulture),
                    _ => MacText.Safe(property.Value.ToString())
                };
                return CliText.Translate(label) + ": " + text;
            })));
        return string.Join("\n\n", rows);
    }
}
