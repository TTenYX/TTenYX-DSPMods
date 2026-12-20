# -*- coding: utf-8 -*-
"""Wait for a quiet TEST-profile test slot before launching a game probe.

Other sessions also launch DSPGAME on the same TEST profile (e.g. FlowTradeMeter's
SmokeTest3), which hijacks the menu/save flow and corrupts both runs. This helper
waits until no one else is testing, then claims the slot for us.

Detected "busy" conditions (any one):
  * DSPGAME.exe is running
  * another probe / smoke / selftest plugin folder sits in TEST plugins
  * a python process runs a game-test runner (run_ui_probe / run-test-profile / smoke / selftest)
  * TEST's BepInEx/LogOutput.log was written less than --quiet seconds ago
  * another live claim file exists in <TEST>/_test_slots/*.json (<= --claim-ttl)

Usage:
  python -X utf8 -B BpToolOpt/tools/wait_test_slot.py            # wait, claim, exit 0 when ours
  python -X utf8 -B BpToolOpt/tools/wait_test_slot.py --release  # drop our claim
"""
from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import time
from pathlib import Path

APP = Path(os.environ["APPDATA"]) / "r2modmanPlus-local" / "DysonSphereProgram"
PROFILE = APP / "profiles" / "TEST"
PLUGINS = PROFILE / "BepInEx" / "plugins"
LOG = PROFILE / "BepInEx" / "LogOutput.log"
CLAIMS = PROFILE / "_test_slots"
OWN = "bptoolopt"
OWN_CLAIM = CLAIMS / (OWN + ".json")
RUNNER_HINTS = ("run_ui_probe", "run-test-profile", "run_test_profile", "smoke", "selftest")
SKIP_PLUGIN_OWN = "BpToolOptProbe"


def _game_running() -> bool:
    try:
        out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq DSPGAME.exe"], capture_output=True, timeout=20).stdout
        return b"dspgame.exe" in out.lower()
    except Exception:
        return False


def _other_test_plugins() -> list[str]:
    if not PLUGINS.is_dir():
        return []
    hits = []
    for p in PLUGINS.iterdir():
        if not p.is_dir() or p.name == SKIP_PLUGIN_OWN:
            continue
        low = p.name.lower()
        if any(k in low for k in ("probe", "smoke", "selftest")):
            hits.append(p.name)
    return hits


def _other_test_procs() -> list[str]:
    try:
        power = ("Get-CimInstance Win32_Process | Where-Object { $_.Name -match 'python|pwsh|powershell' } "
                 "| ForEach-Object { $_.ProcessId.ToString() + '|' + $_.CommandLine }")
        out = subprocess.run(["powershell", "-NoProfile", "-Command", power], capture_output=True, timeout=30).stdout
        text = out.decode("utf-8", "replace")
        hits = []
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
            if any(h in low for h in RUNNER_HINTS) and "wait_test_slot" not in low:
                hits.append(f"{pid_s}:{cmd[:90]}")
        return hits
    except Exception:
        return []


def _other_claims(ttl: float) -> list[str]:
    if not CLAIMS.is_dir():
        return []
    now = time.time()
    hits = []
    for p in CLAIMS.glob("*.json"):
        if p.name == OWN_CLAIM.name:
            continue
        try:
            if now - p.stat().st_mtime <= ttl:
                hits.append(p.name)
        except OSError:
            pass
    return hits


def _claim(state: str) -> None:
    CLAIMS.mkdir(parents=True, exist_ok=True)
    OWN_CLAIM.write_text(json.dumps({"owner": OWN, "state": state, "pid": os.getpid(),
                                     "utc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())}),
                         encoding="utf-8")


def _busy(quiet: float, claim_ttl: float) -> list[str]:
    reasons = []
    if _game_running():
        reasons.append("DSPGAME running")
    plugs = _other_test_plugins()
    if plugs:
        reasons.append("other test plugins: " + ",".join(plugs))
    procs = _other_test_procs()
    if procs:
        reasons.append("other test procs: " + " ; ".join(procs[:3]))
    try:
        age = time.time() - LOG.stat().st_mtime
        if age < quiet:
            reasons.append(f"LogOutput active {age:.0f}s ago")
    except OSError:
        pass
    claims = _other_claims(claim_ttl)
    if claims:
        reasons.append("other claims: " + ",".join(claims))
    return reasons


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--poll", type=float, default=5.0)
    ap.add_argument("--quiet", type=float, default=30.0)
    ap.add_argument("--timeout", type=float, default=1200.0)
    ap.add_argument("--claim-ttl", type=float, default=600.0)
    ap.add_argument("--release", action="store_true")
    ap.add_argument("--check", action="store_true",
                    help="just report whether the slot is currently free (exit 0 free / 1 busy); no waiting, no claim")
    args = ap.parse_args()

    if args.check:
        reasons = _busy(args.quiet, args.claim_ttl)
        print("FREE" if not reasons else "BUSY: " + "; ".join(reasons))
        return 0 if not reasons else 1

    if args.release:
        try:
            OWN_CLAIM.unlink()
            print("claim released")
        except FileNotFoundError:
            print("no claim to release")
        return 0

    start = time.time()
    _claim("waiting")
    quiet_since = None
    while True:
        reasons = _busy(args.quiet, args.claim_ttl)
        if not reasons:
            if quiet_since is None:
                quiet_since = time.time()
            if time.time() - quiet_since >= min(args.quiet, 8.0) and quiet_since - start >= 0:
                _claim("testing")
                print(f"slot acquired after {time.time() - start:.0f}s (quiet >= {min(args.quiet, 8.0):.0f}s)")
                return 0
        else:
            quiet_since = None
            print(time.strftime("%H:%M:%S"), "wait:", "; ".join(reasons), flush=True)
        if time.time() - start > args.timeout:
            print("TIMEOUT waiting for a quiet test slot")
            try:
                OWN_CLAIM.unlink()
            except OSError:
                pass
            return 2
        time.sleep(args.poll)


if __name__ == "__main__":
    sys.exit(main())
