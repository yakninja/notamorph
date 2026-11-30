"""Read stereo float WAV from capture.html and decode Notamorph's numbered markers."""
import argparse
from array import array
import json
from pathlib import Path
import struct
import sys


def read_capture(path):
    with path.open("rb") as f:
        header = f.read(44)
        if (header[:4], header[8:16], header[36:40]) != (b"RIFF", b"WAVEfmt ", b"data"):
            raise ValueError("Expected a WAV exported by the capture page")
        fmt, channels, rate, _, _, bits = struct.unpack_from("<HHIIHH", header, 20)
        if (fmt, channels, bits) != (3, 2, 32):
            raise ValueError("Expected stereo Float32")
        data = array("f")
        data.fromfile(f, struct.unpack_from("<I", header, 40)[0] // 4)
    if sys.byteorder != "little":
        data.byteswap()
    return rate, data


def analyze(rate, data, source_rate, expected):
    ratio = rate / source_rate
    frames = len(data) // 2
    markers = []
    max_seam = 0.0
    i = 0
    while i < frames:
        if data[2*i] < 0.45:
            i += 1
            continue
        # Sync is a positive left pulse followed 32 source frames later by a negative right pulse.
        right = i + round(36 * ratio)
        if right >= frames or data[2*right + 1] > -0.25:
            i += 1
            continue
        if i + round(340 * ratio) >= frames:
            break
        number = 0
        for bit in range(16):
            sample = i + round((68 + 16 * bit) * ratio)
            if data[2*sample] > 0:
                number |= 1 << bit
        # The right channel contains only the sine around each block boundary.
        boundary = i - round(32 * ratio)
        if boundary >= 17:
            step = max(abs(data[2*j+1] - data[2*j-1])
                       for j in range(boundary-16, boundary+17))
            max_seam = max(max_seam, step)
        markers.append((i, number))
        i += max(1, round(16 * ratio))
    ids = [n for _, n in markers]
    errors = [frame - markers[0][0] - (number - ids[0]) * 2048 * ratio
              for frame, number in markers if 0 <= number < expected]
    return {
        "capture_rate": rate, "source_rate": source_rate, "expected": expected,
        "markers": len(ids), "first_ids": ids[:6], "last_ids": ids[-6:],
        "max_seam_step": round(max_seam, 6),
        "sequence_ok": ids == list(range(expected)),
        "max_marker_error_frames": round(max(map(abs, errors)), 3) if errors else None,
        "final_drift_frames": round(errors[-1], 3) if errors else None,
    }


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("wav", type=Path)
    p.add_argument("--source-rate", type=int, default=48000)
    p.add_argument("--expected", required=True, type=int)
    p.add_argument("--accept", action="store_true", help="Enforce the probe timing and seam limits")
    args = p.parse_args()
    result = analyze(*read_capture(args.wav), args.source_rate, args.expected)
    print(json.dumps(result, indent=2))
    passed = result["sequence_ok"]
    if args.accept and passed:
        passed = (result["max_marker_error_frames"] <= 4
                  and abs(result["final_drift_frames"]) <= 4
                  and result["max_seam_step"] <= 0.012)
    sys.exit(0 if passed else 1)
