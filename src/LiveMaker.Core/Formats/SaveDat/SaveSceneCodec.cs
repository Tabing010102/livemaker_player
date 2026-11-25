using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Cinema;

namespace LiveMaker.Core.Formats.SaveDat;

internal sealed partial class SaveStreamReader
{
    internal SaveRecord NewComponent(byte type, int targetVersion, bool tagged)
    {
        version = targetVersion;
        return Component(type, tagged);
    }
    private SaveRecord Scene() => Build("Scene", r =>
    {
        Fields(r, "iii", "Width Height Native_044");
        R(r, "Base0", Component(1, tagged: false));
        R(r, "Base1", Component(1, tagged: false));
        List(r, "NonVisualComponents", () => Component(0, tagged: true));
        List(r, "PendingEvents", () => Build("Event", e =>
        {
            Fields(e, "ssbi", "Script Sender EventType CallDepth");
            Strings(e, "Parameters");
        }));
        S(r, "FocusedComponent");
    });

    private SaveRecord Component(byte type, bool tagged) => Build("Component", r =>
    {
        if (tagged)
        {
            if (create) Add(r, "Type", SaveStorage.Byte, type);
            else type = B(r, "Type");
        }
        var kind = type & 0x7f;
        if (kind is 0 or 10 or > 27) throw new InvalidDataException($"Unknown saved component type {type} at 0x{r.Offset:X}.");
        Fields(r, "siis", "Name Native_010 Native_014 Native_00C");
        if (kind is not (7 or 15 or 17 or 26)) Control(r);
        switch (kind)
        {
            case 1: case 7: case 27: break;
            case 2:
                Fields(r, "iiissbbsbb", "Native_0C0 Native_0C4 Native_0C8 Native_0CC Source Native_0D4 Native_0D5 Native_0D8 Native_0DC Native_0A0");
                if (version >= 140) Fields(r, "ii", "Native_0E0 Native_0E4");
                TrackOverrides(r);
                break;
            case 3:
                Images(r);
                Fields(r, "ssibbsss", "InImage OutImage Native_1A0 Native_1A4 Native_1A5 Native_1A8 Native_1AC SettleImage");
                R(r, "Decorator", Decorator());
                if (version >= 145) S(r, "Text");
                break;
            case 4:
                Fields(r, "sbbbssibibb", "Source Native_0D0 Native_0D1 Native_0D2 Native_0D4 Native_0D8 Index Native_0E8 Native_0E4 Native_0E9 Native_0DC");
                TrackOverrides(r);
                break;
            case 5: case 11:
                Fields(r, "bssibiib", "Native_3DC Text FontName FontSize FontStyle FontColor Native_2E4 Native_28C");
                if (kind == 11) B(r, "Native_120");
                S(r, "Native_0C4");
                if (version >= 200) I(r, "Native_2A4");
                break;
            case 6:
                Fields(r, "iii", "Native_404 Native_0C4 Native_0C8");
                Scale(r, "ZoomX");
                Fields(r, "sb", "Native_60C Native_610");
                Scale(r, "ZoomY");
                break;
            case 8: Images(r); break;
            case 9:
                Fields(r, "siibiibbbb", "FontName Native_0C8 Native_0CC Native_0D0 Native_0DC Native_0E0 Native_0E4 Native_0E5 Native_0E6 Native_0E7");
                Scale(r, "Rotation"); Scale(r, "ZoomX");
                Fields(r, "sssbbsb", "Text Native_114 Source Native_11C Native_11D Native_120 Native_124");
                Scale(r, "ZoomY");
                TrackOverrides(r);
                break;
            case 12:
                Menu(r);
                Fields(r, "iibbbssss", "Native_1F8 Native_1FC Native_200 Native_201 Native_202 Native_204 Native_208 Native_20C Native_210");
                break;
            case 13: Message(r); break;
            case 14:
                Parser(r, "Expression_0C4"); Parser(r, "Expression_0C8"); Parser(r, "Expression_0CC");
                Fields(r, "sb", "Source Native_0E0");
                E(r, "Native_0E8"); E(r, "Native_0F2"); E(r, "Native_0FC");
                Fields(r, "iisbi", "Native_108 Native_114 Native_118 Native_11C Native_120");
                break;
            case 15: Fields(r, "sibbb", "Script Interval Native_020 Native_021 Native_028"); break;
            case 16:
                CustomImage(r);
                Fields(r, "sbbbiiiibssbbb", "Source Native_168 Native_180 Native_169 Native_16C Native_170 Native_178 Index PlayState Native_184 Native_188 Native_190 Native_192 Native_191");
                break;
            case 17:
                Fields(r, "sbbbbbiiiibsbbi", "Source Native_024 Native_044 Native_02C Native_04C Native_04D Native_030 Native_034 Native_03C Index PlayState Native_048 Native_04E Native_04F Native_028");
                break;
            case 18:
                Fields(r, "sssiissbbsbsi", "Source InImage Native_354 Native_0D4 Native_0D8 Native_0E0 Native_0E4 Native_0DC Native_0DD Native_10C Native_0DE Native_0E8 Native_108");
                break;
            case 19: Fields(r, "iiisb", "Native_0C4 Native_0C8 Native_0D4 Native_0D8 Native_0DC"); break;
            case 20:
                CustomImages(r);
                Fields(r, "iissii", "Native_178 Native_17C Source Native_180 Native_184 Native_188");
                TrackOverrides(r);
                break;
            case 21: case 22:
                Fields(r, "sssiiiiibbssssbi", "Source ThumbSource TrackSource Native_0CC Native_0D0 Native_0D4 Native_12C Native_0D8 Native_0DC Native_0DD Native_0E0 Native_124 Native_128 Native_130 Native_134 Native_44C");
                if (version >= 200) I(r, "Native_138");
                if (kind == 22) I(r, "Native_148");
                break;
            case 23:
                Fields(r, "siiiibbiibsi", "Source Native_0C4 Native_0C8 Native_0CC Native_0D0 Native_0D4 Native_0D5 Native_0D8 Native_0DC Native_104 Native_108 Native_44C");
                break;
            case 24:
                Fields(r, "sss", "Source Native_0C4 Native_0C8");
                X(r, "Native_0CC", 8);
                Fields(r, "ibbis", "Native_0D4 Native_0D8 Native_0D9 Native_0DC Native_0E8");
                break;
            case 25:
                Fields(r, "sbbbsssss", "Source Native_0C5 Native_0C6 Native_0C4 Native_0D0 Native_0D4 Native_0CC Native_0C8 Native_0D8");
                Blob(r, "EnabledItems"); Blob(r, "VisibleItems"); Blob(r, "CheckedItems");
                break;
            case 26:
                Fields(r, "sieiieib", "Target Property TargetValue Duration MotionType InitialValue Native_034 Native_042");
                break;
        }
    });

