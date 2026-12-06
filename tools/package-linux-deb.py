"""Create a Debian 12/13 amd64 GUI-installable package from the verified Linux archive."""
from __future__ import annotations
import argparse
import copy
import hashlib
import io
import json
import math
from pathlib import Path, PurePosixPath
import shutil
import subprocess
import sys
import tarfile
import tempfile

ROOT = Path(__file__).resolve().parent.parent
BUILD = ROOT / "build"
VERSION = "1.7.1~linux3"
PACKAGE = "mc-harbor"
APP = "opt/mc-harbor/"
DEPENDS = [
    "libc6 (>= 2.36)", "libgcc-s1", "libstdc++6", "ca-certificates", "tzdata", "zlib1g", "libgssapi-krb5-2",
    "libicu76 | libicu72", "libssl3t64 | libssl3", "libgtk-3-0t64 | libgtk-3-0",
    "libx11-6", "libxext6", "libxrandr2", "libxi6", "libxrender1", "libxcursor1", "libice6", "libsm6",
    "libfontconfig1", "libfreetype6", "libgl1", "libegl1", "libegl-mesa0", "libgl1-mesa-dri", "libglx-mesa0", "libmpv2",
    "libgomp1", "libglib2.0-bin", "libsecret-tools", "xdg-utils", "util-linux", "xwayland"
]
DESKTOP = """[Desktop Entry]
Type=Application
Name=MC Harbor
GenericName=Minecraft Launcher
GenericName[zh_CN]=Minecraft 启动器
Comment=Manage Minecraft instances, accounts and resources
Comment[zh_CN]=管理 Minecraft 实例、账号和资源
Exec=/opt/mc-harbor/AppRun
TryExec=/opt/mc-harbor/AppRun
Icon=mc-harbor
Terminal=false
Categories=Game;
StartupWMClass=MCHarbor.Linux
"""

def sha(path):
    with path.open("rb") as source: return hashlib.file_digest(source, "sha256").hexdigest()

class HashReader:
    def __init__(self, source):
        self.source = source; self.sha256 = hashlib.sha256(); self.md5 = hashlib.md5()
    def read(self, size=-1):
        data = self.source.read(size); self.sha256.update(data); self.md5.update(data); return data

def info(name, size=0, mode=0o644):
    value = tarfile.TarInfo(name); value.size = size; value.mode = mode
    value.uid = value.gid = value.mtime = 0; value.uname = value.gname = "root"
    return value

