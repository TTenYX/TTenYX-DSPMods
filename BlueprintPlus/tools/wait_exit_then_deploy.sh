#!/usr/bin/env bash
# Wait for the user's running game to close, then deploy the rewritten build and probe it.
for i in $(seq 1 180); do
  if ! tasklist 2>/dev/null | grep -qi '^DSPGAME.exe'; then
    sleep 3
    python -X utf8 -B BlueprintPlus/tools/deploy_test_r2.py 2>&1 | tail -3 || exit 1
    python -X utf8 -B BlueprintPlus/tools/run_ui_probe.py 2>&1 | tail -40
    exit $?
  fi
  sleep 10
done
echo "TIMEOUT waiting for DSPGAME to exit"
exit 2
