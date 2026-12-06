using System.Globalization;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal static class InvestigationReport
{
    internal static void Render(MacInvestigation data, TextWriter output, bool noColor)
    {
        string N(double? value) => TerminalAppearance.Number(value);
        void Table(string[] columns, TerminalRow[] rows, string note) => TerminalAppearance.RenderReport(new(columns, rows, note), output, noColor);
        Table(["Metric", "Selected UTC", "Value", "Peak", "Observations", "Gaps"],
            [new("selection", [data.Metric, data.SelectedUtc.ToString("O"), N(data.SelectedValue), N(data.Peak), data.Observations.ToString(), data.Gaps.ToString()], "")], CliText.Get("Resource unit") + ": " + data.ResourceUnit);
        if (data.Trigger is { } trigger)
            Table(["Metric", "Threshold", "Hold seconds", "Value", "Unit"], [new("trigger", [trigger.Metric, N(trigger.Threshold), trigger.HoldSeconds.ToString(CultureInfo.CurrentCulture), N(trigger.Value), trigger.Unit], "")], CliText.Get("Saved trigger"));
        Table(["Window", "Average", "Observations"], new[] { ("Before", data.Before), ("During", data.During), ("After", data.After) }
            .Select(row => new TerminalRow(row.Item1, [CliText.Get(row.Item1), N(row.Item2.Average), row.Item2.Observations.ToString()], "")).ToArray(), CliText.Get("Adjacent ten-second windows; missing readings stay unavailable."));
        Table(["Name", "PID", "Value"], data.Contributors.Select(row => new TerminalRow(row.Process.Identity.StartToken,
            [row.Process.Name, row.Process.Identity.Pid.ToString(), N(row.Value)], "")).ToArray(), CliText.Get("Contributors") + " · " + data.ContributorUnit);
        Table(["Name", "PID", "Before", "During", "After", "Change"], data.ProcessChanges.Select(row => new TerminalRow(row.Process.Identity.StartToken,
            [row.Process.Name, row.Process.Identity.Pid.ToString(), N(row.Before.Average), N(row.During.Average), N(row.After.Average), N(row.Change)], "")).ToArray(), CliText.Get("Process changes") + " · " + data.ContributorUnit);
        Table(["Name", "PID", "State"], data.Started.Select(p => new TerminalRow(p.Identity.StartToken, [p.Name, p.Identity.Pid.ToString(), CliText.Get("Started")], ""))
            .Concat(data.Stopped.Select(p => new TerminalRow(p.Identity.StartToken, [p.Name, p.Identity.Pid.ToString(), CliText.Get("Stopped")], ""))).ToArray(), CliText.Get("Observed lifetime changes"));
        Table(["UTC", "Source", "Kind", "Application", "Index", "Approximate"], data.Events.Select((row, i) => new TerminalRow(i.ToString(),
            [row.Event.TimestampUtc.ToString("O"), row.Event.Source, row.Event.Kind, row.Event.Application ?? "—", row.ObservationIndex?.ToString() ?? "—", CliText.Get(row.Approximate ? "Yes" : "No")], "")).ToArray(),
            CliText.Get("Coverage") + ": " + string.Join(" · ", data.Coverage.Select(c => c.Source + " " + c.Status)) + " · " + CliText.Get("Limited") + ": " + CliText.Get(data.EventsLimited ? "Yes" : "No"));
    }
}
