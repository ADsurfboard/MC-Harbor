"""Verify Light's bundle, ZIP, deployment targets and headless backend."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
MINIMUM = {"x86_64": "10.15", "arm64": "11.0"}


def command(*args):
    return subprocess.check_output(args, text=True, stderr=subprocess.STDOUT)


def check_macho(executable):
    assert set(command("/usr/bin/lipo", "-archs", executable).split()) == set(MINIMUM), executable
    for arch, minimum in MINIMUM.items():
        result = command("xcrun", "vtool", "-arch", arch, "-show-build", executable)
        deployment = re.search(r"^\s+(?:minos|version) (\d+\.\d+)", result, flags=re.MULTILINE)
        assert deployment and deployment.group(1) == minimum, result


def check_bundle(app, archive):
    contents = app / "Contents"
    info = plistlib.loads((contents / "Info.plist").read_bytes())
    assert info["CFBundleIdentifier"] == "net.morben.shenggan.launcher.light"
    assert info["LSMinimumSystemVersion"] == "10.15"
    assert info["LSMinimumSystemVersionByArchitecture"] == MINIMUM
    assert info["CFBundleURLTypes"][0]["CFBundleURLSchemes"] == ["mcharbor-light"]
    binary = contents / "MacOS" / info["CFBundleExecutable"]
    resources = contents / "Resources"
    check_macho(binary)
    check_macho(resources / "InstanceShortcut")
    assert (contents / "Frameworks/libswift_Concurrency.dylib").is_file()
    loads = command("/usr/bin/otool", "-arch", "x86_64", "-l", binary)
    translation = [load for load in loads.split("Load command ") if "/Translation.framework/" in load]
    assert not translation or all("LC_LOAD_WEAK_DYLIB" in load for load in translation)
    assert not (resources / "Runtime").exists()
    assert (resources / "Interface.soundbank").is_file() or os.getenv("HARBOR_TEST_WITHOUT_SFX") == "1"
    assert {p.name for p in resources.glob("welcome*.mp3")} == {
        "welcome.mp3", "welcome-male.mp3", "welcome-female2.mp3", "welcome-male2.mp3",
    }
    assert len(list((resources / "Loaders").glob("*.png"))) == 7
    assert len(list((resources / "javafx").glob("*.jar"))) == 3
    size = sum(p.stat().st_size for p in app.rglob("*") if p.is_file())
    assert size <= 50_000_000, size
    command("/usr/bin/codesign", "--verify", "--deep", "--strict", app)

    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    assert (archive.parent / "MC-Harbor-Light-SHA256.txt").read_text().split()[0] == digest
    with zipfile.ZipFile(archive) as compressed:
        assert compressed.testzip() is None
    with tempfile.TemporaryDirectory(prefix="harbor-light-delivery-") as directory:
        command("/usr/bin/ditto", "-x", "-k", archive, directory)
        unpacked = Path(directory) / app.name
        command("/usr/bin/codesign", "--verify", "--deep", "--strict", unpacked)
        assert hashlib.sha256(binary.read_bytes()).digest() == hashlib.sha256(
            (unpacked / binary.relative_to(app)).read_bytes()).digest()
    print(f"PASS universal bundle, signature and ZIP ({size:,} bytes; {archive.stat().st_size:,} compressed)")
    return resources


def check_backend(resources, runtimes):
    classpath = [resources / "Backend.jar", resources / "HMCLCore.jar", *sorted((resources / "javafx").glob("*.jar"))]
    path = os.pathsep.join(map(str, classpath))
    jdk = Path(os.environ.get("JAVA_HOME") or command("/usr/libexec/java_home", "-v", "21").strip())
    with tempfile.TemporaryDirectory(prefix="harbor-light-backend-") as directory:
        scratch = Path(directory)
        classes = scratch / "classes"
        classes.mkdir()
        source_names = ("UpdateBackendChecks.java", "LocalizationBackendChecks.java", "DependencyChecks.java")
        command(jdk / "bin/javac", "--release", "17", "-encoding", "UTF-8", "-cp", path,
                "-d", classes, *(ROOT / "tools" / source for source in source_names))
        for index, java in enumerate(runtimes or [jdk / "bin/java"]):
            print(command(java, "-version").splitlines()[0], flush=True)
            target = scratch / str(index)
            target.mkdir()
            total = 0
            for runner, report in [
                ("UpdateBackendChecks", "update-backend-report.json"),
                ("DependencyChecks", "dependency-checks-report.json"),
            ]:
                subprocess.run([java, "-Djava.awt.headless=true", "-Dshenggan.headless=true",
                                "-Dhmcl.dir=" + str(target), "-cp", str(classes) + os.pathsep + path,
                                "net.morben.shenggan." + runner, target / runner],
                               check=True, capture_output=True, text=True, timeout=150)
                findings = json.loads((target / report).read_text())
                assert findings["failed"] == 0, findings
                total += findings["passed"]
            print(f"PASS {total} backend checks on {command('/usr/bin/lipo', '-archs', java).strip()}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime", action="append", type=Path, help="Test a specific Java executable")
    args = parser.parse_args()
    build = ROOT / "build"
    app = build / "MC Harbor Light.app"
    archives = list(build.glob("MC-Harbor-Light-*-macOS-universal.zip"))
    assert len(archives) == 1, "Build one Light release before running checks"
    resources = check_bundle(app, archives[0])
    check_backend(resources, args.runtime)


if __name__ == "__main__":
    main()
