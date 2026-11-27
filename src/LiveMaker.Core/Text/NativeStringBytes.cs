using System.Runtime.CompilerServices;
using System.Text;

namespace LiveMaker.Core.Text;

/// <summary>Delphi AnsiStrings in save data may contain incomplete or undefined characters.</summary>
internal static class NativeStringBytes
{
    // VM variables, frame parameters and DB cells pass strings by reference. Keep the exceptional
    // spelling on that value, not on a table/row index or on the (possibly ambiguous) display text.
    private sealed record Spelling(int CodePage, byte[] Bytes);
    private static readonly ConditionalWeakTable<string, Spelling> spellings = new();

    internal static byte[]? Original(string text, Encoding encoding) =>
        spellings.TryGetValue(text, out var spelling) && spelling.CodePage == encoding.CodePage ? spelling.Bytes : null;
    internal static (int CodePage, byte[] Bytes)? Original(string text) => spellings.TryGetValue(text, out var s) ? (s.CodePage, s.Bytes) : null;

    internal static bool SameValue(string a, string b) => ReferenceEquals(a, b) || a == b &&
        (!spellings.TryGetValue(a, out var x) || !spellings.TryGetValue(b, out var y) || x.CodePage == y.CodePage && x.Bytes.AsSpan().SequenceEqual(y.Bytes));

    internal static string Remember(string text, Encoding encoding, byte[] bytes)
    {
        var key = new string(text.AsSpan()); // distinct even when two broken byte strings look identical
        spellings.Add(key, new(encoding.CodePage, bytes));
        return key;
    }

    internal static string Decode(ReadOnlySpan<byte> bytes, Encoding encoding)
    {
        try { return encoding.GetString(bytes); }
        catch (DecoderFallbackException)
        {
            var display = Encoding.GetEncoding(encoding.CodePage); // includes Windows' CP932 duplicate mappings
            var text = encoding.CodePage == 932 && EndsWithLead(bytes)
                ? display.GetString(bytes[..^1]) + LegacyByteView.LeadBytePlaceholder : display.GetString(bytes);
            return Remember(text, encoding, bytes.ToArray());
        }
    }

    private static bool EndsWithLead(ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
            if (bytes[i] is >= 0x81 and <= 0x9f or >= 0xe0 and <= 0xfc)
            {
                if (i + 1 == bytes.Length) return true;
                if (bytes[i + 1] is >= 0x40 and <= 0x7e or >= 0x80 and <= 0xfc) i++;
            }
        return false;
    }
}
