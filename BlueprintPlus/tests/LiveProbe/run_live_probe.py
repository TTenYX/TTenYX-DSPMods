"""Run the TEST live probe on a new disposable sandbox; optionally replay a blueprint file."""

import argparse
import ctypes
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import time

ROOT = Path(__file__).resolve().parents[2]
BUILD = ROOT / "tests" / "LiveProbe" / "bin" / "Release" / "netstandard2.1"
PROFILE = Path(os.environ["APPDATA"]) / "r2modmanPlus-local" / "DysonSphereProgram" / "profiles" / "TEST"
PLUGINS = PROFILE / "BepInEx" / "plugins"
DST = PLUGINS / "BlueprintPlusLiveProbe"
GAME = Path(r"D:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program")
EXE = GAME / "DSPGAME.exe"
PRELOADER = PROFILE / "BepInEx" / "core" / "BepInEx.Preloader.dll"
LOG = PROFILE / "BepInEx" / "LogOutput.log"
CONFIG = PROFILE / "BepInEx" / "config" / "TTenYX.DSP.BlueprintPlus.cfg"
OUT = ROOT / "tests" / "LiveProbe" / "out"


def running():
    out = subprocess.check_output(["tasklist", "/FI", "IMAGENAME eq DSPGAME.exe", "/FO", "CSV", "/NH"],
                                  creationflags=subprocess.CREATE_NO_WINDOW, timeout=15)
    return b"dspgame.exe" in out.lower()


@contextmanager
def claim_slot():
    slots = PROFILE / "_test_slots"
    slots.mkdir(exist_ok=True)
    claim = slots / "blueprintplus-liveprobe.json"
    with claim.open("x", encoding="utf-8") as handle:
        json.dump({"owner": "blueprintplus-liveprobe", "pid": os.getpid()}, handle)
    try:
        if any(p != claim and time.time() - p.stat().st_mtime <= 600 for p in slots.glob("*.json")):
            raise ValueError("another agent holds a TEST slot")
        if running() or DST.exists():
            raise ValueError("DSPGAME already running or probe directory belongs to another run")
        yield
    finally:
        claim.unlink()


def save_dir():
    path_file = GAME / "Configs" / "path.txt"
    override = path_file.read_text(encoding="utf-8-sig").strip() if path_file.is_file() else ""
    if not override:
        buffer = ctypes.create_unicode_buffer(260)
        # GameConfig.systemDocumentFolder takes the actual Windows Documents folder.
        if ctypes.windll.shell32.SHGetFolderPathW(None, 5, None, 0, buffer) != 0:
            raise ValueError("Windows Documents folder could not be resolved")
        override = buffer.value
    return (GAME / Path(override) / "Dyson Sphere Program" / "Save").resolve(strict=True)


def effective_save_dir(root, subfolder):
    if subfolder is None:
        # SaveTheWindows changes GameConfig.gameSaveFolder even for new games.
        cfg = CONFIG.with_name("starfi5h.plugin.SaveTheWindows.cfg")
        options = {}
        if cfg.is_file():
            for line in cfg.read_text(encoding="utf-8-sig").splitlines():
                key, sep, value = line.partition("=")  # an empty Save Subfolder is the default save root
                if sep and key.strip() in ("Save Subfolder", "Enable Save Subfolder"):
                    options[key.strip()] = value.strip()
        subfolder = options.get("Save Subfolder", "") if options.get("Enable Save Subfolder", "").lower() == "true" else ""
    active = (root / subfolder).resolve(strict=True)
    if not active.is_dir() or not active.is_relative_to(root):
        raise ValueError("effective save directory must be in the inventoried save tree")
    return active


