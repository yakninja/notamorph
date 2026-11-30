"""Build the .NET Standard libraries and pack a standalone Unity Package Manager tarball."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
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


def tag_package(package, version, publish):
    # Index the assembled directory independently of the developer's checkout.
    # The tag points to a root commit containing only the installable UPM files.
    tag = "upm/v" + version
    ref = "refs/tags/" + tag
    if publish:
        # A package-only commit is outside the source branch's history. A fresh
        # checkout may need its existing tag before it can compare the payload.
        if subprocess.check_output(["git", "ls-remote", "--refs", "origin", ref], cwd=ROOT):
            subprocess.run(["git", "fetch", "--no-tags", "origin", f"{ref}:{ref}"], cwd=ROOT, check=True)
    git_dir = subprocess.check_output(["git", "rev-parse", "--absolute-git-dir"], cwd=ROOT, text=True).strip()
    env = dict(os.environ, GIT_INDEX_FILE=str(package.parent / "git-index"))
    git = ["git", "--git-dir", git_dir, "--work-tree", str(package), "-c", "core.autocrlf=false"]
    subprocess.run([*git, "add", "--force", "--all", "--", "."], cwd=package, env=env, check=True)
    tree = subprocess.check_output([*git, "write-tree"], cwd=package, env=env, text=True).strip()

    # A repeat is safe only when the published payload would be byte-identical.
    existing = subprocess.run(["git", "rev-parse", "--verify", "--quiet", f"{ref}^{{tree}}"],
                              cwd=ROOT, capture_output=True, text=True)
    if existing.returncode == 0:
        if existing.stdout.strip() != tree:
            raise SystemExit(f"{tag} already identifies a different package. Bump the package version.")
    elif existing.returncode == 1:
        commit = subprocess.check_output(["git", "commit-tree", tree, "-m", f"Package Notamorph {version}"],
                                         cwd=ROOT, text=True).strip()
        subprocess.run(["git", "tag", "--no-sign", tag, commit], cwd=ROOT, check=True)
    else:
        existing.check_returncode()
    return tag


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=OUT)
    release = parser.add_mutually_exclusive_group()
    release.add_argument("--tag", action="store_true", help="create a local versioned Unity package tag")
    release.add_argument("--push", action="store_true", help="create the package tag and push it to origin")
    args = parser.parse_args()
    output = args.output.resolve()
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
        if args.tag or args.push:
            subprocess.run([sys.executable, ROOT / "scripts/check-package.py", work / name], check=True)
            tag = tag_package(package, manifest["version"], args.push)
            print(tag, flush=True)
        os.replace(work / name, output / name)
    print(output / name)
    if args.push:
        subprocess.run(["git", "push", "origin", f"refs/tags/{tag}"], cwd=ROOT, check=True)


if __name__ == "__main__":
    main()
