#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""DashboardWeb 本地预览服务器（只用 Python 标准库，零第三方依赖）。

用途：在没有游戏、也没有 MOD 的情况下预览 src/Assets 下的前端页面。

  * 静态文件：`src/Assets` → 根路径 `/`（index.html / app.css / app.js）
  * `GET /api/v1/snapshot?page=<pageId>&history=1`
        默认返回 `docs/contract/snapshot-real.json`（游戏内真实快照：
        grid = 152 × 80、35 张卡、9 个页签），并把 `sampledAt` / `sequence`
        改写成「刚刚」，模拟每秒一次的实时采样。
        `?sample=1` 退回 12×7 的小样例 `snapshot-sample.json`（p1 / p2 两页）。
        两种数据都按 `page` 过滤 `cards[].id` 前缀（`p1-*`），没有卡片数据的
        页签（如真实快照里的 p2）返回空页，前端显示「暂无数据」。
  * `GET /api/v1/icon?ref=<kind>:<id>`
        固定返回 404（本地没有游戏图标资源），用于验证前端的字形回退。
  * 默认监听 127.0.0.1:8842

用法：
    python docs/contract/serve.py                  # 默认真实快照（152×80）
    python docs/contract/serve.py --all            # 给小样例追加「全部类型」演示页
    #    → 通过 http://127.0.0.1:8842/?sample=1&page=demo 查看
    python docs/contract/serve.py --host 0.0.0.0 --port 8842

