"""Prepare checksum-pinned Linux x64 runtime files; safe to run from a Windows build host."""
from __future__ import annotations
import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import shutil
import tarfile
import tempfile
import time
import urllib.error
import urllib.request
from urllib.parse import urlparse

ROOT = Path(__file__).resolve().parent.parent
BUILD = ROOT / "build"
CACHE = BUILD / "linux-deps"
DEST = BUILD / "linux-x64"

def download(record):
    name = record["name"]
    if Path(name).name != name:
        raise ValueError("Dependency filename is not a leaf name")
    if "source" in record:
        source = (ROOT / record["source"]).resolve()
        if not source.is_relative_to(ROOT) or not source.is_file() or source.stat().st_size != record["size"]:
            raise ValueError("Bundled dependency is missing or has an unexpected size: " + name)
        with source.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != record["sha256"]:
                raise ValueError("Bundled dependency checksum mismatch: " + name)
        return source
    destination = CACHE / name
    def valid():
        if not destination.is_file() or destination.stat().st_size != record["size"]:
            return False
        with destination.open("rb") as source:
            return hashlib.file_digest(source, "sha256").hexdigest() == record["sha256"]
    if valid():
        return destination
    temporary = destination.with_name(destination.name + ".partial")
    print(f"Downloading {name}", flush=True)
    request = urllib.request.Request(record["url"], headers={"User-Agent": "MC-Harbor-Linux-build", "Accept": record.get("accept", "*/*")})
    if urlparse(record["url"]).scheme == "https" and urlparse(record["url"]).hostname == "api.github.com":
        token = os.environ.get("GH_TOKEN") or os.environ.get("GITHUB_TOKEN")
        if token:
            # urllib does not copy unredirected headers to the asset host.
            request.add_unredirected_header("Authorization", "Bearer " + token)
    try:
        for attempt in range(6):
            try:
                with urllib.request.urlopen(request, timeout=60) as source, temporary.open("wb") as target:
                    size = 0
                    while block := source.read(1024 * 1024):
                        size += len(block)
                        if size > record["size"]:
                            raise ValueError("Dependency exceeds its pinned size")
                        target.write(block)
                break
            except (urllib.error.URLError, TimeoutError, ConnectionError) as error:
                if isinstance(error, urllib.error.HTTPError) and error.code not in (408, 429, 500, 502, 503, 504):
                    raise
                if attempt == 5:
                    raise
                retry_after = error.headers.get("Retry-After", "") if isinstance(error, urllib.error.HTTPError) else ""
                delay = min(30, max(2 ** (attempt + 1), int(retry_after) if retry_after.isdigit() else 0))
                print(f"Download interrupted for {name}; retry {attempt + 1}/5 in {delay}s", flush=True)
                time.sleep(delay)
        temporary.replace(destination)
        if not valid():
            destination.unlink(missing_ok=True)
            raise ValueError(f"Checksum mismatch: {name}")
        return destination
    finally:
        temporary.unlink(missing_ok=True)

def safe_remove(path):
    resolved = path.resolve()
    if not resolved.is_relative_to(BUILD.resolve()) or resolved == BUILD.resolve():
        raise ValueError("Build cleanup must stay below build/")
    if path.is_symlink():
        raise ValueError("Build output cannot be a symlink")
    if path.exists():
        shutil.rmtree(path)

