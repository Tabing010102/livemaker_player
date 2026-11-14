"""Read a feedback ZIP without extracting it. Standard library only; run through uv."""
import argparse
import hashlib
import json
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
        if not state or not plan or not manifest:
            raise ValueError("Missing progress.json, guide-steps.json or kit-manifest.json")
        if state.get("schema") != 2:
            raise ValueError("Unsupported progress schema")
        summary = {"schema": 1, "zip": Path(path).name, "dryRun": state["dryRun"], "steps": [], "experiments": [], "missing": [], "integrityErrors": []}
        summary["lastGuideError"] = read("fatal-error.json")
        expected_hash = state.get("kitSha256", "").lower()
        if hashlib.sha256(archive.read("kit-manifest.json")).hexdigest() != expected_hash:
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
                   "reason": record.get("error", record.get("reason", "")), "answers": record.get("answers", []), "comparisons": [], "missing": [], "audio": [], "midiBanks": [], "logicalPages": []}
            for run in record.get("runs", []):
                for expected in run.get("expected", []):
                    name = f"{prefix}/{run['path']}/{expected}"
                    if name not in names:
                        row["missing"].append(name)
                loopback = read(f"{prefix}/{run['path']}/loopback.json")
                if loopback:
                    row["audio"].append({"run": run["name"], "metrics": loopback})
                    if "Frames" in loopback and f"{prefix}/{run['path']}/loopback.wav" not in names:
                        row["missing"].append(f"{prefix}/{run['path']}/loopback.wav")
                log_name = f"{prefix}/{run['path']}/player.log"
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
                compact = {"path": name, "slot": comparison.get("slot"), "equal": report["Equal"], "complete": report["Complete"],
                           "values": report["ComparedValues"], "differences": len(report["Differences"]),
                           "changedImages": sum(i["DifferentPixels"] != 0 for i in report["Images"]), "errors": report["Errors"]}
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
        for experiment in manifest["Experiments"]:
            slot = experiment["Slot"]
            comparisons = []
            for step_id, selected, report in all_comparisons:
                if selected != slot and not (selected is None and experiment["Automatic"]):
                    continue
                differences = [d for d in report["Differences"] if d["Key"].startswith(f"slot/{slot}/")]
                errors = [e for e in report["Errors"] if f"slot/{slot}" in e or "save.dat" in e]
                comparisons.append({"step": step_id, "slotComplete": not errors, "variableDifferences": len(differences),
                                    "errors": errors, "note": "图像差异见步骤完整比较报告；随机像素/时间差由协调者判读。"})
            summary["experiments"].append({"id": experiment["Id"], "slot": slot, "automatic": experiment["Automatic"], "comparisons": comparisons})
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
    lines += ["", "## 用户回答与备注", "", "编码：1一致/正常，2略有差异，3明显不同/失败，4未观察；LFT语料题单列其原问题。"]
    for row in result["steps"]:
        if not row["answers"]:
            continue
        lines += ["", f"### {row['title']}"]
        for answer in row["answers"]:
            lines.append(f"- {cell(answer['question'])}：**{cell(answer['answer'])}**；{cell(answer.get('note', ''))}")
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
        lines.append("- 引导异常记录（可能已经重做）：" + cell(result["lastGuideError"].get("message")))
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
