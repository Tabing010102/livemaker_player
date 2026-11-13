"""Generate synthetic format oracles with pylivemaker, never with the C# writer.

Run from the worktree root:
  uv run --no-project --with pylivemaker==1.2.1 python -X utf8 tests/LiveMaker.Tests/Lsb/Reference/generate_fixtures.py
"""

from pathlib import Path

from livemaker.lsb.command import CommandType, _command_classes
from livemaker.lsb.lmscript import LMScript
from livemaker.lsb.novel import TpWord


DESTINATION = Path(__file__).resolve().parents[3] / "fixtures" / "lsb"


def parser():
    return {"entries": [
        {"type": "To", "name": "value", "count": 1, "func": None,
         "operands": [{"type": "Str", "value": r"literal\n"}]},
        {"type": "Func", "name": "____arg", "count": 1, "func": "IntToStr",
         "operands": [{"type": "Int", "value": -17}]},
    ]}


def word(version):
    common = {"condition": -1, "link_name": "link", "link": -1, "text_speed": 50}
    variable = {"decorator": 0, "unk3": 123, "link_name": "var-link", "link": -1,
                "var_name_params": parser(), "var_name": r'"ソ表\301\n"'}
    return {
        "version": version,
        "decorators": [{"count": 3, "unk2": 17, "unk3": 18, "unk4": 19,
                        "unk5": 2, "unk6": 3, "unk7": 24, "unk8": "font", "ruby": "ルビ",
                        "unk10": 31, "unk11": 32}],
        "conditions": [{"count": 5, "target": "history"}],
        "links": [{"count": 7, "event": "CLICK\r\narg", "unk3": "unknown"}],
        "body": [
            {**common, "type": "TWdChar", "ch": "ソ", "decorator": 0},
            {**common, "type": "TWdChar", "ch": "A", "decorator": 0},
            {**common, "type": "TWdOpeDiv", "align": 3, "padleft": -7, "padright": 8, "noheight": 1},
            *[{**common, "type": "TWdOpeReturn", "break_type": kind} for kind in range(4)],
            {**common, "type": "TWdOpeIndent"},
            {**common, "type": "TWdOpeUndent"},
            {**common, "type": "TWdOpeEvent", "event": "\x01EVENT\r\narg\n\rfinal\r\n"},
            {**common, **variable, "type": "TWdOpeVar"},
            {**common, **variable, "type": "TWdOpeHistChar"},
            {**common, "type": "TWdImg", "src": "image.gal", "align": 5, "hoversrc": "hover.gal",
             "mgnleft": -1, "mgnright": 2, "mgntop": -3, "mgnbottom": 4, "downsrc": "down.gal"},
            255,
        ],
    }


def command(kind):
    fields = {field.name: parser() for field in _command_classes[kind]._struct_fields.subcons}
    fields.update(type=kind.name, Indent=2, Mute=True, NotUpdate=False, LineNo=int(kind) + 10)
    for name in ("Type", "Scope", "AllClear", "End", "Start", "Label"):
        if name in fields:
            fields[name] = 1
    if kind in (CommandType.Label, CommandType.VarNew, CommandType.VarDel, CommandType.Comment):
        fields["Name"] = "synthetic"
    if "Page" in fields:
        fields["Page"] = "next.lsb" if kind == CommandType.GameSave else {"Page": "next.lsb", "Label": 7}
    if "Result" in fields:
        fields["Result"] = "result"
    if "VarName" in fields:
        fields["VarName"] = "output"
    for name in ("Params", "Targets", "components"):
        if name in fields:
            fields[name] = [parser()]
    if "Param" in fields:
        fields["Param"] = [parser(), parser()]
    if "Text" in fields:
        fields["Text"] = word(102)
    return fields


def main():
    DESTINATION.mkdir(parents=True, exist_ok=True)
    for version in range(103, 118):
        data = {"version": version, "flags": 7, "command_count": 64, "param_stream_size": 1,
                "command_params": [[True] + [False] * 7 for _ in CommandType],
                "commands": [command(kind) for kind in CommandType]}
        (DESTINATION / f"all-commands-v{version}.lsb").write_bytes(LMScript._struct().build(data))
    for version in range(99, 106):
        (DESTINATION / f"all-glyphs-v{version}.tpword").write_bytes(TpWord._struct().build(word(version)))
    print("Generated 15 LSB and 7 TpWord synthetic reference fixtures.")


if __name__ == "__main__":
    main()
