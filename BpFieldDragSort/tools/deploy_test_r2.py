"""Package BpFieldDragSort and direct-write import it into the r2modman TEST profile.

Same as BlueprintPasteTimer's deployer: cache + profile + mods.yml, refuses while
DSPGAME or r2modman is running. Dev tool only.
"""
import hashlib
import json
import os
import shutil
import subprocess
import sys
import time
import zipfile
from pathlib import Path

TEAM = "TTenYX"
NAME = "BpFieldDragSort"
VERSION = "0.1.0"
PKG = f"{TEAM}-{NAME}-{VERSION}"
PKG_DIR = f"{TEAM}-{NAME}"
R2 = Path(os.environ["APPDATA"]) / "r2modmanPlus-local" / "DysonSphereProgram"
DIST = Path(r"X:\戴森球计划\【MOD】修改仓库\2.导出的MOD\TEST-R2")
ROOT = Path(__file__).resolve().parents[1]
DLL = ROOT / "bin" / "Release" / "netstandard2.1" / f"{NAME}.dll"
FILES = [f"{NAME}.dll", "manifest.json", "icon.png", "README.md", "CHANGELOG.md"]

ENTRY = """- manifestVersion: 1
  name: {name}
  authorName: {team}
  websiteUrl: https://thunderstore.io/c/dyson-sphere-program/p/{team}/{display}/
  displayName: {display}
  description: >-
    Drag to reorder blueprint properties in the Blueprint Browser.
    蓝图库属性支持拖动排序。
  gameVersion: '0'
  networkMode: both
  packageType: other
  installMode: managed
  installedAtTime: {ms}
  loaders: []
  dependencies:
    - xiaoye97-BepInEx-5.4.17
  incompatibilities: []
  optionalDependencies: []
  versionNumber:
    major: {mj}
    minor: {mn}
    patch: {pt}
  enabled: true
  onlineSource: false
  trustedPackage: false
"""


def die(msg):
    print(f"BLOCKED: {msg}", file=sys.stderr)
    raise SystemExit(1)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def game_running():
    for exe in ("DSPGAME.exe", "r2modman.exe", "r2modmanPlus.exe"):
        r = subprocess.run(["tasklist", "/FI", f"IMAGENAME eq {exe}", "/FO", "CSV", "/NH"],
                           capture_output=True)
        out = (r.stdout or b"").decode("mbcs", "replace")
        if exe.lower() in out.lower():
            die(f"{exe} is running; close it first")


def main():
    game_running()
    if not DLL.is_file():
        die(f"missing build output: {DLL}")
    manifest = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8-sig"))
    if manifest.get("version_number") != VERSION:
        die("manifest version mismatch")

    stage = ROOT / "tools" / "dist-pkg"
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir()
    for f in FILES:
        src = DLL if f == f"{NAME}.dll" else ROOT / f
        if not src.is_file():
            die(f"missing package file: {src}")
        shutil.copyfile(src, stage / f)
    if sha((stage / FILES[0]).read_bytes()) != sha(DLL.read_bytes()):
        die("staged dll differs from build output")

    zip_path = DIST / f"{PKG}.zip"
    DIST.mkdir(parents=True, exist_ok=True)
    if zip_path.exists():
        zip_path.unlink()
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        for f in FILES:
            z.write(stage / f, f)

    cache = R2 / "cache" / PKG_DIR / VERSION
    profile = R2 / "profiles" / "TEST" / "BepInEx" / "plugins" / PKG_DIR
    for dst in (cache, profile):
        if dst.exists():
            shutil.rmtree(dst)
        shutil.copytree(stage, dst)

    mods_yml = R2 / "profiles" / "TEST" / "mods.yml"
    text = mods_yml.read_text(encoding="utf-8")
    # Repair the first-run bug: entry name mistakenly embedded the version.
    wrong = f"name: {PKG}\n"
    if wrong in text:
        text = text.replace(wrong, f"name: {PKG_DIR}\n")
        tmp = mods_yml.with_suffix(".yml.tmp")
        tmp.write_bytes(text.encode("utf-8"))
        os.replace(tmp, mods_yml)
        print(f"mods.yml repaired: entry name -> {PKG_DIR}")
    if f"name: {PKG_DIR}" not in text:
        if not text.endswith("\n"):
            text += "\n"
        mj, mn, pt = (int(x) for x in VERSION.split("."))
        text += ENTRY.format(name=PKG_DIR, display=NAME, team=TEAM, ms=int(time.time() * 1000), mj=mj, mn=mn, pt=pt)
        tmp = mods_yml.with_suffix(".yml.tmp")
        tmp.write_bytes(text.encode("utf-8"))
        os.replace(tmp, mods_yml)
        try:
            import yaml  # noqa: PLC0415
            data = yaml.safe_load(mods_yml.read_text(encoding="utf-8"))
            names = [e.get("name") for e in data]
            if len(names) != len(set(names)):
                die("duplicate entries after append")
            if PKG not in names:
                die("append did not land")
            print(f"mods.yml ok: {len(names)} entries, {PKG} present")
        except ImportError:
            print("mods.yml appended (yaml module unavailable, structural check only)")

    report = {"package": PKG, "zip": str(zip_path), "files": {}}
    ok = True
    with zipfile.ZipFile(zip_path) as z:
        for f in FILES:
            h = sha(z.read(f))
            a = sha((cache / f).read_bytes())
            b = sha((profile / f).read_bytes())
            line = {"zip": h, "cache": a, "profile": b, "match": h == a == b}
            ok &= line["match"]
            report["files"][f] = line
    yml_text = mods_yml.read_text(encoding="utf-8")
    entry_ok = f"name: {PKG_DIR}" in yml_text and "enabled: true" in yml_text
    report["mods_entry_present"] = entry_ok
    report["dll_sha256"] = sha(DLL.read_bytes())
    ok &= entry_ok
    out = DIST / f"deploy-{PKG}-report.json"
    out.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"zip={zip_path}")
    print(f"cache={cache}")
    print(f"profile={profile}")
    print(f"dll sha256={report['dll_sha256']}")
    print("THREE-WAY HASH " + ("MATCH" if ok else "MISMATCH"))
    if not ok:
        die("verification failed, see report")
    print("IMPORT DONE (enable/disable round-trip pending user's next r2modman look)")


if __name__ == "__main__":
    main()
