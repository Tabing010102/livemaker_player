"""Independent format validation. Run with uv run --with pylivemaker; never runs an EXE."""
import argparse
import hashlib
import io
import json
import os
import struct
import importlib.util
import xml.etree.ElementTree as ET
from pathlib import Path

from livemaker.archive import LMArchive
from livemaker.lpb import LMProject
from livemaker.lsb.lmscript import LMScript
from livemaker.lsb.command import CommandType
from livemaker.lsb.core import PropertyType
from PIL import Image
import livemaker.GalImagePlugin  # Register the independent GAL decoder.
_spec = importlib.util.spec_from_file_location('component_audit', Path(__file__).with_name('component-audit.py'))
_component_audit = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_component_audit)


def check_project_links(archive):
    names = {n.replace('/', '\\').lower() for n in archive.namelist()}
    for name in archive.namelist():
        if not name.lower().endswith('.lpb'):
            continue
        project = LMProject.from_file(io.BytesIO(archive.read(name)))
        for field, optional in [('init_lsb', False), ('exit_lsb', True)]:
            page = getattr(project, field, '') or ''
            if optional and not page:
                continue
            assert page.lower().endswith('.lsb') and page.replace('/', '\\').lower() in names, f'{name}:{field} missing compiled page: {page}'


def check_stream_storage(archive):
    for name in archive.namelist():
        if Path(name).suffix.lower() in ('.ogg', '.wav', '.wma', '.mp3', '.mpg', '.mpeg', '.wmv', '.asf', '.avi'):
            assert int(archive.getinfo(name).compress_type) in (1, 2), f'Native streaming cannot consume zlib payload: {name}'


def check_user_media(folder, archive, run):
    run_id = run['id']
    if run_id not in ('media-full-directshow', 'media-full-wmp', 'media-click-directshow', 'media-click-wmp'):
        return
    wmp = run_id.endswith('-wmp')
    assert run['ini'] == '[Video]\r\nUseWMP=' + ('1' if wmp else '0') + '\r\n'
    page = 'video-wmp.lsb' if wmp else 'video.lsb'
    script = LMScript.from_file(io.BytesIO(archive.read(page)), call_name=page)
    sources = []
    for command in script.commands:
        if command.type != CommandType.Movie:
            continue
        flags = script.command_params[int(command.type)]
        props = {PropertyType(i + 1).name: p for i, p in zip((i for i, flag in enumerate(flags) if flag), command['components'])}
        sources.append(props['PR_SOURCE'].entries[0].operands[0].value)
    assert sources == (['timecode.wmv'] * 2 if wmp else ['timecode.mpg'] * 2 + ['timecode.avi'] * 2), sources
    for kind in (CommandType.MediaPlay, CommandType.MovieStop):
        assert sum(c.type == kind for c in script.commands) == len(sources)
    stops = [i for i, c in enumerate(script.commands) if c.type == CommandType.MovieStop]
    assert all(str(script.commands[i]['Wait']) == '0' for i in stops), f'{page}: full page MovieStop must be Wait=FALSE'
    for i in stops:
        assert i + 1 < len(script.commands) and script.commands[i + 1].type == CommandType.Wait
        assert int(str(script.commands[i + 1]['Time'])) >= 1300, f'{page}: MovieStop needs an explicit post-stop wait'


