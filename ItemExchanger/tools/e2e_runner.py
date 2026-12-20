"""Item Exchanger external e2e runner — lifecycle primitives.

First slice: save snapshot/restore, Doorstop launch, load-wait and own-process stop.
Step execution/assertions are layered on top in the next step. It never kills a
DSPGAME process it did not launch.
"""
from __future__ import annotations
import argparse, ctypes, json, os, re, shutil, subprocess, sys, time
from ctypes import wintypes
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
GAME = Path(r"D:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program")
PRELOADER = Path(os.path.expandvars(r"%APPDATA%\r2modmanPlus-local\DysonSphereProgram\profiles\TEST\BepInEx\core\BepInEx.Preloader.dll"))
LOG = Path(os.path.expandvars(r"%APPDATA%\r2modmanPlus-local\DysonSphereProgram\profiles\TEST\BepInEx\LogOutput.log"))
SAVE = Path(r"D:\Game\DSP\Dyson Sphere Program\Save\MOD测试存档")
SNAP = ROOT / "tools" / "e2e-snapshots"
STATE = ROOT / "tools" / "e2e-runner-state.json"

class PE(ctypes.Structure):
    _fields_=[("dwSize",wintypes.DWORD),("cntUsage",wintypes.DWORD),("th32ProcessID",wintypes.DWORD),("th32DefaultHeapID",ctypes.c_void_p),("th32ModuleID",wintypes.DWORD),("cntThreads",wintypes.DWORD),("th32ParentProcessID",wintypes.DWORD),("pcPriClassBase",wintypes.LONG),("dwFlags",wintypes.DWORD),("szExeFile",wintypes.WCHAR*260)]

def pids():
    k=ctypes.WinDLL("kernel32", use_last_error=True); k.CreateToolhelp32Snapshot.restype=wintypes.HANDLE
    h=k.CreateToolhelp32Snapshot(2,0); out=[]
    if h==wintypes.HANDLE(-1).value: return out
    try:
        e=PE(); e.dwSize=ctypes.sizeof(e)
        if k.Process32FirstW(h,ctypes.byref(e)):
            while True:
                if e.szExeFile.lower()=="dspgame.exe": out.append(int(e.th32ProcessID))
                if not k.Process32NextW(h,ctypes.byref(e)): break
    finally: k.CloseHandle(h)
    return out

ACTIVE_FILES=("_lastexit_.dsv","_lastexit_.moddsv","_lastexit_.dspcore")
def snapshot():
    SNAP.mkdir(parents=True, exist_ok=True)
    dst=SNAP/time.strftime("save-%Y%m%d-%H%M%S"); dst.mkdir()
    for name in ACTIVE_FILES:
        src=SAVE/name
        if src.exists(): shutil.copy2(src,dst/name)
    print(dst); return dst

def restore(snapshot_dir):
    if pids(): raise SystemExit("DSPGAME is running; exit before restoring a save snapshot")
    src=Path(snapshot_dir)
    if not src.is_dir(): raise SystemExit("snapshot missing")
    for name in ACTIVE_FILES:
        if (src/name).exists(): shutil.copy2(src/name,SAVE/name)
        elif (SAVE/name).exists(): (SAVE/name).unlink()
    print("restored",SAVE)

def launch():
    if pids(): raise SystemExit("DSPGAME already running; not launching a second instance")
    p=subprocess.Popen([str(GAME/"DSPGAME.exe"),"--doorstop-enable","true","--doorstop-target",str(PRELOADER),"-screen-fullscreen","0"],cwd=str(GAME),creationflags=subprocess.DETACHED_PROCESS|subprocess.CREATE_NEW_PROCESS_GROUP)
    STATE.write_text(json.dumps({"pid":p.pid,"launched_at":time.time()}),encoding="utf-8"); print(p.pid); return p.pid

