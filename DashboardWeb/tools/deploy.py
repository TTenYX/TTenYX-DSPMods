"""Build the Thunderstore-shaped package and import it into an r2modman profile.

Equivalent to r2modman's "Install from file": cache/<Team>-<Name>/<version>/ plus
profiles/<profile>/BepInEx/plugins/<Team>-<Name>/ plus a managed entry in mods.yml.

Usage:
  python -B tools/deploy.py [--profile TEST] [--repo-root <path>]
                            [--skip-mods-yml] [--force]

mods.yml is only rewritten when r2modman is not running (it rewrites the file on exit).
"""
from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import subprocess
import sys
import time
import zipfile
from pathlib import Path

PACKAGE_FILES = ["manifest.json", "icon.png", "README.md", "CHANGELOG.md"]
DLL_REL = Path("bin/Release/netstandard2.1/DashboardWeb.dll")


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def process_running(name: str) -> bool:
    try:
        out = subprocess.run(["tasklist"], capture_output=True, timeout=30).stdout.decode("mbcs", "replace").lower()
    except Exception:
        return False
    return name.lower() in out


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--profile", default="TEST")
    parser.add_argument("--repo-root", default=str(Path(__file__).resolve().parents[1]))
    parser.add_argument("--skip-mods-yml", action="store_true")
    parser.add_argument("--force", action="store_true")
    args = parser.parse_args()

    root = Path(args.repo_root)
    manifest = json.loads((root / "manifest.json").read_text(encoding="utf-8"))
    name = manifest["name"]
    version = manifest["version_number"]
    team = "TTenYX"
    package_name = f"{team}-{name}"

    dll = root / DLL_REL
    if not dll.is_file():
        print(f"BLOCKED: missing build output {dll}", file=sys.stderr)
        return 2

    dist = root / "dist"
    if dist.exists():
        shutil.rmtree(dist)
    dist.mkdir(parents=True)

    copied = []
    for filename in PACKAGE_FILES:
        src = root / filename
        if not src.is_file():
            print(f"BLOCKED: missing {src}", file=sys.stderr)
            return 2
        shutil.copy2(src, dist / filename)
        copied.append(filename)
    shutil.copy2(dll, dist / f"{name}.dll")
    copied.append(f"{name}.dll")

    zip_path = root / "dist" / f"{package_name}-{version}.zip"
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
        for filename in copied:
            zf.write(dist / filename, filename)

    profile_dir = Path.home() / "AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles" / args.profile
    if not profile_dir.is_dir():
        print(f"BLOCKED: profile not found: {profile_dir}", file=sys.stderr)
        return 2

    cache_root = Path.home() / "AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/cache"
    cache_dir = cache_root / package_name / version
    plugin_dir = profile_dir / "BepInEx/plugins" / package_name

    if process_running("DSPGAME") and not args.force:
        print("BLOCKED: DSPGAME is running; close it before deploying the DLL.", file=sys.stderr)
        return 3

    cache_dir.mkdir(parents=True, exist_ok=True)
    for filename in copied:
        shutil.copy2(dist / filename, cache_dir / filename)
    shutil.copy2(zip_path, cache_dir / f"{version}.zip")

    plugin_dir.mkdir(parents=True, exist_ok=True)
    for filename in copied:
        shutil.copy2(dist / filename, plugin_dir / filename)

    for filename in copied:
        a = sha256(dist / filename)
        b = sha256(plugin_dir / filename)
        c = sha256(cache_dir / filename)
        if not (a == b == c):
            print(f"BLOCKED: hash mismatch for {filename}: dist={a} profile={b} cache={c}", file=sys.stderr)
            return 4

    mods_yml = profile_dir / "mods.yml"
    yml_status = "skipped"
    if not args.skip_mods_yml:
        if process_running("r2modman") and not args.force:
            yml_status = "pending (r2modman is running; rerun after it exits)"
        else:
            text = mods_yml.read_text(encoding="utf-8")
            if f"  name: {package_name}\n" in text:
                yml_status = "already-present"
            else:
                backup = mods_yml.with_suffix(f".yml.bak-dashboardweb-{time.strftime('%Y%m%d-%H%M%S')}")
                shutil.copy2(mods_yml, backup)
                major, minor, patch = (version.split(".") + ["0", "0"])[:3]
                entry = (
                    "- manifestVersion: 1\n"
                    f"  name: {package_name}\n"
                    f"  authorName: {team}\n"
                    f"  websiteUrl: https://thunderstore.io/c/dyson-sphere-program/p/{team}/{name}/\n"
                    f"  displayName: {name}\n"
                    f"  description: {manifest.get('description', '')}\n"
                    "  gameVersion: '0'\n"
                    "  networkMode: both\n"
                    "  packageType: other\n"
                    "  installMode: managed\n"
                    f"  installedAtTime: {int(time.time() * 1000)}\n"
                    "  loaders: []\n"
                    "  dependencies:\n"
                    "    - xiaoye97-BepInEx-5.4.17\n"
                    "  incompatibilities: []\n"
                    "  optionalDependencies: []\n"
                    "  versionNumber:\n"
                    f"    major: {major}\n    minor: {minor}\n    patch: {patch}\n"
                    "  enabled: true\n"
                    "  onlineSource: false\n"
                    "  trustedPackage: false\n"
                )
                if not text.endswith("\n"):
                    text += "\n"
                mods_yml.write_text(text + entry, encoding="utf-8")
                yml_status = f"added (backup {backup.name})"

    print(f"package      : {zip_path}")
    print(f"zip sha256   : {sha256(zip_path)}")
    print(f"dll sha256   : {sha256(dll)}")
    print(f"cache        : {cache_dir}")
    print(f"plugin dir   : {plugin_dir}")
    print(f"mods.yml     : {yml_status}")
    print(f"profile      : {profile_dir}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
