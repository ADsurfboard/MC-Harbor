"""Assemble relocatable Linux payloads, retaining licenses and checksum manifests."""
from __future__ import annotations
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tarfile

ROOT = Path(__file__).resolve().parent.parent
BUILD = ROOT / "build"

def digest(path):
    with path.open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()

def bundle_mpv(destination):
    if os.name == "nt":
        return False
    output = subprocess.run(["ldconfig", "-p"], check=True, capture_output=True, text=True).stdout
    match = re.search(r"libmpv\.so\.2\s+[^\n]*=>\s+(\S+)", output)
    if not match:
        raise SystemExit("Install libmpv2 before assembling the Linux media payload.")
    target = destination / "Native"
    target.mkdir(exist_ok=True)
    queue = [(Path(match.group(1)), "libmpv.so.2")]
    excluded = re.compile(r"^(ld-linux|libc\.|libm\.|libpthread\.|libdl\.|librt\.|libresolv\.|libGL|libEGL|libGLES|libglapi|libgbm|libdrm|libnvidia)")
    copied = set()
    packages = set()
    while queue:
        path, name = queue.pop()
        if name in copied or excluded.match(name):
            continue
        copied.add(name)
        shutil.copy2(path, target / name)
        owner = subprocess.run(["dpkg-query", "-S", str(path), str(path.resolve())], capture_output=True, text=True, check=False)
        for line in owner.stdout.splitlines():
            if ": " in line: packages.add(line.split(": ", 1)[0])
        linked = subprocess.run(["ldd", str(path)], capture_output=True, text=True, check=False).stdout
        for soname, library in re.findall(r"\s*(\S+)\s+=>\s+(/\S+)", linked):
            queue.append((Path(library), soname))
    versions = subprocess.run(["dpkg-query", "-W", "-f=${Package}\t${Version}\t${source:Package}\t${source:Version}\n", *sorted(packages)], capture_output=True, text=True, check=False)
    (destination / "Licenses/linux-media-packages.txt").write_text(versions.stdout, encoding="utf-8")
    for package in packages:
        package_name = package.split(":", 1)[0]
        copyright_file = Path("/usr/share/doc") / package_name / "copyright"
        if copyright_file.is_file():
            shutil.copy2(copyright_file, destination / "Licenses" / (package_name + "-copyright.txt"))
    return True

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--directory", type=Path, default=BUILD / "MC-Harbor-Linux-x64")
    parser.add_argument("--test", action="store_true", help="CI-only payload; allows absent soundbank/media and is labelled accordingly")
    parser.add_argument("--appimage-tool", type=Path)
    parser.add_argument("--appimage", action="store_true", help="Use the checksum-pinned tool prepared by setup-linux-deps.py")
    parser.add_argument("--deb", action="store_true", help="Also build the graphical Debian 12/13 amd64 installer")
    parser.add_argument("--check-native", action="store_true", help="Validate the published directory under Xvfb before compressing artifacts")
    parser.add_argument("--directory-only", action="store_true", help="Prepare and optionally validate the publish directory without compressing artifacts")
    args = parser.parse_args()
    if args.appimage:
        record = json.loads((ROOT / "tools/linux-deps.lock.json").read_text(encoding="utf-8"))["appimagetool"]
        args.appimage_tool = BUILD / "linux-deps" / record["name"]
        if not args.appimage_tool.is_file() or digest(args.appimage_tool) != record["sha256"]:
            raise SystemExit("Prepare the pinned AppImage tool with setup-linux-deps.py --with-appimage-tool.")
    payload = args.directory.resolve()
    if not payload.is_relative_to(BUILD.resolve()) or payload == BUILD.resolve():
        raise SystemExit("Publish directory must stay below build/.")
    required = ["MCHarbor.Linux", "MCHarbor.Linux.dll", "MCHarbor.Core.dll", "Backend/Backend.jar", "Backend/HMCLCore.jar", "Runtime/bin/java", "Translation/Python/bin/python3", "Translation/worker.py", "Translation/requirements-linux.txt"]
    if not args.test:
        required.append("Assets/Audio/Interface.soundbank")
    for name in required:
        if not (payload / name).is_file():
            raise SystemExit(f"Missing Linux payload component: {name}")
    for name in ("MCHarbor.Linux", "Runtime/bin/java", "Translation/Python/bin/python3"):
        content = (payload / name).read_bytes()[:20]
        if content[:6] != b"\x7fELF\x02\x01" or int.from_bytes(content[18:20], "little") != 62:
            raise SystemExit(f"Wrong Linux x64 architecture: {name}")
    licenses = payload / "Licenses"
    shutil.copytree(ROOT / "Licenses", licenses, dirs_exist_ok=True)
    for name in ("LICENSE", "THIRD_PARTY_NOTICES.md", "SOURCE.json"):
        shutil.copy2(ROOT / name, payload / name)
    shutil.copy2(ROOT / "docs/LINUX_PORT.md", payload / "README-Linux.md")
    shutil.copy2(ROOT / "docs/QA-LINUX.md", payload / "QA-LINUX.md")
    lock = json.loads((ROOT / "tools/linux-deps.lock.json").read_text(encoding="utf-8"))
    for record in lock.get("licenses", []):
        if digest(ROOT / record["path"]) != record["sha256"]: raise SystemExit("Dependency license checksum mismatch.")
    for name in ("LICENSE.txt", "ThirdPartyNotices.txt", "THIRD-PARTY-NOTICES.TXT"):
        for runtime in (ROOT / "build/linux-x64/Runtime", ROOT / "build/linux-x64/Translation/Python"):
            if (runtime / name).is_file(): shutil.copy2(runtime / name, licenses / (runtime.name + "-" + name))
    shutil.copy2(ROOT / "tools/linux-deps.lock.json", payload / "linux-deps.lock.json")
    if os.name != "nt":
        bundle_mpv(payload)
    elif not args.test:
        raise SystemExit("Assemble the release on Linux so media dependencies can be bundled and checked.")
    (payload / "AppRun").write_text('#!/bin/sh\nset -eu\napp_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"\nexport LD_LIBRARY_PATH="$app_dir/Native${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"\nexec "$app_dir/MCHarbor.Linux" "$@"\n', encoding="utf-8", newline="\n")
    (payload / "mcharbor.desktop").write_text("[Desktop Entry]\nType=Application\nName=MC Harbor\nExec=MCHarbor.Linux\nIcon=mcharbor\nTerminal=false\nCategories=Game;\nStartupWMClass=MCHarbor.Linux\n", encoding="utf-8", newline="\n")
    shutil.copy2(ROOT / "Assets/Brand/Icon.png", payload / "mcharbor.png")
    label = "ci" if args.test else "portable"
    subprocess.run([sys.executable, str(ROOT / "tools/package-linux-source.py"), *(["--snapshot"] if args.test else [])], check=True)
    shutil.copy2(BUILD / "linux-source-manifest.json", payload / "source-manifest.json")
    (payload / "build-info.json").write_text(json.dumps({"artifactKind": label, "architecture": "linux-x64", "mediaBundled": (payload / "Native/libmpv.so.2").is_file(), "soundbankIncluded": (payload / "Assets/Audio/Interface.soundbank").is_file(), "linuxDesktopValidated": False}, indent=2) + "\n", encoding="utf-8")
    manifest = {path.relative_to(payload).as_posix(): digest(path) for path in sorted(payload.rglob("*")) if path.is_file() and path.name != "payload-sha256.json"}
    (payload / "payload-sha256.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    if os.name != "nt":
        for path in payload.rglob("*"):
            if path.is_symlink(): continue
            relative = path.relative_to(payload).as_posix()
            if path.is_dir(): path.chmod(0o755)
            elif path.is_file():
                executable = relative in ("AppRun", "MCHarbor.Linux") or "/bin/" in relative or relative.endswith("jspawnhelper")
                path.chmod(0o755 if executable else 0o644)
        subprocess.run(["desktop-file-validate", str(payload / "mcharbor.desktop")], check=True)
    if args.check_native:
        if os.name == "nt": raise SystemExit("Native package validation requires Linux.")
        subprocess.run(["xvfb-run", "-a", sys.executable, str(ROOT / "tools/check-linux-native.py"), "--directory", str(payload)], check=True)
        checked = {path.relative_to(payload).as_posix(): digest(path) for path in sorted(payload.rglob("*")) if path.is_file() and path.name != "payload-sha256.json"}
        if checked != manifest: raise SystemExit("Native validation modified the published application files.")
    if args.directory_only:
        print(f"Linux publish directory prepared: {payload}")
        return
    archive = BUILD / f"MC-Harbor-Linux-x64-{label}.tar.gz"
    def attributes(info):
        info.uid = info.gid = 0; info.uname = info.gname = ""
        relative = info.name.split("/", 1)[-1]
        if info.isfile():
            info.mode = 0o755 if (relative in ("AppRun", "MCHarbor.Linux") or "/bin/" in relative or relative.endswith("jspawnhelper")) else 0o644
        elif info.isdir(): info.mode = 0o755
        return info
    with tarfile.open(archive, "w:gz") as output:
        output.add(payload, arcname="MC-Harbor-Linux", filter=attributes)
    checksum = BUILD / "SHA256SUMS-linux.txt"
    checksum.write_text(f"{digest(archive)}  {archive.name}\n", encoding="utf-8")
    source_name = json.loads((BUILD / "linux-source-manifest.json").read_text(encoding="utf-8"))["archiveName"]
    source = BUILD / source_name
    with checksum.open("a", encoding="utf-8") as target: target.write(f"{digest(source)}  {source.name}\n")
    if args.appimage_tool:
        if os.name == "nt":
            raise SystemExit("AppImage assembly requires a Linux host.")
        appimage = BUILD / "MC-Harbor-Linux-x64.AppImage"
        subprocess.run([str(args.appimage_tool.resolve()), str(payload), str(appimage)], env={**os.environ, "ARCH": "x86_64", "APPIMAGE_EXTRACT_AND_RUN": "1"}, check=True)
        with checksum.open("a", encoding="utf-8") as target:
            target.write(f"{digest(appimage)}  {appimage.name}\n")
    if args.deb: subprocess.run([sys.executable, str(ROOT / "tools/package-linux-deb.py"), "--archive", str(archive)], check=True)
    subprocess.run([sys.executable, str(ROOT / "tools/check-linux-payload.py"), "--archive", str(archive)], check=True)
    print(f"Linux {label} payload: {archive}")

if __name__ == "__main__":
    main()
