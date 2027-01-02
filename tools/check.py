"""Fast offline unit checks for RopeWerks (no VS dedicated server required). Compiles RopeWerks sources + tests/Offline/Checks.cs and executes."""
import os, shutil, subprocess, sys
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import build

REPO = build.REPO
OUT = build.WORK / "out/OfflineChecks"
OBJ = build.WORK / "obj/OfflineChecks"


def main():
    atlas = build.compile_mod("AtlasCore", build.ATLAS, build.API[:2] + build.API[3:] + build.MORE + build.LIBS)
    refs = build.API + [build.MORE[1], atlas]
    OBJ.mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    (OBJ / "OfflineChecks.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>disable</ImplicitUsings>
    <Nullable>disable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="{build.MOD / 'src'}\\**\\*.cs" />
    <Compile Include="{REPO / 'tests/Offline/Checks.cs'}" />
    {"".join(f'<Reference Include="{r}" />' for r in refs)}
  </ItemGroup>
</Project>""", "utf-8")
    tmp = build.WORK / f"tmp-check-{os.getpid()}"
    tmp.mkdir(exist_ok=True)
    try:
        r = subprocess.run(
            ["dotnet", "build", str(OBJ), "-c", "Release", "-o", str(OUT), "--nologo", "-v", "q", "-p:UseSharedCompilation=false", "-nodeReuse:false", "-warnaserror"],
            capture_output=True, text=True, env={**os.environ, "TEMP": str(tmp), "TMP": str(tmp)},
        )
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    if r.returncode:
        print(r.stdout + r.stderr, file=sys.stderr)
        sys.exit(r.returncode)
    run = subprocess.run([str(OUT / "OfflineChecks.exe")], capture_output=True, text=True)
    print(run.stdout + run.stderr, end="", flush=True)
    sys.exit(run.returncode)


if __name__ == "__main__":
    main()
