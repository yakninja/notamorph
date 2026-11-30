"""Drive the packaged game scene for one wall-clock hour. Shorter runs are rehearsal only."""
import argparse
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
from threading import Thread
import time
from statistics import median

import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"tests/WebIntegration"))
from release_browser import MUTE_PAGE, open_browser
from selenium.webdriver.support.ui import WebDriverWait

here = Path(__file__).resolve().parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("build", type=Path)
parser.add_argument("output", type=Path)
parser.add_argument("--seconds", type=int, default=3600)
parser.add_argument("--profile-only",action="store_true",help="Measure the reference and 64-voice DSP before playback")
parser.add_argument("--browser",choices=["firefox","chrome","edge"],default="firefox")
parser.add_argument("--piece", choices=["the-unseen", "astral-temple"], default="the-unseen")
parser.add_argument("--binary")
parser.add_argument("--driver")
args = parser.parse_args()
if args.seconds < 60:
    parser.error("Use at least 60 seconds for a rehearsal")
args.output.mkdir(parents=True, exist_ok=False)
class Handler(SimpleHTTPRequestHandler):
    def log_message(self,*args): pass

with ThreadingHTTPServer(("127.0.0.1",0),partial(Handler,directory=args.build)) as server:
    Thread(target=server.serve_forever,daemon=True).start()
    with open_browser(args.browser,args.binary,args.driver) as b:
        def js(code,*args):
            return b.execute_script("const el=id=>document.getElementById(id);\n"+code,*args)
        wait=WebDriverWait(b,45,poll_frequency=.1)
        b.get(f"http://127.0.0.1:{server.server_port}/adaptive.html")
        wait.until(lambda _:js("return el('play') && !el('play').disabled"))
        js(MUTE_PAGE)
        js("const s=document.createElement('script');s.textContent=arguments[0];document.head.appendChild(s)",(here/"observe-release.js").read_text())
        score=(args.build/"scores"/(args.piece+".nota")).read_text()
        astral = args.piece == "astral-temple"
        adaptive = (score.replace('Techno909', 'Uzu').replace('.lpf(320)', '.lpf(480)')
                    .replace('.gain(0.65)', '.gain(0.5)').replace('<0 1>/4', '<1 0>/4')
                    if astral else (args.build/"scores/adaptive-the-unseen.nota").read_text())
        track = "#2" if astral else "drone"
        chord = "note('[c3,eb3,g3,bb3]').s('sine').attack(0).release(0).gain(0.015)"
        polyphony = "\n".join("track"+str(i)+": "+chord for i in range(16))
        profiles = {}
        for label,source in (("64 voices across 16 tracks",polyphony),(args.piece,score)):
            js("resetBlocks();command('ProfileBlocks',arguments[0])",source)
            data = js("return readRelease()")
            profiles[label] = {k:data[k] for k in ("allocationControl","block","blockBytes")}
        (args.output/"profiles.json").write_text(json.dumps(profiles,indent=2)+"\n")
        def verify_profiles():
            for profile in profiles.values():
                assert profile["allocationControl"] >= 4096 and profile["blockBytes"] == 0, profile
                assert profile["block"]["n"] > 1000 and profile["block"]["max"] < 1000*2048/48000/2, profile
        if args.profile_only:
            verify_profiles()
            print(json.dumps(profiles),flush=True)
            raise SystemExit(0)
        cadence = []

        def begin_rate(fps):
            setting = f"display-{fps}" if args.browser == "firefox" else str(fps)
            js("""measure.fps=arguments[0];
                  command('FrameRate',arguments[1]);
                  measure.rateStart=performance.now();
                  measure.startTick=measure.frame.n;""", fps, setting)

        def finish_rate():
            sample = js("""return {target:measure.fps,
                measured:(measure.frame.n-measure.startTick)*1000/(performance.now()-measure.rateStart)}""")
            cadence.append(sample)

        begin_rate(60)
        js("el('source').value=arguments[0]",score)
        b.find_element("id","play").click()
        wait.until(lambda _:js("return measure.state?.audible>0"))
        start=time.monotonic()
        total=args.seconds
        changes=100 if total>=3600 else 8
        baseline=total/6
        snapshots=[]
        changed=0
        extra_stalls=0
        last_frame=0
        baseline_result=None
        def action(method,value=None):
            result=js("measure.last=null; command(arguments[0],arguments[1]??undefined);return measure.last",method,value)
            if not result or result['error']: raise RuntimeError((method,result))
        def snapshot():
            js("command('Snapshot')")
            data=js("return readRelease()")
            data.update(seconds=round(time.monotonic()-start,2),changes=changed)
            snapshots.append(data)
            with (args.output/"samples.jsonl").open("a") as out:
                out.write(json.dumps(data)+"\n")
            print(f"{data['seconds']:.0f}s edits={changed} underruns={data['state']['underruns']} objects={data['memory']['objects']}",flush=True)
            return data
        next_sample=total/60 if total>=3600 else 5
        while True:
            elapsed=time.monotonic()-start
            if elapsed>=baseline and baseline_result is None:
                baseline_result=js("return readRelease()")
                assert baseline_result["visibility"]==["visible"] and baseline_result["state"]["underruns"]==0,baseline_result
                js("command('Quantize','Immediate')")
            if changed<changes and elapsed>=baseline+(total*2/3)*changed/changes:
                action("ApplySource",adaptive if changed%2==0 else score)
                action("Danger",str((changed%11)/10))
                action("Tempo",str(148 if astral else 72+changed%5))
                if changed%10==0:
                    action("MuteTrack",track); action("UnmuteTrack",track)
                    action("SoloTrack",track); action("ClearSoloTrack")
                if changed in (0,changes//2):
                    fps=30 if changed==0 else 60
                    finish_rate()
                    begin_rate(fps)
                if changed in (changes//4,3*changes//4):
                    action("PauseMusic")
                    wait.until(lambda _:js("return measure.state.state==='Paused'"))
                    action("ResumeMusic")
                    wait.until(lambda _:js("return measure.state.state==='Playing'"))
                    page=b.current_window_handle
                    b.switch_to.new_window("tab"); time.sleep(.7); b.close(); b.switch_to.window(page)
                    wait.until(lambda _:js("return document.visibilityState==='visible'"))
                    shown=js("return measure.state.audible")
                    wait.until(lambda _:js("return measure.state.state==='Playing' && measure.state.audible>arguments[0]+9600",shown))
                    old=js("return measure.state")
                    js("const t=performance.now();while(performance.now()-t<450){}")
                    wait.until(lambda _:js("return measure.state.underruns>arguments[0] && measure.state.audible>arguments[1]+24000",old["underruns"],old["audible"]))
                    extra_stalls+=1
                changed+=1
            if elapsed>=next_sample or elapsed>=total:
                data=snapshot()
                assert data["state"]["audible"]>last_frame and not data["errors"],data
                last_frame=data["state"]["audible"]
                next_sample+=total/60 if total>=3600 else 5
            if elapsed>=total: break
            time.sleep(min(.5,max(.02,total-elapsed)))
        finish_rate()
        action("StopMusic")
        steady=[r['memory'] for r in snapshots if r['seconds']>=total*.85]
        result=dict(duration=snapshots[-1]["seconds"],browser=b.capabilities["browserVersion"],
                    baseline=baseline_result,final=snapshots[-1],injectedStalls=extra_stalls,edits=changed,
                    cadence=cadence,steady=steady)
        (args.output/"result.json").write_text(json.dumps(result,indent=2)+"\n")
        assert changed==changes and extra_stalls==2
        assert all(abs(s["measured"] - s["target"]) <= 0.1 * s["target"] for s in cadence), cadence
        assert data["visibility"].count("hidden")>=2 and data["queue"]<=9600
        assert data["block"]["max"]<1000*2048/48000/2 and baseline_result["frame"]["p95"]<=4
        assert data["allocationControl"]>=4096 and data["blockBytes"]==0
        if total>=3600:
            # Compare equally-sized windows after edits have stopped. Periodic GC and
            # a one-off high-water mark can both appear as nonzero consecutive deltas.
            width=len(steady)//3
            assert width>=3,steady
            for metric in ("objects","managed"):
                levels=[median(v[metric] for v in window) for window in (steady[:width],steady[width:2*width],steady[-width:])]
                assert not levels[0]<levels[1]<levels[2],(metric,levels)
        verify_profiles()
