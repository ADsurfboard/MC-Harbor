"""Refresh the reviewed Linux dependency lock from upstream publisher metadata."""
from __future__ import annotations
import hashlib
import json
from pathlib import Path
import re
import urllib.request

ROOT = Path(__file__).resolve().parent.parent
CACHE = ROOT / "build/linux-deps"

def read(url: str) -> bytes:
    request = urllib.request.Request(url, headers={"User-Agent": "MC-Harbor-Linux-build"})
    with urllib.request.urlopen(request, timeout=60) as response:
        return response.read(100_000_000)

def metadata(url: str):
    return json.loads(read(url))

def asset_record(asset):
    digest = asset.get("digest", "")
    if digest.startswith("sha256:"):
        digest = digest[7:]
    else:
        digest = read(asset["browser_download_url"] + ".sha256").decode().strip().split()[0]
    if not re.fullmatch(r"[0-9a-f]{64}", digest):
        raise ValueError("Publisher did not provide a valid SHA-256")
    return dict(name=asset["name"], url=asset["browser_download_url"], size=asset["size"], sha256=digest)

def fetch_record(name, url):
    blob = read(url)
    (CACHE / name).write_bytes(blob)
    return dict(name=name, url=url, size=len(blob), sha256=hashlib.sha256(blob).hexdigest())

def main():
    CACHE.mkdir(parents=True, exist_ok=True)
    java = metadata("https://api.github.com/repos/adoptium/temurin21-binaries/releases/latest")
    jre = next(asset for asset in java["assets"] if asset["name"].startswith("OpenJDK21U-jre_x64_linux_hotspot_") and asset["name"].endswith(".tar.gz"))
    lock = dict(schemaVersion=1, architecture="x64", jre=asset_record(jre), javafx=[], python={}, wheels=[], fonts=[])
    lock["jre"]["version"] = java["tag_name"]
    for module in ("base", "graphics", "controls"):
        name = f"javafx-{module}-21.0.8-linux.jar"
        lock["javafx"].append(fetch_record(name, f"https://repo.maven.apache.org/maven2/org/openjfx/javafx-{module}/21.0.8/{name}"))
    release = metadata("https://api.github.com/repos/astral-sh/python-build-standalone/releases/latest")
    python = next(asset for asset in release["assets"] if re.match(r"cpython-3\.12\..*-x86_64-unknown-linux-gnu-install_only\.tar\.gz$", asset["name"]))
    lock["python"] = asset_record(python)
    for name, version in (("ctranslate2", "4.8.0"), ("numpy", "2.2.6"), ("PyYAML", "6.0.2"), ("sentencepiece", "0.2.3"), ("setuptools", "78.1.1")):
        package = metadata(f"https://pypi.org/pypi/{name}/{version}/json")
        wheels = [row for row in package["urls"] if row["filename"].endswith(".whl") and (
            ("cp312" in row["filename"] and "manylinux" in row["filename"] and "x86_64" in row["filename"])
            or row["filename"].endswith("py3-none-any.whl"))]
        if not wheels:
            raise ValueError(f"No CPython 3.12 Linux x64 wheel for {name} {version}")
        wheel = wheels[0]
        lock["wheels"].append(dict(package=name, version=version, name=wheel["filename"], url=wheel["url"], size=wheel["size"], sha256=wheel["digests"]["sha256"]))
    for weight in ("Regular", "Bold"):
        name = f"SourceHanSerifCN-{weight}.otf"
        path = ROOT / "Assets/Fonts" / name
        lock["fonts"].append(dict(name=name, source=path.relative_to(ROOT).as_posix(), size=path.stat().st_size, sha256=hashlib.sha256(path.read_bytes()).hexdigest()))
    appimage = metadata("https://api.github.com/repos/AppImage/appimagetool/releases/latest")
    tool = next(asset for asset in appimage["assets"] if asset["name"] == "appimagetool-x86_64.AppImage")
    lock["appimagetool"] = {**asset_record(tool), "url": tool["url"], "accept": "application/octet-stream", "publisherUrl": tool["browser_download_url"], "assetId": tool["id"]}
    lock["licenses"] = []
    bundled_license = ROOT / "Licenses/Source-Han-Serif-OFL.txt"
    lock["licenses"].append(dict(path=bundled_license.relative_to(ROOT).as_posix(), sha256=hashlib.sha256(bundled_license.read_bytes()).hexdigest(), url="https://github.com/adobe-fonts/source-han-serif"))
    for name, url in (("Inter-OFL.txt", "https://raw.githubusercontent.com/rsms/inter/v4.1/LICENSE.txt"),
                      ("Avalonia-MIT.txt", "https://raw.githubusercontent.com/AvaloniaUI/Avalonia/12.1.6/licence.md")):
        data = read(url); (ROOT / "Licenses" / name).write_bytes(data)
        lock["licenses"].append(dict(path="Licenses/" + name, sha256=hashlib.sha256(data).hexdigest(), url=url))
    destination = ROOT / "tools/linux-deps.lock.json"
    destination.write_text(json.dumps(lock, indent=2) + "\n", encoding="utf-8")
    print(f"Locked Java, JavaFX, Python, {len(lock['wheels'])} wheels and {len(lock['fonts'])} fonts: {destination}")

if __name__ == "__main__":
    main()
