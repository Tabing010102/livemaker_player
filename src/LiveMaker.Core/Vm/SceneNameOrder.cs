using System.Text;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Vm;

/// <summary>Native ordinary-sibling tie break: CompareStr, unsigned CP932 bytes (16D065 -> 18824).</summary>
public static class SceneNameOrder
{
    internal static byte[] Key(string name)
    {
        try { return [0, .. LmEncoding.Cp932.GetBytes(name)]; }
        // Unicode-only authored names have no native CP932 representation. Keep a deterministic,
        // disjoint extension range rather than collapsing them to replacement question marks.
        // The leading encoding tag is separate from the bytes: CP932 itself permits FF.
        catch (EncoderFallbackException) { return [1, .. Encoding.UTF8.GetBytes(name)]; }
    }
    public static int Compare(string left, string right) => Key(left).AsSpan().SequenceCompareTo(Key(right));
    internal static IComparer<SceneObject> Objects { get; } = Comparer<SceneObject>.Create((a, b) =>
        a.SiblingNameOrderKey.AsSpan().SequenceCompareTo(b.SiblingNameOrderKey));
}
