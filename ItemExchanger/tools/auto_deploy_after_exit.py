"""Wait for the user to leave the game, then deploy ItemExchanger to R2 TEST.

Normally spawned automatically by tools/package.py after a new full package is
produced. Safe to run more than once: a cross-project workspace lock serializes
all watcher-driven R2 writes, and a watcher exits early when the latest dist
files are already installed in both cache and profile.
"""
from __future__ import annotations

import argparse
import hashlib
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

from deploy_test import DISPLAY as EXPECTED_DISPLAY, PACKAGE

ROOT = Path(__file__).resolve().parents[1]
WORKSPACE = ROOT.parents[1]
TOOLS = ROOT / "tools"
DIST = ROOT / "dist"
APPDATA = Path(r"C:\Users\Administrator\AppData\Roaming")
R2 = APPDATA / "r2modmanPlus-local" / "DysonSphereProgram"
LOG = TOOLS / "auto-deploy.log"
LOCK = WORKSPACE / ".work" / "r2-auto-deploy.lock"


def log(message: str) -> None:
    stamp = time.strftime("%Y-%m-%d %H:%M:%S")
    line = f"[{stamp}] {message}\n"
    LOG.parent.mkdir(parents=True, exist_ok=True)
    with LOG.open("a", encoding="utf-8") as f:
        f.write(line)


def acquire_lock():
    """Blocking cross-process file lock; released automatically on exit too."""
    LOCK.parent.mkdir(parents=True, exist_ok=True)
    f = LOCK.open("a+b")
    if f.tell() == 0:
        f.write(b"\0")
        f.flush()
    try:
        import msvcrt
    except ImportError:
        msvcrt = None
    if msvcrt is None:
        return f
    while True:
        try:
            f.seek(0)
            msvcrt.locking(f.fileno(), msvcrt.LK_NBLCK, 1)
            return f
        except OSError:
            time.sleep(1.0)


def release_lock(f) -> None:
    try:
        import msvcrt
        f.seek(0)
        msvcrt.locking(f.fileno(), msvcrt.LK_UNLCK, 1)
    except (ImportError, OSError):
        pass
    finally:
        f.close()


def processes_running() -> list[str]:
    """Enumerate processes in-process (no child console window flashing)."""
    if os.name != "nt":
        return ["probe-unsupported"]
    try:
        import ctypes
        from ctypes import wintypes

        class PROCESSENTRY32W(ctypes.Structure):
            _fields_ = [
                ("dwSize", wintypes.DWORD), ("cntUsage", wintypes.DWORD),
                ("th32ProcessID", wintypes.DWORD), ("th32DefaultHeapID", ctypes.c_void_p),
                ("th32ModuleID", wintypes.DWORD), ("cntThreads", wintypes.DWORD),
                ("th32ParentProcessID", wintypes.DWORD), ("pcPriClassBase", wintypes.LONG),
                ("dwFlags", wintypes.DWORD), ("szExeFile", wintypes.WCHAR * 260),
            ]

        k = ctypes.WinDLL("kernel32", use_last_error=True)
        k.CreateToolhelp32Snapshot.argtypes = (wintypes.DWORD, wintypes.DWORD)
        k.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
        k.Process32FirstW.argtypes = (wintypes.HANDLE, ctypes.POINTER(PROCESSENTRY32W))
        k.Process32FirstW.restype = wintypes.BOOL
        k.Process32NextW.argtypes = (wintypes.HANDLE, ctypes.POINTER(PROCESSENTRY32W))
        k.Process32NextW.restype = wintypes.BOOL
        k.CloseHandle.argtypes = (wintypes.HANDLE,)
        k.CloseHandle.restype = wintypes.BOOL
        h = k.CreateToolhelp32Snapshot(0x00000002, 0)
        if h == wintypes.HANDLE(-1).value or not h:
            return ["probe-failed"]
        names = set()
        try:
            entry = PROCESSENTRY32W()
            entry.dwSize = ctypes.sizeof(PROCESSENTRY32W)
            ok = k.Process32FirstW(h, ctypes.byref(entry))
            while ok:
                names.add(entry.szExeFile.lower())
                ok = k.Process32NextW(h, ctypes.byref(entry))
        finally:
            k.CloseHandle(h)
        return [name for name in ("dspgame.exe", "r2modman.exe") if name in names]
    except Exception as exc:  # pragma: no cover - defensive on Windows
        log(f"process probe failed: {exc}")
        return ["probe-failed"]


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for block in iter(lambda: f.read(1024 * 1024), b""):
            h.update(block)
    return h.hexdigest()


def stage_files() -> tuple[str, Path, list[Path]]:
    import json
    manifest = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8"))
    version = manifest["version_number"]
    stage = DIST / f"{manifest['name']}-{version}"
    if not stage.is_dir():
        raise FileNotFoundError(f"missing dist stage: {stage}")
    files = sorted(p for p in stage.iterdir() if p.is_file())
    return version, stage, files


def installed_matches(profile: str, files: list[Path]) -> bool:
    profile_dir = R2 / "profiles" / profile / "BepInEx" / "plugins" / PACKAGE
    cache_dir = R2 / "cache" / PACKAGE
    # cache has one subdirectory per installed version; match the newest dist against profile and its cache twin.
    version = None
    try:
        import json
        version = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8"))["version_number"]
    except Exception:
        pass
    cache_version = cache_dir / version if version else None
    if not profile_dir.is_dir() or cache_version is None or not cache_version.is_dir():
        return False
    for src in files:
        for base in (profile_dir, cache_version):
            dst = base / src.name
            if not dst.is_file() or sha256(src) != sha256(dst):
                return False
    return True


