"""Collect Unity Web probe recordings with a dedicated WebDriver session."""
import argparse
import base64
import json
import subprocess
import time
from pathlib import Path

from selenium import webdriver
from selenium.webdriver.common.by import By
from selenium.webdriver.support.select import Select
from selenium.webdriver.support.ui import WebDriverWait


def record_with_process_tap(driver, recorder, executable, output, mode):
    # WebDriver creates a dedicated browser instance. Only its process tree is
    # in scope, including audio services launched after the browser opened.
    caps = driver.capabilities
    pid = caps.get("moz:processID") or caps.get("goog:processID") or caps.get("ms:processId")
    if not isinstance(pid, int) or pid < 1:
        raise RuntimeError("This driver does not identify its dedicated browser process")
    listing = subprocess.check_output(["ps", "-axo", "pid=,ppid="], text=True)
    children = {}
    for row in listing.splitlines():
        child, parent = map(int, row.split())
        children.setdefault(parent, []).append(child)
    tree = [pid]
    for parent in tree:
        tree.extend(children.get(parent, ()))
    command = [str(executable), str(output / (mode + ".f32")), "18", *map(str, tree)]
    with subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True) as tap:
        status = tap.stderr.readline()
        if not status.startswith("RECORDING"):
            raise RuntimeError("Core Audio tap failed to start: " + status)
        recorder.click()
        metadata, errors = tap.communicate(timeout=30)
        if tap.returncode:
            raise RuntimeError(f"Core Audio tap exited with {tap.returncode}: {errors}")
        (output / (mode + "-tap.json")).write_text(metadata)


def collect(driver, args):
    driver.get(args.url)
    if args.quadrant is not None:
        display = driver.execute_script("return [screen.availWidth, screen.availHeight, screen.availLeft || 0, screen.availTop || 0]")
        width, height = display[0] // 2, display[1] // 2
        driver.set_window_rect(display[2] + width * (args.quadrant % 2),
                               display[3] + height * (args.quadrant // 2), width, height)
    wait = WebDriverWait(driver, 45)
    def element(name):
        return driver.find_element(By.ID, name)

    def save_session():
        (args.output / "session.json").write_text(json.dumps({
            "browser": driver.capabilities["browserName"],
            "version": driver.capabilities["browserVersion"],
            "source_rate": args.rate, "probe_log": element("log").text.splitlines()
        }, indent=2) + "\n")

    wait.until(lambda _: element("arm").is_enabled())
    Select(element("rate")).select_by_value(str(args.rate))
    Select(element("transport")).select_by_value(args.transport)
    element("arm").click()
    try:
        wait.until(lambda _: element("record").is_enabled())
    except Exception as error:
        raise RuntimeError("Capture setup: " + element("status").text + " " + element("log").text) from error
    print(element("status").text, flush=True)
    for mode in args.modes:
        if mode == "run" and args.start_file:
            (args.output / "ready").touch()
            while not args.start_file.exists():
                time.sleep(0.25)
        Select(element("mode")).select_by_value(mode)
        if args.process_tap and mode in ("gain30", "gain60"):
            record_with_process_tap(driver, element("record"), args.process_tap, args.output, mode)
        else:
            element("record").click()
        if mode == "hide":
            time.sleep(2.4)
            original = driver.current_window_handle
            driver.switch_to.new_window("tab")
            time.sleep(1)
            driver.close()
            driver.switch_to.window(original)

        def captured(_):
            if not element("record").is_enabled():
                return False
            if not element("save").is_displayed():
                raise RuntimeError(element("status").text)
            return element("save").get_attribute("download") == mode + ".wav"

        try:
            WebDriverWait(driver, 660 if mode == "run" else 45).until(captured)
        except Exception:
            observations = driver.execute_script("return window.probeObservations")
            (args.output / (mode + "-incomplete.json")).write_text(json.dumps(observations, indent=2) + "\n")
            save_session()
            raise
        # Slice the exported Blob to bound both browser and WebDriver memory.
        size = driver.execute_async_script("""
            const done = arguments[0];
            fetch(document.querySelector('#save').href).then(r => r.blob()).then(b => {
                window.captureExport = b; done(b.size);
            }).catch(() => done(0));
        """)
        if not size:
            raise RuntimeError("Browser did not return a WAV")
        with (args.output / (mode + ".wav")).open("wb") as out:
            for offset in range(0, size, 1024 * 1024):
                data = driver.execute_async_script("""
                    const [offset, done] = arguments;
                    const reader = new FileReader();
                    reader.onload = () => done(reader.result.split(',')[1]);
                    reader.onerror = () => done(null);
                    reader.readAsDataURL(window.captureExport.slice(offset, offset + 1048576));
                """, offset)
                out.write(base64.b64decode(data))
        driver.execute_script("delete window.captureExport")
        observations = driver.execute_script("return window.probeObservations")
        (args.output / (mode + ".json")).write_text(json.dumps(observations, indent=2) + "\n")
        print(mode, element("status").text, flush=True)
        save_session()


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("browser", choices=["chrome", "firefox", "safari", "edge"])
    p.add_argument("output", type=Path)
    p.add_argument("--rate", type=int, choices=[44100, 48000], default=48000)
    p.add_argument("--transport", choices=["pcm", "clip"], default="pcm")
    p.add_argument("--url", default="http://127.0.0.1:8784/capture.html")
    p.add_argument("--quadrant", type=int, choices=range(4), help="Tile this test window on the display (0–3)")
    p.add_argument("--start-file", type=Path, help="Wait for this operator signal before the sustained capture")
    p.add_argument("--process-tap", type=Path, help="macOS scoped Core Audio helper for gain trials with a dedicated driver PID")
    p.add_argument("--modes", nargs="+", choices=["control", "single", "baseline", "short", "run", "gain30", "gain60", "pause", "stall", "hide"],
                   default=["control", "single", "baseline", "short"])
    args = p.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    browsers = {"chrome": webdriver.Chrome, "firefox": webdriver.Firefox,
                "safari": webdriver.Safari, "edge": webdriver.Edge}
    with browsers[args.browser]() as driver:
        collect(driver, args)
