"""Package BlueprintPlus and direct-write import it into the r2modman TEST profile.

Also performs a reversible BlueprintTweaks disable for TEST only: the two mods
intentionally do not patch together. BPT files are renamed to *.old (the r2modman
disabled convention) and mods.yml keeps the original entry with enabled: false.
"""
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import time
import zipfile
from pathlib import Path

TEAM = "TTenYX"
NAME = "BlueprintPlus"
LEGACY_PKG_DIR = f"{TEAM}-BpToolOpt"
PKG_DIR = f"{TEAM}-{NAME}"
R2 = Path(os.environ["APPDATA"]) / "r2modmanPlus-local" / "DysonSphereProgram"
PROFILE = R2 / "profiles" / "TEST"
DIST = Path(r"K:\戴森球计划\【MOD】修改仓库\2.导出的MOD\TEST-R2")
ROOT = Path(__file__).resolve().parents[1]
VERSION = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8-sig"))["version_number"]
PKG = f"{TEAM}-{NAME}-{VERSION}"
DLL = ROOT / "bin" / "Release" / "netstandard2.1" / f"{NAME}.dll"
FILES = [f"{NAME}.dll", "manifest.json", "icon.png", "README.md", "CHANGELOG.md", "THIRD_PARTY_NOTICES.md"]
BPT_NAME = "kremnev8-BlueprintTweaks"
BPT_PLUGIN = PROFILE / "BepInEx" / "plugins" / BPT_NAME
BPT_PATCHER = PROFILE / "BepInEx" / "patchers" / BPT_NAME
BACKUP = Path(__file__).resolve().parent / "_test_env_backup"

