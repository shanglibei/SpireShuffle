"""Create the standalone SpireShuffle release and optional local test fixtures."""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import tempfile
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parent
MOD = "SpireShuffle"
RELEASE = Path("bin", "Release", "net9.0")
FILES = ("SpireShuffle.dll", "SpireShuffle.json", "SpireShuffle.cfg")
NOTICES = ("LICENSE", "THIRD_PARTY_NOTICES.md")


def pack(source: Path, dest: Path) -> Path:
    info = json.loads((source / "SpireShuffle.json").read_text(encoding="utf-8-sig"))
    version = info.get("version", "")
    if (info.get("id") != MOD or info.get("has_dll") is not True
            or info.get("has_pck") is not False or not re.fullmatch(r"\d+\.\d+\.\d+", version)):
        raise ValueError("Invalid release manifest")
    files = [source / name for name in FILES] + [ROOT / name for name in NOTICES]
    entries = {f"mods/{MOD}/{f.name}": f.read_bytes() for f in files}
    if not all(entries.values()):
        raise ValueError("Empty release file")
    dest.mkdir(parents=True, exist_ok=True)
    target = dest / f"{MOD}-{version}.zip"
    with tempfile.TemporaryDirectory(dir=dest) as staging:
        temp = Path(staging) / target.name
        with ZipFile(temp, "w") as archive:
            for name, payload in entries.items():
                # Stable metadata regardless of machine, build time and file permissions.
                item = ZipInfo(name, date_time=(1980, 1, 1, 0, 0, 0))
                item.create_system = 3
                item.external_attr = 0o100644 << 16
                archive.writestr(item, payload, compress_type=ZIP_DEFLATED, compresslevel=9)
        with ZipFile(temp) as archive:
            if archive.namelist() != list(entries) or archive.testzip() is not None:
                raise ValueError("Invalid ZIP entries")
            for name, payload in entries.items():
                if archive.read(name) != payload:
                    raise ValueError(f"ZIP content mismatch for {name}")
        os.replace(temp, target)
    return target


def stage_tests(archive: Path, base: Path) -> None:
    # Keep the test runner and its local dependencies outside the distribution.
    mods = base / "mods"
    if mods.exists() and any(p.name != MOD for p in mods.iterdir()):
        raise ValueError("Use a separate fixture directory containing only SpireShuffle")
    base.mkdir(parents=True, exist_ok=True)
    for path in (ROOT / "Verify" / RELEASE).iterdir():
        if path.name == "SpireShuffle.dll" or not path.is_file():
            continue
        if path.suffix == ".dll" or path.name in ("Verify.deps.json", "Verify.runtimeconfig.json"):
            shutil.copy2(path, base / path.name)
    with ZipFile(archive) as packed:
        packed.extractall(base)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=ROOT / MOD / RELEASE,
                        help="Folder with the three built mod files")
    parser.add_argument("--dest", type=Path, default=ROOT / "packages")
    parser.add_argument("--fixtures", type=Path, help="Local directory for the Verify runner")
    args = parser.parse_args()
    archive = pack(args.source.resolve(), args.dest.resolve())
    if args.fixtures:
        stage_tests(archive, args.fixtures.resolve())
    print("Packed", archive)


if __name__ == "__main__":
    main()
