"""Exercise the installed Unity package on macOS and build Windows or Linux smoke players."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import wave

here = Path(__file__).resolve().parent
root = here.parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("package", type=Path)
parser.add_argument("host", type=Path)
parser.add_argument("--editor", required=True, type=Path)
parser.add_argument("--steps", nargs="+", choices=["editor", "mono", "il2cpp", "windows-build", "linux-build"], default=["editor", "mono", "il2cpp"])
parser.add_argument("--window", action="store_true", help="Show the Editor to verify score-window keyboard routing")
args = parser.parse_args()
host = args.host.resolve()
if not host.exists():
    for name in ("Packages", "ProjectSettings"):
        shutil.copytree(root / "unity-host" / name, host / name)
    manifest = host / "Packages/manifest.json"
    config = json.loads(manifest.read_text())
    config["dependencies"]["com.notamorph.audio"] = "file:" + args.package.name
    manifest.write_text(json.dumps(config, indent=2) + "\n")
    shutil.copy2(args.package, host / "Packages")
    (host / "Assets/Editor").mkdir(parents=True)
    shutil.copy2(root / "examples/suspense/the-unseen.nota", host / "Assets/the-unseen.txt")
elif (json.loads((host/"Packages/manifest.json").read_text())["dependencies"].get("com.notamorph.audio") != "file:"+args.package.name
      or (host/"Packages"/args.package.name).read_bytes() != args.package.read_bytes()):
    parser.error("The host contains a different package. Use a fresh host directory.")
with wave.open(str(host / "Assets/tap.bytes"), "wb") as sample:
    sample.setparams((1, 2, 24000, 0, "NONE", "uncompressed"))
    sample.writeframes(bytes.fromhex("0000001000f00000"))
for source, destination in [("NativeSmoke.cs", "Assets"), ("NativeSmokeBuild.cs", "Assets/Editor")]:
    shutil.copy2(here / source, host / destination)
for step in args.steps:
    log = host / (step + ".log")
    targets = {"windows-build": ("StandaloneWindows64","Windows"), "linux-build": ("StandaloneLinux64","Linux")}
    target,method = targets.get(step,("StandaloneOSX",{"editor":"PlayEditor","mono":"Mono","il2cpp":"Il2cpp"}.get(step)))
    cmd = [args.editor, "-batchmode", "-nographics", "-projectPath", host, "-buildTarget", target,
           "-logFile", log, "-executeMethod", "NativeSmokeBuild." + method]
    if step == "editor" and args.window:
        del cmd[-2:]  # Launch the GUI check after the window layout has loaded.
        cmd.append("-notamorphScoreWindow")
        cmd.remove("-batchmode")
        cmd.remove("-nographics")
    if step != "editor":
        cmd.append("-quit")
    subprocess.run(cmd, check=True, timeout=90 if step == "editor" else 900)
    if step in targets:
        print("Built",host/"Builds"/method,flush=True)
        continue
    if step != "editor":
        folder = "Mono2x" if step == "mono" else "IL2CPP"
        executable, = (host / "Builds" / folder / "NativeSmoke.app/Contents/MacOS").iterdir()
        log = host / (step + "-play.log")
        subprocess.run([executable, "-batchmode", "-nographics", "-logFile", log], check=True, timeout=75)
    results = log.read_text().splitlines()
    if step == "editor" and args.window and not any("NOTAMORPH_SCORE_WINDOW_OK" in line for line in results):
        raise RuntimeError("The graphical score window check did not run.")
    marker = next(line for line in results if "NOTAMORPH_NATIVE_OK" in line)
    print(step, marker, flush=True)