def wait_loaded(pid,timeout=180):
    t0=time.time()
    while time.time()-t0<timeout:
        if pid not in pids(): raise SystemExit("DSPGAME exited while waiting")
        if LOG.exists():
            text=LOG.read_text(encoding="utf-8",errors="replace")
            if "当前存档变化" in text: print("loaded",round(time.time()-t0,1)); return True
        time.sleep(2)
    raise SystemExit("timeout waiting for save load")

def stop_own():
    st=json.loads(STATE.read_text(encoding="utf-8")) if STATE.exists() else {}
    pid=int(st.get("pid",0))
    if pid and pid in pids():
        subprocess.run(["taskkill","/PID",str(pid),"/F"],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
        print("stopped",pid)
    else: print("no own pid")
    # taskkill /PID only stops the game. The IcarusII sidecar is a child process
    # and can survive holding 8765, making the next launch exit with EADDRINUSE.
    # Only pids recorded in this run's log are candidates; never touch unrelated
    # sidecars.
    time.sleep(1)
    try:
        text = LOG.read_text(encoding='utf-8', errors='replace')
        own = sorted(set(map(int, re.findall(r'已拉起 sidecar：pid=(\d+)', text))))
        for spid in own:
            subprocess.run(["taskkill","/PID",str(spid),"/F"],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
        if own: print("stopped own sidecars", " ".join(map(str,own)))
    except OSError:
        pass


# ----------------------------- step executor (chat `!tool`) -----------------------------
DEV_LOOP = Path(os.environ.get("ICARUS2_DEV_LOOP", r"X:\戴森球计划\【MOD】修改仓库\19.调试方案\DSP-MPD-runtime-debug-slim-20261218\tools\dev-loop.ps1"))
DIRECT_INPUT_DIR = PRELOADER.parents[2] / "BepInEx" / "plugins" / "IcarusII.DirectInputProbe"

def _dev(*args):
    subprocess.run(["powershell","-NoProfile","-ExecutionPolicy","Bypass","-File",str(DEV_LOOP),*map(str,args)],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)

def _set_clipboard(text):
    import tkinter as tk
    r=tk.Tk(); r.withdraw(); r.clipboard_clear(); r.clipboard_append(text); r.update(); r.destroy()

def _paste_enter():
    import ctypes, time
    u=ctypes.windll.user32
    u.keybd_event(0x11,0,0,0); u.keybd_event(0x56,0,0,0); time.sleep(.03); u.keybd_event(0x56,0,2,0); u.keybd_event(0x11,0,2,0)
    time.sleep(.1); u.keybd_event(0x0D,0,0,0); u.keybd_event(0x0D,0,2,0)

def send_tool(tool, args=None, input_x=1742, input_y=1477, timeout=15):
    """Send one `!tool` line through the IcarusII chat box and wait for a log result.
    When the IC2 direct-input probe is loaded, submit through
    Plugin.SubmitChatFromScript (no mouse/keyboard/clipboard). The old UI path is
    only a fallback when the direct probe was not installed.
    Returns True on `[tool] 完成`, False otherwise."""
    import json, time
    args = args or {}
    before = LOG.stat().st_size if LOG.exists() else 0
    command = "!tool "+tool+" "+json.dumps(args,ensure_ascii=False)
    direct = DIRECT_INPUT_DIR / "ready.txt"
    if direct.exists():
        reqid = f"e2e-{time.time_ns()}"
        temp = DIRECT_INPUT_DIR / "request.tmp"
        req = DIRECT_INPUT_DIR / "request.txt"
        ack = DIRECT_INPUT_DIR / "ack.txt"
        temp.write_text(reqid + "\n" + command, encoding="utf-8")
        os.replace(temp, req)
        ack_end = time.time() + 5
        acknowledged = False
        while time.time() < ack_end:
            try:
                parts = ack.read_text(encoding="utf-8").splitlines()
                if len(parts) >= 2 and parts[0] == reqid:
                    acknowledged = parts[1] == "OK"
                    break
            except OSError:
                pass
            time.sleep(0.05)
        if not acknowledged:
            return False
    else:
        _set_clipboard(command)
        for _ in range(2):
            _dev("-Mode","click","-X",input_x,"-Y",input_y,"-Foreground"); time.sleep(.2)
        _paste_enter()
    end=time.time()+timeout
    while time.time()<end:
        if LOG.exists():
            txt=LOG.read_bytes()[before:].decode("utf-8","replace")
            if ("[tool] 完成 "+tool) in txt: return True
            if ("[tool] 执行异常" in txt and tool in txt) or ("[tool] "+tool+" 参数/初始化失败" in txt): return False
        time.sleep(.3)
    return False

def _lookup(data, path):
    cur=data
    for part in path.replace('[','.').replace(']','').split('.'):
        if part=='': continue
        cur=cur[int(part)] if isinstance(cur,list) else cur[part]
    return cur

def _check_value(actual, op, expected):
    if op=='eq': return actual==expected
    if op=='ne': return actual!=expected
    if op=='lt': return actual<expected
    if op=='le': return actual<=expected
    if op=='gt': return actual>expected
    if op=='ge': return actual>=expected
    raise ValueError('unknown op '+op)

def run_scenario(path, input_x=1742, input_y=1477):
    import json, time
    data=json.loads(Path(path).read_text(encoding="utf-8"))
    steps=data.get("steps",[]) if isinstance(data,dict) else data
    checks=data.get("checks",[]) if isinstance(data,dict) else []
    report={"scenario":str(path),"started":time.strftime("%Y-%m-%d %H:%M:%S"),"steps":[],"checks":[]}
    ok_all=True
    for st in steps:
        if "sleep" in st: time.sleep(float(st["sleep"])); continue
        ok=send_tool(st["tool"],st.get("args"),input_x,input_y,st.get("timeout",15))
        report["steps"].append({"name":st.get("name",st["tool"]),"tool":st["tool"],"ok":ok}); ok_all &= ok
        if not ok and st.get("stop_on_fail",True): break
    for c in checks:
        actual=_lookup(json.loads(Path(c["file"]).read_text(encoding="utf-8")),c["path"])
        expected=c.get("value")
        if "ref" in c:
            expected=_lookup(json.loads(Path(c["ref"]["file"]).read_text(encoding="utf-8")),c["ref"]["path"])
        ok=_check_value(actual,c["op"],expected); ok_all &= ok
        report["checks"].append({"path":c["path"],"op":c["op"],"expected":expected,"actual":actual,"ok":ok})
    report["ok"]=ok_all; report["finished"]=time.strftime("%Y-%m-%d %H:%M:%S")
    outp=ROOT/"tools"/("e2e-report-"+time.strftime("%Y%m%d-%H%M%S")+".json")
    outp.write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding="utf-8")
    print(json.dumps(report,ensure_ascii=False)); print("report",outp)
    return 0 if ok_all else 1

def main():
    ap=argparse.ArgumentParser(); sub=ap.add_subparsers(dest="cmd",required=True)
    sub.add_parser("status"); sub.add_parser("snapshot"); sub.add_parser("launch"); sub.add_parser("wait"); sub.add_parser("stop")
    r=sub.add_parser("restore"); r.add_argument("snapshot_dir")
    sc=sub.add_parser("run"); sc.add_argument("scenario"); sc.add_argument("--input-x",type=int,default=1742); sc.add_argument("--input-y",type=int,default=1477)
    a=ap.parse_args()
    if a.cmd=="status": print(json.dumps({"pids":pids(),"state":json.loads(STATE.read_text()) if STATE.exists() else None}))
    elif a.cmd=="snapshot": snapshot()
    elif a.cmd=="restore": restore(a.snapshot_dir)
    elif a.cmd=="launch": launch()
    elif a.cmd=="wait": wait_loaded(int(json.loads(STATE.read_text())["pid"]))
    elif a.cmd=="stop": stop_own()
    elif a.cmd=="run": raise SystemExit(run_scenario(a.scenario,a.input_x,a.input_y))

if __name__=="__main__": main()
