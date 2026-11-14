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


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("kit", type=Path)
    args = parser.parse_args()
    manifest = json.loads((args.kit / "kit-manifest.json").read_text(encoding="utf-8"))
    expected = {a["Path"]: a for a in manifest["Assets"]}
    for name, asset in expected.items():
        if name == "runtime-prefix":
            with (args.kit / "native" / "Verify.exe").open("rb") as stream:
                data = stream.read(asset["Bytes"])
        else:
            data = (args.kit / name if name.startswith("native/") else args.kit / "loose" / name).read_bytes()
        assert len(data) == asset["Bytes"] and hashlib.sha256(data).hexdigest() == asset["Sha256"], name
    counts = {"entries": 0, "scripts": 0, "images": 0}
    with LMArchive(args.kit / "native" / "Verify.exe") as archive:
        for name in archive.namelist():
            data = archive.read(name, skip_checksum=False)
            assert data == (args.kit / "loose" / name).read_bytes(), name
            assert hashlib.sha256(data).hexdigest() == expected[name]["Sha256"], name
            counts["entries"] += 1
            if name.endswith(".lsb"):
                script = LMScript.from_file(io.BytesIO(data), call_name=name)
                assert script.version == 117, name
                assert script.to_lsb() == data, name
                counts["scripts"] += 1
            elif name.endswith(".gal"):
                with Image.open(io.BytesIO(data)) as image:
                    image.load()
                    assert image.width > 0 and image.height > 0
                counts["images"] += 1
        assert "INSTALL.DAT" in archive.namelist()
    data = (args.kit / "loose" / "live.lpb").read_bytes()
    project = LMProject.from_file(io.BytesIO(data))
    assert project.init_lsb == "main.lsb" and project.project_name == "LiveMaker Verification Kit v1"
    prefix = project.to_lpb()
    # pylivemaker has no folder-table schema. Validate the remaining field independently.
    assert data[:len(prefix)] == prefix
    tail = data[len(prefix):]
    assert struct.unpack("<III", tail) == (1, 0, 0), "Expected one empty root folder on disk zero"
    counts["lpb_prefix_bytes"] = len(prefix)
    counts["lpb_folder_entries"] = 1
    print(json.dumps(counts, indent=2))


if __name__ == "__main__":
    main()
