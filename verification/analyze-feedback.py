"""Read a feedback ZIP without extracting it. Standard library only; run through uv."""
import argparse
import hashlib
import json
import re
import zipfile
from pathlib import Path, PurePosixPath


def analyze(path):
    with zipfile.ZipFile(path) as archive:
        names = archive.namelist()
        if len(names) != len(set(names)):
            raise ValueError("Duplicate ZIP entries")
        for item in archive.infolist():
            p = PurePosixPath(item.filename)
            if p.is_absolute() or ".." in p.parts or "\\" in item.filename or ":" in item.filename:
                raise ValueError("Unsafe ZIP entry: " + item.filename)
            if item.file_size > 512 * 1024 * 1024:
                raise ValueError("Unexpectedly large feedback entry: " + item.filename)

        def read(name, default=None):
            if name not in names:
                return default
            info = archive.getinfo(name)
            if info.file_size > 64 * 1024 * 1024:
                raise ValueError("JSON exceeds analysis limit: " + name)
            return json.loads(archive.read(name).decode("utf-8-sig"))

        state = read("progress.json")
        plan = read("guide-steps.json")
        manifest = read("kit-manifest.json")
        session, probes = read('session.json'), read('summary.json')
        focused = session is not None and session.get('schema') == 1 and isinstance(probes, list)
        if focused:
            plan = [{"id": p['id'], "title": p['title']} for p in probes]
            expected = ['host.json', 'answer.json'] + (['player-report.json'] if session['dryRun'] else
                       ['dbglog.txt', 'probe-livelog.txt', 'last-command.json', 'command-map.json'])
            state = {'schema': 2, 'dryRun': session['dryRun'], 'steps': {p['id']: {
                'directory': p['id'], 'status': p['status'], 'error': p.get('error'),
                'answers': [{'question': p['question'], 'answer': p['answer']}],
                'runs': [{'name': 'player-dryrun' if session['dryRun'] else 'native', 'path': '', 'expected': expected}]
            } for p in probes}}
            manifest = {'version': 1, 'experiments': []}
        if not state or plan is None or not manifest:
            raise ValueError("Missing progress.json, guide-steps.json or kit-manifest.json")
        if state.get("schema") != 2:
            raise ValueError("Unsupported progress schema")
        if type(manifest.get("version")) is not int or manifest["version"] != 1:
            raise ValueError("Unsupported kit manifest version")
        summary = {"schema": 1, "zip": Path(path).name, "dryRun": state["dryRun"], "steps": [], "experiments": [], "missing": [], "integrityErrors": []}
        summary["lastGuideError"] = read("fatal-error.json")
        expected_hash = state.get("kitSha256", "").lower()
        if not focused and hashlib.sha256(archive.read("kit-manifest.json")).hexdigest() != expected_hash:
            summary["integrityErrors"].append("kit-manifest.json does not match progress")
        build_hash = state.get("buildInfoSha256")
        if build_hash and ("build-info.json" not in names or hashlib.sha256(archive.read("build-info.json")).hexdigest() != build_hash.lower()):
            summary["integrityErrors"].append("build-info.json does not match progress")
        for item in read("artifact-inventory.json", []):
            name = item["path"]
            if name not in names:
                summary["missing"].append(name)
            elif name != "artifact-inventory.json":
                with archive.open(name) as source:
                    digest = hashlib.file_digest(source, "sha256").hexdigest()
                if digest != item["sha256"].lower():
                    summary["integrityErrors"].append(name)
        all_comparisons = []
        for step in plan:
            record = state["steps"].get(step["id"], {})
            prefix = record.get("directory", "")
            row = {"id": step["id"], "title": step["title"], "references": step.get("references", []),
                   "status": record.get("status", "not-run"), "startedUtc": record.get("startedUtc"), "endedUtc": record.get("endedUtc"),
                   "reason": record.get("error", record.get("reason", "")), "answers": record.get("answers", []), "comparisons": [], "missing": [], "audio": [], "midiBanks": [], "logicalPages": [], "nativeLogs": []}
            for run in record.get("runs", []):
                run_prefix = '/'.join(part for part in (prefix, run['path']) if part)
                native = read(f"{run_prefix}/last-command.json")
                # Older recorders may only copy the raw CP932 log. Reconstruct the tail without executing code.
                if native is None:
                    log = next((f"{run_prefix}/{name}" for name in ("probe-livelog.txt", "dbglog.txt") if f"{run_prefix}/{name}" in names), None)
                    if log:
                        lines = archive.read(log).decode("cp932", errors="replace").splitlines()
                        commands = [re.match(r"^[0-9a-fA-F]{8} : (?:<Event>)?(.+)\((\d+)\)$", line) for line in lines]
                        commands = [match for match in commands if match]
                        native = {"commandLines": len(commands), "lastRaw": commands[-1][0] if commands else None,
                                  "finalSeen": "# LiveLogFinal" in lines, "commands": []}
                        if commands:
                            page, line = commands[-1][1].replace("/", "\\"), int(commands[-1][2])
                            native.update(page=page, line=line)
                            mapping = read(f"{run_prefix}/command-map.json", {}).get("scripts", {})
                            entries = next((rows for name, rows in mapping.items() if name.replace("/", "\\").lower() == page.lower()), [])
                            native["commands"] = [entry for entry in entries if entry["line"] == line]
                if native is not None:
                    row["nativeLogs"].append({"run": run["name"], **native})
                for expected in run.get("expected", []):
                    name = f"{run_prefix}/{expected}"
                    if name not in names:
                        row["missing"].append(name)
                loopback = read(f"{run_prefix}/loopback.json")
                if loopback:
                    row["audio"].append({"run": run["name"], "metrics": loopback})
                    if "Frames" in loopback and f"{run_prefix}/loopback.wav" not in names:
                        row["missing"].append(f"{run_prefix}/loopback.wav")
                log_name = f"{run_prefix}/player.log"
                if log_name in names:
                    for line in archive.read(log_name).decode("utf-8-sig", errors="replace").splitlines():
                        if "MIDI bank:" in line:
                            row["midiBanks"].append({"run": run["name"], "line": line})
            for comparison in record.get("comparisons", []):
                name = f"{prefix}/{comparison['path']}"
                report = read(name)
                if report is None:
                    row["missing"].append(name)
                    continue
                compact = {"path": name, "slot": comparison.get("slot"), "equal": report["equal"], "complete": report["complete"],
                           "values": report["comparedValues"], "differences": len(report["differences"]),
                           "changedImages": sum(i["differentPixels"] != 0 for i in report["images"]), "errors": report["errors"]}
                row["comparisons"].append(compact)
                all_comparisons.append((step["id"], comparison.get("slot"), report))
            if record.get("status") == "completed":
                for page in step.get("logicalPages", []):
                    image = f"{prefix}/player-baseline/gpu/{page}.png"
                    row["logicalPages"].append({"page": page, "playerImage": image, "nativeFrames": f"{prefix}/native/frames.jsonl"})
                    if image not in names:
                        row["missing"].append(image)
            summary["missing"].extend(row["missing"])
            summary["steps"].append(row)
        for experiment in manifest["experiments"]:
            slot = experiment["slot"]
            comparisons = []
            for step_id, selected, report in all_comparisons:
                if selected != slot and not (selected is None and experiment["automatic"]):
                    continue
                differences = [d for d in report["differences"] if d["key"].startswith(f"slot/{slot}/")]
                errors = [e for e in report["errors"] if f"slot/{slot}" in e or "save.dat" in e]
                comparisons.append({"step": step_id, "slotComplete": not errors, "variableDifferences": len(differences),
                                    "errors": errors, "note": "图像差异见步骤完整比较报告；随机像素/时间差由协调者判读。"})
            summary["experiments"].append({"id": experiment["id"], "slot": slot, "automatic": experiment["automatic"], "comparisons": comparisons})
        summary["missing"] = sorted(set(summary["missing"]))
        return summary


