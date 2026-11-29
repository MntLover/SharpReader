#!/usr/bin/env python3
"""Pair opt-in reader stage timing with numbered real-book UI test attempts."""
import argparse
import json
from pathlib import Path
import re
import statistics


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--metrics", required=True, type=Path)
    parser.add_argument("--ui-log", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    stages = []
    current = None
    for line in args.metrics.read_text().splitlines():
        match = re.search(r"stage=([\w-]+) elapsed_ms=([\d.]+)", line)
        if not match:
            continue
        name, elapsed = match[1], float(match[2])
        if name == "request":
            current = {}
            stages.append(current)
        if current is not None:
            current[name] = elapsed
    attempts = [(int(index), int(round_)) for index, round_ in re.findall(
        r"LIBZORA_READER_OPEN_UI actual_index=(\d+) round=(\d+) begin", args.ui_log.read_text())]
    if len(attempts) != len(stages):
        raise SystemExit(f"Timing/attempt mismatch: {len(stages)} stage groups for {len(attempts)} UI attempts")
    rows = []
    for (index, round_), timing in zip(attempts, stages):
        rows.append({"index": index, "round": round_, "firstFrameMs": timing.get("first-frame"),
                     "errorFrameMs": timing.get("error-frame"), "completeMs": timing.get("animation-end"),
                     "animationMs": timing["animation-end"] - timing["animation-start"]
                     if "animation-start" in timing and "animation-end" in timing else None})
    args.output.write_text(json.dumps(rows, indent=2), encoding="utf-8")
    for key in ["firstFrameMs", "animationMs", "completeMs"]:
        values = [row[key] for row in rows if row[key] is not None and row["errorFrameMs"] is None]
        if values:
            print(f"{key}: count={len(values)} min={min(values):.1f} median={statistics.median(values):.1f} max={max(values):.1f}")
    print(f"Error frames: {sum(row['errorFrameMs'] is not None for row in rows)}; rows: {args.output}")


if __name__ == "__main__":
    main()
