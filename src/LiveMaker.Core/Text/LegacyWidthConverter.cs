using System.Text;

namespace LiveMaker.Core.Text;

/// <summary>The native CP932 width table, independent of the OS locale and Unicode compatibility normalization.</summary>
public static class LegacyWidthConverter
{
    private const string Kana = "。「」、・ヲァィゥェォャュョッーアイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワン゛゜";
    private const string VoicedBase = "カキクケコサシスセソタチツテトハヒフヘホ";
    private const string Voiced = "ガギグゲゴザジズゼゾダヂヅデドバビブベボ";
    private static readonly Dictionary<char, string> Narrow = BuildNarrow();

    private static char Wide(char value) => value switch
    {
        ' ' => '　', '"' => '”', '\'' => '’', '\\' => '￥', '`' => '‘',
        >= '!' and <= '~' => (char)(value + 0xfee0),
        >= '｡' and <= 'ﾟ' => Kana[value - '｡'], _ => value
    };

    private static Dictionary<char, string> BuildNarrow()
    {
        var result = new Dictionary<char, string>();
        for (char c = ' '; c <= '~'; c++) result[Wide(c)] = c.ToString();
        for (char c = '｡'; c <= 'ﾟ'; c++) result[Wide(c)] = c.ToString();
        for (var i = 0; i < Voiced.Length; i++) result[Voiced[i]] = result[VoicedBase[i]] + 'ﾞ';
        for (var i = 0; i < 5; i++) result["パピプペポ"[i]] = result["ハヒフヘホ"[i]] + 'ﾟ';
        return result;
    }

    public static string ToWide(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i]; var wide = Wide(c);
            if (c is >= '｡' and <= 'ﾟ' && i + 1 < text.Length)
            {
                var voiced = VoicedBase.IndexOf(wide, StringComparison.Ordinal);
                var semi = "ハヒフヘホ".IndexOf(wide, StringComparison.Ordinal);
                if (text[i + 1] == 'ﾞ' && voiced >= 0) { wide = Voiced[voiced]; i++; }
                else if (text[i + 1] == 'ﾟ' && semi >= 0) { wide = "パピプペポ"[semi]; i++; }
            }
            // Native HanToZen drops unmapped single-byte control characters.
            if (c >= ' ') result.Append(wide);
        }
        return result.ToString();
    }

    public static string ToNarrow(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text) result.Append(Narrow.GetValueOrDefault(c, c.ToString()));
        return result.ToString();
    }
}