def markdown(result):
    def cell(value):
        return str(value or "").replace("|", "\\|").replace("\n", "<br>").replace("\r", "")
    lines = ["# 实机反馈摘要", "", f"文件：{result['zip']}", "", f"**演练数据：{result['dryRun']}**。演练不证明原版、IME、DPI或听感通过。", "",
             "|步骤|状态|自动比较|原因/缺项|", "|---|---|---|---|"]
    for row in result["steps"]:
        comparisons = "; ".join(f"slot {r['slot'] if r['slot'] is not None else 'auto'}: 完整={r['complete']}, 相等={r['equal']}, 值差={r['differences']}, 图差={r['changedImages']}" for r in row["comparisons"])
        lines.append(f"|{cell(row['id'])} {cell(row['title'])}|{row['status']}|{cell(comparisons)}|{cell(row['reason'])} {cell('; '.join(row['missing']))}|")
    lines += ["", "## 每项实验", "", "|ID/槽位|比较结果|", "|---|---|"]
    for row in result["experiments"]:
        text = "; ".join(f"{r['step']}: 槽完整={r['slotComplete']}, 变量差={r['variableDifferences']}" for r in row["comparisons"]) or "未收到此槽比较；检查步骤跳过/阻塞记录"
        lines.append(f"|{row['id']}/{row['slot']}|{text}|")
    lines += ["", "## 用户回答与备注", "", "以每道原问题的选项为准；一般为1一致/正常、2略有差异、3明显不同/失败、4未观察。GAL尾提示等题另有编号含义。"]
    for row in result["steps"]:
        if not row["answers"]:
            continue
        lines += ["", f"### {row['title']}"]
        for answer in row["answers"]:
            lines.append(f"- {cell(answer['question'])}：**{cell(answer['answer'])}**；{cell(answer.get('note', ''))}")
    lines += ["", "## 原生最后执行位置", "", "LiveLog在命令执行前记录；尾行是定位线索，不证明该命令成功，重复挂起的Wait也不会重复输出。"]
    for row in result["steps"]:
        for log in row["nativeLogs"]:
            mapped = "; ".join(f"pc={c['index']} {c['type']}" for c in log.get("commands", [])) or "无命令映射"
            lines.append(f"- {row['id']}/{log['run']}: `{cell(log.get('lastRaw'))}`；{cell(mapped)}；Final={log.get('finalSeen', False)}")
    lines += ["", "## 音频记录与实际MIDI音色库", ""]
    for row in result["steps"]:
        for bank in row["midiBanks"]:
            lines.append(f"- {row['id']}/{bank['run']}: {cell(bank['line'])}")
        for audio in row["audio"]:
            metrics = audio["metrics"]
            lines.append(f"- {row['id']}/{audio['run']}: WASAPI frames={metrics.get('Frames', 0)}, peak={metrics.get('Peak')}, RMS={metrics.get('Rms')}, error={cell(metrics.get('Error', metrics.get('error', '')))}")
    lines += ["", "## PLAY同逻辑页配对索引", "", "以剧情文字、菜单、片尾位置识别原版帧；下列命名基线不可与原版启动毫秒直接配对。"]
    for row in result["steps"]:
        for page in row["logicalPages"]:
            lines.append(f"- {row['id']}/{page['page']}: `{page['playerImage']}`；原版帧索引 `{page['nativeFrames']}`（待人工同页配对）。")
    lines += ["", "## 缺失/完整性", ""]
    if result.get("lastGuideError"):
        lines.append("- 引导异常记录（可能已经重做）：" + cell(result["lastGuideError"].get("message", result["lastGuideError"].get("error"))))
    lines += ["- " + name for name in result["missing"] + result["integrityErrors"]] or ["- 未发现清单内文件缺失或哈希变化。"]
    return "\n".join(lines) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("zip", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    result = analyze(args.zip)
    args.output.mkdir(parents=True, exist_ok=True)
    (args.output / "summary.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    (args.output / "summary.md").write_text(markdown(result), encoding="utf-8")
    print(f"{len(result['steps'])} steps; dryRun={result['dryRun']}; missing={len(result['missing'])}; integrityErrors={len(result['integrityErrors'])}")
    return 1 if result["missing"] or result["integrityErrors"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