def sha(path):
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(4 * 1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def snapshot_saves(save_root, active_save):
    # The player library can be hundreds of GB. Fingerprint the full recursive
    # path/size/time inventory and hash automatic/last-exit files in the root and active directory.
    # Keep only both aggregate fingerprints; no save names/contents in the report.
    metadata, automatic = hashlib.sha256(), hashlib.sha256()
    count = auto_count = 0
    for p in sorted(save_root.rglob("*")):
        if not p.is_file():
            continue
        st = p.stat()
        name = p.relative_to(save_root).as_posix()
        metadata.update(json.dumps((name, st.st_size, st.st_mtime_ns, st.st_ctime_ns)).encode("utf-8"))
        count += 1
        if p.parent in (save_root, active_save) and p.name.lower().startswith(("_autolast_", "_autosave", "_lastexit_")):
            automatic.update(json.dumps((name, sha(p))).encode("utf-8"))
            auto_count += 1
    return {"files": count, "inventory_sha256": metadata.hexdigest(),
            "auto_files": auto_count, "auto_sha256": automatic.hexdigest()}


def config_state():
    if not CONFIG.is_file():
        return {"exists": False, "sha256": None, "decoration_true": False}
    data = CONFIG.read_bytes()
    lines = data.decode("utf-8-sig", errors="replace").splitlines()
    return {"exists": True, "sha256": hashlib.sha256(data).hexdigest(),
            "decoration_true": any(line.strip() == "DecorationBlueprint = true" for line in lines)}


def write_json(path, content):
    path.write_text(json.dumps(content, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def run(replay, subfolder):
    deploy_dll = PLUGINS / "TTenYX-BlueprintPlus" / "BlueprintPlus.dll"
    probe = BUILD / "BlueprintPlus.LiveProbe.dll"
    pdb = probe.with_suffix(".pdb")
    for file in (EXE, PRELOADER, deploy_dll, probe, pdb):
        if not file.is_file():
            raise ValueError(f"missing required file: {file}")
    cfg_before = config_state()
    if not cfg_before["decoration_true"]:
        raise ValueError("TEST DecorationBlueprint must already be enabled")
    fixtures = {}
    root = ROOT.parent.parent / "7.蓝图Blueprints"
    for label, pattern in (("belt", "0.375高传送带.txt"), ("pole", "半格偏移电线杆.txt")):
        source = next(iter(sorted(root.rglob(pattern))), None)
        if source is None:
            raise ValueError("missing live fixture blueprint " + pattern)
        fixtures[f"sample-{label}.txt"] = source
    replay_data = replay.read_bytes() if replay else None
    if replay is not None and (replay.suffix.lower() != ".txt" or not replay_data.startswith(b"BLUEPRINT:")):
        raise ValueError("--replay-blueprint must be a BLUEPRINT text file")

    save_root = save_dir()
    active_save = effective_save_dir(save_root, subfolder)
    before = snapshot_saves(save_root, active_save)
    if running():
        raise ValueError("DSPGAME started while preparing the probe")
    stamp = time.strftime("%Y%m%d-%H%M%S")
    out = OUT / stamp
    out.mkdir(parents=True, exist_ok=False)
    print("out:", out, flush=True)
    write_json(out / "saves-before.json", before)
    info = {"stamp": stamp, "out": str(out), "probe_dir": str(DST), "save_root": str(active_save),
            "save_inventory_root": str(save_root),
            "dll_sha256": sha(deploy_dll), "probe_sha256": sha(probe),
            "replay": {"file": replay.name, "sha256": hashlib.sha256(replay_data).hexdigest()} if replay else None}

    proc = None
    DST.mkdir()  # do not overwrite or delete someone else's probe
    start = time.monotonic()
    try:
        shutil.copyfile(probe, DST / probe.name)
        shutil.copyfile(pdb, DST / pdb.name)
        if sha(DST / probe.name) != info["probe_sha256"]:
            raise ValueError("temporary probe copy does not match the build")
        for label, source in fixtures.items():
            shutil.copyfile(source, DST / label)
        if replay_data is not None:
            (DST / "sample-replay.txt").write_bytes(replay_data)
        (DST / "expected-save-root.txt").write_text(str(active_save), encoding="utf-8")
        if running():
            raise ValueError("DSPGAME started before the probe could launch")
        proc = subprocess.Popen([str(EXE), "--doorstop-enable", "true", "--doorstop-target", str(PRELOADER),
                                 "-logFile", str(out / "Player.log")], cwd=str(GAME),
                                creationflags=subprocess.CREATE_NEW_PROCESS_GROUP)
        info["pid"] = proc.pid
        print("started PID", proc.pid, flush=True)
        done = DST / "probe-done.txt"
        deadline = start + 260
        while time.monotonic() < deadline and proc.poll() is None and not done.is_file():
            time.sleep(1)
        if proc.poll() is None:
            try:
                proc.wait(timeout=25)
            except subprocess.TimeoutExpired:
                pass
        info["exited_naturally"] = proc.poll() is not None
    finally:
        if proc is not None:
            if proc.poll() is None:
                print("probe still running; stopping only own PID", proc.pid, flush=True)
                proc.terminate()
                proc.wait(timeout=10)
            info["exit_code"] = proc.returncode
        if proc is not None:
            for name in ("liveprobe.log", "probe-done.txt", "batch-settings-window.png", "batch-settings-choices.png"):
                f = DST / name
                if f.is_file():
                    shutil.copyfile(f, out / name)
            if LOG.is_file():
                shutil.copyfile(LOG, out / "LogOutput.log")
        if (DST / probe.name).exists() and sha(DST / probe.name) != info["probe_sha256"]:
            raise ValueError("probe DLL changed on disk; leaving its directory untouched")
        shutil.rmtree(DST)

    after = snapshot_saves(save_root, active_save)
    cfg_after = config_state()
    write_json(out / "saves-after.json", after)
    report = out / "liveprobe.log"
    lines = report.read_text(encoding="utf-8", errors="replace").splitlines() if report.is_file() else []
    summaries = [line.split("PROBE_SUMMARY", 1)[-1].strip() for line in lines if "PROBE_SUMMARY" in line]
    summary = summaries[-1] if summaries else "missing"
    expected = "pass=145 fail=0" if replay else "pass=137 fail=0"
    done_path = out / "probe-done.txt"
    done_ok = done_path.is_file() and done_path.read_text(encoding="utf-8").strip() == expected
    unchanged = replay is None or (replay.is_file() and sha(replay) == info["replay"]["sha256"])
    info.update({"elapsed_sec": round(time.monotonic() - start, 1), "saves_unchanged": before == after,
                 "probe_remaining": DST.exists(), "probe_summary": summary, "expected_summary": expected,
                 "config_before": cfg_before, "config_after": cfg_after, "replay_unchanged": unchanged})
    write_json(out / "run-info.json", info)
    print(json.dumps(info, ensure_ascii=False, indent=2))
    print("--- liveprobe tail ---")
    print("\n".join(lines[-30:]))
    accepted = (summary == expected and done_ok and info["exited_naturally"] and info["exit_code"] == 0
                and info["saves_unchanged"] and cfg_before == cfg_after and unchanged and not DST.exists())
    if not accepted:
        print("LIVE PROBE NOT ACCEPTED", flush=True)
    return 0 if accepted else 2


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--replay-blueprint", type=Path, help="optional mixed blueprint with railings and foundations")
    parser.add_argument("--save-subfolder", help="override the active TEST save subfolder; empty means game default")
    args = parser.parse_args()
    try:
        with claim_slot():
            return run(args.replay_blueprint, args.save_subfolder)
    except (OSError, subprocess.SubprocessError, ValueError) as e:
        print(f"LIVE PROBE BLOCKED: {e}", flush=True)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
