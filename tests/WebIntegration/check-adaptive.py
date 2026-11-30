"""Exercise the packaged adaptive game controls and verify their page-local stereo output."""
import argparse
from array import array
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import json
import math
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from threading import Thread
import time

from release_browser import MUTE_PAGE, open_browser
from selenium.common.exceptions import TimeoutException
from selenium.webdriver.support.ui import WebDriverWait

HERE = Path(__file__).resolve().parent
RATE = 48000
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("player", type=Path)
parser.add_argument("reference", type=Path, nargs="?", help="Built LiveReference.dll for replay")
parser.add_argument("--dotnet", default="dotnet")
parser.add_argument("--browser",choices=["firefox","chrome","edge","safari"],default="firefox")
parser.add_argument("--piece", choices=["the-unseen", "astral-temple"], default="the-unseen")
parser.add_argument("--binary")
parser.add_argument("--driver")
parser.add_argument("--fps",type=int,choices=[30,60],nargs="+",help="Target frame rates in a benchmark host")
parser.add_argument("--only",choices=["replay","latency"])
args = parser.parse_args()
if args.only != "latency" and (args.reference is None or not args.reference.is_file()):
    parser.error("Adaptive replay requires a built LiveReference.dll.")


class Handler(SimpleHTTPRequestHandler):
    def translate_path(self, path):
        return str(HERE / "recorder.js") if path == "/recorder.js" else super().translate_path(path)

    def do_POST(self):
        size = int(self.headers.get("Content-Length", 0))
        if self.path != "/capture" or size != RATE * 16 * 8:
            self.send_error(400)
            return
        self.server.capture = array("f", self.rfile.read(size))
        self.send_response(200)
        self.end_headers()


