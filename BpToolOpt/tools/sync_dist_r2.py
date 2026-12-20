# -*- coding: utf-8 -*-
"""Package the current BpToolOpt build and refresh zip / cache / TEST profile files only.

Use while r2modman is open: the TEST profile already has the enabled managed entry for
BpToolOpt 0.1.0 (same version), so per the 2026-12-19 deploy rule only the package files
must be synced and hash-verified. mods.yml and the BlueprintTweaks enable-state are NOT
touched here (deploy_test_r2.py full deploy handles those when r2modman is closed).

Modes:
  default          build stage + dist zip, copy cache/profile, verify (refuses while DSPGAME runs)
  --package-only   only rebuild tools/dist-pkg and the dist zip from the current build (safe while
                   the game is running; the exit-watcher installs it later)
"""
from __future__ import annotations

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
NAME = "BpToolOpt"
VERSION = "0.1.0"
PKG = f"{TEAM}-{NAME}-{VERSION}"
PKG_DIR = f"{TEAM}-{NAME}"
R2 = Path(os.environ["APPDATA"]) / "r2modmanPlus-local" / "DysonSphereProgram"
PROFILE = R2 / "profiles" / "TEST"
DIST = Path(r"K:\戴森球计划\【MOD】修改仓库\2.导出的MOD\TEST-R2")
ROOT = Path(__file__).resolve().parents[1]
DLL = ROOT / "bin" / "Release" / "netstandard2.1" / f"{NAME}.dll"
FILES = [f"{NAME}.dll", "manifest.json", "icon.png", "README.md", "CHANGELOG.md", "THIRD_PARTY_NOTICES.md"]


def sha(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def game_running() -> bool:
    try:
        out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq DSPGAME.exe"], capture_output=True, timeout=20).stdout
        return b"dspgame.exe" in out.lower()
    except Exception:
        return False


def build_dist() -> Path:
    if not DLL.is_file():
        raise SystemExit(f"missing build output: {DLL}")
    manifest = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8-sig"))
    if manifest.get("version_number") != VERSION:
        raise SystemExit("manifest version mismatch")

    stage = ROOT / "tools" / "dist-pkg"
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir(parents=True)
    for f in FILES:
        src = DLL if f == f"{NAME}.dll" else ROOT / f
        if not src.is_file():
            raise SystemExit(f"missing package file: {src}")
        shutil.copyfile(src, stage / f)
    if sha((stage / FILES[0]).read_bytes()) != sha(DLL.read_bytes()):
        raise SystemExit("staged DLL differs from build output")

    DIST.mkdir(parents=True, exist_ok=True)
    zip_path = DIST / f"{PKG}.zip"
    if zip_path.exists():
        zip_path.unlink()
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        for f in FILES:
            z.write(stage / f, f)
    return zip_path


def install_files() -> tuple[Path, Path]:
    if game_running():
        raise SystemExit("DSPGAME is running; refusing to replace plugin files")
    stage = ROOT / "tools" / "dist-pkg"
    cache = R2 / "cache" / PKG_DIR / VERSION
    profile_plugin = PROFILE / "BepInEx" / "plugins" / PKG_DIR
    for dst in (cache, profile_plugin):
        if dst.exists():
            shutil.rmtree(dst)
        shutil.copytree(stage, dst)
    return cache, profile_plugin


def verify(zip_path: Path, cache: Path, profile_plugin: Path) -> dict:
    report = {"package": PKG, "zip": str(zip_path), "files": {}, "time": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())}
    ok = True
    with zipfile.ZipFile(zip_path) as z:
        for f in FILES:
            h = sha(z.read(f))
            a = sha((cache / f).read_bytes())
            b = sha((profile_plugin / f).read_bytes())
            match = h == a == b
            report["files"][f] = {"zip": h, "cache": a, "profile": b, "match": match}
            ok &= match
    report["dll_sha256"] = sha((cache / FILES[0]).read_bytes())
    report["zip_sha256"] = sha(zip_path.read_bytes())
    report["match"] = ok
    out = DIST / f"sync-{PKG}-report.json"
    out.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    return report


def main() -> int:
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument("--package-only", action="store_true", help="only rebuild dist zip from the current build")
    args = ap.parse_args()
    zip_path = build_dist()
    if args.package_only:
        print(f"package-only: zip={zip_path} sha256={sha(zip_path.read_bytes())[:16]}")
        return 0
    if game_running():
        raise SystemExit("DSPGAME is running; refusing to replace plugin files")
    cache, profile_plugin = install_files()
    r = verify(zip_path, cache, profile_plugin)
    print(f"zip sha256={r['zip_sha256']}")
    print(f"dll sha256={r['dll_sha256']}")
    print("FILES-ONLY SYNC " + ("MATCH" if r["match"] else "MISMATCH"))
    return 0 if r["match"] else 1


if __name__ == "__main__":
    sys.exit(main())
