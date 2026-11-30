"""Verify Unity playback across a real macOS output change and restore the original route."""
import argparse
import json
from pathlib import Path
import signal
import subprocess
from tempfile import TemporaryDirectory
import time


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("utility", type=Path)
    parser.add_argument("player", type=Path)
    parser.add_argument("log", type=Path)
    parser.add_argument("--destination", required=True, help="Exact alternative output name")
    parser.add_argument("--expected-source", help="Run only if this device is still the default")
    args = parser.parse_args()
    route = str(args.utility.resolve())
    log = args.log.resolve()

    def devices():
        return json.loads(subprocess.check_output([route], timeout=2))

    def current():
        return next(device for device in devices() if device["current"])

    def select(device):
        subprocess.run([route, device["uid"]], check=True, timeout=2)
        deadline = time.monotonic() + 2
        while time.monotonic() < deadline:
            if current()["uid"] == device["uid"]:
                return
            time.sleep(0.05)
        raise RuntimeError("Could not verify output selection for " + device["name"])

    original = current()
    if args.expected_source and original["name"] != args.expected_source:
        parser.error("The default output changed since the test was arranged.")
    targets = [d for d in devices() if d["name"] == args.destination and not d["current"]]
    if len(targets) != 1:
        parser.error("Choose one available alternative output.")
    if log.exists():
        parser.error("Choose a fresh log path.")

    with TemporaryDirectory() as directory:
        state = Path(directory) / "route"
        process = subprocess.Popen([str(args.player.resolve()), "-batchmode", "-nographics",
                                    "-notamorph-route-state", str(state), "-logFile", str(log)])

        def marker(expected, timeout):
            deadline = time.monotonic() + timeout
            while time.monotonic() < deadline:
                lines = log.read_text(errors="replace").splitlines() if log.exists() else []
                for line in lines:
                    if expected in line:
                        print(line, flush=True)
                        return
                if process.poll() is not None:
                    break
                time.sleep(0.05)
            raise RuntimeError("Missing " + expected + " in " + str(log))

        def notify(phase):
            staging = state.with_suffix(".new")
            staging.write_text(phase)
            staging.replace(state)

        def interrupted(signum, frame):
            raise KeyboardInterrupt

        signal.signal(signal.SIGTERM, interrupted)
        signal.signal(signal.SIGHUP, interrupted)
        try:
            marker("NOTAMORPH_ROUTE_READY", 35)
            if current()["uid"] != original["uid"]:
                raise RuntimeError("Default output changed while the player started.")
            try:
                select(targets[0])
                notify("switched")
                marker("NOTAMORPH_ROUTE_CHANGED", 5)
            finally:
                select(original)
                print("Restored output:", original["name"], flush=True)
            notify("restored")
            marker("NOTAMORPH_ROUTE_RESTORED", 10)
            marker("NOTAMORPH_NATIVE_OK", 5)
            if process.wait(timeout=10) != 0:
                raise RuntimeError("Native player failed.")
        finally:
            if process.poll() is None:
                process.terminate()
                process.wait(timeout=10)


if __name__ == "__main__":
    main()
