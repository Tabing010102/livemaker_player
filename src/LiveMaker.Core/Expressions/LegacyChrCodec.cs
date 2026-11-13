using System.Text;

namespace LiveMaker.Core.Expressions;

/// <summary>Lossless intermediate bytes for Chr-built expressions. Unpaired low surrogates never represent displayed text.</summary>
internal sealed class LegacyChrCodec(Encoding encoding)
{
    public string Character(int code)
    {
        byte[] bytes = [(byte)code];
        try { return encoding.GetString(bytes); }
        catch (DecoderFallbackException) { return string.Concat(bytes.Select(b => (char)(0xdc00 + b))); }
    }
    public int Ordinal(string text) => text.Length == 0 ? 0 : text[0] is >= '\udc00' and <= '\udcff'
        ? text[0] - 0xdc00 : encoding.GetBytes(LiveMaker.Core.Text.LegacyByteView.JCopy(text, 1, 1))[0];
    public string Concat(string left, string right)
    {
        var text = left + right;
        if (!text.Any(c => c is >= '\udc00' and <= '\udcff')) return text;
        var result = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var current = text[i];
            if (char.IsHighSurrogate(current) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            { result.Append(current).Append(text[++i]); continue; }
            if (current is >= '\udc00' and <= '\udcff' && i + 1 < text.Length)
            {
                byte? next = text[i + 1] is >= '\udc00' and <= '\udcff' ? (byte)(text[i + 1] - 0xdc00) : SingleByte(text[i + 1]);
                if (next is { } trail)
                {
                    try { result.Append(encoding.GetString([(byte)(current - 0xdc00), trail])); i++; continue; }
                    catch (DecoderFallbackException) { }
                }
            }
            result.Append(current);
        }
        return result.ToString();
    }
    private byte? SingleByte(char value)
    {
        try { var bytes = encoding.GetBytes([value]); return bytes.Length == 1 ? bytes[0] : null; }
        catch (EncoderFallbackException) { return null; }
    }
}
