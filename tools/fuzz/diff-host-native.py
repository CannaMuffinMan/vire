#!/usr/bin/env python3
import os, pathlib, subprocess, sys, concurrent.futures

ROOT = pathlib.Path(__file__).resolve().parents[2]
DLL = ROOT / "bin" / "Release" / "net10.0" / "vire.dll"
WORKDIR = ROOT / "data" / "fuzz-native-diff"
VALID = ROOT / "tools" / "fuzz" / "corpus" / "valid"
N = int(os.environ.get("VIRE_FUZZ_NATIVE_ITERS", "4"))
JOBS = int(os.environ.get("VIRE_FUZZ_NATIVE_JOBS", "1"))

seeds = []
if VALID.exists():
    seeds = sorted(VALID.glob("p*.vire"))
if not seeds:
    seeds = [
        ROOT / "tools/fuzz/corpus/diff-add.vire",
        ROOT / "tools/fuzz/corpus/diff-say.vire",
        ROOT / "tools/fuzz/corpus/diff-list.vire",
        ROOT / "tests/fuzz/corpus/hello.vire",
    ]
seeds = [p for p in seeds if p.exists()][:N]
if not seeds:
    sys.exit("no seeds")
WORKDIR.mkdir(parents=True, exist_ok=True)
env = os.environ.copy()
env["VIRE_HEADLESS"] = "1"
env.pop("VIRE_BUDGET", None)

def hex_to_bin(hx, dest):
    pathlib.Path(dest).write_bytes(bytes.fromhex(pathlib.Path(hx).read_text().strip()))

def one(i, src):
    guest = WORKDIR / ("g%d.vire" % i)
    guest.write_text(src.read_text(encoding="utf-8"), encoding="utf-8")
    rel = "data/fuzz-native-diff/g%d.vire" % i
    host = subprocess.run(
        ["dotnet", "exec", str(DLL), rel],
        cwd=ROOT, env=env, capture_output=True, text=True, timeout=60,
    )
    hexrel = "data/fuzz-native-diff/g%d.hex" % i
    comp = subprocess.run(
        ["dotnet", "exec", str(DLL), "--compiler", "compile-native.vire", rel, hexrel],
        cwd=ROOT, env=env, capture_output=True, text=True, timeout=120,
    )
    if comp.returncode != 0:
        if "internal error" in (comp.stdout + comp.stderr).lower():
            return i, False, "internal error compile"
        return i, True, "compile-fail-closed"
    hx = ROOT / hexrel
    elf = WORKDIR / ("g%d.elf" % i)
    hex_to_bin(hx, elf)
    elf.chmod(0o755)
    nat = subprocess.run([str(elf)], cwd=ROOT, capture_output=True, text=True, timeout=30)
    if host.stdout == nat.stdout and host.returncode == nat.returncode:
        return i, True, "match"
    pathlib.Path(ROOT / "tests/fuzz/findings").mkdir(parents=True, exist_ok=True)
    (ROOT / "tests/fuzz/findings" / ("native-diff-g%d.vire" % i)).write_text(src.read_text(), encoding="utf-8")
    return i, False, "mismatch host=%r native=%r" % (host.stdout, nat.stdout)

ok = fail = 0
print("native-diff n=%s jobs=%s" % (len(seeds), JOBS))
with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, JOBS)) as ex:
    futs = [ex.submit(one, i, src) for i, src in enumerate(seeds)]
    for fut in concurrent.futures.as_completed(futs):
        i, good, msg = fut.result()
        print("g%d %s %s" % (i, "ok" if good else "FAIL", msg))
        if good:
            ok += 1
        else:
            fail += 1
print("native-diff ok=%s fail=%s corpus=%s" % (ok, fail, len(seeds)))
sys.exit(0 if fail == 0 else 1)
