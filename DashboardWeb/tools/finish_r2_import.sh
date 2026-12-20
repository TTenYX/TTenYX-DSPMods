#!/usr/bin/env bash
# Waits until r2modman and the game exit, then adds the managed entry only.
# It must not rebuild the ZIP: the recorded hash belongs to the packaged build.
set -u
cd "$(dirname "$0")/.." || exit 2
log="../../.work/webdash/r2-import.log"
mkdir -p ../../.work/webdash
echo "$(date '+%F %T') waiting for r2modman and DSPGAME" >> "$log"
for i in $(seq 1 1440); do
  if ! tasklist | grep -qi r2modman && ! tasklist | grep -qi dspgame; then
    echo "$(date '+%F %T') processes exited; adding mods.yml entry" >> "$log"
    python -X utf8 -B tools/add_mods_entry.py >> "$log" 2>&1
    echo "$(date '+%F %T') add entry exit=$?" >> "$log"
    exit 0
  fi
  sleep 15
done
echo "$(date '+%F %T') timeout: r2modman or DSPGAME still running" >> "$log"
exit 3
