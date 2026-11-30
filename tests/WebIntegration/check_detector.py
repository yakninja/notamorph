"""Verify that an omitted or duplicated middle block fails the marker sequence check."""
import argparse
from pathlib import Path
from analyze import analyze, read_capture

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("--source-rate", type=int, default=48000)
    args = parser.parse_args()
    rate, samples = read_capture(args.baseline)
    expected = (args.source_rate * 8 + 2047) // 2048
    if not analyze(rate, samples, args.source_rate, expected)["sequence_ok"]:
        parser.error("Provide a complete, clean eight-second one-clip baseline")
    sync = next(i // 2 for i in range(0, len(samples), 2) if samples[i] >= 0.45)
    start = 2 * (sync + round((8 * 2048 - 32) * rate / args.source_rate))
    stop = start + 2 * round(2048 * rate / args.source_rate)
    for name, corrupted in (("omitted", samples[:start] + samples[stop:]),
                            ("duplicated", samples[:stop] + samples[start:])):
        result = analyze(rate, corrupted, args.source_rate, expected)
        if result["sequence_ok"]:
            raise SystemExit(f"Detector missed {name} block")
        print(f"{name}: rejected ({result['markers']} markers)")
