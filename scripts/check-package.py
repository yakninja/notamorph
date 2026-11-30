"""Check payload identity, license, import GUIDs and package assembly boundaries."""
import argparse
import json
from pathlib import Path, PurePosixPath
import re
import tarfile

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("archive",type=Path)
archive = parser.parse_args().archive
with tarfile.open(archive) as tar:
    files = {item.name for item in tar if item.isfile()}
    def read(name):
        return tar.extractfile("package/"+name).read()
    manifest = json.loads(read("package.json"))
    assert archive.name == f"{manifest['name']}-{manifest['version']}.tgz"
    assemblies = {PurePosixPath(f).stem for f in files if f.endswith(".dll")}
    assert assemblies == {"Notamorph."+n for n in ("Core","Patterns","Language","Dsp","Samples","Runtime")}, assemblies
    assert manifest == json.loads((root/"integrations/unity/package.json").read_text())
    assert manifest["license"] == "MIT" and read("LICENSE.md") == (root/"LICENSE").read_bytes()
    assert read("Uzu-LICENSE.txt") == (root/"src/Notamorph.Samples/Uzu/LICENSE.txt").read_bytes()
    assert read("THIRD-PARTY-NOTICES.md") == (root/"THIRD-PARTY-NOTICES.md").read_bytes()
    assert read("Samples~/Astral Temple/astral-temple.txt") == (root/"examples/goa-trance/astral-temple.nota").read_bytes()
    guids = set()
    for f in files:
        path = PurePosixPath(f)
        assert path.parts[0] == "package" and ".." not in path.parts
        assert path.name not in ("SPECIFICATION.md","AGENTS.md")
        if f.endswith(".meta"):
            guid = re.search(rb"^guid: ([a-f0-9]{32})$",tar.extractfile(f).read(),re.M)
            assert guid and guid[1] not in guids, f
            guids.add(guid[1])
        elif path.name != "package.json":
            assert f+".meta" in files, f
    assert read("Runtime/Plugins/notamorph-pcm.txt") == (root/"unity-host/Assets/StreamingAssets/notamorph-pcm.js").read_bytes()
    assert read("Runtime/Plugins/NotamorphPcm.jslib") == (root/"unity-host/Assets/Probe/Plugins/WebGL/NotamorphPcm.jslib").read_bytes()
print(f"{archive.name}: {len(assemblies)} project assemblies, {len(guids)} distinct Unity GUIDs, MIT license and verified PCM assets")
