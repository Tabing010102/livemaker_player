using System.Text;

namespace LiveMaker.Core.Text;

/// <summary>One-based LiveMaker string operations over a Unicode string's legacy byte view.</summary>
public sealed class LegacyByteView
{
    // Reserved internal sentinels; each represents exactly one byte, not a Unicode glyph.
    public const char LeadBytePlaceholder = '\uFDD0';
    public const char TrailBytePlaceholder = '\uFDD1';
    private readonly Encoding encoding;

    public LegacyByteView(Encoding? encoding = null)
    {
        var selected = encoding ?? LmEncoding.Cp932;
        this.encoding = Encoding.GetEncoding(selected.CodePage,
            EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public int Length(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var length = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            length = checked(length + Width(rune));
        }
        return length;
    }

    // Native DB setters use StrLCopy: clamp the byte count at assignment, stop at NUL,
    // and keep a partial final character. FixStr is a separate, explicit script operation.
    internal string FixedField(string value, int capacity)
    {
        int nul = value.IndexOf('\0', StringComparison.Ordinal);
        if (nul >= 0) value = value[..nul];
        if (NativeStringBytes.Original(value, encoding) is { } raw)
            return raw.Length <= capacity ? value : NativeStringBytes.Decode(raw.AsSpan(0, capacity), encoding);
        int position = 0, chars = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            int left = capacity - position;
            if (left == 0) return value[..chars];
            int width = Width(rune);
            if (width > left)
            {
                var wire = Encoding.GetEncoding(encoding.CodePage, EncoderFallback.ReplacementFallback, DecoderFallback.ExceptionFallback);
                var prefix = value[..chars];
                var bytes = wire.GetBytes(value[..(chars + rune.Utf16SequenceLength)]);
                Array.Resize(ref bytes, Math.Min(bytes.Length, wire.GetByteCount(prefix) + left));
                return NativeStringBytes.Remember(prefix + new string(LeadBytePlaceholder, left), encoding, bytes);
            }
            position += width; chars += rune.Utf16SequenceLength;
        }
        return value;
    }

    public string Copy(string value, int index, int? count = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (index < 1 || count <= 0)
        {
            return string.Empty;
        }
        var start = (long)index - 1;
        var end = count.HasValue ? start + count.Value : long.MaxValue;
        var position = 0L;
        var result = new StringBuilder();
        foreach (var rune in value.EnumerateRunes())
        {
            var width = Width(rune);
            var next = position + width;
            if (position >= end)
            {
                break;
            }
            if (next > start)
            {
                if (position >= start && next <= end)
                {
                    result.Append(rune.ToString());
                }
                else
                {
                    var remaining = (int)(Math.Min(next, end) - Math.Max(position, start));
                    result.Append(position >= start ? LeadBytePlaceholder : TrailBytePlaceholder, remaining);
                }
            }
            position = next;
        }
        return result.ToString();
    }

    public string Delete(string value, int index, int? count = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (index < 1 || count <= 0 || index > Length(value))
        {
            return value;
        }
        var prefix = Copy(value, 1, index - 1);
        if (!count.HasValue || (long)index + count.Value > int.MaxValue)
        {
            return prefix;
        }
        return prefix + Copy(value, index + count.Value);
    }

    /// <summary>Inserts source into value before the one-based byte index, clamped to either end.</summary>
    public string Insert(string source, string value, int index)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(value);
        var before = Math.Clamp((long)index - 1, 0, Length(value));
        return Copy(value, 1, (int)before) + source + Copy(value, checked((int)before + 1));
    }

    /// <summary>Returns a one-based byte position, or zero if absent (including an empty needle).</summary>
    public int Pos(string needle, string value)
    {
        ArgumentNullException.ThrowIfNull(needle);
        ArgumentNullException.ThrowIfNull(value);
        var found = needle.Length == 0 ? -1 : value.IndexOf(needle, StringComparison.Ordinal);
        return found < 0 ? 0 : checked(Length(value[..found]) + 1);
    }

    public static string FixStr(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.TrimEnd(LeadBytePlaceholder);
    }

    public static int JLength(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.EnumerateRunes().Count();
    }

    public static string JCopy(string value, int index, int? count = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (index < 1 || count <= 0)
        {
            return string.Empty;
        }
        var result = new StringBuilder();
        foreach (var rune in value.EnumerateRunes().Skip(index - 1).Take(count ?? int.MaxValue))
        {
            result.Append(rune.ToString());
        }
        return result.ToString();
    }

    public static string JDelete(string value, int index, int? count = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (index < 1 || count <= 0)
        {
            return value;
        }
        return JCopy(value, 1, index - 1) +
            (!count.HasValue || (long)index + count.Value > int.MaxValue ? string.Empty : JCopy(value, index + count.Value));
    }

    public static string JInsert(string source, string value, int index)
    {
        ArgumentNullException.ThrowIfNull(source);
        var before = (int)Math.Clamp((long)index - 1, 0, JLength(value));
        return JCopy(value, 1, before) + source + JCopy(value, checked(before + 1));
    }

    public static int JPos(string needle, string value)
    {
        ArgumentNullException.ThrowIfNull(needle);
        ArgumentNullException.ThrowIfNull(value);
        var found = needle.Length == 0 ? -1 : value.IndexOf(needle, StringComparison.Ordinal);
        return found < 0 ? 0 : JLength(value[..found]) + 1;
    }

    private int Width(Rune rune)
    {
        if (rune.Value is LeadBytePlaceholder or TrailBytePlaceholder)
        {
            return 1;
        }
        Span<char> chars = stackalloc char[2];
        var count = rune.EncodeToUtf16(chars);
        try
        {
            return encoding.GetByteCount(chars[..count]);
        }
        catch (EncoderFallbackException)
        {
            return 2;
        }
    }
}
