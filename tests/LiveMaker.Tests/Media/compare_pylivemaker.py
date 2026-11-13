"""Run from the worktree after dotnet build; requires pylivemaker (uv run --with pylivemaker).

Real resources and comparison outputs stay in the ignored tmp/ directory.
"""

import contextlib
import io
import json
import os
from pathlib import Path
import random
import re
import shutil
import struct
import subprocess
import zlib
from collections import Counter, defaultdict
from html import escape

from PIL import Image, ImageChops
import livemaker.GalImagePlugin  # noqa: F401 - registers the decoder
from livemaker.GalImagePlugin import GalImageDecoder


def metadata(path):
    data = path.read_bytes()
    if data.startswith(b"GaleX200"):
        xml = zlib.decompress(data[12:12 + struct.unpack_from("<I", data, 8)[0]]).decode("cp932")
        root = dict(re.findall(r'(\w+)="([^"]*)"', xml.split(">", 1)[0]))
        return ("X200", int(root["Bpp"]), int(root["CompType"]), int(root["Count"]))
    return (data[:7].decode(), struct.unpack_from("<I", data, 23)[0], data[33], struct.unpack_from("<I", data, 27)[0])


def verify_encoder(workspace, work):
    directory = work / "encoder"
    directory.mkdir(parents=True, exist_ok=True)
    reference = escape(str(workspace / "src/LiveMaker.Core/LiveMaker.Core.csproj"))
    (directory / "encoder.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
        '<TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup>'
        f'<ProjectReference Include="{reference}" /></ItemGroup></Project>', encoding="utf8")
    (directory / "Program.cs").write_text('''
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
var pixels = new byte[17 * 9 * 4];
new Random(42).NextBytes(pixels);
pixels[3] = 0;
pixels[7] = 255;
var image = new RgbaImage(17, 9, pixels);
File.WriteAllBytes(Path.Combine(args[0], "roundtrip.gal"), GalEncoder.Encode(image));
using var png = File.Create(Path.Combine(args[0], "roundtrip.png"));
StandardImageCodec.WritePng(image, png);
''', encoding="utf8")
    subprocess.run(["dotnet", "run", "--project", str(directory / "encoder.csproj"), "--", str(directory)], check=True)
    decoded = Image.open(directory / "roundtrip.gal").convert("RGBA")
    expected = Image.open(directory / "roundtrip.png").convert("RGBA")
    assert decoded.size == expected.size and decoded.tobytes() == expected.tobytes()
    print("GaleX encoder -> pylivemaker: exact 17x9 RGBA round trip")


