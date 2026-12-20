"""Direct-write the packaged ItemExchanger into r2modman's TEST profile.

Run only after DSPGAME and r2modman have exited. Mirrors the disk layout of
r2modman's local import: cache/<Team-Name>/<version>/, profile plugin dir, and
a managed entry in mods.yml.
"""
from __future__ import annotations

import json
import shutil
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"
APPDATA = Path(r"C:\Users\Administrator\AppData\Roaming")
R2 = APPDATA / "r2modmanPlus-local" / "DysonSphereProgram"
CACHE = R2 / "cache"
PROFILE = R2 / "profiles" / "TEST"
PACKAGE = "TTenYX-ItemExchanger"
DISPLAY = "Item Exchanger"
LEGACY_PACKAGE = "TTenYX-FlowTradeMeter"


def block_for(manifest: dict) -> str:
    v = manifest["version_number"].split(".")
    desc = manifest.get("description", "")
    lines = [
        "- manifestVersion: 1",
        f"  name: {PACKAGE}",
        "  authorName: TTenYX",
        "  websiteUrl: null",
        f"  displayName: {DISPLAY}",
        "  description: >-",
    ]
    # Fold at a modest width to mirror r2modman's own YAML style.
    words = desc.split(" ")
    cur = ""
    for w in words:
        if len(cur) + len(w) + 1 > 78 and cur:
            lines.append("    " + cur)
            cur = w
        else:
            cur = w if not cur else cur + " " + w
    if cur:
        lines.append("    " + cur)
    lines += [
        "  gameVersion: '0'",
        "  networkMode: both",
        "  packageType: other",
        "  installMode: managed",
        f"  installedAtTime: {int(time.time() * 1000)}",
        "  loaders: []",
        "  dependencies:",
        "    - xiaoye97-BepInEx-5.4.17",
        "    - CommonAPI-DSPModSave-1.2.2",
        "  incompatibilities: []",
        "  optionalDependencies: []",
        "  versionNumber:",
        f"    major: {v[0]}",
        f"    minor: {v[1]}",
        f"    patch: {v[2]}",
        "  enabled: true",
        "  onlineSource: false",
        "  trustedPackage: false",
    ]
    return "\n".join(lines) + "\n"


def replace_entry(text: str, block: str) -> str:
    blocks = text.split("- manifestVersion:")
    kept = [blocks[0]]
    found = False
    for chunk in blocks[1:]:
        full = "- manifestVersion:" + chunk
        if f"  name: {LEGACY_PACKAGE}\n" in full:
            continue
        if f"  name: {PACKAGE}\n" in full:
            if not found:
                kept.append(block)
                found = True
        else:
            kept.append(full)
    if not found:
        if kept and kept[-1] and not kept[-1].endswith("\n"):
            kept[-1] += "\n"
        kept.append(block)
    return "".join(kept)


def main() -> int:
    manifest = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8"))
    version = manifest["version_number"]
    stage = DIST / f"{manifest['name']}-{version}"
    if not stage.is_dir():
        print("missing dist stage; run package.py first", file=sys.stderr)
        return 2
    mods_path = PROFILE / "mods.yml"
    if not mods_path.is_file():
        print(f"missing profile mods.yml: {mods_path}", file=sys.stderr)
        return 2

    cache_dir = CACHE / PACKAGE / version
    plugin_dir = PROFILE / "BepInEx" / "plugins" / PACKAGE
    # Rename migration: register only the new package id. Leaving the old
    # assembly beside it would load the same patches twice under the old GUID.
    for legacy_dir in (CACHE / LEGACY_PACKAGE, PROFILE / "BepInEx" / "plugins" / LEGACY_PACKAGE):
        if legacy_dir.exists():
            shutil.rmtree(legacy_dir)
    for d in (cache_dir, plugin_dir):
        if d.exists():
            shutil.rmtree(d)
        d.mkdir(parents=True)
        for file in sorted(stage.iterdir()):
            shutil.copy2(file, d / file.name)

    text = mods_path.read_text(encoding="utf-8")
    text = replace_entry(text, block_for(manifest))
    mods_path.write_text(text, encoding="utf-8", newline="\n")
    print("cache", cache_dir)
    print("plugin", plugin_dir)
    print("mods", mods_path)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
