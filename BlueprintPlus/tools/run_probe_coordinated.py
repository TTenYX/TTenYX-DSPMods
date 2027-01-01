#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Run the BlueprintPlus probe only in a quiet TEST slot, retrying if another session hijacks it.

Flow (each attempt):
  wait_test_slot -> re-check -> deploy (first time) -> enable BPT -> re-check -> run_ui_probe -> release
  if no probe-report was produced (another session's test plugin loaded the save and
  deactivated the main menu) -> wait for the slot again and retry.

Usage: python -X utf8 -B BlueprintPlus/tools/run_probe_coordinated.py [--attempts 4]
"""
from __future__ import annotations

import argparse
import os
import subprocess
import sys
import time
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
PROFILE = Path(os.environ["APPDATA"]) / "r2modmanPlus-local" / "DysonSphereProgram" / "profiles" / "TEST"
PROBE = PROFILE / "BepInEx" / "plugins" / "BlueprintPlusProbe"
REPORT = PROBE / "probe-report.txt"


def log(msg: str) -> None:
    print(time.strftime("%H:%M:%S"), msg, flush=True)


def py(script: str, *args: str, timeout: float = 900.0) -> subprocess.CompletedProcess:
    return subprocess.run([sys.executable, "-X", "utf8", "-B", str(TOOLS / script), *args],
                          capture_output=True, text=True, timeout=timeout)


def release() -> None:
    try:
        py("wait_test_slot.py", "--release", timeout=60)
    except Exception:
        pass


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--attempts", type=int, default=4)
    ap.add_argument("--wait-timeout", default="900")
    args = ap.parse_args()

    deployed = False
    for attempt in range(1, args.attempts + 1):
        log(f"attempt {attempt}: waiting for a quiet TEST slot")
        r = py("wait_test_slot.py", "--quiet", "30", "--timeout", args.wait_timeout, timeout=float(args.wait_timeout) + 60)
        print((r.stdout or "").strip()[-600:])
        if r.returncode != 0:
            log("no quiet slot within timeout; giving up")
            return 2

        ok = py("wait_test_slot.py", "--check", timeout=60)
        if ok.returncode != 0:
            log("slot lost right after acquire: " + ok.stdout.strip())
            release()
            time.sleep(3)
            continue

        if not deployed:
            r = py("deploy_test_r2.py", timeout=300)
            print((r.stdout or "").strip()[-300:])
            if r.returncode != 0:
                log("deploy failed")
                release()
                return 3
            deployed = True
        py("enable_test_bpt.py", timeout=120)

        ok = py("wait_test_slot.py", "--check", timeout=60)
        if ok.returncode != 0:
            log("slot lost before launch: " + ok.stdout.strip())
            release()
            time.sleep(5)
            continue

        log("launching probe")
        r = py("run_ui_probe.py", timeout=420)
        tail = "\n".join((r.stdout or "").splitlines()[-2:])
        log("probe finished rc=" + str(r.returncode) + " :: " + tail.replace("\n", " | "))
        release()

        if REPORT.is_file() and REPORT.stat().st_size > 0:
            log("probe report present -> success")
            return 0
        log("no probe report (likely hijacked by another session's test plugin); will retry")
        time.sleep(3)

    log("attempts exhausted")
    return 4


if __name__ == "__main__":
    sys.exit(main())
