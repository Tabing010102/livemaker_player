"""Independent editor-row and conservative literal sibling overlap checks."""
import json
from pathlib import Path
from livemaker.lsb.command import CommandType
from livemaker.lsb.core import PropertyType

ROWS = json.loads(Path(__file__).with_name('editor-component-rows.json').read_text(encoding='utf-8'))['rows']


def check_rows(script, name):
    for kind, hex_row in ROWS.items():
        allowed = bytes.fromhex(hex_row)
        flags = script.command_params[int(CommandType[kind])]
        extra = [PropertyType(i + 1).name for i, flag in enumerate(flags) if flag and
                 (i >= len(allowed) * 8 or not allowed[i // 8] & (1 << (i % 8)))]
        assert not extra, f'{name}: {kind} outside observed editor rows: {extra}'


def check_authored_menus(script, name):
    # Synthetic pages use a black stage. Unlike the intentionally empty defaults probe,
    # actual choices need explicit contrasting normal and hover text colors.
    for command in script.commands:
        if command.type != CommandType.Menu:
            continue
        flags = script.command_params[int(command.type)]
        parsers = {PropertyType(i + 1).name: p for i, p in
                   zip((i for i, flag in enumerate(flags) if flag), command['components'])}
        text = parsers.get('PR_TEXT')
        if text is None or not text.entries:
            continue
        def constant(prop, default=None):
            p = parsers.get(prop)
            if p is None or not p.entries:
                return default
            assert len(p.entries) == 1 and len(p.entries[0].operands) == 1, f'{name}: nonliteral menu style {prop}'
            return p.entries[0].operands[0].value
        foreground = constant('PR_FONTCOLOR')
        hover = constant('PR_FONTHOVERCOLOR')
        assert foreground is not None and foreground != constant('PR_COLOR', 0), f'{name}: invisible normal Menu text'
        assert hover is not None and hover != constant('PR_HOVERCOLOR', 0), f'{name}: invisible hover Menu text'


def check_authored_controls(script, name):
    """All synthetic text-bearing UI has explicit font/color; buttons have labels and states."""
    kinds = {CommandType[n] for n in ('Menu', 'Button', 'Caption', 'EditNew', 'MemoNew', 'MesNew')}
    for command in script.commands:
        if command.type not in kinds:
            continue
        flags = script.command_params[int(command.type)]
        props = {PropertyType(i + 1).name: p for i, p in
                 zip((i for i, flag in enumerate(flags) if flag), command['components'])}
        def constant(key):
            p = props.get(key)
            if p and len(p.entries) == 1 and len(p.entries[0].operands) == 1:
                return p.entries[0].operands[0].value
            return None
        if constant('PR_NAME') == 'default_probe':
            continue
        for key in ('PR_FONTNAME', 'PR_FONTHEIGHT', 'PR_FONTCOLOR'):
            assert props.get(key) and props[key].entries, f'{name}: {command.type.name} lacks {key}'
        if command.type in (CommandType.EditNew, CommandType.MemoNew):
            assert constant('PR_COLOR') is not None and constant('PR_COLOR') != constant('PR_FONTCOLOR'), f'{name}: invisible editor text'
        if command.type == CommandType.Button:
            assert constant('PR_TEXT'), f'{name}: blank Button label'
            assert constant('PR_HOVERSOURCE') and constant('PR_PRESSEDSOURCE'), f'{name}: no Button hover/press feedback'


def check_literal_root_overlaps(script, name, image_size=None):
    # Conservative authoring guard, not a native renderer: literal rectangles/GAL bounds
    # and text extents catch full-screen root occluders. Dynamic expressions, branches,
    # called-page lifetimes and per-pixel alpha are handled by the VM scene survey.
    def literal(parser):
        if len(parser.entries) == 1 and int(parser.entries[0].type) == 1:
            operands = parser.entries[0].operands
            if len(operands) == 1 and int(operands[0].type) != 0:
                return operands[0].value
        return None
    active = {}
    for command in script.commands:
        if command.type == CommandType.ObjDel:
            target = literal(command.args['Name'])
            if target in active:
                del active[target]
        if command.type not in (CommandType.BoxNew, CommandType.ImgNew, CommandType.Caption, CommandType.Menu):
            continue
        flags = script.command_params[int(command.type)]
        parsers = {PropertyType(i + 1).name: parser for i, parser in
                   zip((i for i, flag in enumerate(flags) if flag), command['components'])}
        props = {prop: literal(parser) for prop, parser in parsers.items()}
        if any(parsers.get(prop) and parsers[prop].entries and props[prop] is None for prop in
               ('PR_PARENT', 'PR_PRIORITY', 'PR_LEFT', 'PR_TOP', 'PR_WIDTH', 'PR_HEIGHT')):
            continue
        if props.get('PR_PARENT') not in ('', None) or props.get('PR_VISIBLE') == 0 or props.get('PR_ALPHA') == 0:
            continue
        obj = props.get('PR_NAME')
        x, y, w, h = (props.get(p) or 0 for p in ('PR_LEFT', 'PR_TOP', 'PR_WIDTH', 'PR_HEIGHT'))
        if command.type == CommandType.ImgNew and image_size and isinstance(props.get('PR_SOURCE'), str):
            size = image_size(props['PR_SOURCE'])
            if size:
                w, h = size
                w *= (props.get('PR_ZOOMX') if props.get('PR_ZOOMX') is not None else 256) / 256
                h *= (props.get('PR_ZOOMY') if props.get('PR_ZOOMY') is not None else 256) / 256
        if command.type in (CommandType.Caption, CommandType.Menu) and isinstance(props.get('PR_TEXT'), str):
            lines = props['PR_TEXT'].splitlines()
            if lines:
                font = props.get('PR_FONTHEIGHT') or 16
                w = w or max(map(len, lines)) * font / 2
                h = h or (props.get('PR_ROWCOUNT') or len(lines)) * font
        priority = props.get('PR_PRIORITY') or 0
        if not isinstance(obj, str) or not all(isinstance(v, (int, float)) for v in (x, y, w, h, priority)) or min(w, h) <= 0:
            continue
        for other, (ox, oy, ow, oh, op) in active.items():
            assert priority != op or min(x+w, ox+ow) <= max(x, ox) or min(y+h, oy+oh) <= max(y, oy), \
                f'{name}({command.LineNo}): overlapping equal-priority root siblings {other!r}, {obj!r}'
        active[obj] = (x, y, w, h, priority)


def check_text_control_overlaps(script, name, image_size=None):
    """Reject literal Caption/Button text boxes that collide under the same parent."""
    def literal(parser):
        if len(parser.entries) == 1 and int(parser.entries[0].type) == 1:
            operands = parser.entries[0].operands
            if len(operands) == 1 and int(operands[0].type) != 0:
                return operands[0].value
        return None

    active = {}
    for command in script.commands:
        if command.type == CommandType.ObjDel:
            target = literal(command.args['Name'])
            if target in active:
                del active[target]
        if command.type not in (CommandType.Caption, CommandType.Button):
            continue
        flags = script.command_params[int(command.type)]
        parsers = {PropertyType(i + 1).name: parser for i, parser in
                   zip((i for i, flag in enumerate(flags) if flag), command['components'])}
        props = {prop: literal(parser) for prop, parser in parsers.items()}
        required = ('PR_NAME', 'PR_PARENT', 'PR_LEFT', 'PR_TOP')
        if any(parsers.get(prop) and parsers[prop].entries and props[prop] is None for prop in required):
            continue
        obj, parent = props.get('PR_NAME'), props.get('PR_PARENT')
        text = props.get('PR_TEXT')
        if not isinstance(obj, str) or not isinstance(parent, str) or not isinstance(text, str):
            continue
        x, y = props.get('PR_LEFT') or 0, props.get('PR_TOP') or 0
        font = props.get('PR_FONTHEIGHT') or 16
        if not all(isinstance(value, (int, float)) for value in (x, y, font)) or font <= 0:
            continue
        if command.type == CommandType.Caption:
            lines = text.splitlines() or ['']
            width = props.get('PR_WIDTH') or max(map(len, lines), default=1) * font * .6
            height = props.get('PR_HEIGHT') or len(lines) * font
        else:
            width = props.get('PR_WIDTH')
            height = props.get('PR_HEIGHT')
            source = props.get('PR_SOURCE')
            if image_size and isinstance(source, str):
                size = image_size(source)
                if size:
                    width = width or size[0]
                    height = height or size[1]
            width = width or max(len(text), 1) * font * .6
            height = height or font
        if not all(isinstance(value, (int, float)) and value > 0 for value in (width, height)):
            continue
        current = (command.type.name, obj, parent, x, y, width, height)
        for kind, other, other_parent, ox, oy, ow, oh in active.values():
            if parent != other_parent:
                continue
            if min(x + width, ox + ow) > max(x, ox) and min(y + height, oy + oh) > max(y, oy):
                raise AssertionError(f'{name}({command.LineNo}): overlapping text controls {other!r}, {obj!r}')
        active[obj] = current