ENTRY = """- manifestVersion: 1
  name: {name}
  authorName: {team}
  websiteUrl: {site}
  displayName: BlueprintPlus
  description: >-
    BepInEx blueprint tools: collapsible blueprint sections, inspector editing,
    browser conveniences and single-player QoL. DSPCore integration is optional.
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


def check_closed():
    for exe in ("DSPGAME.exe", "r2modman.exe", "r2modmanPlus.exe"):
        r = subprocess.run(["tasklist", "/FI", f"IMAGENAME eq {exe}", "/FO", "CSV", "/NH"],
                           capture_output=True, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        out = (r.stdout or b"").decode("mbcs", "replace")
        if exe.lower() in out.lower():
            die(f"{exe} is running; close it first")


def set_enabled(text, name, enabled):
    lines = text.splitlines(keepends=True)
    in_block = False
    changed = False
    for i, line in enumerate(lines):
        if line.startswith("- "):
            in_block = False
        m = re.match(r"^(?:  )?name:\s*(\S+)\s*$", line)
        if m:
            in_block = m.group(1) == name
        if in_block and re.match(r"^  enabled:\s*(true|false)\s*$", line):
            lines[i] = f"  enabled: {'true' if enabled else 'false'}\n"
            changed = True
            break
    return "".join(lines), changed


def remove_entry(text, name):
    parts = text.split("- manifestVersion:")
    kept = [parts[0]]
    removed = 0
    for block in parts[1:]:
        if re.search(rf"(?m)^  name:\s*{re.escape(name)}\s*$", block):
            removed += 1
        else:
            kept.append(block)
    return "- manifestVersion:".join(kept), removed


def rename_dlls(folder, to_old):
    if not folder.is_dir():
        return
    if to_old:
        for p in sorted(folder.rglob("*.dll")):
            old = p.with_name(p.name + ".old")
            if old.exists():
                p.unlink()  # stale .old from a previous disable; keep one canonical copy
            p.rename(old)
    else:
        for p in sorted(folder.rglob("*.dll.old")):
            p.rename(p.with_name(p.name[:-4]))


def main():
    check_closed()
    if not DLL.is_file():
        die(f"missing build output: {DLL}")
    manifest = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8-sig"))
    if manifest.get("version_number") != VERSION:
        die("manifest version mismatch")

    BACKUP.mkdir(exist_ok=True)
    mods = PROFILE / "mods.yml"
    original_mods = mods.read_text(encoding="utf-8")
    if not (BACKUP / "mods.yml.original").exists():
        (BACKUP / "mods.yml.original").write_bytes(mods.read_bytes())
    (BACKUP / "disable-state.txt").write_text(
        f"utc={time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime())}\n"
        f"bpt_plugin_dll_old={len(list(BPT_PLUGIN.rglob('*.dll.old'))) if BPT_PLUGIN.exists() else 0}\n",
        encoding="utf-8")

    # Disable BPT in this profile only when it is present: *.dll -> *.dll.old and enabled: false.
    rename_dlls(BPT_PLUGIN, True)
    rename_dlls(BPT_PATCHER, True)
    text, bpt_disabled = set_enabled(original_mods, BPT_NAME, False)

    # Remove the former package from this profile so both plugins never load together.
    text, removed_legacy = remove_entry(text, LEGACY_PKG_DIR)
    for legacy_dir in (R2 / "cache" / LEGACY_PKG_DIR, PROFILE / "BepInEx" / "plugins" / LEGACY_PKG_DIR):
        if legacy_dir.exists():
            shutil.rmtree(legacy_dir)

    # Stage and package.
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
        die("staged DLL differs from build output")

    DIST.mkdir(parents=True, exist_ok=True)
    zip_path = DIST / f"{PKG}.zip"
    if zip_path.exists():
        zip_path.unlink()
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        for f in FILES:
            z.write(stage / f, f)

    cache = R2 / "cache" / PKG_DIR / VERSION
    profile_plugin = PROFILE / "BepInEx" / "plugins" / PKG_DIR
    for dst in (cache, profile_plugin):
        if dst.exists():
            shutil.rmtree(dst)
        shutil.copytree(stage, dst)

    if f"name: {PKG_DIR}" not in text:
        if not text.endswith("\n"):
            text += "\n"
        mj, mn, pt = (int(x) for x in VERSION.split("."))
        text += ENTRY.format(name=PKG_DIR, team=TEAM, site="https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/BlueprintPlus/",
                             ms=int(time.time() * 1000), mj=mj, mn=mn, pt=pt)
    else:
        text, _ = set_enabled(text, PKG_DIR, True)
    tmp = mods.with_suffix(".yml.blueprintplus.tmp")
    tmp.write_bytes(text.encode("utf-8"))
    os.replace(tmp, mods)

    # Verify three-way hashes.
    report = {"package": PKG, "zip": str(zip_path), "bpt_disabled": bpt_disabled, "legacy_removed": removed_legacy, "files": {}}
    ok = True
    with zipfile.ZipFile(zip_path) as z:
        for f in FILES:
            h = sha(z.read(f))
            a = sha((cache / f).read_bytes())
            b = sha((profile_plugin / f).read_bytes())
            match = h == a == b
            report["files"][f] = {"zip": h, "cache": a, "profile": b, "match": match}
            ok &= match
    report["dll_sha256"] = sha(DLL.read_bytes())
    entries = [ln.strip() for ln in text.splitlines() if ln.strip().startswith("name:")]
    ok &= text.count(f"name: {PKG_DIR}") == 1
    report["mods_entries"] = len(entries)
    report["bpt_enabled_lines"] = [ln for ln in text.splitlines() if f"name: {BPT_NAME}" in ln or
                                   (ln.strip() == "enabled: false" and False)]
    out = DIST / f"deploy-{PKG}-report.json"
    out.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"zip={zip_path}")
    print(f"cache={cache}")
    print(f"profile={profile_plugin}")
    print(f"dll sha256={report['dll_sha256']}")
    print("THREE-WAY HASH " + ("MATCH" if ok else "MISMATCH"))
    print("BPT plugin and patcher DLLs renamed *.old, mods.yml enabled=false" if bpt_disabled else "BPT not present in TEST; no disable needed")
    if not ok:
        die("verification failed, see report")
    print("IMPORT DONE")


if __name__ == "__main__":
    main()
