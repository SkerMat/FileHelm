"""Verify RAR and 7z extraction against archives made by independent encoders."""
import argparse
import os
import random
import shutil
import struct
import subprocess
import tempfile
import zipfile
import zlib
from pathlib import Path

project = Path(__file__).resolve().parents[1]
programs = Path(os.environ["ProgramFiles"])
parser = argparse.ArgumentParser()
parser.add_argument("app", type=Path, nargs="?", default=project / "FileHelm.exe")
parser.add_argument("--rar", default=shutil.which("rar.exe") or programs / "WinRAR/Rar.exe")
parser.add_argument("--sevenzip", default=shutil.which("7z.exe") or programs / "7-Zip/7z.exe")
args = parser.parse_args()
compiler = next((Path(os.environ["WINDIR"]) / "Microsoft.NET").glob("Framework*/v4.0.30319/csc.exe"))
failures = []


def check(ok, label):
    print("PASS" if ok else "FAIL", label)
    if not ok:
        failures.append(label)


def tree(folder):
    return {p.relative_to(folder): None if p.is_dir() else p.read_bytes() for p in folder.rglob("*")}


def make(name, files, *options):
    archive = base / name
    if name.lower().endswith(".rar"):
        command = [args.rar, "a", "-cfg-", "-idq", "-r"]
    else:
        command = [args.sevenzip, "a", "-t7z", "-bd", "-bso0"]
    subprocess.run([*command, *options, archive, *files], cwd=source, check=True, timeout=60)
    return archive


def extract(archive, expected=None, output=None):
    before = set(target.iterdir())
    result = subprocess.run([driver, args.app.resolve(), "unpack", target, archive],
                            capture_output=True, timeout=30)
    created = set(target.iterdir()) - before
    if expected is None:
        check(result.returncode == 1 and not created, "reject and clean up " + archive.name)
    else:
        folder = target / (output or archive.stem)
        if result.returncode:
            print(result.stderr.decode("utf-8", "replace")[:600])
        check(result.returncode == 0 and created == {folder} and tree(folder) == expected,
              "exact tree " + folder.name)
    return result


def rar4_stored(name, data):
    # Current RAR encoders no longer create the older RAR 4 format.
    def header(kind, flags, body=b""):
        block = struct.pack("<BHH", kind, flags, 7 + len(body)) + body
        return struct.pack("<H", zlib.crc32(block) & 0xffff) + block

    fields = struct.pack("<IIBIIBBHI", len(data), len(data), 2, zlib.crc32(data),
                         0x50210000, 20, 0x30, len(name), 0x20)
    return (b"Rar!\x1a\x07\x00" + header(0x73, 0, bytes(6)) +
            header(0x74, 0x8000, fields + name) + data + header(0x7b, 0x4000))


