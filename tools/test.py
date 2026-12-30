"""Check RopeWerks on a real, throwaway server: only the game, Atlas Core and this mod, a new world, a player who is not really there.
Usage: test.py            every part
       test.py ring winch only these
       test.py --repeat 3 ring        --zip FILE: another build of the mod than the one in this folder
The parts do not need each other. They are shared out over as many servers as the computer has room for at the moment (JOBS says how many), and never more than three:
other work goes on here too. The robot steps the physics itself, so a busy computer makes a run longer but not wrong.
'restart' stops the server half way and starts it again from the save. 'upgrade' does the same, but the world is built and saved by a version that is out already (--from v0.1.0-rc.9).
Nothing of the player's own game is touched."""
import argparse, ctypes, json, os, re, shutil, socket, subprocess, sys, tempfile, threading, time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent)); import build
OURS = ("ropewerks", "atlasphysics", "roperobot", "ropes")


# How long each takes about, to share them out evenly.
TAKES = dict(ring=45, bridge=45, lash=14, winch=12, haul=16, snug=16, tie=8, knot=8, shaft=14, cost=8, hook=5, cut=4, cable=20, ropeway=10, boxes=20, grapnel=20, restart=45, upgrade=50, switch=70)


def port(taken=set(), lock=threading.Lock()):
    with lock:
        while True:
            with socket.socket() as s: s.bind(("127.0.0.1", 0)); p = s.getsockname()[1]
            if p not in taken: taken.add(p); return p


def room():
    """How many servers the computer has room for: a gigabyte and a half each on top of two that stay free, and none beside the first while the processor is full."""
    if os.environ.get("JOBS"): return max(1, int(os.environ["JOBS"]))
    class Memory(ctypes.Structure): _fields_ = [("size", ctypes.c_ulong), ("load", ctypes.c_ulong)] + [(n, ctypes.c_ulonglong) for n in "total free pages freepages virtual freevirtual extended".split()]
    m = Memory(size=ctypes.sizeof(Memory)); ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(m))
    def times(): t = [ctypes.c_ulonglong() for _ in range(3)]; ctypes.windll.kernel32.GetSystemTimes(*map(ctypes.byref, t)); return [x.value for x in t]
    a = times(); time.sleep(1); b = times(); idle, busy = b[0] - a[0], b[1] + b[2] - a[1] - a[2]
    return 1 if idle < busy * .15 else max(1, min(3, int((m.free / 2**30 - 2) / 1.5)))


class Server:
    def __init__(self, zips):
        build.TEST.mkdir(parents=True, exist_ok=True); self.data = Path(tempfile.mkdtemp(prefix="server-", dir=build.TEST)); self.port = port(); (self.data / "tmp").mkdir()
        env = {k: v for k, v in os.environ.items() if not k.upper().startswith(("VSLIVE_", "DOTNET_STARTUP", "DOTNET_MODIF"))}; env.update(APPDATA=str(self.data), LOCALAPPDATA=str(self.data), TEMP=str(self.data / "tmp"), TMP=str(self.data / "tmp"), ROPE_TEST="1")
        self.cmd = [str(build.GAME / "VintagestoryServer.exe"), "--dataPath", str(self.data)]; self.opt = dict(cwd=self.data, env=env, creationflags=subprocess.CREATE_NO_WINDOW | build.IDLE)
        subprocess.run([*self.cmd, "--genconfig"], **self.opt, timeout=120, capture_output=True, check=True); p = self.data / "serverconfig.json"; c = json.loads(p.read_text("utf-8-sig"))
        c.update(AdvertiseServer=False, VerifyPlayerAuth=False, Ip="127.0.0.1", Port=self.port, Upnp=False); c["WorldConfig"].update(WorldName="ropetest", PlayStyle="creativebuilding", WorldType="superflat"); p.write_text(json.dumps(c, indent=2), "utf-8")
        (self.data / "Mods").mkdir(exist_ok=True); [shutil.copyfile(z, self.data / "Mods" / z.name) for z in zips]

    def run(self, parts, seconds, **more):
        """Starts, does these parts, stops. Gives back what the log says."""
        opt = {**self.opt, "env": {**self.opt["env"], **more}}
        log = self.data / "Logs/server-main.log"; log.unlink(missing_ok=True); read = lambda: log.read_text("utf-8-sig", "replace") if log.is_file() else ""
        with (self.data / "console.txt").open("wb") as con: s = subprocess.Popen([*self.cmd, "--ip", "127.0.0.1", "--port", str(self.port)], **opt, stdin=subprocess.PIPE, stdout=con, stderr=subprocess.STDOUT)
        def say(t): s.stdin.write((t + "\r\n").encode()); s.stdin.flush()
        def wait(t, sec):
            end = time.monotonic() + sec
            while time.monotonic() < end and s.poll() is None and "[Fatal]" not in read():
                if t in read(): return True
                time.sleep(.2)
            return t in read()
        ok = False
        try:
            if wait("Dedicated Server now running", 240): say("/ropetest " + ",".join(parts)); ok = wait("[ropetest] DONE", seconds)
        finally:
            if s.poll() is None:
                say("/stop")
                try: s.wait(60)
                except subprocess.TimeoutExpired: s.kill(); s.wait()
        text = read(); return text if ok and s.returncode == 0 else text + "\n[ropetest] FAIL the server came to an end by itself: ran to the end {}, exit {}\n".format(ok, s.returncode)


    def leave(self, bad, keep, say):
        """What stays of it: nothing. After a failure the logs. The unpacked mods alone are six hundred files. With --keep everything."""
        if keep: say("  the server's folder stays: " + self.data.relative_to(build.REPO).as_posix()); return
        if not bad: shutil.rmtree(self.data, ignore_errors=True); return
        for f in self.data.iterdir():
            if f.name in ("Logs", "console.txt"): continue
            shutil.rmtree(f, ignore_errors=True) if f.is_dir() else f.unlink(missing_ok=True)
        say("  the server's logs stay: " + self.data.relative_to(build.REPO).as_posix() + ". --keep keeps its world as well")


