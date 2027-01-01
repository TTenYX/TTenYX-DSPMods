# -*- coding: utf-8 -*-
"""Wait for a quiet TEST/TEST2 slot before launching a game probe.

Slot-aware rewrite (2027-01-02): busy checks and claims are scoped to one slot
via ``9.准则与参考/dsp-tools/slot_broker.py``.  Default slot stays TEST so
existing callers keep working; set ``--slot TEST2`` or env ``DSP_SLOT`` to use
the second slot.  Only the same slot (plus foreign/isolated DSPGAME instances,
foreign leases and legacy unslotted runners) blocks the wait.

Detected "busy" conditions for the chosen slot (any one):
  * DSPGAME running on this slot, another profile sharing its docs root, or a
    foreign/isolated DSPGAME (global exclusive)
  * another owner's live lease in %LOCALAPPDATA%\\DSP-SlotBus\\lease-<slot>.json
  * probe/smoke/selftest plugin folders in this slot's plugins (except ours)
  * a python/pwsh runner process (run_ui_probe / run-test-profile / smoke /
    selftest) that targets this slot or has no --slot marker (legacy)
  * this slot's BepInEx/LogOutput.log was written less than --quiet seconds ago

Usage:
  python -X utf8 -B BlueprintPlus/tools/wait_test_slot.py [--slot TEST|TEST2]            # wait, claim, exit 0
  python -X utf8 -B BlueprintPlus/tools/wait_test_slot.py --check [--slot TEST2]        # 0 free / 1 busy
  python -X utf8 -B BlueprintPlus/tools/wait_test_slot.py --release [--slot TEST2]      # drop our lease
"""
from __future__ import annotations

import argparse
import os
import re
import subprocess
import sys
import time
from pathlib import Path

OWN = "blueprintplus"
RUNNER_HINTS = ("run_ui_probe", "run-test-profile", "run_test_profile", "smoke", "selftest")
IGNORE_PROBE_PLUGINS = ("BlueprintPlusProbe",)
SLOT_RUNNER_RE = re.compile(r"(?:--slot[ =]+|dsp_slot\s*=\s*)(TEST2?)\b", re.I)
CREATE_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)


def _find_dsp_tools() -> Path:
    cands: list[Path] = []
    if os.environ.get("DSP_TOOLS_DIR"):
        cands.append(Path(os.environ["DSP_TOOLS_DIR"]))
    here = Path(__file__).resolve()
    for parent in here.parents[:10]:
        cands.append(parent / "9.准则与参考" / "dsp-tools")
        cands.append(parent / "dsp-tools")
    cands.append(Path(r"K:\戴森球计划\【MOD】修改仓库\9.准则与参考\dsp-tools"))
    for cand in cands:
        if (cand / "slot_broker.py").is_file():
            return cand
    raise SystemExit("slot_broker.py not found; set DSP_TOOLS_DIR to dsp-tools")


sys.path.insert(0, str(_find_dsp_tools()))
import slot_broker as broker  # noqa: E402


def resolve_slot(arg_slot: str | None) -> str:
    slot = (arg_slot or os.environ.get("DSP_SLOT") or "TEST").strip().upper()
    if slot not in broker.SLOT_NAMES:
        raise SystemExit(f"unknown slot {slot!r}; expected TEST or TEST2")
    return slot


def _runner_busy(slot: str) -> list[str]:
    power = ("Get-CimInstance Win32_Process | Where-Object { $_.Name -match 'python|pwsh|powershell' } "
             "| ForEach-Object { $_.ProcessId.ToString() + '|' + $_.CommandLine }")
    try:
        out = subprocess.run(["powershell", "-NoProfile", "-NonInteractive", "-Command", power],
                             capture_output=True, timeout=30,
                             creationflags=CREATE_NO_WINDOW).stdout or b""
    except Exception:
        return []
    text = out.decode("utf-8", "replace")
    hits: list[str] = []
    me = os.getpid()
    for line in text.splitlines():
        if "|" not in line:
            continue
        pid_s, cmd = line.split("|", 1)
        try:
            if int(pid_s) == me:
                continue
        except ValueError:
            continue
        low = cmd.lower()
        if not any(h in low for h in RUNNER_HINTS) or "wait_test_slot" in low:
            continue
        m = SLOT_RUNNER_RE.search(cmd)
        if m and m.group(1).upper() != slot:
            continue  # runner explicitly belongs to the other slot
        hits.append(f"{pid_s}:{cmd[:90]}")
    return hits


def _busy(slot: str, quiet: float, env: dict[str, str] | None = None) -> list[str]:
    st = broker.status(env=env, owner=OWN, ignore_probe_plugins=IGNORE_PROBE_PLUGINS)
    reasons = list(st["slots"][slot]["busyReasons"])
    procs = _runner_busy(slot)
    if procs:
        reasons.append("other test procs: " + " ; ".join(procs[:3]))
    log = broker.slot_profile_dir(slot, env) / "BepInEx" / "LogOutput.log"
    try:
        age = time.time() - log.stat().st_mtime
        if age < quiet:
            reasons.append(f"LogOutput active {age:.0f}s ago")
    except OSError:
        pass
    return reasons


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default=None)
    ap.add_argument("--poll", type=float, default=5.0)
    ap.add_argument("--quiet", type=float, default=30.0)
    ap.add_argument("--timeout", type=float, default=1200.0)
    ap.add_argument("--claim-ttl", type=float, default=600.0)
    ap.add_argument("--release", action="store_true")
    ap.add_argument("--check", action="store_true",
                    help="just report whether the slot is currently free (exit 0 free / 1 busy); no waiting, no claim")
    args = ap.parse_args()
    slot = resolve_slot(args.slot)

    if args.release:
        res = broker.release(OWN, slot=slot)
        if res["released"]:
            print(f"claim released: {slot}")
        elif res["skipped"]:
            print(f"claim not released: {res['skipped']}")
        else:
            print("no claim to release")
        return 0

    if args.check:
        reasons = _busy(slot, args.quiet)
        print("FREE" if not reasons else f"BUSY[{slot}]: " + "; ".join(reasons))
        return 0 if not reasons else 1

    start = time.time()
    quiet_since = None
    while True:
        reasons = _busy(slot, args.quiet)
        if not reasons:
            if quiet_since is None:
                quiet_since = time.time()
            if time.time() - quiet_since >= min(args.quiet, 8.0):
                lease = broker.write_lease(slot, OWN, ttl=args.claim_ttl)
                print(f"slot {slot} acquired after {time.time() - start:.0f}s "
                      f"(quiet >= {min(args.quiet, 8.0):.0f}s, lease until "
                      f"{time.strftime('%H:%M:%S', time.localtime(lease['expiresAt']))})")
                return 0
        else:
            quiet_since = None
            print(time.strftime("%H:%M:%S"), f"wait[{slot}]:", "; ".join(reasons), flush=True)
        if time.time() - start > args.timeout:
            print(f"TIMEOUT waiting for a quiet {slot} slot")
            broker.release(OWN, slot=slot)
            return 2
        time.sleep(args.poll)


if __name__ == "__main__":
    sys.exit(main())
