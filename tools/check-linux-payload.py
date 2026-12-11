"""Verify Linux archives, bootstrap scripts, source correspondence and executable modes."""
from __future__ import annotations
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import posixpath
import tarfile
import zipfile

ROOT = Path(__file__).resolve().parent.parent

def digest(path):
    with path.open("rb") as source: return hashlib.file_digest(source, "sha256").hexdigest()

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, default=ROOT / "build/MC-Harbor-Linux-x64-ci.tar.gz")
    args = parser.parse_args(); archive = args.archive.resolve(); build = archive.parent; prefix = "MC-Harbor-Linux/"
    with tarfile.open(archive, "r:gz") as tar:
        members = tar.getmembers(); rows = {row.name: row for row in members}
        if len(rows) != len(members): raise ValueError("Duplicate archive paths")
        for row in members:
            path = PurePosixPath(row.name)
            if path.is_absolute() or ".." in path.parts or (row.isdir() and row.mode != 0o755): raise ValueError("Unsafe archive path or directory mode")
        expected = json.load(tar.extractfile(prefix + "payload-sha256.json")); actual = {}; native = 0
        for row in members:
            if not row.isfile(): continue
            relative = row.name.removeprefix(prefix); source = tar.extractfile(row); hasher = hashlib.sha256(); header = source.read(20); hasher.update(header)
            while block := source.read(1024 * 1024): hasher.update(block)
            if relative != "payload-sha256.json": actual[relative] = hasher.hexdigest()
            if header.startswith(b"\x7fELF"):
                if header[:6] != b"\x7fELF\x02\x01" or int.from_bytes(header[18:20], "little") != 62: raise ValueError("Unexpected ELF architecture: " + relative)
                native += 1
        for row in members:
            if row.issym() or row.islnk():
                destination = posixpath.normpath(posixpath.join(posixpath.dirname(row.name), row.linkname)) if row.issym() else row.linkname
                if not destination.startswith(prefix) or destination not in rows: raise ValueError("Broken or escaping runtime link")
                relative = row.name.removeprefix(prefix)
                if relative in expected:
                    with tar.extractfile(row) as source: actual[relative] = hashlib.file_digest(source, "sha256").hexdigest()
        if actual != expected: raise ValueError("Payload manifest mismatch")
        for name in ("AppRun", "MCHarbor.Linux", "Runtime/bin/java", "Translation/Python/bin/python3"):
            if rows[prefix + name].mode != 0o755: raise ValueError("Missing executable mode: " + name)
        for name in ("AppRun", "mcharbor.desktop"):
            if b"\r" in tar.extractfile(prefix + name).read(): raise ValueError("Linux bootstrap has CRLF: " + name)
        manifest = json.load(tar.extractfile(prefix + "source-manifest.json"))
        print(f"PASS: {len(actual)} payload hashes, {native} Linux x64 ELF files, archive paths, LF bootstrap and executable permissions")
    with zipfile.ZipFile(build / manifest["archiveName"]) as source:
        for name, expected_hash in manifest["files"].items():
            if hashlib.sha256(source.read("MC-Harbor-Linux-source/" + name)).hexdigest() != expected_hash: raise ValueError("Source archive mismatch: " + name)
            if digest(ROOT / name) != expected_hash: raise ValueError("Source changed after packaging: " + name)
        print(f"PASS: {len(manifest['files'])} source hashes match this workspace")
    for line in (build / "SHA256SUMS-linux.txt").read_text().splitlines():
        expected_hash, name = line.split("  ", 1)
        if digest(build / name) != expected_hash: raise ValueError("Archive checksum mismatch: " + name)
    evidence = ROOT / "evidence"; evidence.mkdir(exist_ok=True)
    (evidence / "linux-payload-report.json").write_text(json.dumps(dict(payloadFiles=len(actual), nativeElfFiles=native, sourceFiles=len(manifest["files"]), archive=archive.name, sha256=digest(archive), bootstrapLF=True, executableModes=True, sourceMatches=True), indent=2) + "\n", encoding="utf-8")
    print("PASS: archive SHA-256 checksums")

if __name__ == "__main__": main()
