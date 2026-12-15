using Avalonia.Media;

namespace MacMon.PerformanceTests;

internal sealed record PerformanceNavigationItem(string Label, string Title, Geometry Icon, string State)
{
    public bool HasState => State.Length > 0;
    public string DisplayLabel => Label + (HasState ? " · " + State : "");
    public override string ToString() => Label;
}
