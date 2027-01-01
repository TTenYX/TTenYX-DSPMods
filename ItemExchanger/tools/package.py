"""Build the Thunderstore-shaped local package for ItemExchanger."""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"


def queue_auto_deploy() -> None:
    """Attach deployment to an exit watcher so closing the game deploys it."""
    if "--no-auto-deploy" in sys.argv:
        print("auto-deploy disabled by --no-auto-deploy")
        return
    watcher = ROOT / "tools" / "auto_deploy_after_exit.py"
    env = os.environ.copy()
    env.setdefault("PYTHONUTF8", "1")
    kwargs = {}
    if os.name == "nt":
        kwargs["creationflags"] = (
            getattr(subprocess, "DETACHED_PROCESS", 0)
            | getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0)
            | getattr(subprocess, "CREATE_NO_WINDOW", 0)
        )
    launcher = sys.executable
    if os.name == "nt":
        pythonw = Path(sys.executable).with_name("pythonw.exe")
        if pythonw.is_file():
            launcher = str(pythonw)
    proc = subprocess.Popen(
        [launcher, str(watcher), "--profile", "TEST"],
        cwd=str(ROOT), env=env, stdin=subprocess.DEVNULL,
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
        close_fds=True, **kwargs,
    )
    print(f"auto-deploy watcher queued pid={proc.pid} (deploys when DSPGAME/r2modman have exited)")


def main() -> None:
    manifest = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8"))
    version = manifest["version_number"]
    name = f"{manifest['name']}-{version}"
    stage = DIST / name
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir(parents=True)

    sources = {
        ROOT / "bin" / "Release" / "netstandard2.1" / "ItemExchanger.dll": "ItemExchanger.dll",
        ROOT / "manifest.json": "manifest.json",
        ROOT / "icon.png": "icon.png",
        ROOT / "README.md": "README.md",
        ROOT / "README.en.md": "README.en.md",
        ROOT / "CHANGELOG.md": "CHANGELOG.md",
    }
    for src, dst in sources.items():
        if not src.is_file():
            raise SystemExit(f"missing package input: {src}")
        shutil.copy2(src, stage / dst)

    zip_path = DIST / f"{name}.zip"
    candidate = zip_path.with_suffix(f".{os.getpid()}.tmp")
    with zipfile.ZipFile(candidate, "w", zipfile.ZIP_DEFLATED) as zf:
        for file in sorted(stage.iterdir()):
            zf.write(file, file.name)
    with zipfile.ZipFile(candidate) as zf:
        if sorted(zf.namelist()) != sorted(sources.values()) or any(
                zf.read(name) != src.read_bytes() for src, name in sources.items()):
            raise SystemExit("package verification failed")
    os.replace(candidate, zip_path)
    print(zip_path)
    print(stage)
    queue_auto_deploy()


if __name__ == "__main__":
    main()
