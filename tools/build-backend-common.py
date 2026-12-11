"""Compile the shared Java bridge on any host, preserving the fixed HMCL core."""
from __future__ import annotations
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile
from hmcl_display_buffer import prepare_managed_process_source

ROOT = Path(__file__).resolve().parent.parent

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--javafx", type=Path, default=ROOT / "build/linux-x64/javafx")
    args = parser.parse_args()
    executable = "javac.exe" if os.name == "nt" else "javac"
    configured = os.environ.get("JAVA_HOME")
    compiler = str(Path(configured) / "bin" / executable) if configured else shutil.which(executable)
    if not compiler:
        raise SystemExit("Set JAVA_HOME to JDK 21.")
    version = subprocess.run([compiler, "-version"], check=True, capture_output=True, text=True)
    if not (version.stdout + version.stderr).strip().startswith("javac 21."):
        raise SystemExit("The Java bridge must be built with JDK 21.")
    core = ROOT / "vendor/HMCLCore.jar"
    expected = json.loads((ROOT / "SOURCE.json").read_text(encoding="utf-8"))["hmclCoreSHA256"]
    with core.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != expected:
            raise SystemExit("The fixed HMCL core checksum does not match SOURCE.json.")
    javafx = sorted(args.javafx.glob("*.jar"))
    if len(javafx) != 3:
        raise SystemExit("Prepare the three platform-specific JavaFX JARs first.")
    build = ROOT / "build"
    build.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="backend-common-", dir=build) as temporary:
        classes = Path(temporary)
        sources = sorted((ROOT / "linux/backend").rglob("*.java"))
        sources.append(prepare_managed_process_source(ROOT, classes / "generated-hmcl"))
        subprocess.run([compiler, "--release", "17", "-encoding", "UTF-8", "-cp", os.pathsep.join(str(path) for path in [core, *javafx]),
                        "-d", str(classes), *map(str, sources)], check=True)
        stage = build / "Backend.jar.partial"
        try:
            with zipfile.ZipFile(stage, "w", zipfile.ZIP_DEFLATED) as archive:
                for path in sorted(classes.rglob("*.class")):
                    entry = zipfile.ZipInfo(path.relative_to(classes).as_posix(), date_time=(1980, 1, 1, 0, 0, 0))
                    entry.compress_type = zipfile.ZIP_DEFLATED
                    archive.writestr(entry, path.read_bytes())
            stage.replace(build / "Backend.jar")
        finally:
            stage.unlink(missing_ok=True)
    print("Shared backend compiled for Java 17 bytecode.")

if __name__ == "__main__":
    main()
