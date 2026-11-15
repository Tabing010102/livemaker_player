"""Read-only native LSB audit against a sample archive; run with uv --with pylivemaker."""
import argparse
from collections import Counter, defaultdict
import hashlib
import io
import json
from pathlib import Path
import struct
import importlib.util

from livemaker.archive import LMArchive
from livemaker.lpb import LMProject
from livemaker.lsb.command import CommandType, LabelReference
from livemaker.lsb.core import LiveParser, LiveParserArray, PropertyType
from livemaker.lsb.lmscript import LMScript
from PIL import Image
import livemaker.GalImagePlugin

COMPONENTS = 'BoxNew ImgNew MesNew Timer Movie Cinema Caption Menu Button ParticleNew FireNew Sound EditNew MemoNew MapImgNew WaveNew TileNew SliderNew ScrollbarNew GaugeNew CGCaption PrevMenuNew SaveCabinet LoadCabinet'.split()
_spec = importlib.util.spec_from_file_location('component_audit', Path(__file__).with_name('component-audit.py'))
_component_audit = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_component_audit)


def header(data):
    version, param_type, count, width = struct.unpack_from("<IBII", data)
    assert 103 <= version <= 117 and 0 < count <= 64 and width <= 22
    end = 13 + count * width
    masks = [set(i for i in range(width * 8) if data[13 + row * width + i // 8] & (1 << (i % 8))) for row in range(count)]
    return {"version": version, "paramType": param_type, "commandTypes": count, "maskWidth": width,
            "commands": struct.unpack_from("<I", data, end)[0]}, masks


def parsers(value):
    if isinstance(value, LiveParser):
        yield value
    elif isinstance(value, LiveParserArray):
        for item in value.parsers:
            yield from parsers(item)
    elif isinstance(value, (list, tuple)):
        for item in value:
            yield from parsers(item)


def property_names(bits):
    # Masks are zero-based; the published property enumeration includes PR_NONE.
    return [PropertyType(bit + 1).name if bit + 1 <= max(PropertyType) else f"unknown-bit-{bit}" for bit in sorted(bits)]


def canonical_rows(sample):
    counts = {name: Counter() for name in COMPONENTS}
    with LMArchive(sample) as archive:
        for name in archive.namelist():
            if name.lower().endswith('.lsb'):
                _, rows = header(archive.read(name, skip_checksum=False))
                for kind, histogram in counts.items():
                    histogram[tuple(sorted(rows[int(CommandType[kind])]))] += 1
    return {kind: set(histogram.most_common(1)[0][0]) for kind, histogram in counts.items()}


def inspect_archive(path, decoded, canonical=None):
    counts, layouts, commands, masks, active = Counter(), Counter(), Counter(), defaultdict(set), defaultdict(set)
    scripts, anomalies, functions = {}, [], set()
    expression_count, empty_count = 0, 0
    command_map = None
    if path.parent.name.lower() == 'native':
        mapping = json.loads(path.with_name('command-map.json').read_text(encoding='utf-8'))
        assert mapping['schema'] == 1
        command_map = {name.lower().replace('/', '\\'): rows for name, rows in mapping['scripts'].items()}
    with LMArchive(path) as archive:
        sizes = {}
        def image_size(source):
            if source not in sizes:
                try:
                    with Image.open(io.BytesIO(archive.read(source))) as image:
                        sizes[source] = image.size
                except (KeyError, ValueError, OSError):
                    sizes[source] = None
            return sizes[source]
        for name in archive.namelist():
            if not name.lower().endswith(".lsb"):
                continue
            data = archive.read(name, skip_checksum=False)
            info, rows = header(data)
            if canonical is not None:
                for kind, required in canonical.items():
                    enabled = rows[int(CommandType[kind])] if int(CommandType[kind]) < len(rows) else set()
                    if required - enabled:
                        anomalies.append({'script': name, 'kind': 'partial-component-mask', 'command': kind,
                                          'missing': property_names(required - enabled)})
            counts[info["paramType"]] += 1
            layouts[f"{info['version']}/{info['commandTypes']}x{info['maskWidth']}"] += 1
            digest = hashlib.sha256(data).hexdigest()
            if digest not in decoded:
                script = LMScript.from_file(io.BytesIO(data), call_name=name)
                assert script.to_lsb() == data, f"Independent LSB roundtrip differs: {path}:{name}"
                decoded[digest] = script
            script = decoded[digest]
            for command in script.commands:
                if command.type == CommandType.TextIns:
                    text = command['Text']
                    if text.version >= 104:
                        assert all(0 <= g.condition < len(text.conditions) for g in text.body), f'Invalid native condition index: {path}:{name}'
                    if text.version >= 105:
                        assert all(0 <= g.link < len(text.links) for g in text.body if hasattr(g, 'link')), f'Invalid native link index: {path}:{name}'
            _component_audit.check_rows(script, f'{path}:{name}')
            if canonical is not None:
                _component_audit.check_authored_menus(script, f'{path}:{name}')
                _component_audit.check_literal_root_overlaps(script, f'{path}:{name}', image_size)
            if command_map is not None:
                expected_map = [{'line': int(command.LineNo), 'index': index, 'type': command.type.name} for index, command in enumerate(script.commands)]
                assert command_map.get(name.lower().replace('/', '\\')) == expected_map, f'Stale native command map: {path}:{name}'
            assert len(script.commands) == info["commands"]
            scripts[name.lower().replace("/", "\\")] = (script, info)
            for command in script.commands:
                kind = command.type.name
                commands[kind] += 1
                bits = rows[int(command.type)]
                masks[kind].update(bits)
                components = command["components"] if "components" in command.keys() else []
                for bit, parser in zip(sorted(bits), components):
                    if parser.entries:
                        active[kind].add(bit)
                for value in command.args.values():
                    for parser in parsers(value):
                        expression_count += 1
                        if not parser.entries:
                            empty_count += 1
                        elif int(parser.entries[-1].type) != 1 or parser.entries[-1].name != "____arg":
                            # Statement assignments and loop init/update do not consume an expression result.
                            if not (command.type in (CommandType.Calc, CommandType.WhileInit, CommandType.WhileLoop) and int(parser.entries[-1].type) == 1):
                                anomalies.append({"script": name, "line": command.LineNo, "kind": "expression-result", "command": kind})
                        for operation in parser.entries:
                            if operation.func is not None:
                                functions.add(int(operation.func))
        names = set(scripts)
        if command_map is not None:
            assert set(command_map) == names, f'Native command map script inventory mismatch: {path}'
        for name, (script, _) in scripts.items():
            for command in script.commands:
                reference = command.args.get("Page")
                if isinstance(reference, LabelReference):
                    target = (reference.Page or name).lower().replace("/", "\\")
                    if ":" in target or target not in names:
                        anomalies.append({"script": name, "line": command.LineNo, "kind": "unlinked-page", "target": target})
                    elif reference.Label and not 0 <= reference.Label < len(scripts[target][0].commands):
                        anomalies.append({"script": name, "line": command.LineNo, "kind": "label-out-of-range", "target": target, "label": reference.Label})
        project = LMProject.from_file(io.BytesIO(archive.read("live.lpb", skip_checksum=False)))
        initial = project.init_lsb.lower().replace("/", "\\")
        if initial not in names:
            anomalies.append({"kind": "missing-start-page", "target": initial})
        for field, optional in [('init_lsb', False), ('exit_lsb', True)]:
            page = (getattr(project, field, '') or '').lower().replace('/', '\\')
            if optional and not page:
                continue
            if not page.endswith('.lsb') or page not in names:
                anomalies.append({'kind': 'invalid-lpb-page', 'field': field, 'target': page})
    return {"path": str(path), "scripts": len(scripts), "paramTypes": dict(sorted(counts.items())), "layouts": dict(layouts),
            "commands": dict(sorted(commands.items())), "expressions": expression_count, "emptyExpressions": empty_count,
            "functions": sorted(functions), "anomalies": anomalies, "initialPage": initial}, masks, active


def audit(kit, sample):
    decoded = {}
    canonical = canonical_rows(sample)
    reference, reference_masks, reference_active = inspect_archive(sample, decoded)
    archives = []
    aggregate_masks, aggregate_active = defaultdict(set), defaultdict(set)
    smoke = {}
    if (kit / 'smoke-manifest.json').exists():
        smoke = {r['game'] + '/Verify.exe': r['sourcePolicy'] for r in json.loads((kit / 'smoke-manifest.json').read_text(encoding='utf-8-sig'))['runs']}
    for path in sorted(kit.rglob("Verify.exe")):
        if path.parent.name.lower() != "native":
            continue
        # Explicit official tables and unmodified sample-context retain their own editor-version rows.
        explicit = path.relative_to(kit).parts[0] in ('official-mes-control', 'sample-context') or smoke.get(path.relative_to(kit).as_posix()) in ('official', 'sample')
        result, masks, active = inspect_archive(path, decoded, None if explicit else canonical)
        result["path"] = path.relative_to(kit).as_posix()
        result['componentPolicy'] = 'preserved explicit source/sample table, observed-union checked' if explicit else 'all 24 complete canonical rows; extensions restricted to observed editor union; literal root overlap checked'
        assert path.with_name('LiveLog.dll').is_file(), f'Missing LiveLog.dll: {path}'
        assert path.with_name('command-map.json').is_file(), f'Missing command-map.json: {path}'
        assert 0 not in result["paramTypes"], f"ParamType zero: {path}"
        assert not result["anomalies"], f"Native linkage/result anomaly: {path}: {result['anomalies'][:3]}"
        archives.append(result)
        if result["path"].startswith("sample-context/"):
            continue
        for kind, bits in masks.items():
            aggregate_masks[kind].update(bits)
        for kind, bits in active.items():
            aggregate_active[kind].update(bits)
    comparisons = []
    for kind in sorted(aggregate_masks):
        comparisons.append({"command": kind, "sampleMask": property_names(reference_masks[kind]),
                            "kitMask": property_names(aggregate_masks[kind]),
                            "kitActiveOnly": property_names(aggregate_active[kind] - reference_active[kind]),
                            "beyondSampleRuntime171Properties": property_names({x for x in aggregate_active[kind] if x >= 171})})
    return {"sample": reference, "archives": archives, "archiveCount": len(archives),
            "scriptCopies": sum(a["scripts"] for a in archives), "uniqueDecodedScripts": len(decoded), "maskComparison": comparisons,
            'canonical': {kind: property_names(bits) for kind, bits in canonical.items()},
            "interpretation": "A missing native mask bit is a nil parser, not an empty expression/default. Synthetic v117 pages require all modal complete rows and reject properties outside the observed sample/editor union. Explicit official tables and original LSBs retain their own versioned rows, checked against the same union. Every native command map is compared with decoded line/index/type records. Functions 169/170 require the modern named-cinema entry. No original executable was run."}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("kit", type=Path)
    parser.add_argument("--sample", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    result = audit(args.kit, args.sample)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"{result['archiveCount']} native archives; {result['scriptCopies']} LSB copies; no ParamType zero or partial synthetic component rows; all diagnostics present")


if __name__ == "__main__":
    main()