def check_guide(kit):
    path = kit / 'scripts/guide-steps.json'
    if not path.exists():
        return {}
    steps = json.loads(path.read_text(encoding='utf-8-sig'))
    if (kit / 'guide-extra.json').exists():
        steps += json.loads((kit / 'guide-extra.json').read_text(encoding='utf-8-sig'))
    by_id = {s['id']: s for s in steps}
    assert len(by_id) == len(steps)
    plan = json.loads((kit / 'scripts/coordinator-plan.json').read_text(encoding='utf-8-sig'))
    assert plan['estimateSeconds'] == sum(s['estimateSeconds'] for s in plan['steps']) <= 900
    assert plan['globalSeconds'] <= 900
    automatic = {s['id'] for s in plan['steps']}
    for entry in plan['steps']:
        assert set(entry['runs']) == {r['name'] for r in by_id[entry['id']]['runs']}, entry['id']
    visual = by_id['visual-input']
    memo = {r['name']: r for r in visual['runs'] if r.get('case') == 'memo-restore'}
    assert memo['memo-native']['import'] == 'native/saves/save.dat' and memo['memo-player']['import'] == 'player/saves/save.dat'
    assert all(r.get('case') != 'memo-restore' for r in by_id['restore']['runs'])
    assert {'video', 'video-wmp'} <= {r.get('case') for r in by_id['media']['runs']}
    assert not automatic & {'input', 'visual-input', 'media', 'midi-bank', 'midi-device', 'host', 'functions', 'multi-dpi'}
    assert by_id['soak']['deferred']
    human = [s for s in steps if s['id'] not in automatic and not s.get('deferred') and not s.get('optional')]
    return {'coordinator_steps': len(automatic), 'coordinator_estimate_seconds': plan['estimateSeconds'],
            'human_required_minutes': sum(s['minutes'] for s in human), 'human_required_steps': [s['id'] for s in human]}


def read_manifest(kit):
    manifest = json.loads((kit / "kit-manifest.json").read_text(encoding="utf-8"))
    assert type(manifest.get("version")) is int and manifest["version"] == 1, f"Unsupported kit manifest version: {kit}"
    return manifest