    private void Control(SaveRecord r)
    {
        Fields(r, "iiiiiib", "Native_018 Native_01C Native_020 Native_024 Native_028 Native_02C Native_07C");
        Fields(r, "iiii", "Native_090 Native_094 Native_098 Native_09C");
        Fields(r, "iiiibbi", "Native_080 Native_084 Native_088 Native_08C Native_0A0 Native_030 Native_038");
        X(r, "Native_040_Rect", 16);
        B(r, "Native_074");
        Fields(r, "ssssssssssbsssss", "Native_078 Native_050 Native_054 Native_058 Native_05C Native_060 Native_064 Native_068 Native_06C Native_070 Native_0A1 Native_0A4 Native_0A8 Native_0AC Native_0B0 Native_0B4");
        List(r, "Children", () => Component(0, tagged: true));
    }

    private void Scale(SaveRecord r, string name)
    {
        if (version >= 200) E(r, name); else I(r, name);
    }

    private void CustomImage(SaveRecord r)
    {
        I(r, "Opacity"); Scale(r, "ZoomX"); Scale(r, "Rotation");
        if (version >= 200) B(r, "Native_150");
        Fields(r, "bbb", "Native_0FA Native_0FB Native_0FC");
        Scale(r, "ZoomY");
        if (version >= 140) Fields(r, "ii", "Native_10C Native_110");
        if (version >= 200) I(r, "Native_100");
    }

    private void CustomImages(SaveRecord r)
    {
        CustomImage(r);
        Fields(r, "iiib", "Native_158 Index Native_160 Native_164");
        Parser(r, "AnimationExpression");
    }

    private void Images(SaveRecord r)
    {
        CustomImages(r);
        Fields(r, "bbsss", "Native_174 Native_175 Source Native_17C Native_180");
        TrackOverrides(r);
    }

    private void TrackOverrides(SaveRecord r)
    {
        if (version < 202) return;
        var source = r.Text("Source");
        var tracks = Build("CinemaTracks", group =>
        {
            if (!SaveCinemaTracks.HasTrackStream(source)) return;
            var count = options.ResolveTrackCount?.Invoke(source) ?? throw new InvalidDataException($"Supply the v202 cinema track count for '{source}'.");
            if (count < 0 || count > (data.Length - position) / 4) throw new InvalidDataException("Invalid v202 cinema track count.");
            for (int i = 0; i < count; i++) List(group, i.ToString(System.Globalization.CultureInfo.InvariantCulture), () => Build("ClipOverride", item =>
            {
                var property = (CinemaProperty)I(item, "Property");
                switch (SaveCinemaTracks.Storage(property))
                {
                    case SaveStorage.Byte: B(item, "Value"); break;
                    case SaveStorage.String: S(item, "Value"); break;
                    case SaveStorage.FixedBytes: X(item, "Value", 8); break;
                    case SaveStorage.Int32: I(item, "Value"); break;
                }
            }), 5);
        });
        R(r, "CinemaTracks", tracks);
    }