注意：本脚本只是前端自测用的假服务器，接口字段以真实快照和 MOD 的
WebServer.cs 为准，不要把它当作产品代码。
"""

from __future__ import annotations

import argparse
import datetime as _dt
import json
import math
import os
import sys
import threading
import urllib.parse
from http import HTTPStatus
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.normpath(os.path.join(HERE, "..", ".."))
ASSETS_DIR = os.path.join(PROJECT, "src", "Assets")
SAMPLE_PATH = os.path.join(HERE, "snapshot-sample.json")
REAL_PATH = os.path.join(HERE, "snapshot-real.json")

DEFAULT_HOST = "127.0.0.1"
DEFAULT_PORT = 8842

# 由 main() 设置：是否给样例追加演示页 / 载入后的快照数据
DEMO_ALL = False
DATA_SAMPLE = None
DATA_REAL = None

_lock = threading.Lock()
_sequence = 0


# --------------------------------------------------------------------------- #
# 演示页：覆盖前端 13 类渲染器（--all 时才提供）
# --------------------------------------------------------------------------- #
def _series(count=60, base=120.0, amp=8.0, phase=0.0, drift=0.0):
    """生成一段平滑的历史曲线，用于迷你柱状图。"""
    out = []
    for i in range(count):
        value = base + amp * math.sin(i / 5.5 + phase) + amp * 0.45 * math.sin(i / 1.7) + drift * i
        out.append(round(max(0.0, value), 1))
    return out


def _c(cid, ctype, name, x, y, w, h, icon, data, type_id=0, state="ready", note=None,
       locked=False, plan_id=0, preset=0, abbr=None):
    return {
        "id": cid,
        "planId": plan_id,
        "typeId": type_id,
        "type": ctype,
        "name": name,
        "abbr": abbr or name,
        "pos": {"x": x, "y": y, "w": w, "h": h},
        "presetIndex": preset,
        "layout": 0,
        "locked": locked,
        "icon": icon,
        "state": state,
        "note": note,
        "data": data,
    }


def _demo_page():
    """返回 (page, cards)：一张 12x7 的演示页，卡片刻意覆盖全部 13 类渲染器。"""
    page = {"id": "demo", "name": "全部类型", "charts": 0}

    prod_history = {
        "product": _series(60, 150, 22, 0.0, 1.2),
        "consume": _series(60, 140, 18, 0.7, 1.1),
        "peak": 200,
    }

    cards = [
        # 1) itemProduction（详细，h>=2，带历史柱）
        _c("demo-0", "itemProduction", "全星系 · 10 分钟", 0, 0, 3, 2, "item:6002", {
            "itemId": 6002, "itemName": "能量矩阵", "scope": "全星系", "scopeKind": "allGalaxy",
            "timeLevel": 1, "timeLabel": "10 分钟", "isTotal": False, "unit": "/min",
            "production": 1693775.0, "consumption": 1552000.0,
            "refProduction": 1760000.0, "refConsumption": 1660000.0, "refState": "stale",
            "importRate": 1200.0, "exportRate": 800.0,
            "importStorage": 18408, "exportStorage": 12000,
            "storage": 482680, "trash": 12, "history": prod_history,
        }, type_id=1, plan_id=1),

        # 2) power
        _c("demo-1", "power", "电力 · 全星系", 3, 0, 2, 2, "type:AstroPower", {
            "networkId": 3, "generation": 2144000000000.0, "consumption": 1930000000000.0,
            "discharging": 2400000000.0, "charging": 0.0, "shieldPower": 760000000.0,
            "accumulated": 164000000000000000.0, "energyConsumption": 84000000000000000.0,
            "capacity": 2400000000000.0, "sufficiency": 1.11, "unit": "W",
        }, type_id=2, plan_id=2),

        # 3) storage
        _c("demo-2", "storage", "仓储统计项", 5, 0, 2, 2, "item:1101", {
            "itemId": 1101, "itemName": "铁块", "facilities": 24,
            "capacity": 96000, "totalCount": 68240,
            "items": [
                {"itemId": 1101, "itemName": "铁块", "count": 68240, "stackSize": 4000},
                {"itemId": 1104, "itemName": "硅块", "count": 12400, "stackSize": 4000},
                {"itemId": 1106, "itemName": "钛块", "count": 9000, "stackSize": 4000},
                {"itemId": 1201, "itemName": "电磁矩阵", "count": 2600, "stackSize": 4000},
            ],
        }, type_id=6, plan_id=3),

        # 4) transport
        _c("demo-3", "transport", "物流统计项", 7, 0, 2, 2, "type:Logistic", {
            "rows": [
                {"itemId": 1101, "itemName": "铁块", "rate": 302726},
                {"itemId": 1104, "itemName": "硅块", "rate": 48280},
                {"itemId": 1204, "itemName": "引力矩阵", "rate": 1280},
                {"itemId": 1301, "itemName": "氢", "rate": 9600},
            ],
            "ships": {"working": 12, "total": 16},
            "vessels": {"working": 4, "total": 6},
            "trains": {"working": 1, "total": 2},
        }, type_id=7, plan_id=4),

        # 5) resource
        _c("demo-4", "resource", "资源统计项", 9, 0, 3, 2, "type:AstroResource", {
            "rows": [
                {"type": "vein", "protoId": 1, "name": "铁矿", "count": 42, "value": 1280000},
                {"type": "vein", "protoId": 2, "name": "铜矿", "count": 31, "value": 960000},
                {"type": "oil", "protoId": 7, "name": "原油", "count": 12, "value": 0},
                {"type": "gas", "protoId": 9, "name": "氢", "count": 5, "value": 0},
            ],
        }, type_id=8, plan_id=5),

        # 6) tech
        _c("demo-5", "tech", "研究统计项", 0, 2, 2, 2, "tech:1001", {
            "techId": 1001, "techName": "电磁矩阵", "progress": 0.62,
            "speed": 5630000.0, "remainSeconds": 1637,
            "hashRate": 5630000.0, "hashUploaded": 5000000000.0, "hashNeeded": 8000000000.0,
            "unit": "Hash/s",
        }, type_id=11, plan_id=6),

        # 7) dyson
        _c("demo-6", "dyson", "戴森球 · 天枢", 2, 2, 2, 2, "type:DysonSphere", {
            "sailCount": 182000, "nodeCount": 320, "frameCount": 1240, "shellCount": 8,
            "plannedSp": 4200000, "constructedSp": 3980000,
            "plannedCp": 2100000, "constructedCp": 1980000,
            "swarmPower": 860000000.0, "cellPower": 420000000.0, "structurePower": 1250000000.0,
            "plannedShellPower": 1600000000.0, "luminosity": 1.2,
            "capacity": 2530000000.0, "sufficiency": 0.92, "unit": "W",
        }, type_id=3, plan_id=7),

        # 8) atField
        _c("demo-7", "atField", "行星护盾", 4, 2, 2, 2, "type:Shield", {
            "shieldEnergy": 6400000000.0, "shieldEnergyMax": 8000000000.0,
            "damageBlocked": 1250000.0, "coverage": 0.86, "fillRate": 0.8, "unit": "J",
        }, type_id=9, plan_id=8),

        # 9) singleMonitor
        _c("demo-8", "singleMonitor", "运输监控", 6, 2, 2, 1, "type:Monitor", {
            "name": "铁块 / 星际物流塔", "value": 1200.0, "max": 2000.0,
            "period": 60, "pass": True, "unit": "/min",
        }, type_id=12, plan_id=9),

        # 10) singleProducer
        _c("demo-9", "singleProducer", "轨道采集器 #12", 8, 2, 2, 1, "type:Producer", {
            "deviceName": "轨道采集器", "working": True, "progress": 0.45,
            "products": [
                {"itemId": 1120, "itemName": "氢", "count": 120},
                {"itemId": 1121, "itemName": "重氢", "count": 18},
            ],
        }, type_id=13, plan_id=10),

        # 11) singleStorage
        _c("demo-10", "singleStorage", "储液罐 #3", 6, 3, 2, 1, "type:Storage", {
            "capacity": 8000, "totalCount": 5200,
            "items": [
                {"itemId": 1120, "itemName": "氢", "count": 5200, "stackSize": 1000},
            ],
        }, type_id=14, plan_id=11),

        # 12) warning（unsupported 样式）
        _c("demo-11", "warning", "警报统计项", 8, 3, 2, 1, "type:Warning",
           {}, type_id=1000, state="unsupported", plan_id=12,
           note="此统计项类型暂未在网页版支持"),

        # 13) veinGroup
        _c("demo-12", "veinGroup", "矿脉统计项", 10, 2, 2, 2, "type:Vein", {
            "rows": [
                {"name": "铁矿脉", "x": 12, "y": -34, "count": 8, "miningCount": 6, "buried": 1},
                {"name": "铜矿脉", "x": -8, "y": 21, "count": 5, "miningCount": 5, "buried": 0},
                {"name": "硅矿脉", "x": 46, "y": 8, "count": 3, "miningCount": 2, "buried": 1},
                {"name": "钛矿脉", "x": -22, "y": -11, "count": 2, "miningCount": 1, "buried": 0},
            ],
        }, type_id=10, plan_id=13),

        # 14) 未知类型 → 前端兜底「暂不支持此图表」
        _c("demo-13", "hologram", "全息图（未知类型）", 0, 4, 2, 1, "type:Hologram", {},
           type_id=999, plan_id=14),

        # 15) itemProduction 总计（isTotal，无单位）
        _c("demo-14", "itemProduction", "全星系 · 总计", 2, 4, 4, 3, "item:1204", {
            "itemId": 1204, "itemName": "引力矩阵", "scope": "全星系", "scopeKind": "allGalaxy",
            "timeLevel": 5, "timeLabel": "总计", "isTotal": True, "unit": "",
            "production": 25100000000.0, "consumption": 25000000000.0,
            "refProduction": 12900000.0, "refConsumption": 12800000.0, "refState": "ready",
            "importRate": 0.0, "exportRate": 0.0,
            "importStorage": 18408, "exportStorage": 18408,
            "storage": 682000, "trash": 0,
            "history": {
                "product": _series(60, 180, 10, 0.3, 0.8),
                "consume": _series(60, 175, 9, 1.1, 0.75),
                "peak": 230,
            },
        }, type_id=1, plan_id=15),

        # 16) 大号 tech（h>=3）
        _c("demo-15", "tech", "研究统计项 · 大", 6, 4, 3, 3, "tech:1403", {
            "techId": 1403, "techName": "宇宙矩阵", "progress": 0.34,
            "speed": 12800000.0, "remainSeconds": 4380,
            "hashRate": 12800000.0, "hashUploaded": 32000000000.0, "hashNeeded": 96000000000.0,
            "unit": "Hash/s",
        }, type_id=11, plan_id=16),

        # 17) w==1 的 itemProduction（只显示主值与图标）
        _c("demo-16", "itemProduction", "全星系 · 1 分钟", 9, 4, 1, 1, "item:6001", {
            "itemId": 6001, "itemName": "电磁矩阵", "scope": "全星系", "timeLevel": 0,
            "timeLabel": "1 分钟", "isTotal": False, "unit": "/min",
            "production": 302752.0, "consumption": 302726.0,
            "refProduction": 303000.0, "refConsumption": 340000.0, "refState": "ready",
            "importRate": 0.0, "exportRate": 0.0, "importStorage": 0, "exportStorage": 0,
            "storage": 0, "trash": 0,
            "history": {"product": _series(60, 90, 12), "consume": _series(60, 88, 11), "peak": 120},
        }, type_id=1, plan_id=17),

        # 18) w==1 的 power
        _c("demo-17", "power", "电力 · 星球", 10, 4, 1, 1, "type:AstroPower", {
            "networkId": 1, "generation": 1290000000.0, "consumption": 980000000.0,
            "discharging": 0.0, "charging": 12000000.0, "shieldPower": 0.0,
            "accumulated": 0.0, "energyConsumption": 0.0, "capacity": 1400000000.0,
            "sufficiency": 1.0, "unit": "W",
        }, type_id=2, plan_id=18),
    ]

    page["charts"] = len(cards)
    return page, cards


# --------------------------------------------------------------------------- #
# 快照组装
# --------------------------------------------------------------------------- #
def load_data():
    """载入 12×7 小样例；--all 时追加演示页（只读使用，不改 sample 文件）。"""
    with open(SAMPLE_PATH, "r", encoding="utf-8") as fp:
        data = json.load(fp)

    if DEMO_ALL:
        page, cards = _demo_page()
        data["pages"] = list(data.get("pages") or []) + [page]
        data["cards"] = list(data.get("cards") or []) + cards
    return data


def load_real_data():
    """载入游戏内真实快照（grid = 152 × 80，35 张卡，9 个页签）。"""
    with open(REAL_PATH, "r", encoding="utf-8") as fp:
        return json.load(fp)


def build_snapshot(data, requested_page):
    """按 ?page= 过滤 cards：cards[].id 以 `<pageId>-` 开头的才属于该页。"""
    global _sequence

    pages = list(data.get("pages") or [])
    page_ids = [p.get("id") for p in pages]
    page_id = requested_page if requested_page in page_ids else (page_ids[0] if page_ids else None)

    cards = [
        card for card in (data.get("cards") or [])
        if page_id is not None and str(card.get("id", "")).startswith(page_id + "-")
    ]

    # 页目录保留快照给出的 charts 数（真实快照里 p2 有 24 张卡但卡片数据不在本文件内，
    # 这里不按过滤结果回填，否则页签计数会与游戏内不一致）
    counted_pages = [dict(page) for page in pages]

    page_index = next((i + 1 for i, p in enumerate(counted_pages) if p.get("id") == page_id), 1)
    current_page = dict(
        next((p for p in counted_pages if p.get("id") == page_id), {"id": page_id, "name": page_id}),
        index=page_index,
    )

    with _lock:
        _sequence += 1
        sequence = _sequence

    snapshot = dict(data)
    snapshot["sequence"] = sequence
    snapshot["sampledAt"] = _dt.datetime.now().astimezone().replace(microsecond=0).isoformat()
    snapshot["pages"] = counted_pages
    snapshot["page"] = current_page
    snapshot["cards"] = cards
    if requested_page:
        snapshot["requestedPage"] = requested_page
    return snapshot


# --------------------------------------------------------------------------- #
# HTTP 处理
# --------------------------------------------------------------------------- #
class DashboardHandler(SimpleHTTPRequestHandler):
    server_version = "DashboardPreview/1.0"
    protocol_version = "HTTP/1.1"

    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=ASSETS_DIR, **kwargs)

    # ---- 公共小工具 -------------------------------------------------------
    def log_message(self, fmt, *args):
        sys.stderr.write("[serve] %s %s\n" % (self.address_string(), fmt % args))

    def end_headers(self):
        try:
            buffered = b"".join(getattr(self, "_headers_buffer", []) or [])
        except Exception:
            buffered = b""
        if b"cache-control" not in buffered.lower():
            self.send_header("Cache-Control", "no-store, must-revalidate")
        super().end_headers()

    def _send_payload(self, body, content_type, status=HTTPStatus.OK):
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("Access-Control-Allow-Origin", "*")
        self.end_headers()
        try:
            self.wfile.write(body)
        except (BrokenPipeError, ConnectionResetError):
            pass

    def _send_json(self, obj, status=HTTPStatus.OK):
        body = json.dumps(obj, ensure_ascii=False, indent=2).encode("utf-8")
        self._send_payload(body, "application/json; charset=utf-8", status)

    # ---- 路由 -------------------------------------------------------------
    def do_GET(self):
        parsed = urllib.parse.urlsplit(self.path)
        path = urllib.parse.unquote(parsed.path)
        query = urllib.parse.parse_qs(parsed.query)

        if path == "/api/v1/snapshot":
            self._handle_snapshot(query)
            return
        if path == "/api/v1/icon":
            self._handle_icon(query)
            return
        if path.startswith("/api/"):
            self._send_json({"error": "not found", "path": path}, HTTPStatus.NOT_FOUND)
            return

        # 静态文件（index.html / app.css / app.js …）
        super().do_GET()

    def do_HEAD(self):
        parsed = urllib.parse.urlsplit(self.path)
        if parsed.path.startswith("/api/"):
            self.send_response(HTTPStatus.OK)
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            return
        super().do_HEAD()

    def _ensure_data(self):
        """兜底：正常情况下 main() 已经载入好两份数据。"""
        global DATA_REAL, DATA_SAMPLE
        try:
            if DATA_REAL is None:
                DATA_REAL = load_real_data()
            if DATA_SAMPLE is None:
                DATA_SAMPLE = load_data()
            return True
        except Exception as exc:  # 快照缺失 / 损坏
            self._send_json({"error": "snapshot json unreadable", "detail": str(exc)},
                            HTTPStatus.INTERNAL_SERVER_ERROR)
            return False

    def _handle_snapshot(self, query):
        global DATA_REAL, DATA_SAMPLE
        if DATA_SAMPLE is None and self._ensure_data() is False:
            return
        sample = (query.get("sample") or [""])[0].strip() in ("1", "true", "yes")
        data = DATA_SAMPLE if sample else (DATA_REAL if DATA_REAL is not None else DATA_SAMPLE)
        if data is None:
            self._send_json({"error": "snapshot data unavailable"}, HTTPStatus.INTERNAL_SERVER_ERROR)
            return
        requested = (query.get("page") or [""])[0].strip()
        try:
            snapshot = build_snapshot(data, requested)
        except Exception as exc:
            self._send_json({"error": "snapshot build failed", "detail": str(exc)},
                            HTTPStatus.INTERNAL_SERVER_ERROR)
            return
        self._send_json(snapshot)

    def _handle_icon(self, query):
        ref = (query.get("ref") or [""])[0]
        body = json.dumps(
            {
                "error": "icon not available in local preview",
                "ref": ref,
                "hint": "本地预览没有游戏图标资源，前端应回退为内联字形",
            },
            ensure_ascii=False,
        ).encode("utf-8")
        self._send_payload(body, "application/json; charset=utf-8", HTTPStatus.NOT_FOUND)


# --------------------------------------------------------------------------- #
# 入口
# --------------------------------------------------------------------------- #
def main(argv=None):
    global DEMO_ALL, DATA_SAMPLE, DATA_REAL

    parser = argparse.ArgumentParser(description="DashboardWeb 前端本地预览服务器（假接口）")
    parser.add_argument("--host", default=DEFAULT_HOST, help="监听地址，默认 127.0.0.1")
    parser.add_argument("--port", type=int, default=DEFAULT_PORT, help="监听端口，默认 8842")
    parser.add_argument("--all", action="store_true", dest="demo_all",
                        help="追加「全部类型」演示页，覆盖 13 类渲染器")
    args = parser.parse_args(argv)

    DEMO_ALL = bool(args.demo_all)

    if not os.path.isfile(os.path.join(ASSETS_DIR, "index.html")):
        print("[serve] 找不到 %s" % os.path.join(ASSETS_DIR, "index.html"), file=sys.stderr)
        print("[serve] 先把前端页面放进 src/Assets/ 再启动预览", file=sys.stderr)
        return 2
    if not os.path.isfile(REAL_PATH) and not os.path.isfile(SAMPLE_PATH):
        print("[serve] 找不到 %s 或 %s" % (REAL_PATH, SAMPLE_PATH), file=sys.stderr)
        return 2

    try:
        DATA_REAL = load_real_data() if os.path.isfile(REAL_PATH) else None
    except Exception as exc:
        print("[serve] 真实快照读取失败：%s" % exc, file=sys.stderr)
        DATA_REAL = None
    try:
        DATA_SAMPLE = load_data() if os.path.isfile(SAMPLE_PATH) else None
    except Exception as exc:
        print("[serve] 样例快照读取失败：%s" % exc, file=sys.stderr)
        DATA_SAMPLE = None
    if DATA_REAL is None and DATA_SAMPLE is None:
        print("[serve] 没有可用的快照数据", file=sys.stderr)
        return 2

    try:
        httpd = ThreadingHTTPServer((args.host, args.port), DashboardHandler)
    except OSError as exc:
        print("[serve] 无法监听 %s:%s —— %s" % (args.host, args.port, exc), file=sys.stderr)
        return 1
    httpd.daemon_threads = True

    base = "http://%s:%d" % (args.host if args.host not in ("0.0.0.0", "::") else "127.0.0.1",
                             args.port)
    print("[serve] 静态目录 : %s" % ASSETS_DIR)
    active = DATA_REAL if DATA_REAL is not None else DATA_SAMPLE
    if DATA_REAL is not None:
        grid = DATA_REAL.get("grid") or {}
        print("[serve] 真实快照 : %s（grid %sx%s，%s 张卡）" % (
            REAL_PATH, grid.get("x"), grid.get("y"), len(DATA_REAL.get("cards") or [])))
    print("[serve] 样例快照 : %s（?sample=1）" % SAMPLE_PATH)
    print("[serve] 页目录   : %s" % ", ".join(p.get("id", "?") for p in (active.get("pages") or [])))
    print("[serve] 图标接口 : /api/v1/icon 固定 404（验证前端字形回退）")
    if DEMO_ALL:
        print("[serve] 演示页   : ?sample=1&page=demo（全部 13 类渲染器）")
    print("[serve] 打开      : %s/?page=%s" % (base, (active.get("pages") or [{"id": "p1"}])[0]["id"]))
    print("[serve] Ctrl+C 停止", flush=True)

    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        print("\n[serve] stopped", flush=True)
    finally:
        httpd.server_close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
