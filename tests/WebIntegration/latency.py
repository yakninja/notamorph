"""Verify recorded gain edges and measure command-to-output latency on the capture clock."""
import argparse
import json
import math
from pathlib import Path
from analyze import read_capture


def report(wav, observations):
    rate, pcm = read_capture(wav)
    obs = json.loads(observations.read_text())
    if rate != obs["captureRate"]:
        raise ValueError("Capture rate mismatch")
    if [event["state"] for event in obs.get("visibility", [])] != ["visible"]:
        raise ValueError("Gain latency requires an uninterrupted visible test page")
    first = next(i for i, x in enumerate(pcm[::2]) if x > 0.45) - 32
    latency = []
    output = []
    changes = [a for a in obs["actions"] if a["method"] == "ToggleGain"]
    for i, action in enumerate(changes):
        after = 0.5 if i % 2 == 0 else 1.0
        before = 1.5 - after
        frame = action["firstAffectedFrame"]
        pos = first + frame
        # Gain changes are committed at a block boundary. The right sync pulse
        # is later in the block, so both windows here contain only the sine.
        for offset in range(-16, 16):
            target = (before if offset < 0 else after) * 0.08 * math.sin(2*math.pi*233*(frame+offset)/rate)
            if abs(pcm[2*(pos+offset)+1] - target) > 1e-4:
                raise ValueError(f"Gain edge {i+1} differs from expected PCM at offset {offset}")
        t = (obs["firstFrame"] + pos) / rate
        latency.append((t - action["contextTime"]) * 1000)
        if action.get("outputPerformanceTime", 0) > 0:
            output.append(action["outputPerformanceTime"] + 1000*(t-action["outputTime"]) - action["time"])
    if len(latency) != 20:
        raise ValueError(f"Expected 20 gain edges, got {len(latency)}")
    def p95(values):
        return round(sorted(values)[math.ceil(.95*len(values))-1], 2) if values else None
    return {"verified_gain_edges": len(latency), "digital_p95_ms": p95(latency),
            "browser_output_timestamp_p95_ms": p95(output)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("wav", type=Path)
    args = parser.parse_args()
    print(json.dumps(report(args.wav, args.wav.with_suffix(".json")), indent=2))