    private void Parser(SaveRecord r, string name)
    {
        if (create) { Add(r, name, SaveStorage.Parser, new LiveParser()); return; }
        var reader = new LsbBinaryReader(data[position..], options.Encoding, saveStrings: true);
        var value = LiveParser.Read(reader);
        Take(reader.Position);
        Add(r, name, SaveStorage.Parser, value);
    }

    private SaveRecord Decorator() => Build("Decorator", r =>
    {
        Fields(r, "iiiisiib", "Native_010 Native_018 Native_01C Native_020 FontName Native_028 Native_02C Native_030");
        // This native structure is explicitly written as 212 bytes, including padding.
        X(r, "Native_034_StyleBlock", 212);
        Fields(r, "ii", "Native_108 Native_10C");
    });

    private void Menu(SaveRecord r)
    {
        R(r, "NormalDecorator", Decorator()); R(r, "SelectedDecorator", Decorator());
        var text = S(r, "Text").Text;
        Fields(r, "iiiiiii", "Native_0C4 Native_0C8 Native_0D0 Native_0D4 Native_0D8 Native_0DC Native_0E0");
        for (var i = 0; i < 9; i++)
            R(r, $"Image{i}", Build("MenuImage", x => Fields(x, "sbb", "Source Flag0 Flag1")));
        Fields(r, "ssib", "ScrollbarSource NewImageSource Native_1A8 Native_1AC");
        X(r, "ItemFlags", CountDelphiLines(text));
        Fields(r, "sbiisss", "Native_1D4 Native_1D8 Native_1DC Native_1EC Native_1E0 Native_1CC Native_1D0");
    }

    private static int CountDelphiLines(string text)
    {
        var count = 0;
        for (var i = 0; i < text.Length && text[i] != '\0';)
        {
            count++;
            while (i < text.Length && text[i] is not ('\r' or '\n' or '\0')) i++;
            if (i == text.Length || text[i] == '\0') break;
            if (text[i++] == '\r' && i < text.Length && text[i] == '\n') i++;
        }
        return count;
    }

    private void Message(SaveRecord r)
    {
        R(r, "TextPlayback", Build("TpWordState", x =>
        {
            Fields(x, "iiisiiiiib", "Native_02C Native_030 Native_004 Source Native_00C Native_014 Native_018 Native_088 Native_028 Native_038");
            Fields(x, "iiiiib", "Native_03C Native_040 Native_044 Native_048 Native_05C Native_060");
            X(x, "Native_070", 8);
            Fields(x, "ibiii", "Native_07C Native_080 Native_08C Native_090 Native_094");
            if (version >= 200) B(x, "Native_09C");
        }));
        R(r, "MessageData", Build("MessageData", x =>
        {
            var pages = List(x, "Pages", () => Build("Page", p => S(p, "Text")), 4);
            X(x, "CommandIndices", pages.Count * 4);
            X(x, "PageIndices", pages.Count * 4);
            X(x, "Timestamps", pages.Count * 8);
            R(x, "Format", HistoryFormat());
        }));
        Fields(r, "bisiiissssssssbbibsisb", "Native_118 Native_11C Native_10C PageIndex Native_0CC Native_0D0 Native_0D4 Native_0D8 Native_0DC Native_0E0 Native_0E4 Native_0E8 Native_0EC OnNotify Native_0F4 Native_0F5 Native_0F8 Native_0FC Native_104 Native_100 Native_114 Native_120");
        Blob(r, "GlyphStateBytes");
    }

    private SaveRecord HistoryFormat() => Build("HistoryFormat", r =>
    {
        List(r, "Entries", () => Build("FormatEntry", x => Fields(x, "siiiis", "Name Native_008 Native_00C Native_010 Native_014 Extra")));
        I(r, "CurrentIndex");
    });

    private SaveRecord History() => Build("History", r =>
    {
        Fields(r, "siiiiii", "Name Group_00C Group_010 Group_014 Group_018 Group_01C Group_020");
        List(r, "Entries", () => Build("HistoryEntry", x =>
        {
            Fields(x, "sii", "Text CommandIndex PageIndex");
            X(x, "Timestamp", 8);
        }));
        Fields(r, "sii", "Native_028 Native_02C Native_01C");
        X(r, "Native_014", 8);
        S(r, "Native_024");
        Fields(r, "iiiiiiiii", "Native_03C TpWord_004 TpWord_090 TpWord_094 TpWord_018 TpWord_014 TpWord_028 Native_030 Native_034");
        List(r, "Formats", HistoryFormat);
        S(r, "Extra");
        if (version >= 201) Fields(r, "iiii", "TpWord_0AC TpWord_0A8 Group_024 Group_028");
    });
}
