#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Extract the game's full dashboard preset catalogue from resources.assets.

The 15 `ChartPresets` MonoBehaviour assets (GameObject names `chart-presets-<typeId>`)
hold the dashboard preset list: name, default/min/max size (grid cells), prefab
reference and usage. The game does not embed a type tree for these script
fields, so this reads the raw MonoBehaviour bytes (Unity 2022.3 serialization):
PPtr = int32 fileID + int64 pathID; strings = int32 length + UTF-8 + 4-byte pad;
Presets entry = string name, 6 int32 sizes (default/min/max x,y), PPtr uiPrefab,
int32 usage; then iconSprites PPtr[], defaultCreatePresetsIndex, chartExistMaxCount.

Usage:
  python -X utf8 -B tools/extract_presets.py [--managed <DSPGAME_Data dir>] [--out docs/contract/presets.json]

Output is written to docs/contract/presets.json and src/Assets/presets.js. Re-run only
after a game update (preset list / sizes may change); compare with the previous file.
Dependencies: UnityPy (pip install UnityPy). The game must not be running.
"""
from __future__ import annotations

import argparse
import json
import struct
from pathlib import Path

SOURCE_NOTE = ("DSPGAME_Data/resources.assets -> ChartPresets chart-presets-<typeId>"
               "（游戏 0.10.35.29659，2026-12-16 离线解包）")

TYPE_META = {
    "1": ("itemProduction", "星区物品生产统计项"), "2": ("power", "星区电力统计项"),
    "3": ("dyson", "戴森球统计项"), "5": ("transport", "星区物流统计项"),
    "6": ("storage", "星区仓储统计项"), "8": ("resource", "星区资源统计项"),
    "11": ("tech", "研究统计项"), "12": ("atField", "行星护盾统计项"),
    "21": ("veinGroup", "矿脉统计项"), "51": ("singleProducer", "生产设施统计项"),
    "52": ("singleFractionator", "分馏塔统计项"), "53": ("singleEjector", "电磁轨道弹射器统计项"),
    "54": ("singleStorage", "储物仓统计项"), "56": ("singleMonitor", "流速器统计项"),
    "1000": ("warning", "警告系统统计项"),
}


def read_str(b, off):
    n = struct.unpack_from("<i", b, off)[0]
    off += 4
    s = b[off:off + n].decode("utf-8", "replace")
    off += n
    return s, (off + 3) & ~3


def parse(b):
    off = 28  # m_GameObject(12) + m_Enabled(4) + m_Script(12)
    _, off = read_str(b, off)  # m_Name
    count = struct.unpack_from("<i", b, off)[0]
    off += 4
    presets = []
    for i in range(count):
        name, off = read_str(b, off)
        vals = struct.unpack_from("<6i", b, off)
        off += 24
        _, pid = struct.unpack_from("<iq", b, off)
        off += 12
        usage = struct.unpack_from("<i", b, off)[0]
        off += 4
        if usage != 1:  # 1 = Dashboard; watch presets are not dashboard cards
            continue
        presets.append({"index": i, "name": name, "w": vals[0], "h": vals[1],
                        "minW": vals[2], "minH": vals[3], "maxW": vals[4], "maxH": vals[5]})
    icon_count = struct.unpack_from("<i", b, off)[0]
    off += 4 + icon_count * 12
    default_create, max_count = struct.unpack_from("<2i", b, off)
    return presets, default_create, max_count


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--managed", default=r"D:/Program Files (x86)/Steam/steamapps/common/Dyson Sphere Program/DSPGAME_Data")
    ap.add_argument("--out", default="docs/contract/presets.json")
    args = ap.parse_args()

    import UnityPy

    env = UnityPy.load(str(Path(args.managed) / "resources.assets"))
    go_names = {}
    for o in env.objects:
        if o.type.name == "GameObject":
            d = o.read()
            if d.m_Name.startswith("chart-presets-"):
                go_names[o.path_id] = (d.m_Name, [c.component.path_id for c in d.m_Component])

    out = {"source": SOURCE_NOTE, "typeCount": 0, "presetCount": 0, "types": {}}
    for o in env.objects:
        if o.type.name != "MonoBehaviour":
            continue
        owner = next((v for v in go_names.values() if o.path_id in v[1]), None)
        if not owner:
            continue
        presets, default_create, max_count = parse(o.get_raw_data())
        tid = owner[0].split("-")[-1]
        t, disp = TYPE_META.get(tid, ("type" + tid, ""))
        out["types"][tid] = {"type": t, "display": disp, "defaultCreate": default_create,
                             "maxCount": max_count, "presets": presets}
        if presets:
            out["typeCount"] += 1
            out["presetCount"] += len(presets)
    out["types"] = dict(sorted(out["types"].items(), key=lambda kv: int(kv[0])))

    root = Path(__file__).resolve().parent.parent
    (root / args.out).write_text(json.dumps(out, ensure_ascii=False, indent=1), encoding="utf-8")
    js = ("/* Generated from the game: ChartPresets chart-presets-<typeId> in resources.assets (0.10.35.29659).\n"
          "   Full dashboard preset catalogue: typeId -> preset index -> default/min/max size (grid cells). */\n"
          "window.DashboardPresets = " + json.dumps(out, ensure_ascii=False) + ";\n")
    (root / "src/Assets/presets.js").write_text(js, encoding="utf-8")
    print(f"{out['typeCount']} chart types, {out['presetCount']} dashboard presets")


if __name__ == "__main__":
    main()
