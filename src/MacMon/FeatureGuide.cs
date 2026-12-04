namespace MacMon;

public enum GuideDestination { Processes, Jobs, Usage, Connections, LogicalProcessors, Monitoring, Captures, Export }
public sealed record GuideTopic(string TitleKey, string DescriptionKey, GuideDestination Destination)
{
    public string Title => UiText.Get(TitleKey);
    public string Description => UiText.Get(DescriptionKey);
    public string ActionName => UiText.Format("Show me: {0}", Title);
}
public static class FeatureGuide
{
    public static IReadOnlyList<GuideTopic> Topics { get; } = [
        new GuideTopic("Find a busy process", "Rank Processes by CPU, memory or disk I/O. Search, group exact executables and pin rows. Properties describe the observed lifetime; ending a process requires confirmation.", GuideDestination.Processes),
        new GuideTopic("Follow jobs and workers", "Jobs shows loaded jobs in your current bootstrap context. Expand a row for observed workers, or include them in approximate totals. Other job hosts and unobserved workers are excluded. Job controls require a fresh check and confirmation.", GuideDestination.Jobs),
        new GuideTopic("Review session usage", "Usage keeps observed CPU time and disk I/O by executable, including exited apps. Not attributed holds machine activity that cannot be assigned. Reset starts a new accounting period.", GuideDestination.Usage),
        new GuideTopic("Inspect connections and traffic", "Connections groups observed TCP and UDP endpoints by exact executable. Optional traffic adds receive/send rates and byte windows. Partial coverage is marked ≈; missing readings remain unavailable.", GuideDestination.Connections),
        new GuideTopic("Compare logical processors", "Logical processors shares the chart time range and capture navigation. Each processor uses a fixed 0–100% scale. Missing intervals remain gaps; processor indices do not identify efficiency or performance cores.", GuideDestination.LogicalProcessors),
        new GuideTopic("Configure history and peaks", "Monitoring controls retention independently of chart range, gauge peak windows, disks, network interface and optional per-app traffic. Shorter retention or memory limits can shorten byte windows.", GuideDestination.Monitoring),
        new GuideTopic("Capture a spike", "Capture freezes inspection while sampling continues. Click or use arrow keys to select a retained moment; Live returns to current readings. Automatic capture rules can save bounded local reports and optionally notify you.", GuideDestination.Captures),
        new GuideTopic("Export observations", "CSV export uses raw units and all retained observations in the chosen range, independently of table filters. Usage covers its accounting period. Exported addresses, process names and paths can be sensitive.", GuideDestination.Export)
    ];
}