def main():
    workspace = Path.cwd()
    roots = [Path(os.environ["LM_SAMPLE_EXTRACT"]), Path(os.environ["LM_OFFICIAL_DIR"])]
    groups = defaultdict(list)
    for ri, root in enumerate(roots):
        for path in sorted(root.rglob("*.gal")):
            groups[(ri, *metadata(path))].append(path)
    selected = set()
    for paths in groups.values():
        selected.update(paths[::max(1, len(paths) // 12)][:12])
    rest = sorted(set(p for paths in groups.values() for p in paths) - selected)
    selected.update(random.Random(20261114).sample(rest, max(0, 220 - len(selected))))
    paths = sorted(selected)
    work = workspace / "tmp" / "pylivemaker-comparison"
    verify_encoder(workspace, work)
    source = work / "inputs"
    source.mkdir(parents=True, exist_ok=True)
    for old in source.glob("*.gal"):
        old.unlink()
    for i, path in enumerate(paths):
        shutil.copyfile(path, source / f"{i:04d}.gal")
    cli = workspace / "src/LiveMaker.Cli/bin/Debug/net10.0/lmplayer.dll"
    subprocess.run(["dotnet", str(cli), "gal2png", str(source), str(work / "composite")], check=True)
    subprocess.run(["dotnet", str(cli), "gal2png", str(source), str(work / "layers"), "--layer", "0"], check=True)
    reference = work / "pylivemaker"
    reference.mkdir(exist_ok=True)
    results = []
    for i, path in enumerate(paths):
        result = {"path": str(path), "class": metadata(path)}
        try:
            with contextlib.redirect_stdout(io.StringIO()):
                original = Image.open(path)
                info = original.tile[0][3][0]
                plane_offset = original.tile[0][2]
                image = original.convert("RGBA")
            image.save(reference / f"{i:04d}.png")
            ours = Image.open(work / "composite" / f"{i:04d}.gal.png").convert("RGBA")
            layer = Image.open(work / "layers" / f"{i:04d}.gal.png").convert("RGBA")
            result["composite_equal"] = image.tobytes() == ours.tobytes()
            result["layer_equal"] = image.tobytes() == layer.tobytes()
            result["difference_extrema"] = ImageChops.difference(image, ours).getextrema()
            first = info["frames"][0]
            first_layer = first["layers"][0]
            if result["composite_equal"]:
                result["result"] = "exact"
            elif result["class"][2] == 2:
                maxima = [high for low, high in result["difference_extrema"]]
                result["result"] = "jpeg_idct_or_resampling" if max(maxima[:3]) <= 3 and maxima[3] == 0 else "investigate"
            elif result["layer_equal"]:
                result["result"] = "pylivemaker_ignores_composition_or_frame_key"
            else:
                result["result"] = "investigate"
                # pylivemaker never applies layer color keys and skips alpha in its raw branch.
                # Verify the first layer independently with Pillow's raw pixel decoder, the plugin's
                # own block unpacker, and the serialized palette/alpha; do not relax pixel equality.
                mode, rawmode = {4: ("P", "P;4"), 8: ("P", "P"), 16: ("RGB", "BGR;15"),
                                 24: ("RGB", "BGR"), 32: ("RGBA", "BGRA")}[first["bpp"]]
                corrected = Image.frombytes(mode, image.size, first_layer["data"], "raw", rawmode, first["stride"], 1)
                if mode == "P":
                    corrected.putpalette(first["palette"])
                corrected = corrected.convert("RGBA")
                reasons = []
                if first_layer["alpha_on"] and info["compression"] == 1:
                    data = path.read_bytes()
                    color_length = struct.unpack_from("<i", data, plane_offset)[0]
                    alpha_offset = plane_offset + 4 + color_length
                    alpha_length = struct.unpack_from("<i", data, alpha_offset)[0]
                    raw = data[alpha_offset + 4:alpha_offset + 4 + alpha_length]
                    unpacked = GalImageDecoder._unpack_layer(None, io.BytesIO(raw), first,
                        info["block_width"], info["block_height"], False, info["frames"], True)
                    corrected.putalpha(Image.frombytes("L", image.size, unpacked, "raw", "L", first["alpha_stride"]))
                    reasons.append("uncompressed_alpha")
                    if mode == "P":
                        reasons.append("PA_palette")
                elif first_layer["trans_color"] >= 0 and not first_layer["alpha_on"]:
                    key = first_layer["trans_color"]
                    if first["bpp"] <= 8:
                        palette = Image.new("P", (1, 1), key)
                        palette.putpalette(first["palette"])
                        key_rgb = palette.convert("RGB").getpixel((0, 0))
                    else:
                        key_rgb = ((key >> 16) & 255, (key >> 8) & 255, key & 255)
                    rgb = corrected.convert("RGB").tobytes()
                    key_bytes = bytes(key_rgb)
                    corrected.putalpha(Image.frombytes("L", image.size,
                        bytes(0 if rgb[j:j + 3] == key_bytes else 255 for j in range(0, len(rgb), 3))))
                    reasons.append("layer_color_key")
                if corrected.tobytes() == layer.tobytes():
                    result["result"] = "pylivemaker_omissions_verified"
                    result["reasons"] = reasons
                    if len(first["layers"]) > 1:
                        result["reasons"].append("multiple_layers")
                    corrected.save(reference / f"{i:04d}.corrected-layer.png")
        except Exception as exception:
            result["result"] = "pylivemaker_error"
            result["error"] = str(exception)
            # One official file sets AlphaOn but writes a zero-length alpha plane. The native
            # reader skips it; pylivemaker calls zlib.decompress(b'') and fails. Confirm that
            # disabling only that absent plane gives exactly the same first-layer pixels.
            with contextlib.redirect_stdout(io.StringIO()):
                retry = Image.open(path)
            retry_info = retry.tile[0][3][0]
            offset = retry.tile[0][2]
            data = path.read_bytes()
            color_length = struct.unpack_from("<i", data, offset)[0]
            alpha_length = struct.unpack_from("<i", data, offset + 4 + color_length)[0]
            if retry_info["frames"][0]["layers"][0]["alpha_on"] and alpha_length == 0:
                retry_info["frames"][0]["layers"][0]["alpha_on"] = 0
                with contextlib.redirect_stdout(io.StringIO()):
                    fixed = retry.convert("RGBA")
                ours = Image.open(work / "layers" / f"{i:04d}.gal.png").convert("RGBA")
                if fixed.tobytes() == ours.tobytes():
                    result["result"] = "pylivemaker_empty_alpha_verified"
                    fixed.save(reference / f"{i:04d}.corrected-layer.png")
        results.append(result)
    summary = Counter(r["result"] for r in results)
    (work / "report.json").write_text(json.dumps({"summary": summary, "results": results}, ensure_ascii=False, indent=2), encoding="utf8")
    print(json.dumps({"files": len(paths), "classes": {str(k): len(v) for k, v in groups.items()}, "summary": summary}, indent=2))
    return int(summary["investigate"] != 0 or summary["pylivemaker_error"] != 0)


if __name__ == "__main__":
    raise SystemExit(main())
