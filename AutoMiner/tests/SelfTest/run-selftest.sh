#!/usr/bin/env bash
# Run one sandbox or named-save session with the AutoMiner selftest plugin.
# Usage: run-selftest.sh [--profile TEST] [--save "<save name or path>"]
set -u
PROFILE=TEST
SAVE=""
while [ $# -gt 0 ]; do
  case "$1" in
    --profile) PROFILE="$2"; shift 2 ;;
    --save) SAVE="$2"; shift 2 ;;
    *) echo "unknown arg $1"; exit 2 ;;
  esac
done

GAME="D:/Program Files (x86)/Steam/steamapps/common/Dyson Sphere Program"
TEST="$APPDATA/r2modmanPlus-local/DysonSphereProgram/profiles/$PROFILE/BepInEx"
PL="$TEST/plugins"
MOD="K:/戴森球计划/【MOD】修改仓库/1.我的MOD/AutoMiner"
OUT="$MOD/tests/SelfTest/artifacts"
STAMP=$(date +%Y%m%d-%H%M%S)
DIR="$PL/AutoMiner.SelfTest"
SAVES="$(tr -d '\r\n' < "$GAME/Configs/path.txt")/Dyson Sphere Program/Save"
TEMP="selftest-$STAMP"
ROOT=""

if tasklist //FI "IMAGENAME eq DSPGAME.exe" 2>&1 | grep -qi dspgame; then echo "ABORT: DSPGAME running"; exit 2; fi
mkdir -p "$DIR" "$OUT"
cp "$MOD/tests/SelfTest/bin/Release/netstandard2.1/AutoMiner.SelfTest.dll" "$PL/AutoMiner.SelfTest.dll" || exit 3
rm -f "$DIR/selftest.log" "$DIR/RUN_TESTS"
: > "$DIR/RUN_TESTS"

if [ -n "$SAVE" ]; then
  SRC="$SAVE"
  [ -f "$SRC" ] || SRC=$(find "$SAVES" -name "$SAVE" -o -name "$SAVE.dsv" 2>/dev/null | head -1)
  if [ -z "$SRC" ] || [ ! -f "$SRC" ]; then echo "ABORT: save not found: $SAVE"; rm -f "$PL/AutoMiner.SelfTest.dll" "$DIR/RUN_TESTS"; exit 4; fi
  BASE=$(basename "$SRC" .dsv)
  ROOT="$SAVES/$BASE.dsv"
  if [ "$SRC" != "$ROOT" ]; then
    if [ -e "$ROOT" ]; then echo "ABORT: $ROOT 已存在，不覆盖"; rm -f "$PL/AutoMiner.SelfTest.dll" "$DIR/RUN_TESTS"; exit 5; fi
    cp "$SRC" "$ROOT" || exit 5
    SIDE="${SRC%.dsv}.moddsv"
    if [ -f "$SIDE" ]; then cp "$SIDE" "${ROOT%.dsv}.moddsv" || exit 5; echo "copied mod save: $SIDE -> ${ROOT%.dsv}.moddsv"; else echo "no moddsv beside $SRC"; fi
    COPIED="$ROOT"
    echo "copied save under its own name: $ROOT"
  fi
  echo "save=$BASE" > "$DIR/RUN_TESTS"
  echo "loading: $BASE"
fi

cd "$GAME" || exit 6
./DSPGAME.exe --doorstop-enable true --doorstop-target "$TEST/core/BepInEx.Preloader.dll" >"$DIR/launch.log" 2>&1 &
pid=$!
echo "launched pid=$pid"

misses=0
for _ in $(seq 1 330); do
  sleep 3
  if [ -s "$DIR/selftest.log" ]; then break; fi
  if tasklist 2>&1 | grep -qi dspgame; then
    misses=0
  else
    # A slow DLL scan can leave a gap before the window exists; only call it a
    # crash after ten consecutive empty checks (30 s).
    misses=$((misses + 1))
    if [ "$misses" -ge 10 ]; then echo "process exited early"; break; fi
  fi
done

if [ -s "$DIR/selftest.log" ]; then
  cp "$DIR/selftest.log" "$OUT/selftest-$STAMP.log"
  echo "--- report ---"
  cat "$DIR/selftest.log"
  for shot in panel.png settings.png dialog.png; do [ -f "$DIR/$shot" ] && cp "$DIR/$shot" "$OUT/${shot%.png}-$STAMP.png" && echo "captured $shot"; done
else
  echo "NO REPORT"
fi

taskkill //IM DSPGAME.exe //F >/dev/null 2>&1
sleep 2
rm -f "$DIR/RUN_TESTS" "$DIR/selftest.log" "$PL/AutoMiner.SelfTest.dll"
rmdir "$DIR" 2>/dev/null
rm -f "$ROOT" "${ROOT%.dsv}.moddsv"
cp "$TEST/LogOutput.log" "$OUT/LogOutput-$STAMP.log" 2>/dev/null || true
echo "archived=$OUT"
