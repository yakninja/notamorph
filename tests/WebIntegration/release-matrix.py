"""Measure uninterrupted playback and compare both sample rates in a private browser session."""
import argparse
import json
import os
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Thread
import time

from release_browser import MUTE_PAGE, open_browser
from selenium.webdriver.support.ui import Select, WebDriverWait

here = Path(__file__).resolve().parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("browser",choices=["safari","chrome","edge","firefox"])
parser.add_argument("build",type=Path)
parser.add_argument("references",type=Path,help="Directory with the-unseen.wav and the-unseen-44100.wav")
parser.add_argument("output",type=Path)
parser.add_argument("--piece", choices=["the-unseen", "astral-temple"], default="the-unseen")
parser.add_argument("--bpm", type=int)
parser.add_argument("--binary",type=str)
parser.add_argument("--driver",type=str)
parser.add_argument("--checks",nargs="+",choices=["stability","pcm"],default=["stability","pcm"])
parser.add_argument("--start-file",type=Path,help="Wait for the operator before starting the visible interval")
parser.add_argument("--position-seconds",type=int,default=0,help="Time to position the Safari window before stability starts")
parser.add_argument("--rates",nargs="+",type=int,choices=[44100,48000],default=[48000,44100])
a=parser.parse_args()
a.output.mkdir(parents=True,exist_ok=True)
class Handler(SimpleHTTPRequestHandler):
    def log_message(self,*args): pass
    def end_headers(self):
        if self.path.startswith("/reference.wav"):
            self.send_header("Cache-Control","no-store")
        super().end_headers()
    def translate_path(self,path):
        if path.split("?",1)[0]=="/reference.wav": return str(self.server.reference)
        if path=="/recorder.js": return str(here/"recorder.js")
        return super().translate_path(path)

browser = open_browser(a.browser,a.binary,a.driver)

