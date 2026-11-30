"""Check exact marker order and count the discontinuities in a deliberate interruption."""
import argparse
import json
from pathlib import Path
from analyze import analyze, read_capture


def check_resumed_pcm(data, starts, reference, source_rate, rate):
    ref_rate, ref = read_capture(reference)
    if ref_rate != rate or source_rate != rate:
        raise ValueError("PCM comparison requires matched source and capture rates")
    ref_start = next(i for i, value in enumerate(ref[::2]) if value > 0.45) - 32
    start = starts[0] - 32
    for index in range(len(starts) - 1, 0, -1):
        previous, current = starts[index - 1], starts[index]
        gap = current - previous - 2048
        if gap <= 0:
            continue
        # Locate the inserted silence, which can start inside a block. Remove
        # exactly the measured excess frames, retaining the first resumed sample.
        for frame in range(previous, current):
            if data[2 * frame] == data[2 * frame + 1] == 0:
                break
        else:
            raise ValueError("No silence at measured interruption")
        if any(data[2 * frame:2 * (frame + gap)]):
            raise ValueError("Interruption contains unexpected output")
        del data[2 * frame:2 * (frame + gap)]
    length = 2 * source_rate * 8
    actual = data[2 * start:2 * start + length]
    expected = ref[2 * ref_start:2 * ref_start + length]
    if len(actual) != length or len(expected) != length:
        raise ValueError("Incomplete PCM comparison")
    error = max(abs(a - b) for a, b in zip(actual, expected))
    if error > 1e-5:
        raise ValueError(f"Resumed PCM differs from uninterrupted reference by {error}")
    return error


def report(path, source_rate, reference=None):
    rate, data = read_capture(path)
    expected = (source_rate * 8 + 2047) // 2048
    metrics = analyze(rate, data, source_rate, expected)
    if not metrics["sequence_ok"]:
        raise ValueError("Incomplete or reordered marker sequence")
    ratio = rate / source_rate
    left = data[::2]
    starts = [i for i in range(1, len(left)) if left[i - 1] < 0.45 <= left[i]]
    if len(starts) != expected:
        raise ValueError("Unexpected sync pulses")
    gaps = [b - a - 2048 * ratio for a, b in zip(starts, starts[1:])]
    if any(gap < -4 for gap in gaps):
        raise ValueError("Audio skipped at a marker boundary")
    interruptions = [(i + 1, round(gap / rate * 1000, 2))
                     for i, gap in enumerate(gaps) if gap > 4]
    if len(interruptions) > 1:
        raise ValueError(f"Multiple interruptions: {interruptions}")
    if path.stem in ("pause", "stall") and not interruptions:
        raise ValueError("Deliberate interruption missing")
    result = {"markers": expected, "gaps_after_block_count_ms": interruptions}
    if reference:
        result["max_resumed_pcm_error"] = check_resumed_pcm(data, starts, reference, source_rate, rate)
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("wav", type=Path)
    parser.add_argument("--source-rate", type=int, default=44100)
    parser.add_argument("--reference", type=Path, help="Compare all resumed PCM to an uninterrupted short WAV")
    args = parser.parse_args()
    print(json.dumps(report(args.wav, args.source_rate, args.reference), indent=2))
