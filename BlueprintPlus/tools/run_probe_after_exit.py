import subprocess, sys, time, datetime
from pathlib import Path
HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
LOG = HERE / "probe-after-exit.log"
CREATE_NO_WINDOW = 0x08000000

def log(msg):
    line = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S ") + msg
    with LOG.open("a", encoding="utf-8") as f:
        f.write(line + "\n")
    print(line, flush=True)

def game_running():
    try:
        out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq DSPGAME.exe", "/NH"], capture_output=True,
                             creationflags=CREATE_NO_WINDOW, timeout=10).stdout
        return b"DSPGAME.exe" in out
    except Exception:
        return True

def main():
    log("waiting for DSPGAME to exit before deploying/probing")
    stable = 0
    while True:
        if game_running():
            stable = 0
        else:
            stable += 1
            if stable >= 2:
                break
        time.sleep(1.5)
    log("DSPGAME exited; deploying dist to TEST")
    s = subprocess.run([sys.executable, str(HERE / "sync_dist_r2.py")], cwd=str(ROOT), capture_output=True)
    log("sync rc=" + str(s.returncode))
    if s.returncode != 0:
        log("sync stderr: " + s.stderr.decode("utf-8", "replace")[-500:])
        return 1
    log("running live probe")
    p = subprocess.run([sys.executable, str(ROOT / "tests" / "LiveProbe" / "run_live_probe.py")], cwd=str(ROOT), capture_output=True)
    (HERE / "probe-after-exit-run.txt").write_bytes(p.stdout + b"\n--- STDERR ---\n" + p.stderr)
    log("probe rc=" + str(p.returncode))
    for raw in p.stdout.splitlines():
        line = raw.decode("utf-8", "replace")
        if any(k in line for k in ("probe_summary", "out:", "elapsed_sec", "LIVE PROBE NOT ACCEPTED", "saves_unchanged")):
            log("  " + line.strip())
    return 0

if __name__ == "__main__":
    sys.exit(main())
