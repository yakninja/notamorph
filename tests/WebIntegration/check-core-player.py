"""Run the packaged player headlessly and check its packaged C# query result."""
import argparse
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Event, Thread

from selenium import webdriver

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("player", type=Path, help="Built Web player directory containing index.html")
args = parser.parse_args()
if not (args.player / "index.html").is_file():
    parser.error("Build the clean core host first.")

passed = Event()
messages = []


def observe(entry):
    messages.append(entry.text)
    if entry.text.strip() == "NOTAMORPH_LANGUAGE_PACKAGE_OK":
        passed.set()


options = webdriver.FirefoxOptions()
options.add_argument("-headless")
options.enable_bidi = True
options.set_preference("media.volume_scale", "0.0")
handler = partial(SimpleHTTPRequestHandler, directory=str(args.player.resolve()))
with ThreadingHTTPServer(("127.0.0.1", 0), handler) as server:
    thread = Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        with webdriver.Firefox(options=options) as browser:
            browser.script.add_console_message_handler(observe)
            browser.get(f"http://127.0.0.1:{server.server_port}/")
            if not passed.wait(60):
                raise RuntimeError("Packaged query did not pass. Browser log:\n" + "\n".join(messages[-20:]))
            print("NOTAMORPH_LANGUAGE_PACKAGE_OK in Firefox " + browser.capabilities["browserVersion"])
    finally:
        server.shutdown()
        thread.join()
