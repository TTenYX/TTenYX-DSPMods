# -*- coding: utf-8 -*-
"""Silent one-shot finalizer for the BpFieldDragSort -> BlueprintPlus merge (TEST profile).

Waits until BOTH DSPGAME.exe and r2modman.exe are gone (r2modman would rewrite mods.yml
on exit; DSPGAME locks plugin files), then:
  1. disables TTenYX-BpFieldDragSort in profiles/TEST/mods.yml (enabled: false),
  2. renames its profile plugin DLLs to *.dll.old so BepInEx no longer loads it,
  3. re-syncs / hash-verifies the BlueprintPlus package through the existing
     auto_deploy_after_exit helpers (serialized by the same r2-auto-deploy lock).

Run silently:  pythonw.exe disable_bfds_when_idle.py
Log:           BlueprintPlus/tools/bfds-merge-finalize.log
"""
from __future__ import annotations

import os
import shutil
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / "tools"
sys.path.insert(0, str(TOOLS))
import auto_deploy_after_exit as ad  # noqa: E402

LOG = TOOLS / "bfds-merge-finalize.log"
BACKUP = TOOLS / "_test_env_backup"
PROFILE = ad.R2 / "profiles" / "TEST"
MODS = PROFILE / "mods.yml"
BFDS_DIR = PROFILE / "BepInEx" / "plugins" / "TTenYX-BpFieldDragSort"
BFDS_NAME = "TTenYX-BpFieldDragSort"


def log(msg: str) -> None:
    line = f"[{time.strftime('%Y-%m-%d %H:%M:%S')}] {msg}\n"
    try:
        LOG.parent.mkdir(parents=True, exist_ok=True)
        with LOG.open("a", encoding="utf-8") as f:
            f.write(line)
    except OSError:
        pass


def disable_in_mods(text: str) -> tuple[str, bool]:
    """Set enabled: false only inside the TTenYX-BpFieldDragSort manifest block."""
    lines = text.split("\n")
    blocks = []  # (start, end) line indices of each '- manifestVersion:' block
    starts = [i for i, ln in enumerate(lines) if ln.startswith("- manifestVersion:")]
    for k, s in enumerate(starts):
        blocks.append((s, starts[k + 1] if k + 1 < len(starts) else len(lines)))
    for s, e in blocks:
        if any(lines[i].strip() == f"name: {BFDS_NAME}" for i in range(s, e)):
            for i in range(s, e):
                if lines[i].strip() in ("enabled: true", "enabled: false"):
                    was = lines[i].strip()
                    lines[i] = "  enabled: false"
                    return "\n".join(lines), was != "enabled: false"
            raise RuntimeError("BFDS block has no enabled line")
    raise RuntimeError("BFDS block not found in mods.yml")


def rename_dlls() -> list[str]:
    renamed = []
    if not BFDS_DIR.is_dir():
        return renamed
    for p in sorted(BFDS_DIR.iterdir()):
        if p.is_file() and p.suffix.lower() == ".dll" and not p.name.lower().endswith(".old"):
            target = p.with_name(p.name + ".old")
            if target.exists():
                target.unlink()
            os.replace(p, target)
            renamed.append(p.name + " -> " + target.name)
    return renamed


def main() -> int:
    log("watcher started: waiting for DSPGAME + r2modman to be closed")
    quiet = 0
    while quiet < 3:
        running = ad.processes_running()
        if running:
            quiet = 0
        else:
            quiet += 1
        if quiet < 3:
            time.sleep(2.0)
    lock = ad.acquire_lock()
    try:
        log("both idle; editing TEST profile")
        text = MODS.read_text(encoding="utf-8")
        new_text, changed = disable_in_mods(text)
        if changed:
            BACKUP.mkdir(parents=True, exist_ok=True)
            bak = BACKUP / "mods.yml.before-bfds-disable"
            if not bak.exists():
                shutil.copyfile(MODS, bak)
                log(f"backup written: {bak}")
            tmp = MODS.with_name("mods.yml.bfdsmerge.tmp")
            tmp.write_text(new_text, encoding="utf-8")
            os.replace(tmp, MODS)
            log("mods.yml: TTenYX-BpFieldDragSort enabled -> false")
        else:
            log("mods.yml: TTenYX-BpFieldDragSort already disabled")
        renamed = rename_dlls()
        log("BFDS plugin files renamed: " + (", ".join(renamed) if renamed else "(none)"))

        # verify state
        cur = MODS.read_text(encoding="utf-8")
        ok_flag = False
        for block in cur.split("- manifestVersion:")[1:]:
            if f"  name: {BFDS_NAME}\n" in block:
                ok_flag = "  enabled: false\n" in block
        dll_left = [p.name for p in BFDS_DIR.glob("*.dll")] if BFDS_DIR.is_dir() else []
        log(f"verify: bfds_enabled_false={ok_flag} remaining_live_dlls={dll_left}")

        # make sure the merged BlueprintPlus package is in cache/profile (same lock as auto_deploy)
        if not ad.installed_matches():
            ad.log("bfds-finalizer: syncing BlueprintPlus files")
            ad.sync_files()
        pages = ad.installed_matches() and ad.managed_entry_enabled()
        log(f"verify: bto_installed_matches={ad.installed_matches()} bto_managed_enabled={ad.managed_entry_enabled()}")
        log("FINALIZE OK" if (ok_flag and not dll_left and pages) else "FINALIZE INCOMPLETE")
        return 0 if (ok_flag and not dll_left and pages) else 1
    except Exception as exc:  # noqa: BLE001
        log(f"FINALIZE ERROR {type(exc).__name__}: {exc}")
        return 2
    finally:
        ad.release_lock(lock)


if __name__ == "__main__":
    raise SystemExit(main())
