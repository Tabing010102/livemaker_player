namespace LiveMaker.Media.Diagnostics;

/// <summary>Owner-thread LRU. Trimming is explicit so a caller can finish collecting scene references first.</summary>
public sealed class BudgetCache<TKey, TValue> where TKey : notnull
{
    private sealed record Entry(TKey Key, TValue Value, long Bytes);
    private readonly Dictionary<TKey, LinkedListNode<Entry>> entries;
    private readonly LinkedList<Entry> lru = new();
    private long bytes, hits, misses, evictions, pinnedBytes;
    private bool trimPending;
    public long BudgetBytes
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (value < field) trimPending = true;
            field = value;
        }
    }
    /// <summary>Growth or a lower budget warrants an immediate pass. Otherwise the previous overage
    /// was all pinned: the caller can recheck when references change or on a bounded interval.</summary>
    public bool NeedsTrim(bool recheckPins) => bytes > BudgetBytes && (trimPending || recheckPins);
    public Action<TKey, TValue>? Removed { get; set; }
    public IEnumerable<KeyValuePair<TKey, TValue>> Entries => entries.Select(p => new KeyValuePair<TKey, TValue>(p.Key, p.Value.Value.Value));
    public CacheStatistics Statistics => new(entries.Count, bytes, hits, misses, evictions, BudgetBytes, pinnedBytes);
    public BudgetCache(long budgetBytes, IEqualityComparer<TKey>? comparer = null)
    {
        BudgetBytes = budgetBytes; entries = new(comparer);
    }
    public bool TryGet(TKey key, out TValue value)
    {
        if (entries.TryGetValue(key, out var node))
        {
            hits++; lru.Remove(node); lru.AddLast(node); value = node.Value.Value; return true;
        }
        misses++; value = default!; return false;
    }
    public void Set(TKey key, TValue value, long size)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        Remove(key);
        entries.Add(key, lru.AddLast(new Entry(key, value, size))); bytes = checked(bytes + size);
        trimPending = true; // Including replacement by another entry of the same size.
    }
    public bool Remove(TKey key)
    {
        if (!entries.Remove(key, out var node)) return false;
        lru.Remove(node); bytes -= node.Value.Bytes; Removed?.Invoke(key, node.Value.Value); return true;
    }
    public void UpdateSize(TKey key, long size)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        if (!entries.TryGetValue(key, out var node) || size == node.Value.Bytes) return;
        if (size > node.Value.Bytes) trimPending = true;
        bytes = checked(bytes - node.Value.Bytes + size); node.Value = node.Value with { Bytes = size };
    }
    public void Trim(Func<TKey, TValue, bool>? pinned = null)
    {
        trimPending = false;
        pinnedBytes = 0;
        for (var node = lru.First; node is not null;)
        {
            var next = node.Next;
            if (pinned?.Invoke(node.Value.Key, node.Value.Value) == true) pinnedBytes += node.Value.Bytes;
            else if (bytes > BudgetBytes) { Remove(node.Value.Key); evictions++; }
            node = next;
        }
    }
    public void Clear() { foreach (var key in entries.Keys.ToArray()) Remove(key); pinnedBytes = 0; }
}