def unpack(record, destination):
    archive = download(record)
    stamp = destination / ".mcharbor-dependency.json"
    if stamp.is_file() and json.loads(stamp.read_text(encoding="utf-8")).get("sha256") == record["sha256"]:
        return
    with tempfile.TemporaryDirectory(prefix="linux-runtime-", dir=BUILD) as temporary:
        stage = Path(temporary)
        links = []
        with tarfile.open(archive, "r:gz") as source:
            for member in source:
                name = PurePosixPath(member.name)
                if name.is_absolute() or ".." in name.parts or not name.parts:
                    raise ValueError("Unsafe runtime archive path")
                parts = name.parts[1:]
                if not parts:
                    continue
                # The translation interpreter is non-interactive. Omit the optional
                # terminal database, whose names collide on Windows filesystems.
                if parts[:2] == ("share", "terminfo"):
                    continue
                target = stage.joinpath(*parts)
                if not target.resolve().is_relative_to(stage.resolve()):
                    raise ValueError("Runtime archive escapes staging directory")
                if member.isdir():
                    target.mkdir(parents=True, exist_ok=True)
                elif member.isfile():
                    target.parent.mkdir(parents=True, exist_ok=True)
                    with source.extractfile(member) as origin, target.open("xb") as output:
                        shutil.copyfileobj(origin, output)
                    if os.name != "nt":
                        target.chmod(member.mode & 0o777)
                elif member.issym() or member.islnk():
                    links.append((target, member))
                else:
                    raise ValueError("Unsupported runtime archive entry")
        for _ in range(16):
            remaining = []
            for target, member in links:
                linked = target.parent / member.linkname if member.issym() else stage.joinpath(*PurePosixPath(member.linkname).parts[1:])
                linked = linked.resolve()
                if not linked.is_relative_to(stage.resolve()):
                    raise ValueError("Runtime link escapes staging directory")
                if not linked.exists():
                    remaining.append((target, member)); continue
                target.parent.mkdir(parents=True, exist_ok=True)
                if os.name == "nt":
                    if linked.is_dir():
                        shutil.copytree(linked, target)
                    else:
                        shutil.copy2(linked, target)
                else:
                    target.symlink_to(os.path.relpath(linked, target.parent), target_is_directory=linked.is_dir())
            links = remaining
            if not links:
                break
        if links:
            raise ValueError("Unresolved runtime symlinks")
        (stage / ".mcharbor-dependency.json").write_text(json.dumps(record), encoding="utf-8")
        safe_remove(destination)
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copytree(stage, destination, symlinks=os.name != "nt")

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--without-translation", action="store_true", help="Development-only build without the offline translation runtime")
    parser.add_argument("--fonts-only", action="store_true", help="Prepare the embedded UI fonts for rendering checks")
    parser.add_argument("--with-appimage-tool", action="store_true", help="Also prepare the pinned AppImage tool on Linux")
    args = parser.parse_args()
    lock = json.loads((ROOT / "tools/linux-deps.lock.json").read_text(encoding="utf-8"))
    CACHE.mkdir(parents=True, exist_ok=True)
    DEST.mkdir(parents=True, exist_ok=True)
    for license in lock.get("licenses", []):
        with (ROOT / license["path"]).open("rb") as source:
            if hashlib.file_digest(source, "sha256").hexdigest() != license["sha256"]:
                raise ValueError("A pinned dependency license was modified: " + license["path"])
    if args.with_appimage_tool:
        tool = download(lock["appimagetool"])
        if os.name != "nt": tool.chmod(0o755)
    if args.fonts_only:
        (DEST / "fonts").mkdir(exist_ok=True)
        for record in lock["fonts"]:
            shutil.copy2(download(record), DEST / "fonts" / record["name"])
        return
    unpack(lock["jre"], DEST / "Runtime")
    for record in lock["javafx"]:
        (DEST / "javafx").mkdir(exist_ok=True)
        shutil.copy2(download(record), DEST / "javafx" / record["name"])
    for record in lock["fonts"]:
        (DEST / "fonts").mkdir(exist_ok=True)
        shutil.copy2(download(record), DEST / "fonts" / record["name"])
    if not args.without_translation:
        unpack(lock["python"], DEST / "Translation/Python")
        wheels = DEST / "Translation/wheels"
        wheels.mkdir(parents=True, exist_ok=True)
        for record in lock["wheels"]:
            shutil.copy2(download(record), wheels / record["name"])
        requirements = "".join(f"{row['package']}=={row['version']} --hash=sha256:{row['sha256']}\n" for row in lock["wheels"])
        (DEST / "Translation/requirements-linux.txt").write_text(requirements, encoding="utf-8")
    print(f"Verified Linux runtime: {DEST}")

if __name__ == "__main__":
    main()
