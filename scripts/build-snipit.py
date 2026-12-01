#!/usr/bin/env python3
"""Publish SnipIt using one three-part version per distinct set of build inputs."""

import argparse
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent.parent
PROJECT = ROOT / "src.Avalonia/SnipIt.Avalonia.csproj"
STATE = ROOT / ".snipit-build"
RIDS = ("win-x64", "linux-x64", "osx-x64", "osx-arm64")
VERSION_PATTERN = re.compile(r"(\d+)\.(\d+)\.(\d+)")


def git(*arguments: str) -> bytes:
    return subprocess.check_output(["git", *arguments], cwd=ROOT)


def version_parts(label: str) -> tuple[int, int, int]:
    match = VERSION_PATTERN.fullmatch(label)
    if not match:
        raise ValueError(f"Expected a three-part version, got {label!r}")
    major, minor, patch = match.groups()
    return int(major), int(minor), int(patch)


def fingerprint(project: ET.Element) -> str:
    files = {
        ROOT / name
        for name in git("ls-files", "--cached", "--others", "--exclude-standard", "-z", "--", "src.Avalonia").decode("utf-8").split("\0")
        if name
    }
    files.update({PROJECT, Path(__file__).resolve(), ROOT / "scripts/package-macos.py", ROOT / "LICENSE"})
    for item in project.iter():
        if item.tag in {"Compile", "AvaloniaResource"} and (include := item.get("Include")):
            files.add((PROJECT.parent / include.replace("\\", "/")).resolve())
        elif item.tag == "ApplicationIcon" and item.text:
            files.add((PROJECT.parent / item.text.replace("\\", "/")).resolve())

    checksum = hashlib.sha256()
    for path in sorted(files):
        if not path.is_file():
            continue
        relative = path.relative_to(ROOT).as_posix().encode("utf-8")
        data = path.read_bytes()
        if path.suffix in {".cs", ".axaml", ".csproj", ".py"} or path.name == "LICENSE":
            data = data.replace(b"\r\n", b"\n")
        checksum.update(relative + b"\0" + hashlib.sha256(data).digest())
    return checksum.hexdigest()


@contextmanager
def lock_version_file():
    STATE.mkdir(exist_ok=True)
    with (STATE / "version.lock").open("a+b") as lock:
        if os.name == "nt":
            import msvcrt

            lock.seek(0)
            msvcrt.locking(lock.fileno(), msvcrt.LK_LOCK, 1)
        else:
            import fcntl

            fcntl.flock(lock, fcntl.LOCK_EX)
        yield


def reserve_version(release: bool = False) -> str:
    project = ET.parse(PROJECT).getroot()
    base = project.findtext("./PropertyGroup/Version") or ""
    floor = version_parts(base)
    if release:
        target = f"v{base}"
        tagged = git("rev-parse", "--verify", f"{target}^{{commit}}")
        if tagged != git("rev-parse", "HEAD") or git("status", "--porcelain", "--untracked-files=no") or git(
            "ls-files", "--others", "--exclude-standard", "--", "src.Avalonia"
        ):
            raise ValueError(f"Release builds require a clean checkout of {target}.")

    for tag in git("tag", "--list", "v*").decode("utf-8").splitlines():
        if VERSION_PATTERN.fullmatch(tag[1:]):
            floor = max(floor, version_parts(tag[1:]))

    with lock_version_file():
        source = fingerprint(project)
        path = STATE / "version.json"
        if path.exists():
            previous = json.loads(path.read_text(encoding="utf-8"))
            assigned = version_parts(previous["version"])
            if release and assigned > version_parts(base):
                return base
            if not release and previous["fingerprint"] == source and assigned >= floor:
                return previous["version"]
            floor = max(floor, assigned)
        major, minor, patch = floor
        version = base if release else f"{major}.{minor}.{patch + 1}"
        temporary = path.with_suffix(".tmp")
        temporary.write_text(json.dumps({"version": version, "fingerprint": source}) + "\n", encoding="utf-8")
        temporary.replace(path)
        return version


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("rid", choices=RIDS)
    parser.add_argument("-o", "--output", type=Path)
    parser.add_argument("--dotnet", default="dotnet", help="Path to the .NET SDK host.")
    parser.add_argument("--release", action="store_true", help="Use the project version from a clean, matching vX.Y.Z tag.")
    args = parser.parse_args()

    version = reserve_version(args.release)
    output = args.output.resolve() if args.output else STATE / "publish" / args.rid / version
    command = [args.dotnet, "publish", str(PROJECT), "-c", "Release", "-r", args.rid,
               "--self-contained", f"-p:Version={version}", "-o", str(output), "--nologo"]
    if args.rid == "win-x64":
        command.extend(["-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
                        "-p:EnableCompressionInSingleFile=true"])
    print(f"SnipIt v{version} ({args.rid})", flush=True)
    return subprocess.call(command, cwd=ROOT)


if __name__ == "__main__":
    raise SystemExit(main())
