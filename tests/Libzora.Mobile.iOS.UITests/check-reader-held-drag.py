#!/usr/bin/env python3
"""Measure real text displacement in simulator captures, without GUI/mouse control."""
import argparse
from pathlib import Path
import struct
import subprocess
import tempfile


def ink_rows(path):
    with tempfile.TemporaryDirectory() as directory:
        bmp = Path(directory) / "capture.bmp"
        subprocess.run(["sips", "-s", "format", "bmp", str(path), "--out", str(bmp)],
                       check=True, capture_output=True)
        data = bmp.read_bytes()
    offset = struct.unpack_from("<I", data, 10)[0]
    width, height = struct.unpack_from("<ii", data, 18)
    channels = struct.unpack_from("<H", data, 28)[0] // 8
    stride = (width * channels + 3) & ~3
    rows = []
    for y in range(abs(height)):
        row = y if height < 0 else abs(height) - 1 - y
        start = offset + row * stride
        # Exclude page margins and the touched column, and measure dark text.
        rows.append(sum(sum(data[start + x * channels:start + x * channels + 3]) < 480
                        for x in range(int(width * .16), int(width * .58), 2)))
    return width, rows


def displacement(before, after, limit):
    start, end = int(len(before) * .25), int(len(before) * .58)
    def difference(shift):
        pairs = [(before[y + shift], after[y]) for y in range(start, end)
                 if 0 <= y + shift < len(before)]
        return sum(abs(a - b) for a, b in pairs) / max(1, len(pairs))
    shift = min(range(-limit, limit + 1), key=difference)
    return shift, difference(shift)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--before", required=True, type=Path)
    parser.add_argument("--held", required=True, type=Path)
    parser.add_argument("--released", required=True, type=Path)
    parser.add_argument("--viewport-width", required=True, type=float)
    parser.add_argument("--distance", default=170, type=float)
    args = parser.parse_args()
    width, before = ink_rows(args.before)
    held_width, held = ink_rows(args.held)
    released_width, released = ink_rows(args.released)
    if width != held_width or width != released_width or len(before) != len(held) or len(held) != len(released):
        parser.error("Capture sizes must match.")
    scale = width / args.viewport_width
    shift, error = displacement(before, held, int((args.distance + 80) * scale))
    drift, drift_error = displacement(held, released, int(50 * scale))
    print(f"Held text moved {shift / scale:.2f}pt for {args.distance:g}pt finger drag; row error={error:.2f}")
    print(f"Holding then releasing drifted {drift / scale:.2f}pt; row error={drift_error:.2f}")
    if sum(before[int(len(before) * .25):int(len(before) * .58)]) < 100:
        raise SystemExit("No readable text in baseline; cannot validate displacement.")
    if abs(shift / scale - args.distance) > 2 or abs(drift / scale) > 2 or error > 10 or drift_error > 10:
        raise SystemExit("Held-finger displacement or release stability failed.")


if __name__ == "__main__":
    main()
