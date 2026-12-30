"""Compile Atlas Core, RopeWerks and the test robot, and pack them. What has not changed since last time is not compiled again.
Results land in run/ (Git ignores it): run/dist/RopeWerks_VERSION.zip is what players get, run/test/ropewerks-robot.zip only ever goes onto a test server.
Atlas Core is taken from the vs-atlas-core folder beside this one, or from ATLAS_CORE."""
import hashlib, io, json, os, re, shutil, subprocess, sys, tarfile, zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
GAME = Path(os.environ.get("VINTAGE_STORY") or Path(os.environ["APPDATA"]) / "Vintagestory")
ATLAS = Path(os.environ.get("ATLAS_CORE", REPO.parent / "vs-atlas-core")) / "AtlasCore"
MOD, ROBOT = REPO / "RopeWerks", REPO / "tests/RopeRobot"
WORK, DIST, TEST = REPO / "run/build", REPO / "run/dist", REPO / "run/test"
API = [GAME / "VintagestoryAPI.dll", GAME / "Lib/protobuf-net.dll", GAME / "Lib/cairo-sharp.dll", GAME / "Mods/VSSurvivalMod.dll"]
MORE = [GAME / "VintagestoryLib.dll", GAME / "Mods/VSEssentials.dll", GAME / "Lib/0Harmony.dll"]
LIBS = [GAME / f"Lib/{n}.dll" for n in ("Newtonsoft.Json", "OpenTK.Mathematics", "OpenTK.Graphics")]
IDLE = getattr(subprocess, "IDLE_PRIORITY_CLASS", 0)          # this computer has other work to do as well


def info(root): return json.loads((root / "modinfo.json").read_text("utf-8"))
def age(v): n, _, pre = v.partition("-"); return [int(x) for x in n.split(".")], not pre, [int(x) if x.isdigit() else 0 for x in pre.split(".")]          # a release is newer than its candidates


