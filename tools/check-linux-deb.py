"""Verify the Debian package container, control data, desktop entry and every installed file."""
from __future__ import annotations
import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import posixpath
import shutil
import subprocess
import tarfile

ROOT = Path(__file__).resolve().parent.parent
APP = "opt/mc-harbor/"

def main():
    parser = argparse.ArgumentParser(description=__doc__); parser.add_argument("package", type=Path); args = parser.parse_args()
    archive = args.package.resolve(); members = {}
    with archive.open("rb") as source:
        if source.read(8) != b"!<arch>\n": raise ValueError("Invalid Debian ar container")
        while header := source.read(60):
            if len(header) != 60 or header[-2:] != b"`\n": raise ValueError("Invalid ar member header")
            name = header[:16].decode("ascii").strip().removesuffix("/"); size = int(header[48:58])
            if name in members: raise ValueError("Duplicate ar member")
            members[name] = (source.tell(), size); source.seek(size + size % 2, 1)
        if list(members) != ["debian-binary", "control.tar.gz", "data.tar.gz"]: raise ValueError("Unexpected Debian members")
        source.seek(members["debian-binary"][0]);
        if source.read(4) != b"2.0\n": raise ValueError("Unsupported Debian version")
        source.seek(members["control.tar.gz"][0]); control_data = source.read(members["control.tar.gz"][1])
        with tarfile.open(fileobj=io.BytesIO(control_data), mode="r:gz") as control_tar:
            fields = {}; text = control_tar.extractfile("control").read().decode()
            if "\r" in text: raise ValueError("Control data contains CRLF")
            for line in text.splitlines():
                if line and not line[0].isspace(): key, value = line.split(":", 1); fields[key] = value.strip()
            expected_md5 = {line.split("  ", 1)[1]: line.split("  ", 1)[0] for line in control_tar.extractfile("md5sums").read().decode().splitlines()}
        if fields["Package"] != "mc-harbor" or fields["Architecture"] != "amd64": raise ValueError("Unexpected package identity")
        for alternatives in ("libicu76 | libicu72", "libssl3t64 | libssl3", "libgtk-3-0t64 | libgtk-3-0", "libmpv2"):
            if alternatives not in fields["Depends"]: raise ValueError("Missing Debian dependency alternatives")
        source.seek(members["data.tar.gz"][0]); actual_md5 = {}; actual_sha = {}; links = []; names = set(); executable = set(); payload_manifest = None
        desktop = None; source_manifest = None; installed_bytes = 0
        with tarfile.open(fileobj=source, mode="r|gz") as data:
            for row in data:
                path = PurePosixPath(row.name)
                if row.name in names or path.is_absolute() or ".." in path.parts or row.uid != 0 or row.gid != 0: raise ValueError("Unsafe or duplicate package entry")
                names.add(row.name)
                if row.name == APP + "Native" or row.name.startswith(APP + "Native/"): raise ValueError("Distribution media libraries must be supplied by Debian")
                if row.isdir():
                    if row.mode != 0o755: raise ValueError("Unexpected directory mode")
                    continue
                if row.issym() or row.islnk():
                    target = posixpath.normpath(posixpath.join(posixpath.dirname(row.name), row.linkname)) if row.issym() else row.linkname
                    if not target.startswith(APP): raise ValueError("Escaping package link")
                    links.append((row.name, target)); continue
                if not row.isfile(): raise ValueError("Unexpected package entry type")
                stream = data.extractfile(row); md5 = hashlib.md5(); sha = hashlib.sha256(); blob = bytearray() if row.name in (APP + "payload-sha256.json", APP + "source-manifest.json", "usr/share/applications/mc-harbor.desktop", APP + "AppRun") else None
                while block := stream.read(1024 * 1024):
                    md5.update(block); sha.update(block)
                    if blob is not None: blob.extend(block)
                actual_md5[row.name] = md5.hexdigest(); installed_bytes += row.size
                if row.mode == 0o755: executable.add(row.name)
                elif row.mode != 0o644: raise ValueError("Unexpected file mode")
                if row.name.startswith(APP): actual_sha[row.name[len(APP):]] = sha.hexdigest()
                if row.name == APP + "payload-sha256.json": payload_manifest = json.loads(blob)
                if row.name == APP + "source-manifest.json": source_manifest = json.loads(blob)
                if row.name == "usr/share/applications/mc-harbor.desktop": desktop = blob.decode()
                if row.name == APP + "AppRun" and (not blob.startswith(b"#!/bin/sh\n") or b"\r" in blob): raise ValueError("Invalid Linux entry point")
        if actual_md5 != expected_md5: raise ValueError("Installed file MD5 mismatch")
        for name, target in links:
            for _ in range(20):
                next_target = dict(links).get(target)
                if next_target is None: break
                target = next_target
            if target not in names: raise ValueError("Broken runtime link")
            if target.startswith(APP) and target[len(APP):] in actual_sha: actual_sha[name[len(APP):]] = actual_sha[target[len(APP):]]
        actual_sha.pop("payload-sha256.json", None)
        if actual_sha != payload_manifest: raise ValueError("Application payload manifest mismatch")
        if not desktop or "Exec=/opt/mc-harbor/AppRun\n" not in desktop or "Icon=mc-harbor\n" not in desktop or "\r" in desktop: raise ValueError("Invalid desktop menu entry")
        for name in ("AppRun", "MCHarbor.Linux", "Runtime/bin/java", "Translation/Python/bin/python3"):
            if APP + name not in executable: raise ValueError("Missing executable permission")
        if int(fields["Installed-Size"]) < (installed_bytes + 1023) // 1024: raise ValueError("Installed size is too small")
        source_archive = archive.parent / source_manifest["archiveName"]
        if not source_archive.is_file(): raise ValueError("Corresponding source archive is missing")
    # A separate system parser catches errors in the handcrafted ar container.
    if shutil.which("dpkg-deb"):
        subprocess.run(["dpkg-deb", "--info", str(archive)], check=True, stdout=subprocess.DEVNULL)
    elif shutil.which("tar"):
        result = subprocess.run(["tar", "-tf", str(archive)], check=True, capture_output=True, text=True)
        if set(result.stdout.splitlines()) != set(members): raise ValueError("System archive parser disagrees")
    with archive.open("rb") as source: checksum = hashlib.file_digest(source, "sha256").hexdigest()
    evidence = ROOT / "evidence"; evidence.mkdir(exist_ok=True)
    (evidence / "linux-deb-report.json").write_text(json.dumps(dict(package=archive.name, version=fields["Version"], architecture=fields["Architecture"], installedFiles=len(actual_md5), desktopEntry=True, dependencies=fields["Depends"], sha256=checksum, nativeInstallValidated=False), indent=2) + "\n", encoding="utf-8")
    print(f"PASS: Debian control, {len(actual_md5)} installed file hashes, desktop launcher, dependencies and executable permissions")

if __name__ == "__main__": main()
