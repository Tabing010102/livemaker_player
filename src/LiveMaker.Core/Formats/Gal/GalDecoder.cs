// Block layout reference: pylivemaker GalImagePlugin.py (GPL-3.0-or-later).
// Copyright (C) 2019 Peter Rowlands <peter@pmrowla.com>
// Copyright (C) 2014 tinfoil <https://bitbucket.org/tinfoil/>
// See LICENSE and docs/formats/gal.md for provenance and native-reader corrections.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Core.Formats.Gal;

/// <summary>GraphicsGale 100–107 / GaleX200 decoder. Block layout follows pylivemaker and the native reader.</summary>
public static partial class GalDecoder
{
    private enum Planes { Headers, Full, Playback }
    public static GalDocument Decode(ReadOnlyMemory<byte> data, Encoding? encoding = null)
    {
        var document = ReadDocument(data, encoding, Planes.Full);
        foreach (var frame in document.Frames) frame.Composite = Composite(frame);
        return document;
    }

    /// <summary>Open an immutable GAL payload for display. The render thread requests frames by index.</summary>
    public static GalDisplayFrames OpenForDisplay(ReadOnlyMemory<byte> data, Encoding? encoding = null)
    {
        var document = ReadDocument(data, encoding, Planes.Playback);
        // JPEG bypasses GAL block references (including for the separate alpha plane). Other
        // compressions can reference earlier frames/layers, so keep their complete decode path.
        return document.Compression == 2
            ? new(document.Frames.Count, data.Length, i => DecodeJpegFrame(data, document, document.Frames[i]))
            : new(document.Frames.Select(Composite).ToArray());
    }

    /// <summary>Reads every frame header, palette, layer envelope and rectangle table. Pixel payloads are
    /// bounds-checked but not decompressed: use Decode for validation, export, or display.</summary>
    public static GalMetadata ReadMetadata(ReadOnlyMemory<byte> data, Encoding? encoding = null)
    {
        var document = ReadDocument(data, encoding, Planes.Headers);
        var frames = new GalFrameMetadata[document.Frames.Count];
        for (int i = 0; i < frames.Length; i++)
        {
            var frame = document.Frames[i];
            frames[i] = new(frame.Width, frame.Height, frame.BitsPerPixel, frame.DelayMilliseconds);
        }
        return new(document.Width, document.Height, document.BitsPerPixel, frames);
    }

    private static GalDocument ReadDocument(ReadOnlyMemory<byte> data, Encoding? encoding, Planes planes)
    {
        var reader = new MediaReader(data, encoding);
        if (!reader.Take(4).SequenceEqual("Gale"u8)) throw new InvalidDataException("Not a GAL image.");
        var document = new GalDocument();
        var frames = new List<GalFrame>();
        document.Frames = frames;
        if (reader.Remaining == 0) throw new InvalidDataException("Truncated GAL signature.");
        if (data.Span[4] == (byte)'X') ReadXml(reader, document, frames, planes);
        else ReadBinary(reader, document, frames, planes);
        reader.End();
        if (frames.Count == 0) throw new InvalidDataException("GAL has no frames.");
        return document;
    }

