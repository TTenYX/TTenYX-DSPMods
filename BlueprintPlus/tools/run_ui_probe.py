"""Launch TEST once with the temporary blueprint-inspector probe.

This is a diagnostics tool, not part of the mod package.  It refuses to start when
DSPGAME is already running and only ever closes the process it started.
"""
import hashlib
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PROBE_BUILD = ROOT / "tests" / "Probe" / "bin" / "Release" / "netstandard2.1"
PROFILE = Path(os.environ["APPDATA"]) / "r2modmanPlus-local" / "DysonSphereProgram" / "profiles" / "TEST"
PLUGINS = PROFILE / "BepInEx" / "plugins"
PROBE_DST = PLUGINS / "BlueprintPlusProbe"
GAME = Path(r"D:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program")
EXE = GAME / "DSPGAME.exe"
PRELOADER = PROFILE / "BepInEx" / "core" / "BepInEx.Preloader.dll"
SAVE_DIR = Path.home() / "Documents" / "Dyson Sphere Program" / "Save"
REPORT = PROBE_DST / "probe-report.txt"
LOG = PROBE_DST / "probe.log"
SHOT = PROBE_DST / "probe-inspector.png"


def running() -> bool:
    out = subprocess.check_output(
        ["tasklist", "/FI", "IMAGENAME eq DSPGAME.exe", "/FO", "CSV", "/NH"],
        creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
    )
    return b"dspgame.exe" in out.lower()


def snapshot_saves():
    entries = []
    if not SAVE_DIR.exists():
        return entries
    for p in sorted(SAVE_DIR.rglob("*")):
        if p.is_file():
            st = p.stat()
            h = hashlib.sha256()
            with p.open("rb") as f:
                for chunk in iter(lambda: f.read(4 * 1024 * 1024), b""):
                    h.update(chunk)
            entries.append((str(p.relative_to(SAVE_DIR)), st.st_size, st.st_mtime_ns, h.hexdigest()))
    return entries


def main():
    if not (PROBE_BUILD / "BlueprintPlus.Probe.dll").is_file():
        raise SystemExit("BLOCKED: probe DLL missing; build tests/Probe first")
    if running():
        raise SystemExit("BLOCKED: DSPGAME.exe is already running")
    if not PRELOADER.is_file() or not EXE.is_file():
        raise SystemExit("BLOCKED: game or TEST preloader path missing")

    if PROBE_DST.exists():
        shutil.rmtree(PROBE_DST)
    PROBE_DST.mkdir(parents=True)
    shutil.copyfile(PROBE_BUILD / "BlueprintPlus.Probe.dll", PROBE_DST / "BlueprintPlus.Probe.dll")
    samples = list((ROOT.parent.parent / "7.蓝图Blueprints").rglob("化工厂参数.txt"))
    if samples:
        shutil.copyfile(samples[0], PROBE_DST / "sample-blueprint.txt")
        print("sample blueprint:", samples[0])

    before = snapshot_saves()
    proc = subprocess.Popen(
        [str(EXE), "--doorstop-enable", "true", "--doorstop-target", str(PRELOADER)],
        cwd=str(GAME),
        creationflags=getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0),
    )
    print(f"started PID={proc.pid}; waiting for probe report")

    deadline = time.time() + 260
    got_report = False
    while time.time() < deadline:
        if REPORT.is_file() and REPORT.stat().st_size > 0:
            got_report = True
            break
        if proc.poll() is not None:
            break
        time.sleep(2)

    # Give the probe a moment to capture its screenshot and quit on its own.
    if got_report:
        try:
            proc.wait(timeout=45)
        except subprocess.TimeoutExpired:
            pass
    if proc.poll() is None:
        print("probe process still running; asking its main window to close")
        try:
            proc.terminate()
            proc.wait(timeout=10)
        except Exception:
            print("WARNING: could not stop probe process cleanly, pid=", proc.pid)

    after = snapshot_saves()
    unchanged = before == after
    print(f"report={got_report} save_unchanged={unchanged} exit={proc.poll()}")
    if LOG.is_file():
        print("--- probe.log tail ---")
        print("\n".join(LOG.read_text(encoding="utf-8", errors="replace").splitlines()[-25:]))
    if got_report:
        print(f"report path: {REPORT}")
        print(f"screenshot: {SHOT}")
    if not unchanged:
        changed = set(before).symmetric_difference(set(after))
        print("WARNING: save snapshot changed, entries=", len(changed))
        for item in list(changed)[:8]:
            print("  ", item)
    raise SystemExit(0 if got_report and unchanged else 2)


if __name__ == "__main__":
    main()
