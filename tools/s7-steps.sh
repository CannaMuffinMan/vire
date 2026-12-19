#!/usr/bin/env bash
# S7 host compile steps/s. Does not raise arena 33554432, list 100000,
# ProgramStepCap 5000000, compiler itemCap 1000000, gen1 PE 999424, or any timeout.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
export DOTNET_CLI_TELEMETRY_OPTOUT=1
unset VIRE_BUDGET || true
unset VIRE_DEBUGGER || true

# Image floors. Probe guest measured 53248 bytes. Compiler image measured 999424.
# 4096 rejects a 2-byte MZ/ELF stub on the probe. 900000 rejects a short
# compiler blob and stays under the 999424 cap (room for a later L1 shrink).
PROBE_IMAGE_FLOOR=4096
S7_IMAGE_FLOOR=900000
S7_IMAGE_CAP=999424
S7_STEP_CAP=5000000

# Immutable rollup SHA that has no steps/s log (L6 fail-before).
BASE_SHA="${S7_FAIL_BEFORE_SHA:-53381573e16a94f4387cd46adfba3f29a73778c1}"
AFTER_SHA="$(git rev-parse HEAD)"
echo "fail_before_sha $BASE_SHA"
echo "pass_after_sha $AFTER_SHA"
echo "os $(uname -s) $(uname -m)"
echo "cores $(nproc)"
uptime
dotnet --version | awk '{print "dotnet_sdk "$1}'

if ! git cat-file -t "$BASE_SHA" >/dev/null 2>&1; then
  git fetch origin "$BASE_SHA"
fi

missing=0
for path in COMPILE-PERF.md probe-host-compile.vire tools/s7-steps.sh; do
  if git cat-file -e "$BASE_SHA:$path" 2>/dev/null; then
    echo "FAIL_BEFORE expected $path absent at $BASE_SHA" >&2
    exit 1
  fi
  missing=$((missing + 1))
  echo "fail_before_missing $path"
done
echo "FAIL_BEFORE at $BASE_SHA: $missing files absent, no host compile steps/s log on that SHA"

check_caps() {
  grep -q 'public const int ProgramStepCap = 5000000;' Vire.cs
  grep -q 'int itemCap = 100000;' Vire.cs
  grep -q 'itemCap = 1000000;' Vire.cs
  grep -q 'let image be emitU32 with image, 33554432' src/rt.vire
  grep -q '100000' Vire.cs
  echo "caps_ok ProgramStepCap=5000000 list=100000 itemCap=1000000 arena=33554432"
}
check_caps

S7_GATE_DIR="$(mktemp -d)"
cleanup() { rm -rf "$S7_GATE_DIR"; }
trap cleanup EXIT
cat > "$S7_GATE_DIR/s7gate.py" <<'PY'
def reject(steps, image, floor, cap, step_cap):
    if steps < 1 or steps > step_cap:
        return "total_steps %s not in 1..%s" % (steps, step_cap)
    if not (image[:4] == b"\x7fELF" or image[:2] == b"MZ"):
        return "image magic is not ELF or MZ"
    if len(image) < floor:
        return "image %d bytes under floor %d" % (len(image), floor)
    if len(image) > cap:
        return "image %d bytes over cap %d" % (len(image), cap)
    return ""
