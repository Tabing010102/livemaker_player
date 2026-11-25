namespace LiveMaker.Media.Diagnostics;

/// <summary>Owner-thread LRU. Trimming is explicit so a caller can finish collecting scene references first.</summary>
public sealed class BudgetCache<TKey, TValue> where TKey : notnull
{
    private sealed class Entry(TKey key, TValue value, long bytes, long now)
    {
        public readonly TKey Key = key;
        public readonly TValue Value = value;
        public long Bytes = bytes, LastUse = now;
        public bool WasPinned;
    }
    private readonly CacheLifetime lifetime;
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
    public int Count => entries.Count;
    public IEnumerable<KeyValuePair<TKey, TValue>> Entries => entries.Select(p => new KeyValuePair<TKey, TValue>(p.Key, p.Value.Value.Value));
    public CacheStatistics Statistics => new(entries.Count, bytes, hits, misses, evictions, BudgetBytes, pinnedBytes);
    public BudgetCache(long budgetBytes, IEqualityComparer<TKey>? comparer = null, CacheLifetime? lifetime = null)
    {
        BudgetBytes = budgetBytes; entries = new(comparer); this.lifetime = lifetime ?? new();
    }
    public bool TryGet(TKey key, out TValue value)
    {
        if (entries.TryGetValue(key, out var node))
        {
            hits++; node.Value.LastUse = lifetime.Now; lru.Remove(node); lru.AddLast(node); value = node.Value.Value; return true;
        }
        misses++; value = default!; return false;
    }
    public void Set(TKey key, TValue value, long size)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        Remove(key);
        entries.Add(key, lru.AddLast(new Entry(key, value, size, lifetime.Now))); bytes = checked(bytes + size);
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
        bytes = checked(bytes - node.Value.Bytes + size); node.Value.Bytes = size;
    }
    public void Trim(Func<TKey, TValue, bool>? pinned = null)
    {
        trimPending = false;
        pinnedBytes = 0;
        long now = lifetime.Now;
        for (var node = lru.First; node is not null;)
        {
            var next = node.Next;
            var entry = node.Value;
            bool held = pinned?.Invoke(entry.Key, entry.Value) == true;
            // The first census after release starts a fresh idle interval, even for a long-held
            // hidden asset. Do not reorder lookups in the budget LRU or rearm pressure checks.
            if (held || entry.WasPinned) entry.LastUse = now;
            entry.WasPinned = held;
            if (held) pinnedBytes += entry.Bytes;
            else if (bytes > BudgetBytes || lifetime.Expired(now, entry.LastUse)) { Remove(entry.Key); evictions++; }
            node = next;
        }
    }
    public void Clear() { foreach (var key in entries.Keys.ToArray()) Remove(key); pinnedBytes = 0; }
}