with browser as b, ThreadingHTTPServer(("127.0.0.1",0),partial(Handler,directory=a.build)) as server:
    Thread(target=server.serve_forever,daemon=True).start()
    root=f"http://127.0.0.1:{server.server_port}"
    js=b.execute_script
    wait=WebDriverWait(b,100,poll_frequency=.2)
    def open_page(path):
        b.get(root+path)
        wait.until(lambda _:js("return !document.getElementById('play').disabled"))
        js(MUTE_PAGE)
    def save(name,result):
        result.update(browser=a.browser,version=b.capabilities.get("browserVersion"))
        (a.output/(name+".json")).write_text(json.dumps(result,indent=2)+"\n")
        print(name,json.dumps(result),flush=True)

    if "stability" in a.checks:
        open_page("/adaptive.html")
        source = (a.build/"scores"/(a.piece+".nota")).read_text()
        if a.bpm:
            source += f"\nsetbpm({a.bpm})\n"
        js("document.getElementById('source').value=arguments[0]", source)
        if a.start_file:
            print("WINDOW READY",flush=True)
            while not a.start_file.exists():
                js("return document.visibilityState")
                time.sleep(.5)
        elif a.browser == "safari" and a.position_seconds:
            print(f"Position the Safari window now. The visible interval starts in {a.position_seconds} seconds.",flush=True)
            deadline = time.monotonic() + a.position_seconds
            while time.monotonic() < deadline:
                js("return document.visibilityState")
                time.sleep(0.5)
        paced = a.piece == "astral-temple"
        def set_rate(fps):
            setting = f"display-{fps}" if a.browser in ("safari", "firefox") else str(fps)
            js("command('FrameRate',arguments[0]);measure.fps=arguments[1]", setting, fps)
            return time.monotonic(), js("return measure.frame.n")
        def cadence(begin):
            wall, ticks = begin
            return (js("return measure.frame.n") - ticks) / (time.monotonic() - wall)
        measured = {}
        if paced:
            # Run the profiler in the page realm so Firefox can resolve Unity's player.
            js("const script=document.createElement('script'); script.textContent=arguments[0]; "
               "document.head.appendChild(script)", (here.parents[1]/"benchmarks/observe-release.js").read_text())
            phase = set_rate(60)
            # Let the representative scene finish drawing its initial materials before
            # the user gesture. Capture every underrun starting with the first audio frame.
            wait.until(lambda _: js("return document.visibilityState==='visible' && measure.frame.n>=60"))
            phase = time.monotonic(), js("return measure.frame.n")
        js((here/"observe-stability.js").read_text())
        b.find_element("id","play").click()
        wait.until(lambda _:js("return runState.state?.audible>0"))
        first=js("return runState.state.audible")
        start=time.monotonic()
        if a.browser == "safari":
            print("Safari visible interval started. Keep its window visible and stationary for ten minutes.",flush=True)
        else:
            print(f"{a.browser} headless ten-minute interval started.",flush=True)
        warm_profile = False
        while True:
            data=js("return runState")
            elapsed = time.monotonic() - start
            if paced and elapsed >= 60 and not warm_profile:
                warm_profile = True
                summary = js("return readRelease().frame")
                print(f"{a.browser} {a.bpm} BPM first minute: frame P95 {summary['p95']} ms", flush=True)
            if paced and elapsed >= 300 and 60 not in measured:
                measured[60] = cadence(phase)
                phase = set_rate(30)
            if data["visibility"]!=["visible"] or data["errors"] or data["state"]["underruns"] or elapsed > 620:
                failure = dict(seconds=elapsed, focused=js("return document.hasFocus()"), **data)
                if hasattr(os, "getloadavg"): failure["systemLoad"] = os.getloadavg()
                if paced: failure["profile"] = js("return readRelease()")
                failure_name = f"stability-failure-{a.bpm or a.piece}"
                save(failure_name, failure)
                raise RuntimeError(f"{a.browser} stability failed after {elapsed:.1f}s. See {failure_name}.json.")
            if elapsed>=600 and data['state']['audible']>=first+600*48000: break
            if time.monotonic()-start>625: raise RuntimeError("Playback fell behind: "+str(data))
            time.sleep(1)
        if paced:
            measured[30] = cadence(phase)
            profile = js("return readRelease()")
            save(f"profile-{a.bpm}", dict(cadence=measured, **profile))
            assert all(abs(rate-actual) <= 0.1*rate for rate,actual in measured.items()), measured
            assert profile["state"]["bpm"] == a.bpm and profile["queue"] <= 9600, profile
            if a.bpm == 148:
                assert profile["frame"]["p95"] <= 4, profile["frame"]
        save(f"stability-{a.bpm or a.piece}",dict(seconds=time.monotonic()-start,frames=data["state"]["audible"]-first,**data))
        print(f"{a.browser} ten-minute interval finished.",flush=True)
        b.find_element("id","stop").click()
        if paced and a.bpm == 148:
            # Record on a fresh page so the second worklet, its captured buffers and
            # the sample comparison do not consume resources in the stability run.
            open_page("/adaptive.html")
            js("document.getElementById('source').value=arguments[0]; window.compareLivePrefix=true", source)
            server.reference = a.references / "astral-temple.wav"
            decoded = b.execute_async_script((here/"compare-score.js").read_text())
            assert decoded == 48000, decoded
            b.find_element("id","play").click()
            observed = wait.until(lambda _: js("return window.scoreComparison"))
            save("live-pcm-48000", observed)
            assert observed.get("frames") == 32*48000, observed
            b.find_element("id","stop").click()
    if "pcm" in a.checks:
        for rate in a.rates:
            server.reference=a.references/(a.piece + (".wav" if rate==48000 else "-44100.wav"))
            open_page("/")
            js("""window.releaseMessages=[];const previous=console.log;
                console.log=(...args)=>{releaseMessages.push(args.join(' '));previous.apply(console,args);};""")
            Select(b.find_element("id","score")).select_by_value("unseen" if a.piece=="the-unseen" else a.piece)
            js("window.referenceUrl=arguments[0]",f"/reference.wav?rate={rate}")
            decoded=b.execute_async_script((here/"compare-score.js").read_text())
            assert decoded==rate,(decoded,rate)
            Select(b.find_element("id","rate")).select_by_visible_text(str(rate))
            b.find_element("id","play").click()
            result=wait.until(lambda _:js("return window.scoreComparison"))
            if "error" in result:
                save("pcm-failure-"+str(rate), dict(result=result, messages=js("return releaseMessages.slice(-12)")))
                raise RuntimeError(result["error"])
            assert result["frames"] == (rate*160//3 if a.piece=="the-unseen" else rate*32), result
            assert js("return releaseMessages.some(m=>m.includes(arguments[0]))",f"NOTAMORPH_SCORE_FINISHED frames={result['frames']} underruns=0"),js("return releaseMessages.slice(-10)")
            save("pcm-"+str(rate),result)
