"""Package MC Harbor Light without bundling a JVM or player data."""

import hashlib
import os
from pathlib import Path
import plistlib
import re
import shutil
import subprocess
import sys
import zipfile

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / "build"
APP_NAME = "MC Harbor Light"
BUNDLE_ID = "net.morben.shenggan.launcher.light"
EXECUTABLE = "MCHarborLight"
SHORTCUT = "InstanceShortcut"
APP = BUILD / (APP_NAME + ".app")


def run(*arguments):
    subprocess.run(arguments, check=True)


def swift_back_deployment():
    swiftc = Path(subprocess.check_output(["xcrun", "--find", "swiftc"], text=True).strip())
    library = swiftc.parent.parent / "lib/swift-5.5/macosx/libswift_Concurrency.dylib"
    if not library.is_file():
        raise SystemExit("The selected Swift toolchain is missing its macOS back-deployment library.")
    return library


def copy_resources(resources):
    core = Path(os.environ.get("HMCL_CORE_JAR", str(ROOT / "vendor/HMCLCore.jar")))
    shutil.copy2(core, resources / "HMCLCore.jar")
    shutil.copy2(BUILD / "Backend.jar", resources / "Backend.jar")
    for name in ("Brand", "SkinViewer", "Skins", "Localization", "Contributors"):
        shutil.copytree(ROOT / "Assets" / name, resources / name)
    loader_art = resources / "Loaders"
    loader_art.mkdir()
    for image in sorted((ROOT / "Assets/Loaders").glob("*.png")):
        subprocess.run(["/usr/bin/sips", "-Z", "384", image, "--out", loader_art / image.name],
                       check=True, stdout=subprocess.DEVNULL)
    with zipfile.ZipFile(core) as upstream:
        (resources / "Localization/mod_data.txt").write_bytes(upstream.read("assets/mod_data.txt"))

    for voice in sorted((ROOT / "Assets/Voice").glob("welcome*.mp3")):
        shutil.copy2(voice, resources / voice.name)
    shutil.copy2(ROOT / "Assets/Services.json", resources)
    bank = BUILD / "Interface.soundbank"
    if bank.exists():
        shutil.copy2(bank, resources / bank.name)
    elif os.environ.get("HARBOR_TEST_WITHOUT_SFX") != "1":
        raise SystemExit("Release soundbank is missing.")

    javafx = resources / "javafx"
    javafx.mkdir()
    fx = Path(os.environ.get("HMCL_FX_DIR", str(BUILD / "light-deps")))
    jars = sorted(fx.glob("javafx-*-21.0.8-mac.jar"))
    if len(jars) != 3:
        raise SystemExit("Expected three pinned OpenJFX JARs from build-native.py.")
    for jar in jars:
        with zipfile.ZipFile(jar) as original, zipfile.ZipFile(javafx / jar.name, "w") as slim:
            for entry in original.infolist():
                # Only the Java APIs are used by the headless bridge.
                if not entry.filename.endswith((".so", ".dylib", ".dll", ".jnilib")):
                    slim.writestr(entry, original.read(entry))

    licenses = resources / "Licenses"
    shutil.copytree(ROOT / "Licenses", licenses)
    (licenses / "NOTICE.txt").write_text(
        "MC Harbor Light\n"
        "Native macOS interface adapted from WinHarbor.\n"
        "HMCL engine © huangyuhui and contributors, GPL-3.0-or-later.\n"
        "OpenJFX 21.0.8 is distributed under GPLv2 with the Classpath Exception.\n"
        "OpenJFX source: https://github.com/openjdk/jfx/tree/21.0.8%2B1\n"
        "BellSoft Liberica OpenJDK 17 is obtained from BellSoft only when needed.\n"
        "Swift concurrency back-deployment support comes from the Apple Swift toolchain.\n"
        "Interface sounds by JDSherbert, licensed for use in the finished application.\n"
        "Welcome announcements are the author's four supplied ElevenLabs recordings.\n"
        "Minecraft skin preview: skinview3d by bs-community (MIT) with Three.js.\n"
        "Localization metadata: xfl03/I18nUpdateMod3 (AGPL-3.0).\n"
        "Optional community translations: CFPAOrg/Minecraft-Mod-Language-Package (CC BY-NC-SA 4.0).\n"
        "Terracotta © burningtnt and contributors, AGPL-3.0-or-later with its upstream IPC exception.\n",
        encoding="utf-8")


def package():
    version = re.search(r'static let version = "([0-9.]+)"', (ROOT / "Sources/Brand.swift").read_text()).group(1)
    if APP.exists():
        shutil.rmtree(APP)
    contents = APP / "Contents"
    resources = contents / "Resources"
    macos = contents / "MacOS"
    frameworks = contents / "Frameworks"
    for directory in (resources, macos, frameworks):
        directory.mkdir(parents=True)
    shutil.copy2(BUILD / EXECUTABLE, macos / EXECUTABLE)
    shutil.copy2(BUILD / SHORTCUT, resources / SHORTCUT)
    compatibility = frameworks / "libswift_Concurrency.dylib"
    shutil.copy2(swift_back_deployment(), compatibility)

    info = {
        "CFBundleName": APP_NAME,
        "CFBundleDisplayName": APP_NAME,
        "CFBundleExecutable": EXECUTABLE,
        "CFBundleIdentifier": BUNDLE_ID,
        "CFBundlePackageType": "APPL",
        "CFBundleVersion": "1",
        "CFBundleShortVersionString": version,
        "CFBundleIconFile": "HarborMark.icns",
        "LSMinimumSystemVersion": "10.15",
        "LSMinimumSystemVersionByArchitecture": {"x86_64": "10.15", "arm64": "11.0"},
        "LSArchitecturePriority": ["arm64", "x86_64"],
        "NSHighResolutionCapable": True,
        "NSPrincipalClass": "NSApplication",
        "CFBundleURLTypes": [{"CFBundleURLName": "MC Harbor Light Instance Shortcut",
                              "CFBundleURLSchemes": ["mcharbor-light"], "CFBundleTypeRole": "Viewer"}],
        "NSHumanReadableCopyright": "MC Harbor Light · ADsurfboard · GPL-3.0-or-later",
    }
    (contents / "Info.plist").write_bytes(plistlib.dumps(info))
    copy_resources(resources)

    iconset = BUILD / "LightAppIcon.iconset"
    run("swift", str(ROOT / "tools/make-icon.swift"), str(iconset))
    run("/usr/bin/iconutil", "-c", "icns", str(iconset), "-o", str(resources / "HarborMark.icns"))
    for item in (compatibility, resources / SHORTCUT, APP):
        run("/usr/bin/codesign", "--force", "--sign", "-", str(item))
    run("/usr/bin/codesign", "--verify", "--deep", "--strict", str(APP))

    size = sum(path.stat().st_size for path in APP.rglob("*") if path.is_file())
    if size > 50_000_000:
        raise SystemExit(f"Application is {size:,} bytes, above the 50 MB bundle budget.")
    archive = BUILD / f"MC-Harbor-Light-{version}-macOS-universal.zip"
    archive.unlink(missing_ok=True)
    run("/usr/bin/ditto", "-c", "-k", "--sequesterRsrc", "--keepParent", str(APP), str(archive))
    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    (BUILD / "MC-Harbor-Light-SHA256.txt").write_text(f"{digest}  {archive.name}\n", encoding="ascii")
    print(f"{APP}: {size:,} bytes\n{archive}: {archive.stat().st_size:,} bytes")


if __name__ == "__main__":
    package()