def ar_member(output, name, data):
    length = data.stat().st_size if isinstance(data, Path) else len(data)
    header = f"{name + '/':<16}{0:<12}{0:<6}{0:<6}{'100644':<8}{length:<10}`\n".encode("ascii")
    if len(header) != 60: raise ValueError("Invalid ar header")
    output.write(header)
    if isinstance(data, Path):
        with data.open("rb") as source: shutil.copyfileobj(source, output)
    else: output.write(data)
    if length % 2: output.write(b"\n")

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, default=BUILD / "MC-Harbor-Linux-x64-ci.tar.gz")
    args = parser.parse_args(); archive = args.archive.resolve()
    if not archive.is_relative_to(BUILD.resolve()): raise ValueError("Package input must stay below build/")
    destination = BUILD / f"{PACKAGE}_{VERSION}_amd64.deb"; temporary = destination.with_suffix(".partial")
    with tempfile.TemporaryDirectory(prefix="linux-deb-", dir=BUILD) as directory:
        stage = Path(directory); data_path = stage / "data.tar.gz"; control_path = stage / "control.tar.gz"
        md5s = {}; manifest = {}; installed_bytes = 0
        with tarfile.open(archive, "r:gz") as source, tarfile.open(data_path, "w:gz", format=tarfile.GNU_FORMAT) as data:
            original_manifest = json.load(source.extractfile("MC-Harbor-Linux/payload-sha256.json"))
            def add(name, blob, mode=0o644):
                nonlocal installed_bytes
                data.addfile(info(name, len(blob), mode), io.BytesIO(blob)); installed_bytes += len(blob)
                md5s[name] = hashlib.md5(blob).hexdigest()
                if name.startswith(APP) and name != APP + "payload-sha256.json": manifest[name[len(APP):]] = hashlib.sha256(blob).hexdigest()
            for name in ("opt", "usr", "usr/share", "usr/share/applications", "usr/share/pixmaps", "usr/share/doc", "usr/share/doc/mc-harbor"):
                directory_info = info(name, mode=0o755); directory_info.type = tarfile.DIRTYPE; data.addfile(directory_info)
            for item in source:
                path = PurePosixPath(item.name)
                if path.is_absolute() or ".." in path.parts or not path.parts or path.parts[0] != "MC-Harbor-Linux": raise ValueError("Unsafe input path")
                relative = PurePosixPath(*path.parts[1:]).as_posix() if len(path.parts) > 1 else ""
                # Debian resolves its own multimedia libraries. Ubuntu-bundled .so
                # files can require a newer glibc than Debian 12 and must not ship here.
                if relative == "Native" or relative.startswith("Native/") or relative in ("payload-sha256.json", "mcharbor.desktop", "mcharbor.png"): continue
                name = APP.rstrip("/") if not relative else APP + relative
                if relative == "build-info.json":
                    metadata = json.load(source.extractfile(item)); metadata.update(artifactKind="deb-test", mediaBundled=False, debVersion=VERSION, targets=["Debian 12 amd64", "Debian 13 amd64"])
                    add(name, (json.dumps(metadata, indent=2) + "\n").encode()); continue
                entry = copy.copy(item); entry.name = name; entry.uid = entry.gid = entry.mtime = 0; entry.uname = entry.gname = "root"; entry.pax_headers = {}
                if item.isdir(): entry.mode = 0o755; data.addfile(entry)
                elif item.isfile():
                    entry.mode = 0o755 if relative in ("AppRun", "MCHarbor.Linux") or "/bin/" in relative or relative.endswith("jspawnhelper") else 0o644
                    with source.extractfile(item) as raw:
                        reader = HashReader(raw); data.addfile(entry, reader)
                    installed_bytes += item.size; md5s[name] = reader.md5.hexdigest(); manifest[relative] = reader.sha256.hexdigest()
                    if original_manifest.get(relative) != manifest[relative]: raise ValueError("Input payload hash mismatch: " + relative)
                elif item.issym() or item.islnk():
                    if item.islnk(): entry.linkname = APP + PurePosixPath(*PurePosixPath(item.linkname).parts[1:]).as_posix()
                    data.addfile(entry)
                    if relative in original_manifest: manifest[relative] = original_manifest[relative]
                else: raise ValueError("Unsupported input entry")
            add(APP + "payload-sha256.json", (json.dumps(manifest, indent=2, sort_keys=True) + "\n").encode())
            add("usr/share/applications/mc-harbor.desktop", DESKTOP.encode())
            add("usr/share/pixmaps/mc-harbor.png", (ROOT / "Assets/Brand/Icon.png").read_bytes())
            notice = "MC Harbor Linux development package\n\nCopyright: ADsurfboard and contributors; see /opt/mc-harbor/LICENSE.\nLicense: GPL-3.0-or-later. Third-party notices and runtime licenses are\nretained in /opt/mc-harbor/THIRD_PARTY_NOTICES.md and its Licenses,\nRuntime/legal and Translation directories.\n\nCorresponding source: distributed alongside this package. The exact file\nhashes and base revision are in /opt/mc-harbor/source-manifest.json.\nThis is a local development build, not a Debian archive package.\n"
            add("usr/share/doc/mc-harbor/copyright", notice.encode())
        control = f"""Package: {PACKAGE}
Version: {VERSION}
Architecture: amd64
Section: games
Priority: optional
Maintainer: Local test build <nobody@example.invalid>
Installed-Size: {math.ceil(installed_bytes / 1024)}
Depends: {', '.join(DEPENDS)}
Suggests: gnome-keyring, mesa-utils
Homepage: https://github.com/ADsurfboard/MC-Harbor
Description: Minecraft launcher with a glass interface (Linux test build)
 MC Harbor with a self-contained .NET, Java and Python runtime.
 Includes a desktop menu entry and resolves multimedia dependencies
 through Debian. Intended for testing on Debian 12/13 amd64 desktops.
 This build has not yet completed native Debian acceptance testing.
"""
        with tarfile.open(control_path, "w:gz", format=tarfile.GNU_FORMAT) as output:
            for name, blob in (("control", control.encode()), ("md5sums", "".join(f"{digest}  {name}\n" for name, digest in sorted(md5s.items())).encode())):
                output.addfile(info(name, len(blob)), io.BytesIO(blob))
        try:
            with temporary.open("wb") as output:
                output.write(b"!<arch>\n"); ar_member(output, "debian-binary", b"2.0\n"); ar_member(output, "control.tar.gz", control_path); ar_member(output, "data.tar.gz", data_path)
            temporary.replace(destination)
        finally: temporary.unlink(missing_ok=True)
    checksum = BUILD / "SHA256SUMS-linux.txt"
    rows = checksum.read_text().splitlines() if checksum.exists() else []
    checksum.write_text("\n".join([row for row in rows if not row.endswith("  " + destination.name)] + [f"{sha(destination)}  {destination.name}"]) + "\n", encoding="utf-8")
    subprocess.run([sys.executable, str(ROOT / "tools/check-linux-deb.py"), str(destination)], check=True)
    print(f"Debian graphical installer: {destination}")

if __name__ == "__main__": main()
