using System.Globalization;
using System.Text;

namespace LiveMaker.Cli.Commands;

internal sealed record LsbCliOptions(string Path, Encoding Encoding, bool ShowText, bool Json, string? OfficialDirectory)
{
    public static LsbCliOptions Parse(string[] arguments, bool dump)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(932);
        string? path = null;
        var show = false;
        var json = false;
        string? official = null;
        for (var i = 0; i < arguments.Length; i++)
        {
            switch (arguments[i])
            {
                case "--encoding" when i + 1 < arguments.Length:
                    var value = arguments[++i];
                    encoding = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var codePage)
                        ? Encoding.GetEncoding(codePage) : Encoding.GetEncoding(value);
                    break;
                case "--show-text" when dump: show = true; break;
                case "--json" when !dump: json = true; break;
                case "--official-dir" when !dump && i + 1 < arguments.Length: official = arguments[++i]; break;
                default:
                    if (arguments[i].StartsWith('-') || path is not null)
                        throw new ArgumentException($"Unknown or extra argument: {arguments[i]}");
                    path = arguments[i];
                    break;
            }
        }
        return new(path ?? throw new ArgumentException("Missing input path."), encoding, show, json, official);
    }
}
