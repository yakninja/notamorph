"""Observe public queryArc output in the unmodified @strudel/web 1.3.0 browser bundle."""
import argparse
import base64
import hashlib
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import tarfile
import tempfile
from threading import Thread
from urllib.request import urlopen

import mimetypes
from selenium import webdriver

mimetypes.add_type("text/javascript", ".mjs")

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("archive", type=Path, help="Published web-1.3.0.tgz from npm")
parser.add_argument("output", type=Path)
parser.add_argument("--integrity", help="npm dist.integrity value for offline verification")
args = parser.parse_args()
integrity = args.integrity
if integrity is None:
    with urlopen("https://registry.npmjs.org/@strudel%2Fweb/1.3.0", timeout=15) as response:
        integrity = json.load(response)["dist"]["integrity"]
actual = base64.b64encode(hashlib.sha512(args.archive.read_bytes()).digest()).decode()
if integrity != "sha512-" + actual:
    parser.error("Archive differs from the published npm release")
with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
    with tarfile.open(args.archive) as tar:
        (root / "bundle.mjs").write_bytes(tar.extractfile("package/dist/index.mjs").read())
    (root / "index.html").write_text('<!doctype html><title>Strudel event oracle</title>')
    handler = partial(SimpleHTTPRequestHandler, directory=tmp)
    with ThreadingHTTPServer(("127.0.0.1", 0), handler) as server:
        Thread(target=server.serve_forever, daemon=True).start()
        options = webdriver.FirefoxOptions()
        options.add_argument("-headless")
        options.set_preference("media.volume_scale", "0.0")
        with webdriver.Firefox(options=options) as browser:
            browser.get(f"http://127.0.0.1:{server.server_port}/")
            result = browser.execute_async_script("""
                const done = arguments[0];
                (async () => {
                  const library = await import("/bundle.mjs");
                  await library.initStrudel();
                  const fixtures = [
                    ['s("hh*8").gain("0.12 0.03 0.06 0.03")',
                     s("hh*8").gain("0.12 0.03 0.06 0.03"), 1, 3/16],
                    ['note("<[d2,eb2] [d2,ab2] [c2,db2] [d2,eb2]>/2").s("sawtooth").gain(0.13)',
                     note("<[d2,eb2] [d2,ab2] [c2,db2] [d2,eb2]>/2").s("sawtooth").gain(0.13), 8, 5/2]
                  ];
                  return fixtures.map(([source, pattern, end, split]) => ({
                    source, queries: [[0,end], [0,split], [split,end]].map(([from,to]) => ({
                      from,to, events: pattern.queryArc(from,to).map(e => ({
                        onset:e.whole.begin.toFraction(), duration:e.whole.end.sub(e.whole.begin).toFraction(),
                        partStart:e.part.begin.toFraction(), partEnd:e.part.end.toFraction(),
                        note:e.value.note ?? null, sound:e.value.s, gain:e.value.gain
                      }))
                    }))
                  }));
                })().then(done, e => done({error:String(e)}));
            """)
        server.shutdown()
if not isinstance(result, list):
    raise RuntimeError(result)
args.output.write_text(json.dumps(result, indent=2) + "\n")
