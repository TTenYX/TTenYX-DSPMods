# -*- coding: utf-8 -*-
"""Silent exit-waiter for BlueprintPlus (TEST profile).

Launched via pythonw.exe after a build so that, the moment DSPGAME exits, the new
package is synced into r2modman's cache + TEST profile and hash-verified — no need
for the user to come back and say "closed".

Rules honoured (2026-12-24):
  * no console/window: polling uses in-process Win32 APIs only (no tasklist/PowerShell children)
  * target version is read from manifest.json; the enabled managed entry for that version
    must already exist in the TEST profile
  * waits for DSPGAME without closing it; asks r2modman to close before writing
  * workspace lock serializes with other MOD watchers
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import subprocess
import sys
import time
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / "tools"
WORKSPACE = ROOT.parents[1]
DIST = Path(r"K:\戴森球计划\【MOD】修改仓库\2.导出的MOD\TEST-R2")
R2 = Path(os.environ["APPDATA"]) / "r2modmanPlus-local" / "DysonSphereProgram"
LOG = TOOLS / "auto-deploy.log"
LOCK = WORKSPACE / ".work" / "r2-auto-deploy.lock"
PKG = "TTenYX-BlueprintPlus"
PKG_DIR = "TTenYX-BlueprintPlus"
VERSION = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8-sig"))["version_number"]
FILES = ["BlueprintPlus.dll", "manifest.json", "icon.png", "README.md", "CHANGELOG.md", "THIRD_PARTY_NOTICES.md"]


def log(msg: str) -> None:
    line = f"[{time.strftime('%Y-%m-%d %H:%M:%S')}] {msg}\n"
    try:
        LOG.parent.mkdir(parents=True, exist_ok=True)
        with LOG.open("a", encoding="utf-8") as f:
            f.write(line)
    except OSError:
        pass


def sha(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def processes_running() -> list[str]:
    """In-process Toolhelp32 snapshot (no child console windows)."""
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
            e = PROCESSENTRY32W()
            e.dwSize = ctypes.sizeof(PROCESSENTRY32W)
            ok = k.Process32FirstW(h, ctypes.byref(e))
            while ok:
                names.add(e.szExeFile.lower())
                ok = k.Process32NextW(h, ctypes.byref(e))
        finally:
            k.CloseHandle(h)
        return [n for n in ("dspgame.exe", "r2modman.exe", "r2modmanplus.exe") if n in names]
    except Exception as exc:
        log(f"process probe failed: {exc}")
        return ["probe-failed"]


def acquire_lock():
    LOCK.parent.mkdir(parents=True, exist_ok=True)
    f = LOCK.open("a+b")
    if f.tell() == 0:
        f.write(b"\0")
        f.flush()
    try:
        import msvcrt
    except ImportError:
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
    except Exception:
        pass
    finally:
        f.close()


def dist_files() -> list[Path]:
    zip_path = DIST / f"{PKG}-{VERSION}.zip"
    if not zip_path.is_file():
        raise FileNotFoundError(f"missing dist zip: {zip_path}")
    with zipfile.ZipFile(zip_path) as z:
        return [zip_path] + [Path(n) for n in z.namelist()]


def installed_matches() -> bool:
    """dist zip/cache/profile identical for every packaged file."""
    report = DIST / f"sync-{PKG}-{VERSION}-report.json"
    zip_path = DIST / f"{PKG}-{VERSION}.zip"
    if not zip_path.is_file():
        return False
    try:
        with zipfile.ZipFile(zip_path) as z:
            names = z.namelist()
            cache = R2 / "cache" / PKG_DIR / VERSION
            prof = R2 / "profiles" / "TEST" / "BepInEx" / "plugins" / PKG_DIR
            for n in names:
                blob = z.read(n)
                if not (cache / n).is_file() or sha(blob) != sha((cache / n).read_bytes()):
                    return False
                if not (prof / n).is_file() or sha(blob) != sha((prof / n).read_bytes()):
                    return False
        return True
    except Exception:
        return False


def managed_entry_enabled() -> bool:
    try:
        text = (R2 / "profiles" / "TEST" / "mods.yml").read_text(encoding="utf-8")
    except OSError:
        return False
    for block in text.split("- manifestVersion:")[1:]:
        if f"  name: {PKG_DIR}\n" not in block:
            continue
        major, minor, patch = (int(part) for part in VERSION.split("."))
        version_matches = all(token in block for token in (
            f"    major: {major}\n", f"    minor: {minor}\n", f"    patch: {patch}\n"))
        return version_matches and "  enabled: true\n" in block and "  installMode: managed\n" in block
    return False


def sync_files() -> bool:
    kwargs = {}
    if os.name == "nt":
        kwargs["creationflags"] = getattr(subprocess, "CREATE_NO_WINDOW", 0)
    env = os.environ.copy()
    env["PYTHONUTF8"] = "1"
    proc = subprocess.run([sys.executable, "-X", "utf8", "-B", str(TOOLS / "sync_dist_r2.py")],
                          cwd=str(ROOT), env=env, capture_output=True, text=True, encoding="utf-8", errors="replace", **kwargs)
    for line in (proc.stdout + proc.stderr).splitlines():
        if line.strip():
            log("sync: " + line.strip())
    return proc.returncode == 0


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--poll-seconds", type=float, default=2.0)
    ap.add_argument("--quiet-polls", type=int, default=3)
    ap.add_argument("--timeout-seconds", type=float, default=0.0)
    args = ap.parse_args()
    try:
        if installed_matches() and managed_entry_enabled():
            log("watcher: already installed; nothing to do")
            return 0
        running = processes_running()
        log(f"watcher: pending {VERSION}; waiting for DSPGAME exit ({','.join(running) if running else 'idle now'})")
        deadline = time.time() + args.timeout_seconds if args.timeout_seconds > 0 else None
        quiet = 0
        asked_r2 = set()
        while quiet < max(1, args.quiet_polls):
            running = processes_running()
            if not running:
                quiet += 1
            else:
                quiet = 0
                if "dspgame.exe" not in running:
                    for name in ("r2modman.exe", "r2modmanplus.exe"):
                        if name in running and name not in asked_r2:
                            asked_r2.add(name)
                            # One graceful request; do not force-kill or open a console.
                            done = subprocess.run(["taskkill", "/IM", name], capture_output=True,
                                                  creationflags=subprocess.CREATE_NO_WINDOW, timeout=15)
                            log(f"watcher: requested {name} close, rc={done.returncode}")
            if deadline is not None and time.time() >= deadline:
                log("watcher: TIMEOUT waiting for DSPGAME exit")
                return 1
            if quiet < max(1, args.quiet_polls):
                time.sleep(args.poll_seconds)
        lock = acquire_lock()
        try:
            if installed_matches() and managed_entry_enabled():
                log("watcher: already installed after wait; nothing to do")
                return 0
            running = processes_running()
            if running:
                log(f"watcher: write window changed under lock; refused ({','.join(running)})")
                return 1
            log("watcher: DSPGAME and r2modman are closed; syncing files")
            if not sync_files():
                log("AUTO-DEPLOY FAILED (sync_dist_r2)")
                return 1
            ok = installed_matches()
            log(f"watcher: verify files_match={ok} managed_enabled={managed_entry_enabled()}")
            log("AUTO-DEPLOY OK version=" + VERSION if ok else "AUTO-DEPLOY VERIFY FAILED")
            return 0 if ok else 1
        finally:
            release_lock(lock)
    except Exception as exc:
        log(f"watcher: ERROR {type(exc).__name__}: {exc}")
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
