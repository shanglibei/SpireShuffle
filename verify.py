"""Silent Windows build, packaging and managed regression tests. No game executable."""
import argparse
import ctypes
import os
from pathlib import Path
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parent
SCRATCH = ROOT / "checks"
LOGS = SCRATCH / "logs"
FIXTURES = SCRATCH / "fixtures"

def main():
    p = argparse.ArgumentParser()
    p.add_argument("--game-dir", default=os.environ.get("STS2_GAME_DIR"))
    p.add_argument("--dotnet", default=shutil.which("dotnet"))
    p.add_argument("--full", action="store_true")
    args = p.parse_args()
    if os.name != "nt" or not args.game_dir or not args.dotnet:
        p.error("Use Windows, --game-dir and a .NET 9 SDK (--dotnet or PATH).")
    game = Path(args.game_dir).resolve()
    dotnet = Path(args.dotnet).resolve()
    if not (game / "data_sts2_windows_x86_64" / "sts2.dll").is_file() or not dotnet.is_file():
        p.error("Check the path to the game and the .NET 9 SDK.")
    LOGS.mkdir(exist_ok=True, parents=True)
    ctypes.windll.kernel32.SetErrorMode(0x0001 | 0x0002 | 0x8000)
    env = os.environ.copy()
    env.update({
        "STS2_GAME_DIR": str(game), "DOTNET_ROOT": str(dotnet.parent),
        "DOTNET_CLI_HOME": str(SCRATCH / "cli"), "NUGET_PACKAGES": str(SCRATCH / "nuget"),
        "DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_NOLOGO": "1", "MSBUILDDISABLENODEREUSE": "1",
        "DOTNET_EnableDiagnostics": "0", "DOTNET_DbgEnableMiniDump": "0",
        "GODOT_AUDIO_DRIVER": "Dummy", "GODOT_DISPLAY_DRIVER": "headless", "GODOT_HEADLESS": "1",
    })

    def execute(name, argv, cwd=ROOT):
        with (LOGS / (name + ".log")).open("wb") as out:
            result = subprocess.run(argv, cwd=cwd, env=env, timeout=1800, stdin=subprocess.DEVNULL,
                                    stdout=out, stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
        if result.returncode != 0:
            raise SystemExit(f"Failed. See {LOGS / (name + '.log')}")

    execute("build", [dotnet, "build", "Verify/Verify.csproj", "-c", "Release",
                      "--nologo", "-p:UseSharedCompilation=false", "-p:GameDir=" + str(game)])
    execute("package", [sys.executable, ROOT / "package.py", "--fixtures", FIXTURES])
    def check(name, *arguments):
        execute(name, [dotnet, FIXTURES / "Verify.dll", *arguments], cwd=FIXTURES)

    check("adapters", "--adapters")
    runs = "1000" if args.full else "10"
    check("shuffle", runs, runs, "--examples")
    stages = ["save", "coop", "played-cards", "benefit-cards", "status-cards",
              "QUQUQU", "QUQUQU2", "ALLBOSS", "ALLELITE", "20HP00000738"]
    if args.full:
        stages.extend(["groups", "finales,ALLBOSS", "finales,ALLELITE", "finales,QUQUQU", "finales,QUQUQU2"])
    check("lifecycle", "--lifecycle", *stages)
    print("PASS", LOGS)

if __name__ == "__main__":
    main()
