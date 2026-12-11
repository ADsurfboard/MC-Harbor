"""Export the corresponding Linux source with file hashes and existing privacy checks."""
from __future__ import annotations
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import zipfile

ROOT = Path(__file__).resolve().parent.parent
BUILD = ROOT / "build"

def git(*args):
    return subprocess.run(["git", "-c", f"safe.directory={ROOT.as_posix()}", "-C", str(ROOT), *args], check=True, capture_output=True, text=True).stdout.strip()

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--snapshot", action="store_true", help="Explicitly export reviewed working files; mark the archive as an uncommitted snapshot")
    args = parser.parse_args()
    dirty = bool(git("status", "--porcelain"))
    if dirty and not args.snapshot:
        raise SystemExit("Release source requires a clean commit. Use --snapshot for a development archive.")
    spec = importlib.util.spec_from_file_location("linux_source_privacy", ROOT / "tools/check-source-privacy.py")
    privacy = importlib.util.module_from_spec(spec); sys.modules[spec.name] = privacy; spec.loader.exec_module(privacy)
    markers = privacy.personal_markers([])
    files = {}; findings = []
    for name in privacy.source_files(ROOT):
        path = ROOT / name
        if not path.exists(): continue  # Files removed by this working-tree snapshot.
        findings.extend(privacy.path_findings(name, source=True))
        if path.is_symlink():
            findings.append(privacy.Finding(name, "source-symlink")); continue
        data = path.read_bytes(); findings.extend(privacy.data_findings(name, data, markers))
        files[name] = hashlib.sha256(data).hexdigest()
    if findings:
        privacy.print_findings(findings); raise SystemExit("Source privacy checks failed; no archive was exported.")
    BUILD.mkdir(exist_ok=True)
    destination = BUILD / ("MC-Harbor-Linux-1.7.1-source" + ("-snapshot" if dirty else "") + ".zip")
    manifest = dict(baseCommit=git("rev-parse", "HEAD"), workingTreeModified=dirty, archiveName=destination.name, files=files)
    temporary = destination.with_suffix(".partial")
    try:
        with zipfile.ZipFile(temporary, "w", zipfile.ZIP_DEFLATED) as archive:
            for name in files:
                archive.write(ROOT / name, "MC-Harbor-Linux-source/" + name)
            archive.writestr("MC-Harbor-Linux-source/SNAPSHOT.json", json.dumps(manifest, indent=2) + "\n")
        count, findings = privacy.scan_zip(temporary, markers, source=True)
        if findings:
            privacy.print_findings(findings); raise SystemExit("Source archive privacy checks failed.")
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)
    (BUILD / "linux-source-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Corresponding source: {destination.name} ({count} files)")

if __name__ == "__main__":
    main()
