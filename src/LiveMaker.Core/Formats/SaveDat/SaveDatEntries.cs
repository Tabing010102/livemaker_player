using System.Collections.ObjectModel;

namespace LiveMaker.Core.Formats.SaveDat;

/// <summary>Preserve native order and duplicate names; a mounted save: lookup selects the first match.</summary>
public sealed class SaveDatEntries : Collection<SaveDatEntry>
{
    public SaveDatEntries() : base(new List<SaveDatEntry>()) { }
    private Dictionary<string, SaveDatEntry>? first;
    internal SaveDatEntry? Find(string key)
    {
        if (first is null)
        {
            first = new(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in Items) first.TryAdd(entry.Name, entry);
        }
        return first.GetValueOrDefault(key);
    }
    protected override void InsertItem(int index, SaveDatEntry item)
    {
        base.InsertItem(index, item);
        if (index == Count - 1) first?.TryAdd(item.Name, item); else first = null;
    }
    protected override void RemoveItem(int index) { base.RemoveItem(index); first = null; }
    protected override void SetItem(int index, SaveDatEntry item) { base.SetItem(index, item); first = null; }
    protected override void ClearItems() { base.ClearItems(); first = null; }
    public int RemoveAll(Predicate<SaveDatEntry> predicate)
    {
        int removed = ((List<SaveDatEntry>)Items).RemoveAll(predicate);
        if (removed > 0) first = null;
        return removed;
    }
}