def compile_mod(name, root, refs, strict=False, work=None):
    WORK = work or globals()["WORK"]
    raw = info(root)["version"]; number = ".".join((raw.partition("-")[0].split(".") + ["0"] * 4)[:4]); src = root / "src" if (root / "src").exists() else root
    out = WORK / "out" / name; dll = out / f"{name}.dll"; mark = out / "made-from"; seen = hashlib.sha256(f"{raw} {strict} no-symbols".encode())
    for f in sorted(src.rglob("*.cs")) + [Path(r) for r in refs]: seen.update(str(f).encode()); seen.update(f.read_bytes())
    if dll.exists() and mark.exists() and mark.read_text() == seen.hexdigest(): return dll
    d = WORK / "obj" / name; d.mkdir(parents=True, exist_ok=True)
    (d / f"{name}.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework><ImplicitUsings>disable</ImplicitUsings><Nullable>disable</Nullable><AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <AssemblyName>{name}</AssemblyName><AssemblyVersion>{number}</AssemblyVersion><FileVersion>{number}</FileVersion><InformationalVersion>{raw}</InformationalVersion>
    <IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion><EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath><GenerateDependencyFile>false</GenerateDependencyFile>
    <DebugType>none</DebugType><DebugSymbols>false</DebugSymbols>
  </PropertyGroup>
  <ItemGroup><Compile Include="{src}\\**\\*.cs" />{"".join(f'<Reference Include="{r}" Private="false" />' for r in refs)}</ItemGroup>
</Project>""", "utf-8")
    # Compiling leaves folders behind wherever TEMP is. Here they go with it.
    tmp = WORK / f"tmp-{os.getpid()}"; tmp.mkdir(exist_ok=True)
    try: r = subprocess.run(["dotnet", "build", str(d), "-c", "Release", "-o", str(out), "--nologo", "-v", "q", "-p:UseSharedCompilation=false", "-nodeReuse:false", *(["-warnaserror"] if strict else [])], capture_output=True, text=True, creationflags=IDLE, env={**os.environ, "TEMP": str(tmp), "TMP": str(tmp)})
    finally: shutil.rmtree(tmp, ignore_errors=True)
    if r.returncode: sys.exit(f"{name} does not compile\n" + "\n".join(sorted({l.strip()[:300] for l in r.stdout.splitlines() if "error" in l or "warn" in l}) or [r.stdout, r.stderr]))
    mark.write_text(seen.hexdigest()); print(f"compiled {name} {raw}", flush=True)
    return dll


def tells(path):
    """Which files in a ZIP name a folder of the computer it was built on. A compiler likes to write that into a DLL."""
    here = {s for p in (REPO, REPO.parent, Path.home()) for s in (str(p), p.as_posix())}; marks = [m for s in here for m in (s.lower().encode(), s.lower().encode("utf-16-le"))]
    with zipfile.ZipFile(path) as z: return [n for n in z.namelist() if any(m in z.read(n).lower() for m in marks)]


def pack(to, root, dll):
    """Whoever copies the ZIP meanwhile gets the old one or the new one, never half of one."""
    to.parent.mkdir(parents=True, exist_ok=True); done, to = to, to.with_name(f"{to.name}.{os.getpid()}.part")
    with zipfile.ZipFile(to, "w", zipfile.ZIP_DEFLATED) as z:
        z.write(dll, dll.name); z.write(root / "modinfo.json", "modinfo.json")
        for f, name in ((root / "modicon.png", "modicon.png"), (root.parent / "LICENSE", "LICENSE.txt")):
            if f.exists(): z.write(f, name)
        for f in sorted((root / "assets").rglob("*")) if (root / "assets").exists() else ():
            if f.is_file(): z.write(f, f.relative_to(root).as_posix())
    if bad := tells(to): to.unlink(); sys.exit(f"{done.name} would name a folder of this computer: {', '.join(bad)}")
    os.replace(to, done); return done


def build():
    """The ZIPs a test server needs: Atlas Core, RopeWerks, the robot."""
    need, have = info(MOD)["dependencies"]["atlasphysics"], info(ATLAS)["version"]
    if age(have) < age(need): sys.exit(f"RopeWerks needs Atlas Core {need} or newer, but the one in reach is {have}. Check out the right branch there or set ATLAS_CORE.")
    atlas = compile_mod("AtlasCore", ATLAS, API[:2] + API[3:] + MORE + LIBS)
    ropes = compile_mod("RopeWerks", MOD, API + [MORE[1], atlas], strict=True)
    robot = compile_mod("RopeRobot", ROBOT, API + MORE + [atlas, ropes])
    return [pack(TEST / "atlasphysics.zip", ATLAS, atlas), pack(DIST / f"RopeWerks_{info(MOD)['version']}.zip", MOD, ropes), pack(TEST / "ropewerks-robot.zip", ROBOT, robot)]


def before(tag):
    """The same for a version that is out already, from the history of this repository, with the Atlas Core it asked for and the small mod that builds a world with it."""
    if not re.fullmatch(r"v\d[\w.-]*", tag) or ".." in tag: sys.exit(f"{tag} is no version. They look like v0.1.0-rc.10.")        # it names a folder that is cleared below
    root = REPO / "run/before" / tag; done, mark = [root / "atlasphysics.zip", root / f"RopeWerks_{tag[1:]}.zip", root / "rope-old.zip"], root / "made-from"; seen = hashlib.sha256(tag.encode())
    for f in [Path(__file__), *sorted((REPO / "tests/RopeOld").rglob("*"))]: seen.update(f.read_bytes() if f.is_file() else b"")
    if mark.exists() and mark.read_text() == seen.hexdigest() and all(z.exists() for z in done): return done
    for d in ("ropes", "atlas", "build"): shutil.rmtree(root / d, ignore_errors=True)
    def source(repo, tag, to, *what):
        to.mkdir(parents=True, exist_ok=True); tar = subprocess.run(["git", "-C", str(repo), "archive", tag, *what], capture_output=True)
        if tar.returncode: sys.exit(f"{repo.name} has no {tag} here. git fetch --tags brings it.")
        with tarfile.open(fileobj=io.BytesIO(tar.stdout)) as t: t.extractall(to, filter="data")
    source(REPO, tag, root / "ropes", "RopeWerks", "LICENSE"); mod = root / "ropes/RopeWerks"; needs = "v" + info(mod)["dependencies"]["atlasphysics"]; source(ATLAS.parent, needs, root / "atlas", "AtlasCore", "LICENSE"); core = root / "atlas/AtlasCore"; work = root / "build"
    atlas = compile_mod("AtlasCore", core, API[:2] + API[3:] + MORE + LIBS, work=work); ropes = compile_mod("RopeWerks", mod, API + [MORE[1], atlas], work=work); maker = compile_mod("RopeOld", REPO / "tests/RopeOld", API + MORE + [atlas, ropes], work=work)
    for z, of, dll in zip(done, (core, mod, REPO / "tests/RopeOld"), (atlas, ropes, maker)): pack(z, of, dll)
    # Three ZIPs are all that anybody needs from here on. The sources are in the history.
    for d in ("ropes", "atlas", "build"): shutil.rmtree(root / d, ignore_errors=True)
    mark.write_text(seen.hexdigest()); return done


if __name__ == "__main__":
    for z in build(): print(hashlib.sha256(z.read_bytes()).hexdigest(), z.name)
