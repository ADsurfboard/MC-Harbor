"""Run existing dependency and localization regressions on Windows, macOS or Linux."""
from __future__ import annotations
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parent.parent

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--jdk", required=True, type=Path)
    parser.add_argument("--javafx", type=Path, default=ROOT / "build/linux-x64/javafx")
    args = parser.parse_args()
    suffix = ".exe" if os.name == "nt" else ""
    java = str(args.jdk / "bin" / ("java" + suffix)); javac = str(args.jdk / "bin" / ("javac" + suffix))
    classpath = os.pathsep.join(map(str, [ROOT / "build/Backend.jar", ROOT / "vendor/HMCLCore.jar", *args.javafx.glob("*.jar")]))
    evidence = ROOT / "evidence"; evidence.mkdir(exist_ok=True)
    (ROOT / "build").mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="linux-java-checks-", dir=ROOT / "build") as temporary:
        stage = Path(temporary); classes = stage / "classes"; classes.mkdir()
        sources = [ROOT / "linux/backend-checks" / (name + ".java") for name in ("DependencyChecks", "UpdateBackendChecks", "LocalizationBackendChecks")]
        subprocess.run([javac, "--release", "17", "-encoding", "UTF-8", "-cp", classpath, "-d", str(classes), *map(str, sources)], check=True)
        for name, report in (("DependencyChecks", "dependency-checks-report.json"), ("UpdateBackendChecks", "update-backend-report.json")):
            subprocess.run([java, "-Xmx384m", "-Dfile.encoding=UTF-8", "-Djava.awt.headless=true", "-cp", str(classes) + os.pathsep + classpath,
                            "net.morben.shenggan." + name, str(stage / name)], check=True)
            shutil.copy2(stage / report, evidence / ("linux-" + report))
            result = json.loads((stage / report).read_text(encoding="utf-8"))
            if result["failed"]: raise SystemExit("Production backend regression failed.")
            print(f"{name}: {result['passed']} passed", flush=True)

if __name__ == "__main__": main()