    private static void ReadBinary(MediaReader r, GalDocument doc, List<GalFrame> frames, Planes planes)
    {
        doc.Version = MediaReader.Number(Encoding.ASCII.GetString(r.Take(3)));
        if (doc.Version is < 100 or > 107) throw new NotSupportedException($"Gale{doc.Version} is not supported.");
        int count;
        if (doc.Version >= 103)
        {
            doc.HeaderBytes = r.Blob();
            var h = new MediaReader(doc.HeaderBytes);
            h.Int();
            doc.Width = h.Int(); doc.Height = h.Int(); doc.BitsPerPixel = h.Int();
            count = h.Count(65536);
            doc.SynchronizePalette = h.Flag();
            if (h.Flag()) throw new NotSupportedException("Randomized GAL pixel blocks are not supported.");
            doc.Compression = h.Byte(); h.Byte();
            doc.BackgroundColor = h.Int();
            doc.BlockWidth = h.Int(); doc.BlockHeight = h.Int();
            if (h.Remaining > 0) doc.NotFillBackground = h.Flag();
            if (h.Remaining > 0) doc.CompressionLevel = h.Byte();
        }
        else
        {
            count = r.Count(65536);
            doc.SynchronizePalette = r.Flag();
            if (doc.Version >= 102) doc.BackgroundColor = r.Int();
            doc.Compression = 1;
        }
        for (int i = 0; i < count; i++)
        {
            var frame = new GalFrame
            {
                Name = r.String(), TransparentColor = r.Int(), DelayMilliseconds = r.Int(),
                Disposal = r.Byte(), Reserved = r.Int(),
            };
            int layers = r.Count(65536);
            frame.Width = r.Int(); frame.Height = r.Int(); frame.BitsPerPixel = r.Int();
            ValidateDimensions(frame.Width, frame.Height, frame.BitsPerPixel);
            if (doc.Version < 103 && i == 0)
            {
                doc.Width = frame.Width; doc.Height = frame.Height; doc.BitsPerPixel = frame.BitsPerPixel;
            }
            if (frame.BitsPerPixel <= 8) frame.Palette = Palette(r.Take((1 << frame.BitsPerPixel) * 4), 4);
            var list = new List<GalLayer>(); frame.Layers = list;
            for (int j = 0; j < layers; j++)
            {
                var layer = new GalLayer
                {
                    Left = r.Int(), Top = r.Int(), Visible = r.Flag(), TransparentColor = r.Int(),
                    Opacity = r.Int(), AlphaEnabled = doc.Version >= 101 && r.Flag(), Name = r.String(),
                };
                if (doc.Version >= 107) layer.Locked = r.Flag();
                ReadLayerPlanes(r, doc, frame, layer, frames, planes);
                list.Add(layer);
            }
            // These rectangle tables are why scanning for a plausible next frame loses metadata.
            if (doc.Version >= 104)
            {
                frame.Rectangles0 = ReadRectangles(r);
                frame.Rectangles1 = ReadRectangles(r);
            }
            frames.Add(frame);
        }
    }

    private static GalRectangle[] ReadRectangles(MediaReader r)
    {
        int count = r.Int();
        if (count == -1) return [];
        if (count < 0 || count > r.Remaining / 16) throw new InvalidDataException("Invalid GAL rectangle count.");
        var rectangles = new GalRectangle[count];
        for (int i = 0; i < count; i++) rectangles[i] = new(r.Int(), r.Int(), r.Int(), r.Int());
        return rectangles;
    }

