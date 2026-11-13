using System.Globalization;
using System.Text;
using System.Xml.Linq;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Core.Formats.Lpm;

public static class LpmReader
{
    public static LpmDocument Read(ReadOnlyMemory<byte> bytes, Encoding? encoding = null)
    {
        var doc = new LpmDocument { OriginalBytes = bytes.ToArray() };
        if (bytes.Span.StartsWith("LivePrevMenu"u8)) ReadBinary(bytes, doc, encoding);
        else ReadXml(bytes, doc, encoding);
        return doc;
    }

    private static void ReadXml(ReadOnlyMemory<byte> bytes, LpmDocument doc, Encoding? encoding)
    {
        var xml = MediaReader.Xml(bytes, encoding);
        var root = xml.Root;
        if (root?.Name.LocalName != "PrevMenu") throw new InvalidDataException("Missing PrevMenu root.");
        doc.Xml = xml;
        doc.Version = MediaReader.Number((string?)root.Element("Version"));
        doc.Width = MediaReader.Number((string?)root.Element("Width"), 640);
        doc.Height = MediaReader.Number((string?)root.Element("Height"), 480);
        doc.BackgroundFile = (string?)root.Element("BGFile") ?? "";
        doc.Buttons = root.Elements("Button").Elements("Item").Select(item => new LpmButton
        {
            Fields = item.Elements().ToDictionary(e => e.Name.LocalName, e => e.Value, StringComparer.Ordinal),
        }).ToArray();
    }

    private static void ReadBinary(ReadOnlyMemory<byte> bytes, LpmDocument doc, Encoding? encoding)
    {
        var r = new MediaReader(bytes, encoding); r.Take(12);
        int v = MediaReader.Number(Encoding.ASCII.GetString(r.Take(3)));
        if (v is < 100 or > 106) throw new NotSupportedException($"Unsupported binary LPM version {v}.");
        doc.Version = v; doc.Width = r.Int(); doc.Height = r.Int();
        int count = r.Count(100_000);
        var buttons = new List<LpmButton>(count); doc.Buttons = buttons;
        for (int i = 0; i < count; i++)
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            void Number(string key) => fields[key] = r.Int().ToString(CultureInfo.InvariantCulture);
            void Text(string key) => fields[key] = r.String();
            Number("Left"); Number("Top"); Text("Path");
            fields["CapMask"] = r.Byte().ToString(CultureInfo.InvariantCulture);
            Text("Name"); Text("InImagePath"); Text("OutImagePath"); Text("SettleImagePath");
            if (v > 100) Text("DisImagePath");
            if (v > 102) { Text("DisInImagePath"); Text("DisOutImagePath"); }
            Text("InPrevPath"); Text("OutPrevPath"); Text("SettlePrevPath");
            if (v > 101) { Text("DisInPrevPath"); Text("DisOutPrevPath"); }
            Number("PrevLeft"); Number("PrevTop"); Text("CursorPath");
            if (v > 103)
            {
                Text("DownImagePath"); Text("DownInImagePath"); Text("DownOutImagePath");
                Text("DownInPrevPath"); Text("DownOutPrevPath");
                Number("Group");
            }
            if (v > 104) Text("DownOnPrevPath");
            if (v > 105) Text("DownOffPrevPath");
            buttons.Add(new LpmButton { Fields = fields });
        }
        r.End();
    }
}
