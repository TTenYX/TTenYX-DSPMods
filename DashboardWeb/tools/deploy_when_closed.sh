#!/usr/bin/env bash
# Waits for DSPGAME (and optionally r2modman) to exit, then deploys the freshly built package.
set -u
cd "$(dirname "$0")/.." || exit 2
log="../../.work/webdash/deploy.log"
mkdir -p ../../.work/webdash
echo "$(date '+%F %T') waiting for DSPGAME to exit" >> "$log"
for i in $(seq 1 720); do
  if ! tasklist | grep -qi dspgame; then
    mode="--skip-mods-yml"
    if ! tasklist | grep -qi r2modman; then mode=""; fi
    if [ -n "$mode" ]; then python -B tools/deploy.py "$mode" >> "$log" 2>&1; else python -B tools/deploy.py >> "$log" 2>&1; fi
    echo "$(date '+%F %T') deploy exit=$? mode=${mode:-full}" >> "$log"
    exit 0
  fi
  sleep 10
done
echo "$(date '+%F %T') timeout waiting for DSPGAME" >> "$log"
exit 3
