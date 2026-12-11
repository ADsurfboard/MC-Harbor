"""Exercise a self-contained Linux app, media, activation and bundled Python without an SDK."""
from __future__ import annotations
import argparse
import json
import os
from pathlib import Path
import subprocess
import signal
import tempfile
import tarfile

ROOT = Path(__file__).resolve().parent.parent

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--directory", type=Path, default=ROOT / "build/MC-Harbor-Linux-x64")
    form = parser.add_mutually_exclusive_group()
    form.add_argument("--appimage", type=Path)
    form.add_argument("--archive", type=Path)
    args = parser.parse_args()
    if not os.sys.platform.startswith("linux"): raise SystemExit("Run this check on Linux under X11 or xvfb-run.")
    app = args.directory.resolve(); evidence = ROOT / "evidence"; evidence.mkdir(exist_ok=True)
    (ROOT / "build").mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="native-linux-", dir=ROOT / "build") as temporary:
        workspace = Path(temporary)
        if args.archive:
            unpacked = workspace / "unpacked"; unpacked.mkdir()
            with tarfile.open(args.archive, "r:gz") as archive: archive.extractall(unpacked, filter="data")
            app = unpacked / "MC-Harbor-Linux"
        data = workspace / "data"; data.mkdir(); game = data / "game"; version = game / "versions/Linux Native Smoke"; version.mkdir(parents=True)
        (version / "Linux Native Smoke.json").write_text(json.dumps(dict(id="Linux Native Smoke", gameVersion="1.20.1", libraries=[])))
        video = workspace / "moving-wallpaper.mp4"
        subprocess.run(["ffmpeg", "-nostdin", "-y", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=24:duration=3",
                        "-vf", "hue=H=2*PI*t", "-an", "-c:v", "libx264", "-threads", "2", "-pix_fmt", "yuv420p", str(video)], check=True, timeout=30)
        settings = dict(gameRoot=str(game), introEnabled="false", soundsEnabled="false", wallpaperFile=str(video), wallpaperOpacity="86")
        (data / "preferences.json").write_text(json.dumps(settings))
        report = evidence / ("linux-appimage-smoke-report.json" if args.appimage else "linux-native-smoke-report.json")
        environment = {**os.environ, "SHENGGAN_DATA_DIR": str(data), "LIBGL_ALWAYS_SOFTWARE": "1", "APPIMAGE_EXTRACT_AND_RUN": "1"}
        executable = args.appimage.resolve() if args.appimage else app / "AppRun"
        with subprocess.Popen([str(executable), "--smoke-test", "--smoke-report", str(report)], env=environment, start_new_session=True) as process:
            try:
                exit_code = process.wait(timeout=90)
                if exit_code:
                    if report.is_file(): print(report.read_text(), flush=True)
                    raise SystemExit(f"Published app smoke check failed (exit {exit_code}).")
            finally:
                try: os.killpg(process.pid, signal.SIGTERM)
                except ProcessLookupError: pass
                if process.poll() is None:
                    try: process.wait(timeout=5)
                    except subprocess.TimeoutExpired: os.killpg(process.pid, signal.SIGKILL); process.wait()
        result = json.loads(report.read_text())
        if result.get("failure") or len(result.get("checks", {})) != 4 or not all(result["checks"].values()):
            print(json.dumps(result, indent=2), flush=True)
            raise SystemExit("Native app smoke check did not finish.")
        if not args.appimage:
            python = str(app / "Translation/Python/bin/python3")
            packages = data / "packages"
            subprocess.run([python, "-IB", "-m", "pip", "--isolated", "--disable-pip-version-check", "install", "--no-index", "--only-binary=:all:", "--require-hashes",
                            "--find-links", str(app / "Translation/wheels"), "--target", str(packages), "-r", str(app / "Translation/requirements-linux.txt")], check=True, timeout=120)
            code = "import sys;sys.path.insert(0,sys.argv[1]);import numpy,ctranslate2,sentencepiece,yaml;print(ctranslate2.get_supported_compute_types('cpu'))"
            subprocess.run([python, "-IB", "-c", code, str(packages)], check=True, timeout=30)
        print("Published Linux media, activation and runtime checks passed.")

if __name__ == "__main__": main()
