"""Build the .NET Standard libraries and pack a standalone Unity Package Manager tarball."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile
import uuid

ROOT = Path(__file__).resolve().parents[1]
TEMPLATE = ROOT / "integrations/unity"
OUT = ROOT / ".artifacts"
PROJECT = ROOT / "src/Notamorph.Runtime/Notamorph.Runtime.csproj"


def plugin_metadata(name):
    guid = uuid.uuid5(uuid.NAMESPACE_URL, f"com.notamorph.audio/Runtime/Plugins/{name}").hex
    return f"""fileFormatVersion: 2
guid: {guid}
PluginImporter:
  externalObjects: {{}}
  serializedVersion: 2
  iconMap: {{}}
  executionOrder: {{}}
  defineConstraints: []
  isPreloaded: 0
  isExplicitlyReferenced: 0
  validateReferences: 1
  platformData:
  - first:
      Any:
    second:
      enabled: 1
      settings: {{}}
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def archive_metadata(member):
    # Tar defaults include local account names, IDs and file timestamps.
    member.uid = member.gid = member.mtime = 0
    member.uname = member.gname = ""
    member.pax_headers.clear()
    return member


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=OUT)
    output = parser.parse_args().output
    manifest = json.loads((TEMPLATE / "package.json").read_text())
    output.mkdir(parents=True, exist_ok=True)
    name = f"{manifest['name']}-{manifest['version']}.tgz"
    with tempfile.TemporaryDirectory(dir=output) as temporary:
        work = Path(temporary)
        package = work / "package"
        publish = work / "publish"
        subprocess.run(["dotnet", "publish", str(PROJECT), "-c", "Release",
                        "-p:DebugType=None", "-p:DebugSymbols=false",
                        "-p:EnableSourceControlManagerQueries=false",
                        "-p:IncludeSourceRevisionInInformationalVersion=false", "-o", str(publish)],
                       cwd=ROOT, check=True)
        shutil.copytree(TEMPLATE, package)
        (package / "Runtime/Plugins").mkdir(exist_ok=True)
        shutil.copy2(ROOT / "LICENSE", package / "LICENSE.md")
        shutil.copy2(ROOT / "src/Notamorph.Samples/Uzu/LICENSE.txt", package / "Uzu-LICENSE.txt")
        shutil.copy2(ROOT / "THIRD-PARTY-NOTICES.md", package / "THIRD-PARTY-NOTICES.md")
        sample = package / "Samples~/Astral Temple/astral-temple.txt"
        sample.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(ROOT / "examples/goa-trance/astral-temple.nota", sample)
        for asset in (sample, package / "Uzu-LICENSE.txt", package / "THIRD-PARTY-NOTICES.md"):
            guid = uuid.uuid5(uuid.NAMESPACE_URL, f"com.notamorph.audio/{asset.relative_to(package)}").hex
            asset.with_suffix(asset.suffix + ".meta").write_text(f"fileFormatVersion: 2\nguid: {guid}\n")
        # Ship the exact transport exercised by the standalone Web host.
        plugins = package / "Runtime/Plugins"
        probe = ROOT / "unity-host/Assets"
        bridge = probe / "Probe/Plugins/WebGL/NotamorphPcm.jslib"
        for asset in (bridge, bridge.with_suffix(".jslib.meta")):
            shutil.copy2(asset, plugins / asset.name)
        worklet = probe / "StreamingAssets/notamorph-pcm.js"
        shutil.copy2(worklet, plugins / "notamorph-pcm.txt")
        (plugins / "notamorph-pcm.txt.meta").write_text(
            "fileFormatVersion: 2\nguid: 76ba35bd69434bdc86fb7104551e07f0\n")
        for dll in publish.glob("*.dll"):
            destination = package / "Runtime/Plugins" / dll.name
            shutil.copy2(dll, destination)
            destination.with_suffix(".dll.meta").write_text(plugin_metadata(dll.name))
        with tarfile.open(work / name, "w:gz") as tar:
            tar.add(package, arcname="package", filter=archive_metadata)
        os.replace(work / name, output / name)
    print(output / name)


if __name__ == "__main__":
    main()
