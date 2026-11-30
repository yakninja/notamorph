"""Check a ten-minute worklet recording against its visibility and Unity telemetry."""
import argparse
import json
import re
from pathlib import Path

from analyze import analyze, read_capture


def check(folder, source_rate):
    frames = 600 * source_rate
    expected = (frames + 2047) // 2048
    signal = analyze(*read_capture(folder / "run.wav"), source_rate, expected)
    session = folder / "session.json"
    if session.exists():
        log = "\n".join(json.loads(session.read_text())["probe_log"])
    else:
        log = (folder / "probe.log").read_text()
    _, start, run_log = log.rpartition("PROBE worklet start run ")
    finished = re.search(r"PROBE worklet Finished frame=(\d+) underruns=(\d+)", run_log)
    metrics_file = folder / "run.json"
    observations = json.loads(metrics_file.read_text()) if metrics_file.exists() else {}
    visibility = [event["state"] for event in observations.get("visibility", [])]
    issues = []
    if not signal["sequence_ok"]:
        issues.append("incomplete or reordered markers")
    if signal["max_marker_error_frames"] is None or signal["max_marker_error_frames"] > 4:
        issues.append("marker timing")
    if signal["final_drift_frames"] is None or abs(signal["final_drift_frames"]) > 4:
        issues.append("end drift")
    if signal["max_seam_step"] > 0.012:
        issues.append("seam discontinuity")
    if not start or not finished or int(finished[1]) != frames:
        issues.append("missing end-of-run confirmation")
    elif int(finished[2]):
        issues.append("reported underruns")
    if visibility != ["visible"] or "pause boundary=" in run_log:
        issues.append("foreground continuity unverified")
    memory = [sample["unity"]["usedWASMHeapSize"] for sample in observations.get("memory", [])
              if (sample.get("unity") or {}).get("usedWASMHeapSize") is not None]
    return {
        "passed": not issues, "issues": issues, "signal": signal,
        "underruns": int(finished[2]) if finished else None, "visibility": visibility,
        "wasm_used_bytes_after_first_minute": memory[1:],
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--source-rate", type=int, choices=[44100, 48000], default=44100)
    args = parser.parse_args()
    result = check(args.folder, args.source_rate)
    print(json.dumps(result, indent=2))
    raise SystemExit(0 if result["passed"] else 1)
