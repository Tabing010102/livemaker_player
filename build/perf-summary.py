"""Summarize Player JSONL and emit a standalone SVG; run with uv run build/perf-summary.py."""

import argparse
import html
import json
import statistics
from pathlib import Path


def summarize(path: Path) -> dict:
    records = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]
    samples = [r for r in records if r["kind"] in ("sample", "final")]
    if not samples:
        raise ValueError(f"No samples: {path}")
    tail = samples[max(0, len(samples) * 4 // 5):]
    frames = [r["frames"] for r in samples if r["frames"]["count"]]
    mib = 1024 ** 2
    memory = {}
    for key in ("workingSetBytes", "privateBytes", "managedBytes", "heapBytes"):
        half = samples[len(samples) // 2:]
        x = [r["elapsedMs"] / 60000 for r in half]
        y = [r[key] / mib for r in half]
        mx, my = statistics.mean(x), statistics.mean(y)
        denom = sum((t - mx) ** 2 for t in x)
        memory[key] = {
            "peakMiB": max(r[key] for r in samples) / mib,
            "steadyMeanMiB": statistics.mean(r[key] for r in tail) / mib,
            "finalMiB": samples[-1][key] / mib,
            "lastHalfSlopeMiBPerMinute": sum((t - mx) * (v - my) for t, v in zip(x, y)) / denom if denom else 0,
        }
    stalls = sorted((r for r in records if r["kind"] == "stall"), key=lambda r: r["frameMs"], reverse=True)
    result = {
        "file": str(path.resolve()), "seconds": samples[-1]["elapsedMs"] / 1000,
        "samples": len(samples), "instructions": samples[-1]["instructions"], "pages": samples[-1]["pages"],
        "memory": memory,
        "frames": {
            "count": sum(f["count"] for f in frames),
            "averageMs": sum(f["count"] * f["averageMs"] for f in frames) / max(1, sum(f["count"] for f in frames)),
            "medianIntervalP95Ms": statistics.median(f["p95Ms"] for f in frames),
            "medianIntervalP99Ms": statistics.median(f["p99Ms"] for f in frames),
            "worstIntervalP95Ms": max(f["p95Ms"] for f in frames),
            "maximumMs": max(f["maxMs"] for f in frames), "stalls": sum(f["stalls"] for f in frames),
        },
        "gc": {"collections": samples[-1]["collections"], "pauseMs": samples[-1]["gcPauseMs"], "allocatedMiB": samples[-1]["allocatedBytes"] / mib},
        "caches": samples[-1]["caches"],
        "startupMs": {key: value for r in records if r["kind"] == "startup" for key, value in r["stagesMs"].items()},
        "worstStalls": [{k: s[k] for k in ("elapsedMs", "timeMs", "frameMs", "stagesMs", "operations")} for s in stalls[:20]],
    }
    svg = [f'<svg xmlns="http://www.w3.org/2000/svg" width="1000" height="700" viewBox="0 0 1000 700"><rect width="100%" height="100%" fill="white"/><g font-family="sans-serif" font-size="12"><text x="50" y="22">{html.escape(str(path))}</text>']
    series = [(key, [r[key] / mib for r in samples]) for key in ("workingSetBytes", "privateBytes", "managedBytes")]
    series += [(key, [r["caches"].get(key, {}).get("bytes", 0) / mib for r in samples]) for key in ("images", "textures", "audio", "fontAtlases")]
    colors = ["#0072b2", "#d55e00", "#009e73", "#cc79a7", "#e69f00", "#56b4e9", "#333333"]
    for panel, values in enumerate((series, [("interval p95 ms", [r["frames"]["p95Ms"] for r in samples]), ("interval max ms", [r["frames"]["maxMs"] for r in samples])])):
        top = 65 + panel * 320
        maximum = max(1, max(v for _, items in values for v in items))
        svg.append(f'<text x="50" y="{top - 10}">{"MiB" if panel == 0 else "ms (includes frame pacing)"}; max={maximum:.2f}</text><path d="M50 {top}V{top + 250}H970" stroke="#888" fill="none"/>')
        for (name, points), color in zip(values, colors):
            coords = " ".join(f'{50 + r["elapsedMs"] / samples[-1]["elapsedMs"] * 920:.2f},{top + 250 - v / maximum * 245:.2f}' for r, v in zip(samples, points))
            svg.append(f'<polyline points="{coords}" stroke="{color}" fill="none" stroke-width="1.5"/>')
        for i, ((name, _), color) in enumerate(zip(values, colors)):
            svg.append(f'<text x="{50 + i * 130}" y="{top + 273}" fill="{color}">{name}</text>')
        svg.append(f'<text x="850" y="{top + 292}">{samples[-1]["elapsedMs"] / 60000:.2f} minutes</text>')
    svg.append("</g></svg>")
    path.with_suffix(".svg").write_text("".join(svg), encoding="utf-8")
    path.with_suffix(".summary.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("logs", nargs="+", type=Path)
    args = parser.parse_args()
    for path in args.logs:
        result = summarize(path)
        print(json.dumps({k: result[k] for k in ("file", "seconds", "pages", "memory", "frames", "startupMs")}, ensure_ascii=False))