def run(browser, server, latency, fps=None):
    server.capture = None
    def js(code, *values):
        return browser.execute_script("const el = id => document.getElementById(id);\n" + code, *values)
    wait = WebDriverWait(browser, 70, poll_frequency=0.05)
    browser.get(f"http://127.0.0.1:{server.server_port}/adaptive.html")
    wait.until(lambda _: js("return !el('play').disabled"))
    js(MUTE_PAGE)
    js((HERE / "observe-adaptive.js").read_text())
    if fps:
        pacing = f"display-{fps}" if args.browser in ("safari", "firefox") else str(fps)
        js("""window.releaseTicks=[];
            window.releaseFrame=()=>releaseTicks.push(performance.now());
            command('FrameRate',arguments[0]);""",pacing)
        wait.until(lambda _: js("return releaseTicks.length >= arguments[0]", fps))
    reference = js("return el('source').value")
    astral = args.piece == "astral-temple" and not latency
    if astral:
        reference = (args.player / "scores/astral-temple.nota").read_text()
        js("el('source').value=arguments[0]", reference)
    edits = []
    if latency:
        source = "setcpm(1)\na: s('sine').freq(233).pan(0).attack(0).gain(param('danger',0).range(0.25,0.5))"
        js("el('source').value=arguments[0]", source)

    def action(code, *values):
        result = js(code + "; return audit.actions.at(-1)", *values)
        if result["error"]:
            raise RuntimeError(result["error"])
        return result

    def danger(value):
        return action("el('danger').value=arguments[0]; el('danger').dispatchEvent(new Event('input'))", value)

    def cursor(frame):
        try:
            wait.until(lambda _: js("return audit.state.audible >= arguments[0]", frame))
        except TimeoutException as error:
            observation = js("""return {state:audit.state, visibility:document.visibilityState,
                focused:document.hasFocus(), context:audit.context?.state, audioTime:audit.context?.currentTime,
                frames:window.releaseTicks?.length, submitted:audit.sent, lastAction:audit.actions.at(-1)}""")
            raise RuntimeError(f"Timed out waiting for frame {frame}: {observation}") from error

    def remember(result, value, issued=None):
        edits.append(dict(name=result["name"], issued=result["frame"] if issued is None else issued,
                          frame=result["frame"], value=value))

    browser.find_element("id","play").click()
    wait.until(lambda _: js("return audit.state.audible > 0 || audit.actions.some(a => a.error)"))
    assert not js("return audit.actions.some(a => a.error)"), js("return audit.actions")
    if latency:
        edges = []
        if fps:
            js("releaseTicks.length=0")
        for i in range(20):
            cursor(RATE // 2 + i * RATE // 3)
            edges.append(danger(1 if i % 2 == 0 else 0))
        if fps:
            ticks = js("return releaseTicks.slice()")
            actual = (len(ticks) - 1) * 1000 / (ticks[-1] - ticks[0])
    else:
        cursor(70000)
        remember(danger(1), 1)
        cursor(110000)
        js("el('source').value='broken('; el('apply').click()")
        assert js("return audit.actions.at(-1).error"), "Invalid edit was accepted."
        pause = action("el('pause').click()")["frame"]
        wait.until(lambda _: js("return audit.state.state === 'Paused'"))
        assert js("return audit.state.rendered === arguments[0] && audit.state.audible === arguments[0]", pause)
        time.sleep(0.3)
        assert action("el('resume').click()")["frame"] == pause
        cursor(pause + 8000)
        original = browser.current_window_handle
        browser.switch_to.new_window("tab")
        time.sleep(0.8)
        browser.close()
        browser.switch_to.window(original)
        hidden = js("return audit.hiddenFrame")
        assert hidden is not None and hidden > pause, "Missing hidden-page transport boundary."
        cursor(hidden + 8000)
        bpm = 180 if astral else 96
        remember(action("el('bpm').value=arguments[0]; el('tempo').click()", bpm), bpm)
        percussion, bass = ("#3", "#2") if astral else ("texture", "drone")
        for control, track in [("mute",percussion), ("unmute",percussion), ("solo",bass), ("clear",bass)]:
            cursor(edits[-1]["issued"] + 6000)
            remember(action("el('track').value=arguments[0]; el(arguments[1]).click()", track, control),track)
        score = "setbpm(96)\ndrone: note('a2*4').s('triangle').gain(0.12).room(0.4)"
        if astral:
            score = (reference.replace("Techno909", "Uzu").replace(".gain(0.65)", ".gain(0.4)")
                     .replace(".lpf(320)", ".lpf(680)").replace("<0 0 1 1>/8", "1"))
        # Both sends occur during the same JS turn, before Unity can commit another block.
        result = action("el('danger').dispatchEvent(new Event('input')); el('mode').value='NextBeat'; el('source').value=arguments[0]; el('apply').click()", score)
        issued = js("return audit.actions.at(-2).frame")
        remember(result, score, issued)
        end = result["frame"] + 24000
        cursor(end)
    wait.until(lambda _: js("return audit.saved"))
    state = js("return audit.state")
    assert state["underruns"] == 0, f"Adaptive {'latency' if latency else 'replay'} reported {state}"
    first = js("return audit.firstFrame")
    action("el('stop').click()")
    wait.until(lambda _: js("return audit.state.state === 'Stopped' && audit.state.rendered === 0 && audit.state.audible === 0"))
    pcm = server.capture
    def first_signal(samples, start=0):
        return next(i for i in range(start, len(samples)//2) if samples[2*i] or samples[2*i+1])
    if latency:
        origin = first_signal(pcm) - 1
        times = []
        for i, event in enumerate(edges):
            f = event["frame"]
            for k in range(-24,24):
                loud = (i % 2 == 0) == (k >= 0)
                expected = (0.5 if loud else 0.25) * math.sin(2*math.pi*233*(f+k)/RATE)
                assert abs(pcm[2*(origin+f+k)]-expected) <= 2e-6, (i,k)
            times.append(1000*((first+origin+f)/RATE-event["time"]))
        p95 = sorted(times)[18]
        assert min(times) >= 0 and p95 <= 300, times
        cadence = "Default frame rate"
        if fps:
            cadence = f"{fps} FPS target ({actual:.1f} measured)"
            assert abs(actual - fps) <= fps * 0.1, cadence
        print(f"{cadence}, 20 verified immediate parameter edges, digital P95 {p95:.2f} ms; zero underruns",flush=True)
    else:
        with TemporaryDirectory() as td:
            log, raw = Path(td)/"run.json", Path(td)/"offline.f32"
            log.write_text(json.dumps(dict(source=reference,commands=edits,frames=end)))
            subprocess.run([args.dotnet,str(args.reference.resolve()),str(log),str(raw)],check=True)
            expected = array("f",raw.read_bytes())
        origin = first_signal(pcm) - first_signal(expected)
        before = array("f")
        start, gap = 0, 0
        for boundary in (pause, hidden):
            before.extend(pcm[2*(origin+start+gap):2*(origin+boundary+gap)])
            at = origin + boundary + gap
            resumed = first_signal(pcm,at) - (first_signal(expected,boundary)-boundary)
            assert resumed >= at
            gap += resumed - at
            start = boundary
        before.extend(pcm[2*(origin+start+gap):2*(origin+end+gap)])
        assert len(expected) == len(before)
        error = max(abs(a-b) for a,b in zip(before,expected))
        assert math.isfinite(error) and error <= 2e-6,error
        print(f"Adaptive replay matched {end} stereo frames; peak error {error:.8g}; "
              f"pause at {pause}, hide at {hidden}, {gap} silent frames removed; zero underruns",flush=True)


with ThreadingHTTPServer(("127.0.0.1",0),partial(Handler,directory=str(args.player.resolve()))) as server:
    thread = Thread(target=server.serve_forever,daemon=True)
    thread.start()
    try:
        trials = []
        if args.only != "latency":
            trials.append((False, None))
        if args.only != "replay":
            trials.extend((True, fps) for fps in args.fps or [None])
        for latency, fps in trials:
            with open_browser(args.browser,args.binary,args.driver) as browser:
                print(args.browser, browser.capabilities["browserVersion"], flush=True)
                run(browser, server, latency, fps)
    finally:
        server.shutdown()
        thread.join()
