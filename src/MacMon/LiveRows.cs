using System.Collections.ObjectModel;

namespace MacMon;

internal static class LiveRows
{
    // Apply membership and ranking changes without resetting the item source.
    internal static void Reconcile<T, TKey>(ObservableCollection<T> displayed, IReadOnlyList<T> next,
        Func<T, TKey> key, Action<T, T> refresh) where T : class where TKey : notnull
    {
        var wanted = next.Select(key).ToHashSet();
        for (var i = displayed.Count - 1; i >= 0; i--)
            if (!wanted.Contains(key(displayed[i]))) displayed.RemoveAt(i);
        var previous = displayed.ToDictionary(key);
        for (var i = 0; i < next.Count; i++)
        {
            var item = next[i];
            if (!previous.TryGetValue(key(item), out var retained)) { displayed.Insert(i, item); continue; }
            refresh(retained, item);
            if (!ReferenceEquals(displayed[i], retained)) displayed.Move(displayed.IndexOf(retained), i);
        }
    }
}
