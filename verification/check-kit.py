"""Independent format validation. Run with uv run --with pylivemaker; never runs an EXE."""
import argparse
import hashlib
import io
import json
import struct
from pathlib import Path

from livemaker.archive import LMArchive
from livemaker.lpb import LMProject
from livemaker.lsb.lmscript import LMScript
from PIL import Image
import livemaker.GalImagePlugin  # Register the independent GAL decoder.


def check(kit):
    manifest = json.loads((kit / "kit-manifest.json").read_text(encoding="utf-8"))
    expected = {a["Path"]: a for a in manifest["Assets"]}
    for name, asset in expected.items():
        if name == "runtime-prefix":
            with (kit / "native" / "Verify.exe").open("rb") as stream:
                data = stream.read(asset["Bytes"])
        else:
            data = (kit / name if name.startswith("native/") else kit / "loose" / name).read_bytes()
        assert len(data) == asset["Bytes"] and hashlib.sha256(data).hexdigest() == asset["Sha256"], name
    counts = {"entries": 0, "scripts": 0, "images": 0}
    with LMArchive(kit / "native" / "Verify.exe") as archive:
        for name in archive.namelist():
            data = archive.read(name, skip_checksum=False)
            assert data == (kit / "loose" / name).read_bytes(), name
            assert hashlib.sha256(data).hexdigest() == expected[name]["Sha256"], name
            counts["entries"] += 1
            if name.endswith(".lsb"):
                script = LMScript.from_file(io.BytesIO(data), call_name=name)
                assert script.version == 117, name
                assert script.to_lsb() == data, name
                counts["scripts"] += 1
            elif name.endswith(".gal"):
                with Image.open(io.BytesIO(data)) as image:
                    for frame in range(getattr(image, "n_frames", 1)):
                        image.seek(frame)
                        image.load()
                        assert image.width > 0 and image.height > 0
                counts["images"] += 1
        assert "INSTALL.DAT" in archive.namelist()
    data = (kit / "loose" / "live.lpb").read_bytes()
    project = LMProject.from_file(io.BytesIO(data))
    assert project.init_lsb in ("main.lsb", "focus.lsb") and project.project_name == "LiveMaker Verification Kit v1"
    prefix = project.to_lpb()
    # pylivemaker has no folder-table schema. Validate the remaining field independently.
    assert data[:len(prefix)] == prefix
    tail = data[len(prefix):]
    assert struct.unpack("<III", tail) == (1, 0, 0), "Expected one empty root folder on disk zero"
    counts["lpb_prefix_bytes"] = len(prefix)
    counts["lpb_folder_entries"] = 1
    variants = manifest.get("FocusVariants", [])
    if variants:
        assert len(variants) == 2
        left, right = [(kit / v["Directory"] / "loose" / "live.lpb").read_bytes() for v in variants]
        assert len(left) == len(right)
        offsets = [i for i, pair in enumerate(zip(left, right)) if pair[0] != pair[1]]
        assert offsets == [variants[0]["LpbByteOffset"]] == [variants[1]["LpbByteOffset"]]
        assert left[offsets[0]] == 0 and right[offsets[0]] == 1
        counts["focusVariants"] = {v["Directory"]: check(kit / v["Directory"]) for v in variants}
    return counts


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("kit", type=Path)
    args = parser.parse_args()
    print(json.dumps(check(args.kit), indent=2))


if __name__ == "__main__":
    main()
