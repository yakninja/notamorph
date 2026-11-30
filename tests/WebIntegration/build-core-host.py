"""Build the packaged shared libraries in a fresh copy of the pinned Web acceptance host."""
import argparse
from fractions import Fraction
import json
from pathlib import Path
import shutil
import subprocess
import tarfile

ROOT = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("archive", type=Path)
parser.add_argument("host", type=Path, help="New directory for the standalone project")
parser.add_argument("--editor", required=True, type=Path, help="Unity 6000.6.6f1 executable")
parser.add_argument("--benchmark", action="store_true", help="Include the instrumented release acceptance scene")
args = parser.parse_args()
host = args.host.resolve()
archive = args.archive.resolve(strict=True)
host.mkdir(parents=True, exist_ok=False)
with tarfile.open(archive) as package:
    plugins = package.getnames()
    has_tooling = "package/Runtime/NativeAudioOutput.cs" in plugins
    has_dsp = "package/Runtime/Plugins/Notamorph.Dsp.dll" in plugins
    has_live = "package/Runtime/Plugins/Notamorph.Runtime.dll" in plugins
    has_suspense = "package/Runtime/Plugins/Notamorph.Samples.dll" in plugins
skip_transport = shutil.ignore_patterns("NotamorphPcm.jslib*", "notamorph-pcm.js*") if has_dsp else None
for folder in ("Assets", "Packages", "ProjectSettings"):
    shutil.copytree(ROOT / "unity-host" / folder, host / folder, ignore=skip_transport)
shutil.copy2(archive, host / "Packages" / archive.name)
manifest = host / "Packages/manifest.json"
config = json.loads(manifest.read_text())
config["dependencies"]["com.notamorph.audio"] = "file:" + archive.name
manifest.write_text(json.dumps(config, indent=2) + "\n")
shutil.copy2(Path(__file__).with_name("CorePackageCheck.cs"), host / "Assets")
# Compile the same independently observed rows into the test host. The package
# itself contains neither the oracle nor a JSON/test framework dependency.
fixtures = ROOT / "tests/Compatibility.Tests"
shutil.copy2(fixtures / "ObservedQueries.cs", host / "Assets")
checks = []
def time_literal(value):
    time = Fraction(str(value))
    return f"new MusicalTime({time.numerator}, {time.denominator})"

for fixture in json.loads((fixtures / "strudel-1.3.0.json").read_text()):
    for query in fixture["queries"]:
        rows = ["|".join(str(e[k]) if e[k] is not None else "" for k in
                ("onset", "duration", "partStart", "partEnd", "note", "sound", "gain")) for e in query["events"]]
        span = f"new TimeRange({time_literal(query['from'])}, {time_literal(query['to'])})"
        literals = ", ".join(json.dumps(row) for row in rows)
        checks.append(f"ObservedQueries.Check({json.dumps(fixture['source'])}, {span}, new string[] {{ {literals} }});")
(host / "Assets/LanguageFixtureCheck.cs").write_text(
    "using Notamorph.Core; using Notamorph.Acceptance;\n"
    "internal static class LanguageFixtureCheck { public static void Run() {\n" +
    "\n".join(checks) + "\n} }\n")
method = "Notamorph.Probe.Editor.ProbeBuild.Build"
if has_dsp:
    method = "ScoreDemoBuild.Build"
    shutil.copy2(Path(__file__).with_name("ScoreDemo.cs"), host / "Assets")
    shutil.copy2(Path(__file__).with_name("ScoreDemoBuild.cs"), host / "Assets/Probe/Editor")
    shutil.copy2(ROOT / "examples/dsp/undertow.nota", host / "Assets/undertow.txt")
    shutil.copy2(ROOT / "examples/suspense/the-unseen.nota", host / "Assets/the-unseen.txt")
if has_tooling:
    shutil.copy2(ROOT / "examples/goa-trance/astral-temple.nota", host / "Assets/astral-temple.txt")
    shutil.copy2(ROOT / "examples/tooling/night-drive.nota", host / "Assets/night-drive.txt")
if has_live:
    shutil.copy2(Path(__file__).with_name("AdaptiveDemo.cs"), host / "Assets")
    shutil.copy2(Path(__file__).with_name("AdaptiveDemo.jslib"), host / "Assets/Probe/Plugins/WebGL")
if args.benchmark:
    if not has_tooling:
        raise ValueError("The benchmark needs a package with native playback and voice diagnostics.")
    shutil.copy2(ROOT / "benchmarks/ReleasePlayer.cs", host / "Assets")
    shutil.copy2(ROOT / "benchmarks/ReleaseAllocations.cpp",host / "Assets/Probe/Plugins/WebGL")
    shutil.copy2(ROOT / "benchmarks/ReleaseMetrics.jslib", host / "Assets/Probe/Plugins/WebGL")
    demo = host / "Assets/AdaptiveDemo.cs"
    demo.write_text(demo.read_text().replace("AddComponent<NotamorphPlayer>()", "AddComponent<ReleasePlayer>()"))
subprocess.run([args.editor, "-batchmode", "-nographics", "-quit", "-projectPath", host,
                "-buildTarget", "WebGL", "-executeMethod", method,
                "-logFile", host / "build.log"], check=True)
if has_dsp:
    page = Path(__file__).with_name("score.html").read_text()
    if not has_tooling:
        page = page.replace('<option value="night-drive">Night Drive · 8 seconds</option>', '')
    if not has_suspense:
        page = page.replace('value="unseen"', 'value="unseen" disabled').replace('value="undertow"', 'value="undertow" selected')
    (host / "Builds/Web/index.html").write_text(page)
if has_live:
    web = host / "Builds/Web"
    shutil.copy2(Path(__file__).with_name("adaptive.html"), web)
    scores = web / "scores"
    scores.mkdir(exist_ok=True)
    for path in ("suspense/adaptive-the-unseen.nota", "suspense/the-unseen.nota", "dsp/undertow.nota", "goa-trance/astral-temple.nota"):
        shutil.copy2(ROOT / "examples" / path, scores)
print(host / "Builds/Web")
