"""Measure gain-change latency from synchronized per-process Core Audio captures."""
from array import array
import json
from pathlib import Path
import sys


def decode_markers(left, right, scale):
    peak = max(left)
    if peak < 0.001:
        raise ValueError("No captured output")

    markers = {}
    threshold = peak * 0.34
    for frame in range(1, len(left) - round(348 * scale)):
        if not left[frame - 1] < threshold <= left[frame]:
            continue
        if right[frame + round(36 * scale)] > -peak * 0.17:
            continue
        number = 0
        for bit in range(16):
            sample = frame + round((68 + bit * 16) * scale)
            if left[sample] > right[sample]:
                number |= 1 << bit
        markers.setdefault(number, []).append(frame)
    return markers


def analyze(path):
    obs = json.loads(path.with_suffix(".json").read_text())
    tap = json.loads(path.with_name(path.stem + "-tap.json").read_text())
    data = array("f", path.read_bytes())
    if len(data) != 2 * tap["frames"]:
        raise ValueError("Truncated Core Audio capture")
    left, right = data[::2], data[1::2]
    scale = tap["sampleRate"] / obs["captureRate"]
    markers = decode_markers(left, right, scale)
    block = 2048 * scale
    start = next((a for a in markers.get(0, []) for b in markers.get(1, [])
                  if abs(b - a - block) < round(4 * scale)), None)
    if start is None:
        raise ValueError("No adjacent reference markers")

    def marker(number):
        predicted = start + number * block
        candidates = markers.get(number)
        if not candidates:
            raise ValueError(f"Missing output marker {number}")
        frame = min(candidates, key=lambda x: abs(x - predicted))
        if abs(predicted - frame) > 256:
            raise ValueError(f"Output marker {number} out of range")
        return frame

    def amplitude(frame):
        return max(left[i] - right[i] for i in range(frame, frame + round(7 * scale)))

    latencies = []
    for action in obs["actions"]:
        if action["method"] != "ToggleGain":
            continue
        number, offset = divmod(action["firstAffectedFrame"], 2048)
        if offset:
            raise ValueError("Gain change is between markers")
        frame = marker(number)
        ratio = amplitude(frame) / amplitude(marker(number - 1))
        target = 0.5 if len(latencies) % 2 == 0 else 2
        if abs(ratio / target - 1) > 0.18:
            raise ValueError(f"Gain not verified at marker {number}: {ratio}")
        # The marker begins 32 source frames after the first changed sample.
        edge = frame - 32 * scale
        arrival = tap["firstEpochMs"] + edge * 1000 / tap["sampleRate"]
        latencies.append(arrival - action["epochTime"])
    if len(latencies) != 20 or min(latencies) < 0:
        raise ValueError(f"Invalid latency measurements: {latencies}")
    return {
        "edges": len(latencies),
        "p95_ms": round(sorted(latencies)[18], 2),
        "min_ms": round(min(latencies), 2),
        "max_ms": round(max(latencies), 2),
        "route": "macOS per-process Core Audio tap",
    }


if __name__ == "__main__":
    print(json.dumps(analyze(Path(sys.argv[1])), indent=2))
