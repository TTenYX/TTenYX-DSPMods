# -*- coding: utf-8 -*-
"""Re-enable BlueprintTweaks in the TEST r2modman profile only.
Reverse of deploy_test_r2.py's disable step: *.dll.old -> *.dll and mods.yml enabled: true."""
import os, re, sys
from pathlib import Path

APP = Path(os.environ["APPDATA"]) / "r2modmanPlus-local" / "DysonSphereProgram"
PROFILE = APP / "profiles" / "TEST"
BPT_NAME = "kremnev8-BlueprintTweaks"
DIRS = [PROFILE / "BepInEx" / "plugins" / BPT_NAME, PROFILE / "BepInEx" / "patchers" / BPT_NAME]

n = 0
for d in DIRS:
    if not d.is_dir():
        continue
    for p in sorted(d.rglob("*.dll.old")):
        target = p.with_name(p.name[:-4])
        if target.exists():
            continue
        p.rename(target); n += 1

mods = PROFILE / "mods.yml"
text = mods.read_text(encoding="utf-8")
lines = text.splitlines(keepends=True)
out = []
inside = False
changed = False
for line in lines:
    if re.match(r"^-\s", line):
        inside = False
    m = re.match(r"^\s+name:\s*(\S+)\s*$", line)
    if m and m.group(1) == BPT_NAME:
        inside = True
    if inside and re.match(r"^\s+enabled:\s*false\s*$", line):
        line = re.sub(r"false", "true", line); changed = True
    out.append(line)
if changed:
    mods.write_text("".join(out), encoding="utf-8")
print(f"BPT enabled: restored_dlls={n} mods_yml_changed={changed}")
