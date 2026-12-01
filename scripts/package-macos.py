#!/usr/bin/env python3
"""Package a self-contained macOS publish directory as a SnipIt.app archive."""

import argparse
import io
import json
import plistlib
import re
import struct
import tarfile
from pathlib import Path


def package(publish: Path, output: Path, arch: str, version: str | None) -> None:
    repo = Path(__file__).resolve().parent.parent
    executable = "SnipIt-Avalonia"
    with (publish / executable).open("rb") as launcher:
        magic, cpu = struct.unpack("<II", launcher.read(8))
    if magic != 0xFEEDFACF or cpu != {"x64": 0x01000007, "arm64": 0x0100000C}[arch]:
        raise ValueError(f"The launcher is not a macOS {arch} Mach-O executable.")

    dependencies = json.loads((publish / f"{executable}.deps.json").read_text(encoding="utf-8"))
    entry = next((key for key in dependencies["libraries"] if key.startswith(f"{executable}/")), "")
    build_version = re.fullmatch(r"(\d+\.\d+\.\d+)(?:[-+].+)?", entry.partition("/")[2])
    if build_version is None or version is not None and version != build_version[1]:
        raise ValueError("The publish directory must contain a matching three-part SnipIt version.")
    version = build_version[1]
    plist = plistlib.dumps({
        "CFBundleDisplayName": "SnipIt",
        "CFBundleExecutable": executable,
        "CFBundleIconFile": "SnipIt",
        "CFBundleIdentifier": "com.github.insun2721.snipit",
        "CFBundleName": "SnipIt",
        "CFBundlePackageType": "APPL",
        "CFBundleShortVersionString": version,
        "CFBundleVersion": version,
        "NSHighResolutionCapable": True,
    })

    root = "SnipIt.app/Contents"
    output.parent.mkdir(parents=True, exist_ok=True)
    with tarfile.open(output, "w:gz", compresslevel=5) as archive:
        def add(name: str, data: bytes, mode: int = 0o644) -> None:
            info = tarfile.TarInfo(f"{root}/{name}")
            info.size = len(data)
            info.mode = mode
            archive.addfile(info, io.BytesIO(data))

        add("Info.plist", plist)
        add("Resources/SnipIt.icns", (repo / "src.Avalonia/Assets/SnipIt.icns").read_bytes())
        add("Resources/LICENSE", (repo / "LICENSE").read_bytes())
        for path in sorted(publish.rglob("*")):
            if path.is_file() and path.suffix != ".pdb":
                relative = path.relative_to(publish).as_posix()
                add(f"MacOS/{relative}", path.read_bytes(), 0o755 if relative == executable else 0o644)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("publish", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--arch", required=True, choices=("x64", "arm64"))
    parser.add_argument("--version", help="Verify the version from the published app.")
    args = parser.parse_args()
    package(args.publish, args.output, args.arch, args.version)
