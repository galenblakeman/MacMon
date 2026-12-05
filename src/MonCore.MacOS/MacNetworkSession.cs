namespace MonCore.MacOS;

/// <summary>Observed counter deltas since monitoring the current interface began.</summary>
internal sealed class MacNetworkSession
{
    private string _id = "";
    private ulong? _received = 0, _sent = 0, _priorReceived, _priorSent;

    internal (ulong? Received, ulong? Sent) Observe(MacActivitySnapshot activity)
    {
        if (_id != activity.NetworkId)
        {
            _id = activity.NetworkId;
            _received = _sent = 0;
            _priorReceived = _priorSent = null;
        }
        if (_id.Length == 0) return (null, null);
        var received = Add(ref _received, ref _priorReceived, activity.Received);
        var sent = Add(ref _sent, ref _priorSent, activity.Sent);
        return (received, sent);
    }

    private static ulong? Add(ref ulong? total, ref ulong? prior, ulong? current)
    {
        if (current is { } now && prior is { } before)
        {
            if (now < before) total = 0; // Counter reset starts a new directional baseline.
            else try { total = checked(total + (now - before)); }
                catch (OverflowException) { total = null; }
        }
        prior = current;
        return current is null ? null : total;
    }
}
