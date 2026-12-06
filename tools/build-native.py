"""Build the universal MC Harbor Light application."""

from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / "build"
TARGETS = {
    "x86_64": "x86_64-apple-macos10.15",
    "arm64": "arm64-apple-macos11.0",
}


def javafx_dependencies():
    folder = Path(os.environ.get("HMCL_FX_DIR", str(BUILD / "light-deps"))).resolve()
    folder.mkdir(parents=True, exist_ok=True)
    manifest = json.loads((ROOT / "tools/intel-deps.lock.json").read_text())
    for asset in manifest:
        name = asset["file"]
        if not name.startswith("javafx-"):
            continue
        destination = folder / name

        def verify(path):
            return (path.is_file() and path.stat().st_size == asset["bytes"]
                    and hashlib.sha256(path.read_bytes()).hexdigest() == asset["sha256"])

        if verify(destination):
            continue
        if "HMCL_FX_DIR" in os.environ:
            raise SystemExit(f"OpenJFX file is missing or incorrect in HMCL_FX_DIR: {name}")
        print(f"Downloading {name}", flush=True)
        temporary = destination.with_suffix(".partial")
        try:
            with urllib.request.urlopen(asset["source"], timeout=40) as response:
                temporary.write_bytes(response.read(asset["bytes"] + 1))
            if not verify(temporary):
                raise SystemExit(f"OpenJFX checksum mismatch: {name}")
            temporary.replace(destination)
        finally:
            temporary.unlink(missing_ok=True)
    return folder


def compile_slice(architecture):
    target = TARGETS[architecture]
    executable = BUILD / ("MCHarborLight-" + architecture)
    shortcut = BUILD / ("InstanceShortcut-" + architecture)
    sources = sorted((ROOT / "Sources").glob("*.swift"))
    subprocess.run(["xcrun", "swiftc", "-swift-version", "5", "-Osize", "-whole-module-optimization",
                    "-target", target, "-Xlinker", "-rpath", "-Xlinker", "@executable_path/../Frameworks",
                    "-Xlinker", "-weak_framework", "-Xlinker", "Translation",
                    *map(str, sources), "-o", str(executable)], check=True)
    subprocess.run(["xcrun", "swiftc", "-Osize", "-target", target,
                    str(ROOT / "tools/InstanceShortcut.swift"), "-o", str(shortcut)], check=True)
    subprocess.run(["/usr/bin/strip", "-x", str(executable)], check=True)
    subprocess.run(["/usr/bin/strip", "-x", str(shortcut)], check=True)
    print(f"Built {architecture} at {target}", flush=True)


def main():
    BUILD.mkdir(exist_ok=True)
    bank = BUILD / "Interface.soundbank"
    if not bank.is_file() and os.environ.get("HARBOR_TEST_WITHOUT_SFX") != "1":
        if not os.environ.get("JDS_WAV_DIR"):
            raise SystemExit("Provide the licensed sound source through JDS_WAV_DIR. See BUILDING.md.")
        subprocess.run([sys.executable, str(ROOT / "tools/make-soundbank.py")], check=True)
    environment = dict(os.environ, HMCL_FX_DIR=str(javafx_dependencies()))
    with ThreadPoolExecutor(max_workers=2) as workers:
        slices = [workers.submit(compile_slice, architecture) for architecture in TARGETS]
        subprocess.run([sys.executable, str(ROOT / "tools/build-backend.py")], env=environment, check=True)
        for build in slices:
            build.result()
    for name in ("MCHarborLight", "InstanceShortcut"):
        subprocess.run(["/usr/bin/lipo", "-create", *[str(BUILD / (name + "-" + a)) for a in TARGETS],
                        "-output", str(BUILD / name)], check=True)
    subprocess.run([sys.executable, str(ROOT / "tools/package-app.py")], env=environment, check=True)


if __name__ == "__main__":
    main()