def check(kit, decoded=None):
    if decoded is None:
        decoded = set()
    manifest = read_manifest(kit)
    official = manifest["kitId"] == "lm3-official-mes-control"
    expected = {a["path"]: a for a in manifest["assets"]}
    for name, asset in expected.items():
        if name == "runtime-prefix":
            with (kit / "native" / "Verify.exe").open("rb") as stream:
                data = stream.read(asset["bytes"])
        else:
            data = (kit / name if name.startswith(("native/", "native-input/")) else kit / "loose" / name).read_bytes()
        assert len(data) == asset["bytes"] and hashlib.sha256(data).hexdigest() == asset["sha256"], name
    counts = {"entries": 0, "scripts": 0, "images": 0}
    with LMArchive(kit / "native" / "Verify.exe") as archive:
        check_project_links(archive)
        check_stream_storage(archive)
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
            data = archive.read(name, skip_checksum=False)
            assert data == (kit / "loose" / name).read_bytes(), name
            digest = hashlib.sha256(data).hexdigest()
            assert digest == expected[name]["sha256"], name
            counts["entries"] += 1
            if name.endswith(".lsb"):
                counts["scripts"] += 1
                key = (name, digest)
                if key not in decoded:
                    script = LMScript.from_file(io.BytesIO(data), call_name=name)
                    assert script.version == 117, name
                    assert data[4] in (1, 2, 3, 4), f"Invalid compiled page ParamType: {name}: {data[4]}"
                    assert script.to_lsb() == data, name
                    if not official:
                        _component_audit.check_rows(script, name)
                        _component_audit.check_authored_menus(script, name)
                        _component_audit.check_authored_controls(script, name)
                        _component_audit.check_literal_root_overlaps(script, name, image_size)
                        _component_audit.check_text_control_overlaps(script, name, image_size)
                        for command in script.commands:
                            if command.type == CommandType.MovieStop:
                                assert str(command['Wait']) not in ('1', 'TRUE'), f'{name}:{command.LineNo} MovieStop Wait=TRUE is reserved for the native wait probe'
                    decoded.add(key)
                else:
                    counts["reused_script_decodes"] = counts.get("reused_script_decodes", 0) + 1
            elif name.lower().endswith('.lpm') and not data.startswith(b'LivePrevMenu'):
                xml = ET.fromstring(data.decode('cp932'))
                assert xml.tag == 'PrevMenu' and int(xml.findtext('Version', '0')) >= 200, f'Native XML LPM requires version >=200: {name}'
            elif name.endswith(".gal"):
                if official:
                    # Stock multi-layer Gale files hit known pylivemaker alpha-decoder limitations.
                    # They are copied byte-for-byte, rather than generated by this kit.
                    source = os.environ.get("LM_OFFICIAL_DIR")
                    if source:
                        assert data == (Path(source) / "mes-control" / "runimage" / name).read_bytes(), name
                    counts["preserved_gals"] = counts.get("preserved_gals", 0) + 1
                    counts["official_source_compared"] = bool(source)
                    continue
                counts["images"] += 1
                key = (name, digest)
                if key in decoded:
                    counts["reused_image_decodes"] = counts.get("reused_image_decodes", 0) + 1
                    continue
                stream = io.BytesIO(data)
                with Image.open(stream) as image:
                    for frame in range(getattr(image, "n_frames", 1)):
                        image.seek(frame)
                        # pylivemaker's seek predates Pillow's fp-clearing lifecycle.
                        # Restore the caller-owned stream, as native multi-frame plugins do.
                        image.fp = stream
                        image.load()
                        assert image.width > 0 and image.height > 0
                decoded.add(key)
            elif name in ("named.lcm", "particle.lmt") and not official:
                # Independent fixture-only wire check: no production Cinema reader is used here.
                named = name == "named.lcm"
                assert data[:13] == (b"LiveCinema113" if named else b"LiveMotion112")
                tracks, = struct.unpack_from("<i", data, 38)
                assert tracks == (2 if named else 1)
                offset = 42
                for index in range(tracks):
                    kind, previous, duration, order, authored, period, priority = struct.unpack_from("<B6i", data, offset)
                    assert (kind, previous, duration, order) == (0, index - 1, 60 if named else 30, index)
                    assert authored == (999 if index else 0)
                    offset += 28
                    if named:
                        size, = struct.unpack_from("<I", data, offset)
                        offset += 4
                        assert data[offset:offset + size] == (b"chara" if index == 0 else b"follow")
                        offset += size
                    # Transform: 3 points, 2 flags, angle pair, X scale pair+flag,
                    # alpha pair+flag, 4 clip points+2flags, Y scale pair+flag, 2 blur points.
                    offset += 24 + 2 + 16 + 17 + 9 + 34 + 17 + 16
                    size, = struct.unpack_from("<I", data, offset)
                    offset += 4
                    assert data[offset:offset + size] == (b"color.gal" if named else b"dot.gal")
                    offset += size
                assert offset == len(data)
                counts["authored_cinema"] = counts.get("authored_cinema", 0) + 1
        assert "INSTALL.DAT" in archive.namelist()
    data = (kit / "loose" / "live.lpb").read_bytes()
    project = LMProject.from_file(io.BytesIO(data))
    assert project.project_name == ("LiveMaker Verification Official" if official else "LiveMaker Verification Kit v1")
    if not official:
        assert project.init_lsb in ("main.lsb", "focus.lsb") or project.init_lsb.startswith("entry-")
    prefix = project.to_lpb()
    # pylivemaker has no folder-table schema. Validate the remaining field independently.
    assert data[:len(prefix)] == prefix
    tail = data[len(prefix):]
    if not official:
        assert struct.unpack("<III", tail) == (1, 0, 0), "Expected one empty root folder on disk zero"
    else:
        count, = struct.unpack_from("<I", tail)
        offset = 4
        for _ in range(count):
            size, = struct.unpack_from("<I", tail, offset)
            offset += 4
            tail[offset:offset + size].decode("cp932")
            offset += size + 4
        assert offset == len(tail)
    counts["lpb_prefix_bytes"] = len(prefix)
    counts["lpb_folder_entries"] = count if official else 1
    variants = manifest.get("focusVariants", [])
    if variants:
        assert len(variants) == 2
        for v in variants:
            assert json.loads((kit / v["directory"] / "focus-variant.json").read_text(encoding="utf-8")) == v
        left, right = [(kit / v["directory"] / "loose" / "live.lpb").read_bytes() for v in variants]
        assert len(left) == len(right)
        offsets = [i for i, pair in enumerate(zip(left, right)) if pair[0] != pair[1]]
        assert offsets == [variants[0]["lpbByteOffset"]] == [variants[1]["lpbByteOffset"]]
        assert left[offsets[0]] == 0 and right[offsets[0]] == 1
        counts["focusVariants"] = {v["directory"]: check(kit / v["directory"], decoded) for v in variants}
    if (kit / "official-mes-control").exists():
        counts["official"] = check(kit / "official-mes-control", decoded)
    counts["entryPoints"] = {}
    for entry in manifest.get("entryPoints", []):
        if entry["nativeAvailable"]:
            counts["entryPoints"][entry["id"]] = check(kit / entry["directory"], decoded)
        else:
            assert entry["blockedReason"]
            assert not (kit / entry["directory"] / "native" / "Verify.exe").exists()
    if (kit / "play-inputs" / "inputs.json").exists():
        checkpoints = json.loads((kit / "play-inputs" / "inputs.json").read_text(encoding="utf-8-sig"))
        for checkpoint in checkpoints:
            route = kit / "play-inputs" / "routes" / (checkpoint["route"] + ".json")
            assert hashlib.sha256(route.read_bytes()).hexdigest() == checkpoint["routeSha256"].lower()
            game_manifest = kit / checkpoint["game"] / "kit-manifest.json"
            assert hashlib.sha256(game_manifest.read_bytes()).hexdigest() == checkpoint["gameManifestSha256"].lower()
            for selection in [checkpoint] + ([checkpoint["baseline"]] if "baseline" in checkpoint else []):
                selected_path = kit / selection["save"]
                generated_path = kit / selection["generatedSave"]
                assert hashlib.sha256(selected_path.read_bytes()).hexdigest() == selection["sha256"].lower()
                assert hashlib.sha256(generated_path.read_bytes()).hexdigest() == selection["inputSha256"].lower()
                with LMArchive(selected_path) as selected, LMArchive(generated_path) as generated:
                    assert hashlib.sha256(selected.read("GAMESAVEDATA0")).hexdigest() == selection["slotSha256"]
                    for name in selected.namelist():
                        source_name = {"GAMESAVEDATA0": "GAMESAVEDATA" + str(selection["originalSlot"]),
                                       "LMPLAYER_VM_0": "LMPLAYER_VM_" + str(selection["originalSlot"])}.get(name, name)
                        assert selected.read(name, skip_checksum=False) == generated.read(source_name, skip_checksum=False)
        sample = kit / "sample-context"
        for asset in read_manifest(sample)["assets"]:
            with (sample / asset["path"]).open("rb") as source:
                assert hashlib.file_digest(source, "sha256").hexdigest() == asset["sha256"]
        counts["play_checkpoints"] = len(checkpoints)
        counts["play_continuation_baselines"] = sum("baseline" in c for c in checkpoints)
    return counts


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("kit", type=Path)
    args = parser.parse_args()
    if (args.kit / 'smoke-manifest.json').exists():
        counts = check_smoke(args.kit)
    else:
        counts = check(args.kit)
        counts.update(check_guide(args.kit))
    batches = [p for p in args.kit.rglob("*") if p.is_file() and p.suffix.lower() in (".cmd", ".bat")]
    for path in batches:
        data = path.read_bytes()
        assert data and data.isascii(), f"Batch launcher must contain ASCII only: {path}"
        remainder = data.replace(b"\r\n", b"")
        assert data.endswith(b"\r\n") and b"\r" not in remainder and b"\n" not in remainder, f"Batch launcher must use CRLF: {path}"
        if path.name in ("开始验证.cmd", "Start-Verification.cmd"):
            assert data.endswith(b'pause\r\n') and b'Coordinator' not in data, f"User launcher must end with pause and not invoke preflight: {path}"
    counts["batch_launchers"] = len(batches)
    native_types = {}
    for path in sorted(args.kit.rglob("Verify.exe")):
        if path.parent.name.lower() != "native":
            continue
        assert path.with_name('LiveLog.dll').is_file(), f'Missing LiveLog.dll: {path}'
        command_map = json.loads(path.with_name('command-map.json').read_text(encoding='utf-8'))
        assert command_map['schema'] == 1 and command_map['scripts'], f'Missing/invalid native command map: {path}'
        types = {}
        with LMArchive(path) as archive:
            check_project_links(archive)
            check_stream_storage(archive)
            for name in archive.namelist():
                if name.lower().endswith(".lsb"):
                    data = archive.read(name, skip_checksum=False)
                    assert data[4] in (1, 2, 3, 4), f"Invalid page ParamType: {path}:{name}: {data[4]}"
                    types[data[4]] = types.get(data[4], 0) + 1
        assert types, f"No native LSBs in {path}"
        native_types[path.relative_to(args.kit).as_posix()] = types
    counts["native_page_types"] = native_types
    print(json.dumps(counts, indent=2))


