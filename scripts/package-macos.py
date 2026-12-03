#!/usr/bin/env python3
"""Package a self-contained macOS publish directory as a SnipIt.app archive."""

import argparse
import hashlib
import io
import json
import os
import plistlib
import re
import shutil
import struct
import subprocess
import tarfile
import tempfile
from pathlib import Path

# A release signs the app with the same certificate every time (see sign_bundle). macOS then recognises an
# updated SnipIt as the same app, so the screen recording permission granted once stays in place.
SIGNING_FOLDER = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "SnipIt-release-tools"


def package(publish: Path, output: Path, arch: str, version: str | None, sign: bool = False) -> None:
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

    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as staging:
        bundle = Path(staging) / "SnipIt.app"
        contents = bundle / "Contents"

        def put(name: str, data: bytes) -> None:
            path = contents / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data)

        put("Info.plist", plist)
        put("Resources/SnipIt.icns", (repo / "src.Avalonia/Assets/SnipIt.icns").read_bytes())
        put("Resources/LICENSE", (repo / "LICENSE").read_bytes())
        for path in sorted(publish.rglob("*")):
            if path.is_file() and path.suffix != ".pdb":
                put(f"MacOS/{path.relative_to(publish).as_posix()}", path.read_bytes())
        if sign:
            sign_bundle(bundle)

        with tarfile.open(output, "w:gz", compresslevel=5) as archive:
            for path in sorted(bundle.rglob("*")):
                if not path.is_file():
                    continue
                name = path.relative_to(bundle.parent).as_posix()
                info = tarfile.TarInfo(name)
                info.size = path.stat().st_size
                info.mode = 0o755 if name == f"SnipIt.app/Contents/MacOS/{executable}" else 0o644
                with path.open("rb") as data:
                    archive.addfile(info, data)


def sign_bundle(bundle: Path) -> None:
    """Signs every library and the app with the release certificate kept outside the repository."""
    tool = shutil.which("rcodesign") or str(SIGNING_FOLDER / ("rcodesign.exe" if os.name == "nt" else "rcodesign"))
    certificate = SIGNING_FOLDER / "macos-signing" / "snipit-signing.crt"
    key = SIGNING_FOLDER / "macos-signing" / "snipit-signing.key"
    if not Path(tool).exists() or not certificate.exists() or not key.exists():
        raise FileNotFoundError(f"Signing needs rcodesign and the SnipIt certificate under {SIGNING_FOLDER}.")
    sign = [tool, "sign", "--pem-file", str(certificate), "--pem-file", str(key)]
    subprocess.run([*sign, str(bundle)], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    # rcodesign signs the libraries but leaves out of the app's seal the .NET assemblies and settings that sit beside
    # them in Contents/MacOS, and macOS would report those as files added to a signed app. Their digests are added to
    # the sealed resources, and the launcher is signed again on its own with that list and the Info.plist.
    contents = bundle / "Contents"
    resources = contents / "_CodeSignature" / "CodeResources"
    sealed = plistlib.loads(resources.read_bytes())
    files2 = sealed.setdefault("files2", {})
    for path in sorted((contents / "MacOS").rglob("*")):
        name = path.relative_to(contents).as_posix()
        if path.is_file() and name not in files2 and name != "MacOS/SnipIt-Avalonia" and not is_macho(path):
            data = path.read_bytes()
            files2[name] = {"hash": hashlib.sha1(data).digest(), "hash2": hashlib.sha256(data).digest()}
    resources.write_bytes(plistlib.dumps(sealed, fmt=plistlib.FMT_XML))
    # Paths relative to the bundle's folder: rcodesign would read a Windows drive letter as a "scope:" prefix.
    subprocess.run([*sign, "--binary-identifier", plistlib.loads((contents / "Info.plist").read_bytes())["CFBundleIdentifier"],
                    "--code-resources-file", "SnipIt.app/Contents/_CodeSignature/CodeResources",
                    "--info-plist-file", "SnipIt.app/Contents/Info.plist", "SnipIt.app/Contents/MacOS/SnipIt-Avalonia"],
                   check=True, cwd=bundle.parent, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def is_macho(path: Path) -> bool:
    with path.open("rb") as file:
        magic = file.read(4)
    return magic.hex() in ("cffaedfe", "cefaedfe", "cafebabe", "bebafeca")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("publish", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--arch", required=True, choices=("x64", "arm64"))
    parser.add_argument("--version", help="Verify the version from the published app.")
    parser.add_argument("--sign", action="store_true", help="Sign with the release certificate (see SIGNING_FOLDER).")
    args = parser.parse_args()
    package(args.publish, args.output, args.arch, args.version, args.sign)