def managed_entry_matches(profile: str, version: str) -> bool:
    """True if mods.yml already carries this enabled managed version."""
    mods = R2 / "profiles" / profile / "mods.yml"
    try:
        text = mods.read_text(encoding="utf-8")
    except OSError:
        return False
    for block in text.split("- manifestVersion:")[1:]:
        if f"  name: {PACKAGE}\n" not in block:
            continue
        parts = version.split(".")
        version_ok = (
            f"    major: {parts[0]}\n" in block
            and f"    minor: {parts[1]}\n" in block
            and f"    patch: {parts[2]}\n" in block
        )
        return (version_ok and "  enabled: true\n" in block and "  installMode: managed\n" in block
                and f"  displayName: {EXPECTED_DISPLAY}\n" in block)
    return False


def sync_package_files(profile: str, version: str, files: list[Path]) -> None:
    """Sync package files only; leave mods.yml untouched while R2 is open."""
    targets = (
        R2 / "cache" / PACKAGE / version,
        R2 / "profiles" / profile / "BepInEx" / "plugins" / PACKAGE,
    )
    for target in targets:
        if target.exists():
            shutil.rmtree(target)
        target.mkdir(parents=True)
        for src in files:
            shutil.copy2(src, target / src.name)


def run_deploy(version: str) -> bool:
    kwargs = {}
    if os.name == "nt":
        kwargs["creationflags"] = getattr(subprocess, "CREATE_NO_WINDOW", 0)
    proc = subprocess.run([sys.executable, str(TOOLS / "deploy_test.py")],
                          cwd=str(ROOT), capture_output=True, text=True, encoding="utf-8", errors="replace", **kwargs)
    for line in (proc.stdout + proc.stderr).splitlines():
        if line.strip():
            log("deploy: " + line.strip())
    if proc.returncode != 0:
        log(f"AUTO-DEPLOY FAILED version={version} rc={proc.returncode}")
        return False
    version, _, files = stage_files()
    if not installed_matches(PROFILE, files):
        log(f"AUTO-DEPLOY VERIFY FAILED version={version}")
        return False
    dll = next((p for p in files if p.name.endswith(".dll")), None)
    log(f"AUTO-DEPLOY OK version={version} dll_sha256={sha256(dll) if dll else 'n/a'}")
    return True


PROFILE = "TEST"


def main() -> int:
    global PROFILE
    ap = argparse.ArgumentParser()
    ap.add_argument("--profile", default="TEST")
    ap.add_argument("--poll-seconds", type=float, default=2.0)
    ap.add_argument("--quiet-polls", type=int, default=3)
    ap.add_argument("--timeout-seconds", type=float, default=0, help="0 = wait without a deadline")
    ap.add_argument("--force", action="store_true", help="redeploy even if files already match")
    args = ap.parse_args()
    PROFILE = args.profile
    # Import inside so --help works without project files.
    lock = acquire_lock()
    try:
        version, stage, files = stage_files()
        if not args.force and installed_matches(PROFILE, files) and managed_entry_matches(PROFILE, version):
            log(f"watcher: already installed version={version}; nothing to do")
            return 0
        running = processes_running()
        log(f"watcher: pending version={version}; waiting for DSPGAME exit ({','.join(running) if running else 'idle now'})")
        deadline = time.time() + args.timeout_seconds if args.timeout_seconds > 0 else None
        quiet = 0
        while quiet < max(1, args.quiet_polls):
            running = processes_running()
            # User explicitly wants deployment to fire when the GAME exits.
            # r2modman may stay open; file sync is safe, only metadata changes wait.
            if "dspgame.exe" in running:
                quiet = 0
            else:
                quiet += 1
            if deadline is not None and time.time() >= deadline:
                log(f"watcher: TIMEOUT version={version} still/running_or_not_quiet={running}")
                return 1
            if quiet < max(1, args.quiet_polls):
                time.sleep(args.poll_seconds)
        # Re-read after the idle wait: a rebuild during login/play still deploys the newest zip.
        version, stage, files = stage_files()
        running = processes_running()
        if "r2modman.exe" in running:
            if managed_entry_matches(PROFILE, version):
                log(f"watcher: DSPGAME exited, r2modman still open; syncing package files for current managed entry version={version}")
                try:
                    sync_package_files(PROFILE, version, files)
                    if not installed_matches(PROFILE, files):
                        raise RuntimeError("file hash verification failed")
                    dll = next((p for p in files if p.name.endswith(".dll")), None)
                    log(f"AUTO-DEPLOY OK version={version} mode=files-r2-open dll_sha256={sha256(dll) if dll else 'n/a'}")
                    return 0
                except Exception as exc:
                    log(f"AUTO-DEPLOY FAILED version={version} mode=files-r2-open reason={type(exc).__name__}: {exc}")
                    return 1
            # New module/version metadata cannot be safely written while R2 is open:
            # still leave the package files current, then finish metadata on exit.
            try:
                sync_package_files(PROFILE, version, files)
                log(f"watcher: version={version} files synced; mods.yml metadata update needs r2modman exit")
            except Exception as exc:
                log(f"watcher: early file sync failed: {type(exc).__name__}: {exc}")
            while "r2modman.exe" in processes_running():
                if deadline is not None and time.time() >= deadline:
                    log(f"watcher: TIMEOUT waiting for r2modman exit to update metadata version={version}")
                    return 1
                time.sleep(args.poll_seconds)
        log(f"watcher: DSPGAME idle; deploying version={version}")
        return 0 if run_deploy(version) else 1
    except Exception as exc:
        log(f"watcher: ERROR {type(exc).__name__}: {exc}")
        return 2
    finally:
        release_lock(lock)


if __name__ == "__main__":
    raise SystemExit(main())