def check_smoke(kit):
    plan = json.loads((kit / 'smoke-manifest.json').read_text(encoding='utf-8-sig'))
    ids = {r['id'] for r in plan['runs']}
    assert len(ids) == len(plan['runs'])
    counts = {'smoke_runs': len(ids), 'default_estimate_seconds': 0, 'sweep_estimate_seconds': 0,
              'save_commit_endpoints': [], 'polling_checkpoints': [], 'expected_native_limits': []}
    for run in plan['runs']:
        folder = kit / run['game']
        with LMArchive(folder / 'Verify.exe') as archive:
            check_project_links(archive)
            check_stream_storage(archive)
            check_user_media(folder, archive, run)
            endpoint = run.get('end')
            if run['id'] == 'title-native-write':
                assert endpoint == {'page': 'ノベルシステム\\■終了時.lsb', 'type': 'Calc', 'line': 0}
                endpoint = next(p['point'] for p in run['requiredLogPoints'] if p['id'] == 'terminate')
                assert endpoint == {'page': 'title-snapshot.lsb', 'type': 'Terminate', 'line': 7}
            if (run.get('slots') or run.get('images')) and endpoint and endpoint['type'] in ('Terminate', 'Exit'):
                page = LMScript.from_file(io.BytesIO(archive.read(endpoint['page'])), call_name=endpoint['page'])
                index = next(i for i, c in enumerate(page.commands) if c.LineNo == endpoint['line'] and c.type.name == endpoint['type'])
                wait = page.commands[index - 1]
                assert index > 0 and wait.type == CommandType.Wait and not wait.NotUpdate and int(str(wait['Time'])) >= 1200, f'Missing native save commit interval: {run["id"]}'
                counts['save_commit_endpoints'].append(run['id'])
            if run['id'] == 'video-wmv-loose':
                assert 'timecode.wmv' not in archive.namelist() and run['mediaStorage'] == 'loose-only'
                packed = next(r for r in plan['runs'] if r['id'] == 'video-wmv')
                assert run['sweep'] and packed['sweep'] and run['ini'] == packed['ini'] == '[Video]\r\nUseWMP=0\r\n'
                with LMArchive(kit / packed['game'] / 'Verify.exe') as control:
                    assert (folder / 'timecode.wmv').read_bytes() == control.read('timecode.wmv')
                    assert archive.read('smoke.lsb') == control.read('smoke.lsb'), 'WMV storage control changed script'
            if run['sourcePolicy'] == 'synthetic':
                for page in ('main.lsb', 'transient-load.lsb'):
                    _component_audit.check_authored_menus(LMScript.from_file(io.BytesIO(archive.read(page)), call_name=page), page)
            for name in archive.namelist():
                if name.lower().endswith('.lpm'):
                    data = archive.read(name)
                    if not data.startswith(b'LivePrevMenu'):
                        xml = ET.fromstring(data.decode('cp932'))
                        assert int(xml.findtext('Version', '0')) >= 200, name
        mapping = json.loads((folder / 'command-map.json').read_text(encoding='utf-8'))['scripts']
        if run.get('expectedNativeLimit'):
            assert run['sweep']
            rule = run['nativeLimit']; point = rule['point']
            assert rule['evidence']
            if run.get('mediaWaitProbe'):
                assert rule['kind'] == 'stall'
                assert run['id'] in ('media-wait-directshow', 'media-wait-wmp')
                page = run['mediaWaitPage']; assert page in ('video.lsb', 'video-wmp.lsb')
                with LMArchive(folder / 'Verify.exe') as archive:
                    probe = LMScript.from_file(io.BytesIO(archive.read(page)), call_name=page)
                stops = [c for c in probe.commands if c.type == CommandType.MovieStop]
                assert len(stops) >= 1 and all(str(c['Wait']) == '1' for c in stops)
                assert point == {'page': page, 'line': stops[0].LineNo, 'type': 'MovieStop'}
                assert any(c['line'] == stops[0].LineNo and c['type'] == 'MovieStop' for c in mapping[page])
                assert rule['id'] == 'sample-movie-stop-wait'
            elif run.get('wmpClickProbe'):
                assert run['id'] == 'media-click-wmp' and run['forbiddenLogPage'] == 'video-click.lsb'
                assert rule['kind'] == 'wmp-child-click' and rule['id'] == 'sample-wmp-child-click'
                assert point['page'] == 'video-click.lsb' and point['type'] == 'ObjDel'
                assert any(c['line'] == point['line'] and c['type'] == 'ObjDel' for c in mapping['video-click.lsb'])
            else:
                assert rule['kind'] == 'stall'
                assert run['id'] in ('video-wmv', 'video-wmv-loose') and run['requireVideoPixels']
                assert rule['id'] == 'sample-live-dll-directshow-wmv'
                assert point == {'page': 'smoke.lsb', 'line': 0, 'type': 'Movie'}
                assert any(c['line'] == 0 and c['type'] == 'Movie' for c in mapping['smoke.lsb'])
            counts['expected_native_limits'].append(run['id'])
        if run['id'] == 'video-wmp':
            assert run['sweep'] and not run.get('expectedNativeLimit') and not run['requireVideoPixels']
            assert run['ini'] == '[Video]\r\nUseWMP=1\r\n'
        for field in ('end', 'closeAt', 'dialogAt', 'requiredLogPoint', 'captureAt'):
            point = run.get(field)
            if point:
                assert any(c['line'] == point['line'] and c['type'] == point['type'] for c in mapping[point['page']]), (run['id'], field)
        required_points = run.get('requiredLogPoints') or []
        for required in required_points:
            point = required['point']
            assert required.get('id') and any(c['line'] == point['line'] and c['type'] == point['type'] for c in mapping[point['page']]), (run['id'], required.get('id'))
        for action in run.get('actions', []):
            if action['kind'] == 'click':
                assert 0 <= action['x'] < run['logicalWidth'] and 0 <= action['y'] < run['logicalHeight']
            if 'line' in action:
                assert any(c['line'] == action['line'] and c['type'] == action['type'] for c in mapping[action['page']]), (run['id'], action)
        for checkpoint in [run.get('observeCheckpoint'), run.get('closeCheckpoint'), run.get('actionCheckpoint')]:
            if not checkpoint:
                continue
            point = checkpoint['point']
            assert point['page'] in checkpoint['pages'] and len(checkpoint['pages']) == 2
            assert checkpoint['hits'] >= 3 and checkpoint['stableMs'] >= 1200
            assert point['line'] == (48 if point['type'] == 'While' else 71)
            assert any(c['line'] == point['line'] and c['type'] == point['type'] for c in mapping[point['page']])
            assert not run.get('observeAnyWait')
            counts['polling_checkpoints'].append(run['id'])
        if run['id'] in ('official-sample', 'official-modern'):
            assert run.get('closeCheckpoint') and run.get('visualReview')
        if run['id'] == 'transient-warm':
            assert run['requiredLogPoint']['page'] == 'transient-warm.lsb'
            assert [(a['x'], a['y']) for a in run['actions']] == [(110, 164)]
        if run['id'] == 'transient-cold':
            assert run['forbiddenLogPage'] == 'transient-warm.lsb'
            assert [(a['x'], a['y']) for a in run['actions']] == [(110, 128)]
        if run.get('video'):
            assert 'save:smoke-video.gal' in run['images']
            assert run['requireVideoPixels'] == (run['id'] not in ('video-wmp', 'video-overlay'))
        if run.get('fullMediaPage'):
            assert run['sweep'] == run['fullMediaClick'] and (not run.get('expectedNativeLimit') or run.get('wmpClickProbe'))
            with LMArchive(folder / 'Verify.exe') as archive:
                data = archive.read(run['fullMediaPage'])
                assert hashlib.sha256(data).hexdigest() == run['fullMediaSha256']
                page = LMScript.from_file(io.BytesIO(data), call_name=run['fullMediaPage'])
                kinds = [c.type for c in page.commands]
                assert kinds.count(CommandType.Movie) == (2 if run['id'].endswith('-wmp') else 4)
                assert kinds.count(CommandType.MediaPlay) == kinds.count(CommandType.MovieStop) == kinds.count(CommandType.Movie)
            assert run['ini'] == '[Video]\r\nUseWMP=' + ('1' if run['id'].endswith('-wmp') else '0') + '\r\n'
            if run['fullMediaClick'] and not run.get('wmpClickProbe'):assert run['requiredLogPoint']['page'] == 'video-click.lsb'
        assert run.get('end') or run.get('observeOnly'), run['id']
        assert 0 < run['stallSeconds'] <= run['limitSeconds']
        assert run.get('dependency') is None or run['dependency'] in ids
        if run.get('seed'):
            assert hashlib.sha256((kit / run['seed']).read_bytes()).hexdigest() == run['seedSha256'].lower()
        if run.get('onlyExplicit'):
            if run['id'] == 'title-native-write':
                assert run['sourcePolicy'] == 'official' and not run.get('seed') and not run.get('dependency') and run['slots'] == ['GAMESAVEDATA54']
            else:
                assert run['id'].startswith('resume-') and (run.get('seed') or run.get('dependency')) and run['slots']
            if run.get('seed'):
                with LMArchive(kit / run['seed']) as seed:
                    slot = 0 if run.get('routeSeed') else 14
                    assert f'GAMESAVEDATA{slot}' in seed.namelist() and not set(run['slots']) & set(seed.namelist()), run['id']
                    if run.get('nativeSeedSha256'):
                        assert hashlib.sha256(seed.read('GAMESAVEDATA0')).hexdigest() == run['nativeSeedSha256']
            if run['id'] != 'title-native-write': assert run['end']['type'] == 'Terminate'
            assert not run.get('observeOnly')
            if run['id'] in ('resume-true-portrait','resume-true-portrait-feedback','resume-portrait-missing-idle'):
                negative = run['id'] == 'resume-portrait-missing-idle'
                assert run['portraitExpectation'] == ('eyes-only' if negative else 'whole') and run['slots'] == ['GAMESAVEDATA52']
                assert ('portrait-idle' in {p['id'] for p in required_points}) != negative
        else:
            counts[('sweep' if run['sweep'] else 'default') + '_estimate_seconds'] += run['estimateSeconds']
    assert counts['default_estimate_seconds'] <= 330 and counts['sweep_estimate_seconds'] <= 360
    assert set(counts['expected_native_limits']) == {'video-wmv', 'video-wmv-loose', 'media-wait-directshow', 'media-wait-wmp', 'media-click-wmp'}
    return counts


if __name__ == "__main__":
    main()