def judge(text, say):
    """What it says, and how many passed and failed. An error of ours in the log is a failure too."""
    good = bad = 0
    for l in text.splitlines():
        if "[ropetest]" in l: say("  " + l[l.index("[ropetest]") + 11:][:600])
        good += "[ropetest] PASS" in l; bad += "[ropetest] FAIL" in l
        if re.search(r"\[(Error|Fatal|Warning)\]|Exception", l) and any(o in l.lower() for o in OURS) and "[ropetest]" not in l and "overloaded" not in l.lower(): bad += 1; say("  FAIL in the log: " + l[:400])
    return good, bad


def one(parts, zips, keep, screen=threading.Lock()):
    """One server with these parts. A restart needs the same one twice."""
    t0 = time.monotonic(); lines = []; server = Server(zips); good = bad = 0; again = "restart" in parts; whole = False
    try:
        for r in [[p for p in parts if p != "restart"] + ["before"] * again] + [["after"]] * again: g, b = judge(server.run(r, 900), lines.append); good += g; bad += b
        whole = True
    finally: server.leave(bad or not whole, keep, lines.append)
    with screen: print("\n".join([f"=== {' '.join(parts)}, {time.monotonic() - t0:.0f} s", *lines]), flush=True)
    return good, bad


def upgrade(zips, tag, keep, screen=threading.Lock()):
    """The version before builds a world, and this one opens it."""
    t0 = time.monotonic(); lines = []; old = build.before(tag); server = Server(old); g = b = 0; whole = False
    try:
        g, b = judge("\n".join(l for l in server.run(["old"], 300).splitlines() if "[ropetest]" in l), lines.append)
        for z in old: (server.data / "Mods" / z.name).unlink()
        for z in zips: shutil.copyfile(z, server.data / "Mods" / z.name)
        if not b: more = judge(server.run(["upgraded"], 300), lines.append); g += more[0]; b += more[1]
        whole = True
    finally: server.leave(b or not whole, keep, lines.append)
    with screen: print("\n".join([f"=== upgrade from {tag}, {time.monotonic() - t0:.0f} s", *lines]), flush=True)
    return g, b


def switch(zips, keep, screen=threading.Lock()):
    """A world with the mod, the same one with the mod switched off, and with it once more."""
    t0 = time.monotonic(); lines = []; server = Server(zips); g = b = 0; whole = False
    try:
        for part, more in (("before", {}), ("resting", dict(ROPE_RESTS="1")), ("after", {})):
            if not b: x = judge(server.run([part], 300, **more), lines.append); g += x[0]; b += x[1]
        whole = True
    finally: server.leave(b or not whole, keep, lines.append)
    with screen: print("\n".join([f"=== switched off and on again, {time.monotonic() - t0:.0f} s", *lines]), flush=True)
    return g, b


def main():
    a = argparse.ArgumentParser(); a.add_argument("parts", nargs="*", default=[]); a.add_argument("--repeat", type=int, default=1); a.add_argument("--keep", action="store_true"); a.add_argument("--zip", type=Path); a.add_argument("--from", dest="old", default="v0.1.0-rc.10"); a = a.parse_args()
    if unknown := set(a.parts) - TAKES.keys(): sys.exit(f"no such part: {', '.join(unknown)}. There are {', '.join(TAKES)}")
    zips = build.build(); jobs = room(); all_parts = sorted((a.parts or list(TAKES)) * a.repeat, key=lambda p: -TAKES[p]); shares = [[] for _ in range(min(jobs, len(all_parts)))]
    if a.zip: zips[1] = a.zip
    ups, offs = ([p for p in all_parts if p == name] for name in ("upgrade", "switch")); all_parts = [p for p in all_parts if p not in ("upgrade", "switch")]          # always by themselves: they start a server more than once
    for p in all_parts:                                  # the longest first, each to the server with the least to do. The same part twice needs a second world.
        if not (free := [s for s in shares if p not in s]): shares.append([]); free = shares[-1:]
        min(free, key=lambda s: sum(TAKES[q] for q in s)).append(p)
    with ThreadPoolExecutor(jobs) as pool: said = list(pool.map(lambda s: one(s, zips, a.keep), [s for s in shares if s])) + [upgrade(zips, a.old, a.keep) for _ in ups] + [switch(zips, a.keep) for _ in offs]
    good, bad = sum(g for g, _ in said), sum(b for _, b in said); print(f"{good} passed, {bad} failed, on {jobs} servers at a time"); sys.exit(1 if bad or not good else 0)


if __name__ == "__main__": main()