with tempfile.TemporaryDirectory(dir=project, prefix="ArchiveTests-") as tmp:
    base = Path(tmp)
    source = base / "zdroje"
    target = base / "výsledok"
    driver = base / "ArchiveDriver.exe"
    subprocess.run([compiler, "/nologo", "/target:exe", "/out:" + str(driver),
                    "/win32manifest:" + str(project / "FileHelm.manifest"),
                    project / "tests/ZipDriver.cs"], check=True)
    source.mkdir()
    target.mkdir()
    sub = source / "Žltý priečinok 🚀"
    (sub / "vnorený" / "prázdny").mkdir(parents=True)
    (sub / "vnorený" / "zero").touch()
    (sub / "text.txt").write_bytes("Šťastný deň.\n".encode() * 10000)
    (sub / "vnorený" / "text.txt").write_bytes("Iné dáta.\n".encode() * 10000)
    binary = random.Random(273).randbytes(1024 * 1024 + 17)
    (source / "binary.dat").write_bytes(binary)
    expected = tree(source)
    for ext in ["rar", "7z"]:
        files = [sub.name, "binary.dat"]
        normal = make("Obyčajný " + ext + "." + ext.upper(), files)
        original = normal.read_bytes()
        extract(normal, expected)
        extract(normal, expected, normal.stem + " (2)")
        check(tree(target / normal.stem) == expected and normal.read_bytes() == original,
              ext + " existing files and archive unchanged")
        check((target / normal.stem / "binary.dat").exists() and
              abs((target / normal.stem / "binary.dat").stat().st_mtime -
                  (source / "binary.dat").stat().st_mtime) < 2.1, ext + " timestamp")
        solid = make("Solid-" + ext + "." + ext, files, "-s" if ext == "rar" else "-ms=on")
        extract(solid, expected)
        for sample in [solid, normal]:
            selected = sub.name + "/vnorený/text.txt"
            out = base / ("selection-" + sample.name)
            out.mkdir()
            result = subprocess.run([driver, args.app.resolve(), "browse", out, sample, selected], timeout=30)
            check(result.returncode == 0 and list(out.rglob("*.txt")) == [out / sample.stem / selected]
                  and (out / sample.stem / selected).read_bytes() == (source / selected).read_bytes()
                  and not list(out.rglob("binary.dat")), "selective extraction " + sample.name)
        stored = make("Stored-" + ext + "." + ext, ["binary.dat"], "-m0" if ext == "rar" else "-mx=0")
        extract(stored, {Path("binary.dat"): binary})
        data = bytearray(stored.read_bytes())
        data[data.index(binary[:256]) + 1053] ^= 1
        damaged = base / ("damaged." + ext)
        damaged.write_bytes(data)
        extract(damaged)
        truncated = base / ("truncated." + ext)
        truncated.write_bytes(original[:len(original) // 2])
        extract(truncated)
        invalid = base / ("wrong-format." + ext)
        with zipfile.ZipFile(invalid, "w") as archive:
            archive.writestr("not-the-format", b"ZIP")
        extract(invalid)
        encrypted = make("protected." + ext, ["binary.dat"], "-pTestOnly123")
        extract(encrypted)
        encrypted_headers = make("hidden." + ext, ["binary.dat"],
                                 *(["-hpTestOnly123"] if ext == "rar" else ["-pTestOnly123", "-mhe=on"]))
        extract(encrypted_headers)
        empty = make("empty-" + ext + "." + ext, [str(Path(sub.name) / "vnorený" / "prázdny")])
        extract(empty, {p: v for p, v in expected.items() if v is None})
    old = base / "legacy.rar"
    old.write_bytes(rar4_stored(b"older.txt", b"RAR 4.0"))
    extract(old, {Path("older.txt"): b"RAR 4.0"})
    # This file must never be written outside the new extraction directory.
    unsafe = base / "unsafe.rar"
    unsafe.write_bytes(rar4_stored(b"../outside.txt", b"test"))
    extract(unsafe)
    check(not (target / "outside.txt").exists(), "no parent path writes")
    other = base / "windows.7z"
    subprocess.run(["tar.exe", "-acf", "../windows.7z", "binary.dat"], cwd=source, check=True)
    extract(other, {Path("binary.dat"): binary})
    sparse = make("plain.7z", [sub.name, "binary.dat"], "-ms=off", "-m0=lzma")
    extract(sparse, expected)
    blake = make("alternative.rar", ["binary.dat"], "-htb", "-m0")
    extract(blake, {Path("binary.dat"): binary})
    data = bytearray(blake.read_bytes())
    data[data.index(binary[:256]) + 1234] ^= 1
    damaged = base / "damaged-alternative.rar"
    damaged.write_bytes(data)
    extract(damaged)
    for extension in ("rar", "7z"):
        bad = base / ("empty-file." + extension)
        bad.touch()
        extract(bad)
        bad.write_bytes(b"Invalid archive data")
        extract(bad)
    check(tree(source) == expected, "source unchanged")

if failures:
    raise SystemExit("Failed: " + ", ".join(failures))
