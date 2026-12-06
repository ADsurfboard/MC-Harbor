"""Run the production bridge against disposable files, NBT, accounts and language archives."""
from __future__ import annotations
import argparse
import gzip
import json
import os
from pathlib import Path
import struct
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parent.parent

def string(value):
    data = value.encode("utf-8")
    return struct.pack(">H", len(data)) + data

def tag(kind, name, value):
    return bytes([kind]) + string(name) + value

def world_bytes():
    player = b"".join((tag(5, "Health", struct.pack(">f", 20)), tag(3, "foodLevel", struct.pack(">i", 20)),
        tag(5, "foodSaturationLevel", struct.pack(">f", 5)), tag(3, "XpLevel", struct.pack(">i", 0)),
        tag(5, "XpP", struct.pack(">f", 0)), tag(3, "XpTotal", struct.pack(">i", 0)))) + b"\0"
    data = b"".join((tag(8, "LevelName", string("Fixture World")), tag(3, "GameType", struct.pack(">i", 0)),
        tag(1, "Difficulty", b"\x02"), tag(1, "hardcore", b"\0"), tag(1, "allowCommands", b"\0"),
        tag(4, "Time", struct.pack(">q", 24000)), tag(4, "DayTime", struct.pack(">q", 24000)),
        tag(8, "UnknownModTag", string("keep-me-byte-preserved")), tag(10, "Player", player))) + b"\0"
    return gzip.compress(tag(10, "", tag(10, "Data", data) + b"\0"), mtime=0)

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--java", type=Path, required=True)
    parser.add_argument("--javafx", type=Path, required=True)
    parser.add_argument("--backend", type=Path, default=ROOT / "build/Backend.jar")
    args = parser.parse_args()
    evidence = ROOT / "evidence"
    evidence.mkdir(exist_ok=True)
    checks = []
    (ROOT / "build").mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="harbor-backend-", dir=ROOT / "build") as temporary:
        sandbox = Path(temporary)
        data = sandbox / "data"
        data.mkdir()
        game_root = sandbox / "game 中文"
        run = game_root / "versions/1.20.1"
        (run / "mods").mkdir(parents=True)
        (run / "1.20.1.json").write_text(json.dumps(dict(id="1.20.1", type="release", mainClass="net.minecraft.client.main.Main", libraries=[])), encoding="utf-8")
        with zipfile.ZipFile(run / "1.20.1.jar", "w") as jar:
            jar.writestr("version.json", json.dumps(dict(id="1.20.1", name="1.20.1", pack_version=dict(resource=15, data=15))))
        with zipfile.ZipFile(run / "mods/fixture.jar", "w") as jar:
            jar.writestr("fabric.mod.json", json.dumps(dict(schemaVersion=1, id="harborfixture", version="1", name="Harbor Fixture")))
            jar.writestr("assets/harborfixture/lang/en_us.json", json.dumps({"fixture.greeting": "Hello %s", "fixture.item": "Test item"}))
        world = run / "saves/FixtureWorld"
        world.mkdir(parents=True)
        level = world / "level.dat"
        original = world_bytes()
        level.write_bytes(original)
        cp = os.pathsep.join(map(str, [args.backend.resolve(), ROOT / "vendor/HMCLCore.jar", *sorted(args.javafx.resolve().glob("*.jar"))]))
        base = [str(args.java.resolve()), "-Xmx384m", "-Dfile.encoding=UTF-8", "-Djava.awt.headless=true", "-Dshenggan.headless=true", "-Dhmcl.dir=" + str(data), "-cp", cp, "net.morben.shenggan.NativeBridge"]
        def call(command, expect_error=False, **arguments):
            request = dict(command=command, root=str(game_root), source="official", id="1.20.1", version="1.20.1", loader="vanilla", runDirectory=str(run), **arguments)
            process = subprocess.run(base, input=json.dumps(request, ensure_ascii=False) + "\n", capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60)
            events = []
            for line in process.stdout.splitlines():
                try:
                    events.append(json.loads(line))
                except ValueError:
                    pass
            errors = [event.get("message") for event in events if event.get("event") == "error"]
            if expect_error:
                assert process.returncode or errors, command + " unexpectedly succeeded"
                return errors
            if process.returncode or errors:
                raise AssertionError(command + ": " + str(errors) + "\n" + process.stderr[-2000:])
            return next(event["data"] for event in events if event.get("event") == "result")
        def check(condition, label):
            assert condition, label
            checks.append(label)
            print("PASS: " + label, flush=True)
        info = call("platformInfo")
        check(info["javaVersion"].startswith("21."), "packaged launcher runtime is Java 21")
        check(call("inspectJava", gameJava=str(args.java.resolve()))["compatibleArchitecture"], "native Java architecture matches the game platform")
        offline = call("offlineAccount", username="HarborFixture")
        check(offline["metadata"]["kind"] == "offline", "production offline authentication creates an account")
        check(call("offlineAccount", username="HarborFixture")["metadata"]["uuid"] == offline["metadata"]["uuid"], "offline UUID is deterministic")
        check(len(call("resources")["resources"]) >= 2, "real resource scan finds fixture mod and world")
        snapshot = call("worldRead", world="FixtureWorld")
        check(snapshot["values"]["name"] == "Fixture World", "production NBT reader reads world metadata")
        saved = call("worldSave", world="FixtureWorld", player=snapshot["player"], revision=snapshot["revision"], changes=dict(name="Edited Fixture", day=3, xpLevel=7))
        check(Path(saved["backup"]).is_file(), "world edit creates an original-byte backup")
        check(b"keep-me-byte-preserved" in gzip.decompress(level.read_bytes()), "world edit preserves unknown NBT tags")
        check(call("worldRead", world="FixtureWorld")["values"]["name"] == "Edited Fixture", "world edit persists through production reread")
        call("worldSave", expect_error=True, world="FixtureWorld", player=snapshot["player"], revision=snapshot["revision"], changes=dict(name="Stale"))
        check(True, "stale world revision cannot overwrite newer changes")
        backup = call("backup", world="FixtureWorld")
        with zipfile.ZipFile(backup["path"]) as archive:
            check(archive.testzip() is None and archive.read("saves/FixtureWorld/level.dat") == level.read_bytes(), "world backup preserves exact current bytes and CRC")
        project = call("langScan", name="1.20.1")
        sources = project["sources"]
        found = None
        for source in sources:
            entries = call("langRead", project=project["project"], resource=source["id"])["entries"]
            for entry in entries:
                if entry.get("source") == "Hello %s":
                    found = (source, entry)
        check(found is not None, "production language scanner extracts mod English text")
        source, entry = found
        call("langSave", project=project["project"], resource=source["id"], entry=entry["id"], translation="你好 %s")
        output = sandbox / "translated.zip"
        call("langExport", project=project["project"], selected=[source["id"]], output=str(output), packName="Fixture translation", packFormat=15)
        with zipfile.ZipFile(output) as archive:
            translated = json.loads(archive.read("assets/harborfixture/lang/zh_cn.json"))
            check(translated["fixture.greeting"] == "你好 %s", "language export preserves placeholders and translated values")
        source_zip = sandbox / "ai-source.zip"
        call("langExport", project=project["project"], selected=[source["id"]], output=str(source_zip), packName="AI source", packFormat=15, mode="source")
        check(zipfile.is_zipfile(source_zip), "AI source-template export produces a valid ZIP")
        report = dict(platform=info, checks=checks, count=len(checks))
        (evidence / "backend-common-report.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        print(f"{len(checks)} production backend checks passed.")

if __name__ == "__main__":
    main()
