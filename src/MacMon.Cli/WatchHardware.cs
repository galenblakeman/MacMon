using System.Text.Json;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

public static partial class InteractiveWatch
{
    internal static TerminalTable HardwareTable(MacHardware hardware)
    {
        static string Details(object value) => JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true });
        static int Count(object value) => JsonSerializer.SerializeToElement(value).GetArrayLength();
        return new(["Specification", "Summary"], [
            new("system", ["System", hardware.Model ?? "—"], $"Model: {hardware.Model}\nModel identifier: {hardware.ModelIdentifier}\nmacOS: {hardware.OsVersion} ({hardware.OsBuild})"),
            new("cpu", ["Processor", hardware.Processor ?? "—"], $"Processor: {hardware.Processor}\nPhysical cores: {hardware.PhysicalCores}\nLogical cores: {hardware.LogicalCores}"),
            new("memory", ["Memory", TerminalAppearance.Bytes(hardware.MemoryBytes)], Details(hardware.MemoryModules)),
            new("gpu", ["Graphics adapters", Count(hardware.Graphics) + " adapters"], Details(hardware.Graphics)),
            new("disks", ["Whole disks", Count(hardware.Disks) + " disks"], Details(hardware.Disks)),
            new("volumes", ["Mounted volumes", Count(hardware.Volumes) + " volumes"], Details(hardware.Volumes)),
            new("networks", ["Network interfaces", Count(hardware.Networks) + " interfaces"], Details(hardware.Networks))
        ], $"Observed {hardware.ObservedAtUtc.ToLocalTime():T} · R refresh · unavailable: {string.Join(", ", hardware.UnavailableSections)} · identifiers omitted");
    }
}