    private static void ReadXml(MediaReader r, GalDocument doc, List<GalFrame> frames, Planes planes)
    {
        if (!r.Take(4).SequenceEqual("X200"u8)) throw new NotSupportedException("Only GaleX200 is supported.");
        doc.Version = 200;
        doc.HeaderBytes = Inflate(r.Blob());
        doc.MetadataXml = r.Encoding.GetString(doc.HeaderBytes);
        // The official writer emits two Count attributes on some Frame tags. Preserve both.
        string repaired = TagPattern().Replace(doc.MetadataXml, match =>
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            int duplicate = 0;
            return AttributePattern().Replace(match.Value, attr =>
            {
                string name = attr.Groups[1].Value;
                return names.Add(name) ? attr.Value : name + "__duplicate" + (++duplicate).ToString(System.Globalization.CultureInfo.InvariantCulture) + attr.Value[name.Length..];
            });
        });
        var xml = XDocument.Parse(repaired);
        var root = xml.Root ?? throw new InvalidDataException("Missing GaleX root.");
        doc.Attributes = Attributes(root);
        doc.Width = N(root, "Width"); doc.Height = N(root, "Height"); doc.BitsPerPixel = N(root, "Bpp");
        doc.Compression = N(root, "CompType"); doc.CompressionLevel = N(root, "CompLevel");
        doc.BlockWidth = N(root, "BlockWidth"); doc.BlockHeight = N(root, "BlockHeight");
        doc.BackgroundColor = N(root, "BGColor");
        doc.SynchronizePalette = N(root, "SyncPal") != 0; doc.NotFillBackground = N(root, "NotFillBG") != 0;
        if (N(root, "Randomized") != 0) throw new NotSupportedException("Randomized GAL pixel blocks are not supported.");
        foreach (var f in root.Elements("Frame"))
        {
            var groups = f.Elements("Layers").ToArray();
            if (groups.Length != 1) throw new InvalidDataException("GaleX Frame must have exactly one Layers element.");
            var group = groups[0];
            var frame = new GalFrame
            {
                Name = (string?)f.Attribute("Name") ?? "", Attributes = Attributes(f),
                Width = N(group, "Width", doc.Width), Height = N(group, "Height", doc.Height),
                BitsPerPixel = N(group, "Bpp", N(group, "bpp", doc.BitsPerPixel)),
                DelayMilliseconds = N(f, "Delay"), Disposal = (byte)N(f, "Disposal"), TransparentColor = N(f, "TransColor", -1),
            };
            ValidateDimensions(frame.Width, frame.Height, frame.BitsPerPixel);
            if (frame.BitsPerPixel <= 8)
            {
                string hex = string.Concat(((string?)group.Element("RGB") ?? "").Where(c => !char.IsWhiteSpace(c)));
                frame.Palette = hex.Length != 0 ? Palette(Convert.FromHexString(hex), 3) : frames.LastOrDefault()?.Palette ?? [];
                if (frame.Palette.Length == 0) throw new InvalidDataException("Missing GAL palette.");
            }
            var list = new List<GalLayer>(); frame.Layers = list;
            foreach (var l in group.Elements("Layer"))
            {
                var layer = new GalLayer
                {
                    Name = (string?)l.Attribute("Name") ?? "", Attributes = Attributes(l),
                    Left = N(l, "Left"), Top = N(l, "Top"), Visible = N(l, "Visible", 1) != 0,
                    TransparentColor = N(l, "TransColor", -1), Opacity = N(l, "Alpha", 255),
                    AlphaEnabled = N(l, "AlphaOn") != 0, Locked = N(l, "Lock") != 0,
                };
                ReadLayerPlanes(r, doc, frame, layer, frames, planes);
                list.Add(layer);
            }
            if (N(group, "Count", list.Count) != list.Count) throw new InvalidDataException("GAL layer count mismatch.");
            frames.Add(frame);
        }
        if (N(root, "Count", frames.Count) != frames.Count) throw new InvalidDataException("GAL frame count mismatch.");
    }

    private static void ReadLayerPlanes(MediaReader r, GalDocument doc, GalFrame frame, GalLayer layer, List<GalFrame> previous, Planes planes)
    {
        if (planes == Planes.Full || planes == Planes.Playback && doc.Compression != 2) { ReadPixels(r, doc, frame, layer, previous); return; }
        layer.PayloadOffset = r.Position;
        int colorLength = r.Int();
        r.Take(colorLength);
        r.Take(r.Int()); // Even when AlphaOn is false, an alpha length follows the color plane.
        if (colorLength != 0 && doc.Compression is not (0 or 1 or 2))
            throw new NotSupportedException($"GAL compression {doc.Compression} is not supported.");
    }

    private static RgbaImage DecodeJpegFrame(ReadOnlyMemory<byte> data, GalDocument doc, GalFrame frame)
    {
        // The usual effects/cut-ins are a full-size JPEG and an 8-bit alpha stream. The JPEG
        // decoder already produced RGBA: apply the mask in place rather than retaining RGBA,
        // padded BGR, a second layer RGBA and a composite RGBA at the same time.
        if (frame.Layers is [{ Visible: true, Left: 0, Top: 0 } layer] && frame.BitsPerPixel == 24)
        {
            var reader = new MediaReader(data[layer.PayloadOffset..]);
            int len = reader.Int();
            if (len != 0)
            {
                var image = StandardImageCodec.Decode(data.Slice(layer.PayloadOffset + reader.Position, len));
                if (image.Width != frame.Width || image.Height != frame.Height) throw new InvalidDataException("GAL JPEG dimensions/pixel format mismatch.");
                reader.Take(len); var alpha = reader.Blob();
                using var input = new MemoryStream(alpha, writable: false);
                using var mask = alpha.Length != 0 ? new ZLibStream(input, CompressionMode.Decompress) : null;
                var row = mask is null ? [] : new byte[Stride(frame.Width, 8)];
                int opacity = Math.Clamp(layer.Opacity, 0, 255);
                var rgba = image.Pixels;
                if (mask is null && opacity == 255 && frame.TransparentColor < 0 && layer.TransparentColor < 0) return image;
                for (int y = 0, p = 0; y < frame.Height; y++)
                {
                    mask?.ReadExactly(row);
                    for (int x = 0; x < frame.Width; x++, p += 4)
                    {
                        int rgb = rgba[p] << 16 | rgba[p + 1] << 8 | rgba[p + 2];
                        int a = mask is not null && layer.AlphaEnabled ? row[x] : rgb == layer.TransparentColor ? 0 : 255;
                        rgba[p + 3] = rgb == frame.TransparentColor ? (byte)0 : (byte)(a * opacity / 255);
                    }
                }
                if (mask is not null && mask.ReadByte() >= 0) throw new InvalidDataException("Unexpected trailing bytes in GAL alpha plane.");
                return image;
            }
        }
        // Layered/offset JPEG: use exactly the existing composition rules, one frame at a time.
        try
        {
            foreach (var l in frame.Layers) ReadPixels(new MediaReader(data[l.PayloadOffset..]), doc, frame, l, []);
            return Composite(frame);
        }
        finally { foreach (var l in frame.Layers) { l.Image = null!; l.ColorData = l.AlphaData = []; } }
    }

    private static void ReadPixels(MediaReader r, GalDocument doc, GalFrame frame, GalLayer layer, List<GalFrame> previous)
    {
        byte[] color = r.Blob();
        byte[] alpha = r.Blob();
        if (color.Length != 0)
        {
            if (doc.Compression == 2)
            {
                var jpeg = StandardImageCodec.Decode(color);
                if (jpeg.Width != frame.Width || jpeg.Height != frame.Height || frame.BitsPerPixel != 24)
                    throw new InvalidDataException("GAL JPEG dimensions/pixel format mismatch.");
                color = new byte[Stride(frame.Width, 24) * frame.Height];
                for (int y = 0; y < frame.Height; y++)
                    for (int x = 0; x < frame.Width; x++)
                    {
                        int src = (y * frame.Width + x) * 4, dst = y * Stride(frame.Width, 24) + x * 3;
                        color[dst] = jpeg.Pixels[src + 2]; color[dst + 1] = jpeg.Pixels[src + 1]; color[dst + 2] = jpeg.Pixels[src];
                    }
            }
            else
            {
                if (doc.Compression == 0 || (doc.Version < 103 && color.Length != Stride(frame.Width, frame.BitsPerPixel) * frame.Height)) color = Inflate(color);
                else if (doc.Compression != 1) throw new NotSupportedException($"GAL compression {doc.Compression} is not supported.");
                color = Unpack(color, doc, frame, previous, false);
            }
        }
        if (alpha.Length != 0)
        {
            if (doc.Compression is 0 or 2 || (doc.Version < 103 && alpha.Length != Stride(frame.Width, 8) * frame.Height)) alpha = Inflate(alpha);
            alpha = Unpack(alpha, doc, frame, previous, true);
        }
        layer.ColorData = color; layer.AlphaData = alpha;
        layer.Image = ConvertPixels(frame, layer);
    }

    private static byte[] Unpack(byte[] packed, GalDocument doc, GalFrame f, List<GalFrame> previous, bool alpha)
    {
        int bpp = alpha ? 8 : StorageBpp(f.BitsPerPixel), stride = Stride(f.Width, bpp);
        int size = checked(stride * f.Height);
        int bw = doc.BlockWidth, bh = doc.BlockHeight;
        if (bw <= 0 || bh <= 0 || doc.Compression == 2)
        {
            if (packed.Length != size) throw new InvalidDataException($"GAL plane has {packed.Length} bytes, expected {size}.");
            return packed;
        }
        int columns = (f.Width + bw - 1) / bw, rows = (f.Height + bh - 1) / bh;
        var r = new MediaReader(packed);
        var refs = new (int Frame, int Layer)[checked(columns * rows)];
        for (int i = 0; i < refs.Length; i++) refs[i] = (r.Int(), r.Int());
        byte[] output = new byte[size];
        for (int i = 0; i < refs.Length; i++)
        {
            int x = (i % columns) * bw, y = (i / columns) * bh;
            int width = Math.Min(bw, f.Width - x), height = Math.Min(bh, f.Height - y);
            var reference = refs[i];
            byte[]? source = null;
            int sourceX = x, sourceY = y;
            if (reference.Frame == -2)
            {
                if (reference.Layer < 0 || reference.Layer >= i) throw new InvalidDataException("Forward/invalid same-layer GAL block reference.");
                source = output; sourceX = (reference.Layer % columns) * bw; sourceY = (reference.Layer / columns) * bh;
            }
            else if (reference.Frame >= 0)
            {
                var sourceFrame = reference.Frame == previous.Count ? f : reference.Frame < previous.Count ? previous[reference.Frame] : null;
                if (sourceFrame is null || reference.Layer < 0 || reference.Layer >= sourceFrame.Layers.Count ||
                    sourceFrame.Width != f.Width || sourceFrame.Height != f.Height || (!alpha && sourceFrame.BitsPerPixel != f.BitsPerPixel))
                    throw new InvalidDataException("Invalid cross-frame GAL block reference.");
                var sourceLayer = sourceFrame.Layers[reference.Layer];
                source = alpha ? sourceLayer.AlphaData : sourceLayer.ColorData;
                if (source.Length != size) throw new InvalidDataException("Referenced GAL plane is empty.");
            }
            else if (reference.Frame != -1) throw new InvalidDataException("Unknown GAL block reference.");
            if (sourceX + width > f.Width || sourceY + height > f.Height) throw new InvalidDataException("GAL block exceeds image.");
            int chunk = (width * bpp + 7) / 8;
            for (int row = 0; row < height; row++)
            {
                if (bpp >= 8 || (x * bpp % 8 == 0 && sourceX * bpp % 8 == 0 && width * bpp % 8 == 0))
                {
                    var bytes = source is null ? r.Take(chunk) : source.AsSpan((sourceY + row) * stride + sourceX * bpp / 8, chunk);
                    bytes.CopyTo(output.AsSpan((y + row) * stride + x * bpp / 8, chunk));
                }
                else
                {
                    var bytes = source is null ? r.Take(chunk) : source.AsSpan((sourceY + row) * stride, stride);
                    for (int px = 0; px < width; px++)
                    {
                        int sx = source is null ? px : sourceX + px;
                        int value = (bytes[sx * bpp / 8] >> (8 - bpp - sx * bpp % 8)) & ((1 << bpp) - 1);
                        int dst = (y + row) * stride + (x + px) * bpp / 8, shift = 8 - bpp - (x + px) * bpp % 8;
                        output[dst] = (byte)((output[dst] & ~(((1 << bpp) - 1) << shift)) | value << shift);
                    }
                }
            }
        }
        r.End();
        return output;
    }

    private static RgbaImage ConvertPixels(GalFrame f, GalLayer layer)
    {
        byte[] pixels = new byte[checked(f.Width * f.Height * 4)];
        if (layer.IsEmpty) return new(f.Width, f.Height, pixels);
        int bpp = StorageBpp(f.BitsPerPixel), stride = Stride(f.Width, bpp), alphaStride = Stride(f.Width, 8);
        bool hasAlpha = layer.AlphaEnabled && layer.AlphaData.Length != 0;
        for (int y = 0; y < f.Height; y++)
            for (int x = 0; x < f.Width; x++)
            {
                int p = (y * f.Width + x) * 4, s = y * stride + x * bpp / 8, native;
                byte a = 255;
                if (bpp <= 8)
                {
                    native = (layer.ColorData[s] >> (8 - bpp - x * bpp % 8)) & ((1 << bpp) - 1);
                    if (native * 4 + 4 > f.Palette.Length) throw new InvalidDataException("GAL palette index out of range.");
                    f.Palette.AsSpan(native * 4, 3).CopyTo(pixels.AsSpan(p, 3));
                }
                else if (bpp == 16)
                {
                    native = BinaryPrimitives.ReadUInt16LittleEndian(layer.ColorData.AsSpan(s, 2));
                    pixels[p] = (byte)(((native >> 10) & 31) * 255 / 31);
                    pixels[p + 1] = (byte)(((native >> 5) & 31) * 255 / 31);
                    pixels[p + 2] = (byte)((native & 31) * 255 / 31);
                }
                else
                {
                    pixels[p] = layer.ColorData[s + 2]; pixels[p + 1] = layer.ColorData[s + 1]; pixels[p + 2] = layer.ColorData[s];
                    native = pixels[p] << 16 | pixels[p + 1] << 8 | pixels[p + 2];
                    if (bpp == 32) a = layer.ColorData[s + 3];
                }
                if (hasAlpha) a = layer.AlphaData[y * alphaStride + x];
                else if (layer.TransparentColor >= 0 && native == layer.TransparentColor) a = 0;
                pixels[p + 3] = a;
            }
        return new(f.Width, f.Height, pixels);
    }

    private static RgbaImage Composite(GalFrame f)
    {
        var visible = f.Layers.Where(l => l.Visible && !l.IsEmpty).ToArray();
        byte[] pixels = new byte[checked(f.Width * f.Height * 4)];
        // Preserve RGB even under zero alpha for lossless RGBA export and SaveScreen round trips.
        if (visible.Length == 1 && visible[0].Left == 0 && visible[0].Top == 0)
        {
            visible[0].Image.Pixels.CopyTo(pixels, 0);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = (byte)(pixels[i] * Math.Clamp(visible[0].Opacity, 0, 255) / 255);
        }
        else
        {
            foreach (var layer in visible)
                for (int y = 0; y < f.Height; y++)
                    for (int x = 0; x < f.Width; x++)
                    {
                        long cx = (long)x + layer.Left, cy = (long)y + layer.Top;
                        if (cx < 0 || cy < 0 || cx >= f.Width || cy >= f.Height) continue;
                        int s = (y * f.Width + x) * 4, d = ((int)cy * f.Width + (int)cx) * 4;
                        int sa = layer.Image.Pixels[s + 3] * Math.Clamp(layer.Opacity, 0, 255) / 255, da = pixels[d + 3];
                        int oa = sa * 255 + da * (255 - sa);
                        for (int c = 0; c < 3; c++)
                            pixels[d + c] = oa == 0 ? (byte)0 : (byte)((layer.Image.Pixels[s + c] * sa * 255 + pixels[d + c] * da * (255 - sa) + oa / 2) / oa);
                        pixels[d + 3] = (byte)((oa + 127) / 255);
                    }
        }
        // Frame transparency is applied to the composed bitmap, not to individual layers.
        if (f.TransparentColor >= 0)
        {
            int key = f.TransparentColor;
            if (f.BitsPerPixel <= 8 && key * 4L + 3 < f.Palette.Length)
                key = f.Palette[key * 4] << 16 | f.Palette[key * 4 + 1] << 8 | f.Palette[key * 4 + 2];
            else if (f.BitsPerPixel is 15 or 16)
                key = (((key >> 10) & 31) * 255 / 31) << 16 | (((key >> 5) & 31) * 255 / 31) << 8 | (key & 31) * 255 / 31;
            for (int i = 0; i < pixels.Length; i += 4)
                if ((pixels[i] << 16 | pixels[i + 1] << 8 | pixels[i + 2]) == key) pixels[i + 3] = 0;
        }
        return new(f.Width, f.Height, pixels);
    }

    internal static int Stride(int width, int bpp)
    {
        int bytes = checked((width * StorageBpp(bpp) + 7) / 8);
        return bpp >= 8 ? (bytes + 3) & ~3 : bytes;
    }
    private static int StorageBpp(int bpp) => bpp == 15 ? 16 : bpp;
    private static void ValidateDimensions(int width, int height, int bpp)
    {
        if (width <= 0 || height <= 0 || (long)width * height > 268_435_456 || bpp is not (1 or 4 or 8 or 15 or 16 or 24 or 32))
            throw new InvalidDataException($"Invalid GAL geometry {width}x{height} / {bpp} bpp.");
    }
    private static byte[] Palette(ReadOnlySpan<byte> bytes, int entrySize)
    {
        var palette = new byte[bytes.Length / entrySize * 4];
        for (int i = 0; i < palette.Length / 4; i++)
        {
            palette[i * 4] = bytes[i * entrySize + 2]; palette[i * 4 + 1] = bytes[i * entrySize + 1];
            palette[i * 4 + 2] = bytes[i * entrySize]; palette[i * 4 + 3] = 255;
        }
        return palette;
    }
    internal static byte[] Inflate(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, false);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }
    private static int N(XElement e, string name, int fallback = 0) => MediaReader.Number((string?)e.Attribute(name), fallback);
    private static Dictionary<string, string> Attributes(XElement e) => e.Attributes().ToDictionary(a => a.Name.LocalName, a => a.Value, StringComparer.Ordinal);
    [GeneratedRegex("<[^<>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();
    [GeneratedRegex("([A-Za-z_][A-Za-z_0-9]*)\\s*=\\s*(?:\"[^\"]*\"|'[^']*')", RegexOptions.CultureInvariant)]
    private static partial Regex AttributePattern();
}
