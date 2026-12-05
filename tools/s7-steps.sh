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

dotnet build vire.csproj -c Release --nologo
VIRE_DLL="$ROOT/bin/Release/net10.0/vire.dll"
if [[ ! -f "$VIRE_DLL" ]]; then
  echo "missing $VIRE_DLL" >&2
  exit 1
fi

bash "$ROOT/tools/stage-compiler-src.sh"
mkdir -p data
cp "$ROOT/probe-host-compile.vire" data/probe-host-compile.vire

run_compile() {
  local name="$1"
  local src="$2"
  local hex="$3"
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
  python3 - "$name" "$code" "$start" "$end" "$out" "$err" "$hex" <<'PY'
import pathlib, re, sys
name, code, start, end, outp, errp, hexp = sys.argv[1:8]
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
if steps < 0:
    raise SystemExit(f"{name} missing total_steps")
if steps > 5000000:
    raise SystemExit(f"{name} total_steps {steps} exceeds ProgramStepCap 5000000")
if probes and int(probes.group(1)) != 0:
    raise SystemExit(f"{name} break_probes={probes.group(1)} (unset VIRE_DEBUGGER)")
hex_path = pathlib.Path(hexp)
if not hex_path.is_file() or hex_path.stat().st_size < 2:
    raise SystemExit(f"{name} missing hex {hexp}")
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
  run_compile "probe" data/probe-host-compile.vire data/probe-host-compile.hex | tee -a data/s7-probe-log.txt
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
run_compile "s7" data/compile-native.vire data/s7-gen1.hex

python3 - <<'PY'
from pathlib import Path
raw = Path("data/s7-gen1.hex").read_text().strip()
b = bytes.fromhex(raw)
print("s7_hex_chars", len(raw))
print("s7_image_bytes", len(b))
if len(b) > 999424:
    raise SystemExit("s7 image exceeds gen1 PE policy cap 999424")
print("s7_image_vs_999424", 999424 - len(b))
PY

echo "PASS_AFTER at $AFTER_SHA: printed steps/s for probe x5 and s7 gen1 host compile; total_steps<=5000000; caps unchanged; no timeout raise"
echo "s7 steps probe ok"
