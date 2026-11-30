"""Compare the packaged Unity player's destination PCM to a WAV from the render command."""
import argparse
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Thread

from selenium import webdriver
from selenium.common.exceptions import TimeoutException
from selenium.webdriver.support.ui import Select, WebDriverWait

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("player", type=Path)
parser.add_argument("wav", type=Path, help="Float32 WAV for the selected score and duration, seed 0")
parser.add_argument("--score", choices=["undertow", "unseen", "night-drive"], default="undertow")
args = parser.parse_args()
assets = Path(__file__).resolve().parent


class Handler(SimpleHTTPRequestHandler):
    def translate_path(self, path):
        if path == "/reference.wav":
            return str(args.wav.resolve())
        if path == "/recorder.js":
            return str(assets / "recorder.js")
        return super().translate_path(path)


options = webdriver.FirefoxOptions()
options.add_argument("-headless")
options.enable_bidi = True
options.set_preference("media.volume_scale", "0.0")
messages = []
with ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=str(args.player.resolve()))) as server:
    thread = Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        with webdriver.Firefox(options=options) as browser:
            browser.script.add_console_message_handler(lambda entry: messages.append(entry.text.strip()))
            browser.get(f"http://127.0.0.1:{server.server_port}/")
            wait = WebDriverWait(browser, 90)
            play = wait.until(lambda b: b.find_element("id", "play") if b.find_element("id", "play").is_enabled() else None)
            selectors = browser.find_elements("id", "score")
            if selectors:
                Select(selectors[0]).select_by_value(args.score)
            elif args.score != "undertow":
                raise RuntimeError("This player contains only Undertow.")
            rate = browser.execute_async_script((assets / "compare-score.js").read_text())
            if not isinstance(rate, int):
                raise RuntimeError(rate)
            Select(browser.find_element("id", "rate")).select_by_visible_text(str(rate))
            play.click()
            try:
                result = wait.until(lambda b: b.execute_script("return window.scoreComparison"))
            except TimeoutException as exc:
                raise RuntimeError("Capture timed out. " + "\n".join(messages[-20:])) from exc
            if "error" in result:
                raise RuntimeError(result["error"] + "\n" + "\n".join(messages[-15:]))
            frames = rate * 8 if args.score != "unseen" else rate * 160 // 3
            if result["frames"] != frames:
                raise RuntimeError(f"Compared {result['frames']} frames, expected {frames}.")
            expected = f"NOTAMORPH_SCORE_FINISHED frames={frames} underruns=0"
            if expected not in messages or "NOTAMORPH_LANGUAGE_PACKAGE_OK" not in messages:
                raise RuntimeError("Player checks failed:\n" + "\n".join(messages[-15:]))
            print(f"Firefox {browser.capabilities['browserVersion']}, {rate} Hz: {result}")
    finally:
        server.shutdown()
        thread.join()
