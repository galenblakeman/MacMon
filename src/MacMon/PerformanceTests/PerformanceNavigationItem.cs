using Avalonia.Media;

namespace MacMon.PerformanceTests;

internal sealed record PerformanceNavigationItem(string Label, Geometry Icon, string State)
{
    public bool HasState => State.Length > 0;
    public override string ToString() => Label;
}