PY
export PYTHONPATH="$S7_GATE_DIR${PYTHONPATH:+:$PYTHONPATH}"
python3 - "$PROBE_IMAGE_FLOOR" "$S7_IMAGE_FLOOR" "$S7_IMAGE_CAP" "$S7_STEP_CAP" <<'PY'
import sys
from s7gate import reject
probe_floor, s7_floor, cap, step_cap = (int(x) for x in sys.argv[1:5])
elf = b"\x7fELF"
mz = b"MZ"
full = elf + b"\0" * (cap - 4)
cases = [
    (0, full, s7_floor, "steps"),
    (step_cap + 1, full, s7_floor, "steps"),
    (362526, elf, s7_floor, "floor"),
    (362526, mz, s7_floor, "floor"),
    (362526, b"ZZ" * (s7_floor // 2), s7_floor, "magic"),
    (362526, elf + b"\0" * cap, s7_floor, "cap"),
    (4330, mz, probe_floor, "floor"),
]
for steps, image, floor, kind in cases:
    err = reject(steps, image, floor, cap, step_cap)
    if kind not in err:
        raise SystemExit("gate missed %s: %r" % (kind, err))
if reject(362526, full, s7_floor, cap, step_cap):
    raise SystemExit("gate rejected a full ELF at the cap")
if reject(4330, elf + b"\0" * (53248 - 4), probe_floor, cap, step_cap):
    raise SystemExit("gate rejected a probe-sized ELF")
print("s7_gate_negatives_ok")
print("probe_image_floor", probe_floor)
print("s7_image_floor", s7_floor)
print("s7_image_cap", cap)
print("s7_step_cap", step_cap)
PY

dotnet build vire.csproj -c Release --nologo
VIRE_DLL="$ROOT/bin/Release/net10.0/vire.dll"
if [[ ! -f "$VIRE_DLL" ]]; then
  echo "missing $VIRE_DLL" >&2
  exit 1
fi

bash "$ROOT/tools/stage-compiler-src.sh"
mkdir -p data
cp "$ROOT/samples/probe-host-compile.vire" data/probe-host-compile.vire

run_compile() {
  local name="$1"
  local src="$2"
  local hex="$3"
  local floor="$4"
  rm -f "$hex"
  local out err
  out="$(mktemp)"
  err="$(mktemp)"
  local start end
  start="$(python3 -c 'import time; print("%.6f" % time.time())')"
  set +e
  dotnet exec "$VIRE_DLL" --compiler compile-native.vire "$src" "$hex" >"$out" 2>"$err"
  local code=$?
  set -e
  end="$(python3 -c 'import time; print("%.6f" % time.time())')"
  cat "$out"
  cat "$err" >&2
  python3 - "$name" "$code" "$start" "$end" "$out" "$err" "$hex" "$floor" "$S7_IMAGE_CAP" "$S7_STEP_CAP" <<'PY'
import pathlib, re, sys
from s7gate import reject
name, code, start, end, outp, errp, hexp, floor, cap, step_cap = sys.argv[1:11]
floor, cap, step_cap = int(floor), int(cap), int(step_cap)
code = int(code)
wall = float(end) - float(start)
stdout = pathlib.Path(outp).read_text(errors="replace")
stderr = pathlib.Path(errp).read_text(errors="replace")
m = re.search(r"total_steps=(\d+)", stderr)
pending = re.search(r"total_pending=(\d+)", stderr)
batch = re.search(r"step_batch=(\d+)", stderr)
probes = re.search(r"break_probes=(\d+)", stderr)
beats = re.findall(r"still running steps=(\d+)", stderr)
steps = int(m.group(1)) if m else -1
print(f"{name}_exit {code}")
print(f"{name}_wall_sec {wall:.3f}")
print(f"{name}_total_steps {steps}")
print(f"{name}_total_pending {pending.group(1) if pending else -1}")
print(f"{name}_step_batch {batch.group(1) if batch else -1}")
print(f"{name}_break_probes {probes.group(1) if probes else -1}")
print(f"{name}_heartbeats {len(beats)}")
if wall > 0 and steps >= 0:
    print(f"{name}_steps_per_sec {steps / wall:.3f}")
else:
    print(f"{name}_steps_per_sec nan")
if "compiled" not in stdout:
    raise SystemExit(f"{name} missing compiled on stdout")
if code != 0:
    raise SystemExit(f"{name} exit {code}")
if probes and int(probes.group(1)) != 0:
    raise SystemExit(f"{name} break_probes={probes.group(1)} (unset VIRE_DEBUGGER)")
raw = pathlib.Path(hexp).read_text(errors="replace").strip()
image = bytes.fromhex(raw)
err = reject(steps, image, floor, cap, step_cap)
print(f"{name}_image_bytes {len(image)}")
print(f"{name}_image_floor {floor}")
if err:
    raise SystemExit(f"{name} {err}")
PY
  rm -f "$out" "$err"
}

echo "ci_ref_steps 170656"
echo "ci_ref_wall_sec_lo 332"
echo "ci_ref_wall_sec_hi 362"
echo "ci_ref_steps_per_sec_lo $(python3 -c 'print("%.3f" % (170656/362))')"
echo "ci_ref_steps_per_sec_hi $(python3 -c 'print("%.3f" % (170656/332))')"
echo "grokbuild_7c7c8ea_timeout_sec 420"
echo "grokbuild_7c7c8ea_steps 25363"
echo "grokbuild_7c7c8ea_steps_per_sec $(python3 -c 'print("%.3f" % (25363/420))')"

echo "probe_runs 5"
: > data/s7-probe-log.txt
for i in 1 2 3 4 5; do
  echo "probe_run $i"
  run_compile "probe" data/probe-host-compile.vire data/probe-host-compile.hex "$PROBE_IMAGE_FLOOR" | tee -a data/s7-probe-log.txt
done
python3 - <<'PY'
from pathlib import Path
rates = []
steps = []
walls = []
for line in Path("data/s7-probe-log.txt").read_text().splitlines():
    if line.startswith("probe_steps_per_sec "):
        rates.append(float(line.split()[1]))
    elif line.startswith("probe_total_steps "):
        steps.append(int(line.split()[1]))
    elif line.startswith("probe_wall_sec "):
        walls.append(float(line.split()[1]))
if len(rates) != 5:
    raise SystemExit("expected 5 probe_steps_per_sec lines, got %d" % len(rates))
rates.sort()
print("probe_median_steps_per_sec %.3f" % rates[2])
print("probe_min_steps_per_sec %.3f" % rates[0])
print("probe_max_steps_per_sec %.3f" % rates[4])
print("probe_median_total_steps %d" % sorted(steps)[2])
print("probe_median_wall_sec %.3f" % sorted(walls)[2])
PY

echo "s7_job host compile of data/compile-native.vire (gen1)"
run_compile "s7" data/compile-native.vire data/s7-gen1.hex "$S7_IMAGE_FLOOR" | tee data/s7-gen1-log.txt

python3 - "$S7_IMAGE_FLOOR" "$S7_IMAGE_CAP" "$S7_STEP_CAP" <<'PY'
import pathlib, sys
from s7gate import reject
floor, cap, step_cap = (int(x) for x in sys.argv[1:4])
log = pathlib.Path("data/s7-gen1-log.txt").read_text()
steps = -1
for line in log.splitlines():
    if line.startswith("s7_total_steps "):
        steps = int(line.split()[1])
raw = pathlib.Path("data/s7-gen1.hex").read_text().strip()
image = bytes.fromhex(raw)
err = reject(steps, image, floor, cap, step_cap)
print("s7_hex_chars", len(raw))
print("s7_image_bytes", len(image))
print("s7_image_floor", floor)
print("s7_image_vs_999424", cap - len(image))
if err:
    raise SystemExit("s7 " + err)
PY

echo "PASS_AFTER at $AFTER_SHA: ELF or MZ image, 0 < total_steps <= 5000000, s7 image bytes in ${S7_IMAGE_FLOOR}..${S7_IMAGE_CAP}; caps unchanged; no timeout raise"
echo "s7 steps probe ok"
