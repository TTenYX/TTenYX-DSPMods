"""Append the managed TEST entry without rebuilding or rewriting the package.

Used after r2modman exits, so the already packaged ZIP keeps its recorded hash.
"""
from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
import time
from pathlib import Path


def running(name: str) -> bool:
    out = subprocess.run(["tasklist"], capture_output=True, timeout=30).stdout
    return name.lower().encode("ascii") in out.decode("mbcs", "replace").lower().encode("utf-8")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--profile", default="TEST")
    ap.add_argument("--mods-yml", help="test a copy of mods.yml without touching the profile")
    args = ap.parse_args()
    root = Path(__file__).resolve().parents[1]
    if not args.mods_yml:
        if running("DSPGAME") or running("r2modman"):
            print("BLOCKED: close DSPGAME and r2modman before editing mods.yml", file=sys.stderr)
            return 3
    import json
    manifest = json.loads((root / "manifest.json").read_text(encoding="utf-8"))
    name = f"TTenYX-{manifest['name']}"
    version = manifest["version_number"]
    if args.mods_yml:
        path = Path(args.mods_yml)
    else:
        path = Path.home() / "AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles" / args.profile / "mods.yml"
    text = path.read_text(encoding="utf-8")
    if f"  name: {name}\n" in text:
        print("already-present")
        return 0
    backup = path.with_suffix(f".yml.bak-dashboardweb-{time.strftime('%Y%m%d-%H%M%S')}")
    shutil.copy2(path, backup)
    major, minor, patch = version.split(".")
    entry = (
        "- manifestVersion: 1\n"
        f"  name: {name}\n  authorName: TTenYX\n"
        f"  websiteUrl: https://thunderstore.io/c/dyson-sphere-program/p/TTenYX/{manifest['name']}/\n"
        f"  displayName: {manifest['name']}\n"
        f"  description: {manifest.get('description', '')}\n"
        "  gameVersion: '0'\n  networkMode: both\n  packageType: other\n  installMode: managed\n"
        f"  installedAtTime: {int(time.time() * 1000)}\n  loaders: []\n"
        "  dependencies:\n    - xiaoye97-BepInEx-5.4.17\n"
        "  incompatibilities: []\n  optionalDependencies: []\n"
        f"  versionNumber:\n    major: {major}\n    minor: {minor}\n    patch: {patch}\n"
        "  enabled: true\n  onlineSource: false\n  trustedPackage: false\n"
    )
    out = text if text.endswith("\n") else text + "\n"
    new = out + entry
    try:
        import yaml
        parsed = yaml.safe_load(new)
        found = [x for x in parsed if x.get("name") == name]
        if len(found) != 1 or found[0].get("enabled") is not True:
            raise ValueError("entry validation failed")
    except ImportError:
        pass
    path.write_text(new, encoding="utf-8")
    print(f"added {name} {version}; backup {backup.name}; entries={len(new.splitlines())} lines")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
