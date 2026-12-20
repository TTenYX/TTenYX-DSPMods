"""Offline contract check for the DashboardWeb snapshot format.

Validates the JSON the mod serves against what the web page expects, without starting the game.
Usage: python -B tools/check_contract.py [snapshot.json ...]
Defaults to docs/contract/snapshot-real.json and docs/contract/snapshot-sample.json.
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_FILES = [ROOT / "docs/contract/snapshot-real.json", ROOT / "docs/contract/snapshot-sample.json"]

COMMON = ["schemaVersion", "sessionId", "sequence", "state", "sampledAt", "grid", "pages", "page", "cards"]
CARD = ["id", "planId", "type", "typeId", "name", "pos", "presetIndex", "layout", "state", "data"]
POS = ["x", "y", "w", "h"]
REQUIRED_BY_TYPE = {
    "itemProduction": ["itemId", "production", "consumption", "refState", "isTotal", "scope", "timeLevel"],
    "power": ["generation", "consumption"],
    "tech": ["techId", "progress", "speed", "remainSeconds"],
    "dyson": ["sailCount", "nodeCount", "shellCount", "capacity"],
    "storage": ["itemId", "totalCount"],
    "transport": ["rows"],
    "resource": ["rows"],
    "veinGroup": ["rows"],
    "atField": ["energy", "energyMax"],
    "singleMonitor": ["flow", "targetCargoBytes"],
    "singleProducer": ["products"],
    "singleStorage": ["capacity", "items"],
}


def check(path: Path) -> list[str]:
    problems: list[str] = []
    data = json.loads(path.read_text(encoding="utf-8"))
    for key in COMMON:
        if key not in data:
            problems.append(f"{path.name}: missing top-level {key}")
    grid = data.get("grid") or {}
    gx, gy = grid.get("x"), grid.get("y")
    if not isinstance(gx, int) or not isinstance(gy, int) or gx < 1 or gy < 1:
        problems.append(f"{path.name}: bad grid {grid!r}")
        gx = gy = 1

    pages = data.get("pages") or []
    ids = [p.get("id") for p in pages]
    if len(ids) != len(set(ids)):
        problems.append(f"{path.name}: duplicate page ids")
    if data.get("cards"):
        page = data.get("page") or {}
        if not page.get("id"):
            problems.append(f"{path.name}: cards present without page id")

    for card in data.get("cards") or []:
        cid = card.get("id") or "<no id>"
        for key in CARD:
            if key not in card:
                problems.append(f"{path.name}:{cid} missing {key}")
        pos = card.get("pos") or {}
        for key in POS:
            if not isinstance(pos.get(key), int):
                problems.append(f"{path.name}:{cid} bad pos.{key}")
        if pos.get("x", 0) + pos.get("w", 0) > gx or pos.get("y", 0) + pos.get("h", 0) > gy:
            problems.append(f"{path.name}:{cid} outside grid ({pos})")
        ctype = card.get("type")
        payload = card.get("data") or {}
        if ctype in REQUIRED_BY_TYPE:
            for key in REQUIRED_BY_TYPE[ctype]:
                if key not in payload:
                    problems.append(f"{path.name}:{cid} {ctype} missing data.{key}")
        elif ctype not in ("unknown", "warning"):
            problems.append(f"{path.name}:{cid} unhandled type {ctype!r}")
        if ctype == "itemProduction":
            if payload.get("scope") is not None and not isinstance(payload["scope"], dict):
                problems.append(f"{path.name}:{cid} scope must be an object")
            hist = payload.get("history")
            if hist is not None:
                for key in ("product", "consume", "peak"):
                    if key not in hist:
                        problems.append(f"{path.name}:{cid} history missing {key}")
                if len(hist.get("product") or []) != len(hist.get("consume") or []):
                    problems.append(f"{path.name}:{cid} history series length mismatch")
            if payload.get("refState") not in ("ready", "pending", "stale"):
                problems.append(f"{path.name}:{cid} bad refState {payload.get('refState')!r}")
    return problems


def main(argv: list[str]) -> int:
    files = [Path(a) for a in argv] if argv else DEFAULT_FILES
    problems: list[str] = []
    for path in files:
        if not path.is_file():
            problems.append(f"missing file {path}")
            continue
        problems.extend(check(path))
        cards = len(json.loads(path.read_text(encoding="utf-8")).get("cards") or [])
        print(f"checked {path.name}: {cards} cards")
    if problems:
        for p in problems:
            print("FAIL", p)
        return 1
    print("PASS contract")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
