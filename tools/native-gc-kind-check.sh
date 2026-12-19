#!/usr/bin/env bash
# Host compile-native + Unicorn: gc-kind-stress and gc-churn.
# gc-churn needs a high insn cap; bump after a successful collection is << 32MB.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

list_ids() {
  printf '%s\n' gc-kind-stress gc-split-nopressure
  local keep kind
  for keep in 300 470 478 482 490; do
    for kind in textcat replace hex take_arg split to_text add keys extend; do
      printf '%s\n' "$kind:$keep"
    done
  done
  for keep in 300 470; do
    printf '%s\n' "tt:$keep" "mt:$keep"
  done
  printf '%s\n' tah:300
}

if [[ "${1:-}" == "--list" ]]; then
  list_ids
  exit 0
fi

export VIRE_HEADLESS=1
python3 -m pip install --user -q unicorn
if [[ -f "$ROOT/bin/Release/net10.0/vire.dll" ]]; then
  VIRE=(dotnet exec "$ROOT/bin/Release/net10.0/vire.dll")
else
  VIRE=(dotnet run --no-build -c Release --project "$ROOT/vire.csproj" --)
fi
WORKDIR="$ROOT/data/native-gc-kind"
rm -rf "$WORKDIR"
mkdir -p "$WORKDIR"

run_guest() {
  local name="$1"
  local src="$2"
  local count="$3"
  local want="$4"
  local maxbump="$5"
  cp "$src" "$WORKDIR/$name.vire"
  VIRE_BUDGET= "${VIRE[@]}" --compiler compile-native.vire "data/native-gc-kind/$name.vire" "data/native-gc-kind/$name.hex" pe
  local out
  out="$(python3 "$ROOT/tools/native-pe-emu.py" "$WORKDIR/$name.hex" "$count")"
  echo "$out"
  echo "$out" | grep -q 'EXIT 0'
  echo "$out" | grep -q 'FAULTS \[\]'
  printf '%s\n' "$out" | awk '/STDOUT_BEGIN/{p=1;next} /STDOUT_END/{p=0} p' | tr -d '\r' | grep -qx "$want"
  local bump
  bump="$(printf '%s\n' "$out" | awk '/HEAP_BUMP/{print $2}')"
  python3 - "$bump" "$maxbump" "$name" <<'PY'
import sys
bump = int(sys.argv[1], 16)
maxb = int(sys.argv[2], 16)
name = sys.argv[3]
if bump > maxb:
    raise SystemExit(f"{name} HEAP_BUMP {hex(bump)} exceeds {hex(maxb)}")
print(f"{name} HEAP_BUMP {hex(bump)} <= {hex(maxb)}")
PY
}

declare -A SHARD_ON=()
RAN_N=0
if [[ -n "${VIRE_GC_SHARD:-}" ]]; then
  while IFS= read -r id; do
    [[ -n "$id" ]] || continue
    SHARD_ON["$id"]=1
  done < <(python3 "$ROOT/tools/selfhost-gc-assign.py" --shards "${VIRE_GC_SHARDS:?}" --shard "$VIRE_GC_SHARD")
  if [[ ${#SHARD_ON[@]} -eq 0 ]]; then
    echo "shard $VIRE_GC_SHARD assigned no checks" >&2
    exit 1
  fi
fi

take() {
  local id="$1"
  if [[ -n "${VIRE_GC_SHARD:-}" && -z "${SHARD_ON[$id]:-}" ]]; then
    echo "shard skip $id"
    return 1
  fi
  echo "shard run $id"
  if [[ -n "${VIRE_GC_RAN_FILE:-}" ]]; then
    mkdir -p "$(dirname "$VIRE_GC_RAN_FILE")"
    printf '%s\n' "$id" >> "$VIRE_GC_RAN_FILE"
  fi
  RAN_N=$((RAN_N + 1))
  return 0
}

if take gc-kind-stress; then
  run_guest gc-kind-stress "$ROOT/tests/native/gc-kind-stress.vire" 200000000 "gc-kind-stress ok" 0x200000
fi
if take gc-split-nopressure; then
  run_guest gc-split-nopressure "$ROOT/tests/native/gc-split-nopressure.vire" 200000000 "split ok" 0x600000
fi

run_textcat() {
  local keep="$1"
  python3 - "$ROOT/tests/native/gc-textcat-nearfull.vire" "$WORKDIR/textcat-$keep.vire" "$keep" <<'PY'
import sys
src, dst, keep = sys.argv[1], sys.argv[2], sys.argv[3]
text = open(src, encoding="utf-8").read().replace("while n < 470", f"while n < {keep}", 1)
open(dst, "w", encoding="utf-8").write(text)
PY
  VIRE_BUDGET= "${VIRE[@]}" --compiler compile-native.vire "data/native-gc-kind/textcat-$keep.vire" "data/native-gc-kind/textcat-$keep.hex" pe
  local out
  out="$(python3 "$ROOT/tools/native-pe-emu.py" "$WORKDIR/textcat-$keep.hex" 0 || true)"
  echo "$out"
  python3 - "$keep" "$out" <<'PY'
import sys
keep, out = sys.argv[1], sys.argv[2]
faults = ""
for line in out.splitlines():
    if line.startswith("FAULTS "):
        faults = line[len("FAULTS "):]
body = []
on = False
for line in out.splitlines():
    if line.strip() == "STDOUT_BEGIN":
        on = True
        continue
    if line.strip() == "STDOUT_END":
        on = False
        continue
    if on:
        body.append(line.replace("\r", ""))
text = "\n".join(body)
if faults not in ("[]",):
    raise SystemExit(f"textcat keep={keep} crashed faults={faults}")
if "textcat corrupt" in text:
    raise SystemExit(f"textcat keep={keep} corrupt")
k = int(keep)
if k >= 490 and "out of memory" in text:
    print(f"textcat keep={keep} arena-full ok")
    raise SystemExit(0)
if "out of memory" in text:
    raise SystemExit(f"textcat keep={keep} OOM while live set should fit out={text!r}")
if keep in text and "textcat ok" in text:
    print(f"textcat keep={keep} exact ok")
    raise SystemExit(0)
raise SystemExit(f"textcat keep={keep} unexpected out={text!r} faults={faults}")
PY
}

run_nearfull() {
  local kind="$1"
  local src="$2"
  local keep="$3"
  python3 - "$src" "$WORKDIR/${kind}-$keep.vire" "$keep" <<'PY'
import sys
src, dst, keep = sys.argv[1], sys.argv[2], sys.argv[3]
text = open(src, encoding="utf-8").read().replace("while n < 470", f"while n < {keep}", 1)
open(dst, "w", encoding="utf-8").write(text)
PY
  VIRE_BUDGET= "${VIRE[@]}" --compiler compile-native.vire "data/native-gc-kind/${kind}-$keep.vire" "data/native-gc-kind/${kind}-$keep.hex" pe
  local out
  out="$(python3 "$ROOT/tools/native-pe-emu.py" "$WORKDIR/${kind}-$keep.hex" 0 || true)"
  echo "$out"
  python3 - "$kind" "$keep" "$out" <<'PY'
import sys
kind, keep, out = sys.argv[1], sys.argv[2], sys.argv[3]
faults = ""
for line in out.splitlines():
    if line.startswith("FAULTS "):
        faults = line[len("FAULTS "):]
body = []
on = False
for line in out.splitlines():
    if line.strip() == "STDOUT_BEGIN":
        on = True
        continue
    if line.strip() == "STDOUT_END":
        on = False
        continue
    if on:
        body.append(line.replace("\r", ""))
text = "\n".join(body)
if faults not in ("[]",):
    raise SystemExit(f"{kind} keep={keep} crashed faults={faults}")
if f"{kind} corrupt" in text:
    raise SystemExit(f"{kind} keep={keep} corrupt")
k = int(keep)
if k >= 490 and "out of memory" in text:
    print(f"{kind} keep={keep} arena-full ok")
    raise SystemExit(0)
if "out of memory" in text:
    raise SystemExit(f"{kind} keep={keep} OOM while live set should fit out={text!r}")
if keep in text and f"{kind} ok" in text:
    print(f"{kind} keep={keep} exact ok")
    raise SystemExit(0)
raise SystemExit(f"{kind} keep={keep} unexpected out={text!r} faults={faults}")
PY
}

# Full 300..490 is the Windows PE proof (native speed). Unicorn samples the
# crash keeps plus a fitting keep.
for keep in 300 470 478 482 490; do
  if take "textcat:$keep"; then run_textcat "$keep"; fi
  if take "replace:$keep"; then run_nearfull replace "$ROOT/tests/native/gc-replace-nearfull.vire" "$keep"; fi
  if take "hex:$keep"; then run_nearfull hex "$ROOT/tests/native/gc-hex-nearfull.vire" "$keep"; fi
  if take "take_arg:$keep"; then run_nearfull take_arg "$ROOT/tests/native/gc-takearg-nearfull.vire" "$keep"; fi
  if take "split:$keep"; then run_nearfull split "$ROOT/tests/native/gc-split-nearfull.vire" "$keep"; fi
  if take "to_text:$keep"; then run_nearfull to_text "$ROOT/tests/native/gc-to_text-nearfull.vire" "$keep"; fi
  if take "add:$keep"; then run_nearfull add "$ROOT/tests/native/gc-add-nearfull.vire" "$keep"; fi
  if take "keys:$keep"; then run_nearfull keys "$ROOT/tests/native/gc-keys-nearfull.vire" "$keep"; fi
  if take "extend:$keep"; then run_nearfull extend "$ROOT/tests/native/gc-extend-nearfull.vire" "$keep"; fi
done
for keep in 300 470; do
  if take "tt:$keep"; then run_nearfull tt "$ROOT/tests/native/gc-list-totext-nearfull.vire" "$keep"; fi
  if take "mt:$keep"; then run_nearfull mt "$ROOT/tests/native/gc-map-totext-nearfull.vire" "$keep"; fi
done
# Full 40-loop tah at keep 470/482 is the Windows PE proof (native-gc-loop-proof.ps1).
# run_nearfull passes insn count 0. Unicorn treats count 0 and timeout 0 as
# "run forever", and this guest's `while i < 40` does not exit for ~30 minutes
# even at keep 300 (the push selfhost on da49e0e8 printed nothing from
# 18:41:07 until EXIT 0 at 19:10:24). The PR selfhost was cancelled in that
# silent emu. Sample one churn pass so the keep set and text/map checks still
# run, with a finite insn cap and a wall-clock kill.
run_tah_unicorn() {
  local keep=300
  local loops=1
  python3 - "$ROOT/tests/native/gc-tah-nearfull.vire" "$WORKDIR/tah-$keep.vire" "$keep" "$loops" <<'PY'
import sys
src, dst, keep, loops = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4]
text = open(src, encoding="utf-8").read()
text = text.replace("while n < 470", f"while n < {keep}", 1)
old = "while i < 40"
if old not in text:
    raise SystemExit("tah unicorn sample missing while i < 40")
text = text.replace(old, f"while i < {loops}", 1)
open(dst, "w", encoding="utf-8").write(text)
PY
  VIRE_BUDGET= "${VIRE[@]}" --compiler compile-native.vire "data/native-gc-kind/tah-$keep.vire" "data/native-gc-kind/tah-$keep.hex" pe
  local out code
  echo "tah unicorn keep=$keep loops=$loops cap=400000000 wall=300s"
  set +e
  out="$(timeout --signal=KILL 300 python3 "$ROOT/tools/native-pe-emu.py" "$WORKDIR/tah-$keep.hex" 400000000)"
  code=$?
  set -e
  if [[ "$code" -eq 124 || "$code" -eq 137 ]]; then
    echo "tah keep=$keep unicorn exceeded 300s" >&2
    exit 1
  fi
  echo "$out"
  python3 - "tah" "$keep" "$out" <<'PY'
import sys
kind, keep, out = sys.argv[1], sys.argv[2], sys.argv[3]
faults = ""
for line in out.splitlines():
    if line.startswith("FAULTS "):
        faults = line[len("FAULTS "):]
body = []
on = False
for line in out.splitlines():
    if line.strip() == "STDOUT_BEGIN":
        on = True
        continue
    if line.strip() == "STDOUT_END":
        on = False
        continue
    if on:
        body.append(line.replace("\r", ""))
text = "\n".join(body)
if faults not in ("[]",):
    raise SystemExit(f"{kind} keep={keep} crashed faults={faults}")
if f"{kind} corrupt" in text:
    raise SystemExit(f"{kind} keep={keep} corrupt")
k = int(keep)
if k >= 490 and "out of memory" in text:
    print(f"{kind} keep={keep} arena-full ok")
    raise SystemExit(0)
if "out of memory" in text:
    raise SystemExit(f"{kind} keep={keep} OOM while live set should fit out={text!r}")
if keep in text and f"{kind} ok" in text:
    print(f"{kind} keep={keep} exact ok")
    raise SystemExit(0)
raise SystemExit(f"{kind} keep={keep} unexpected out={text!r} faults={faults}")
PY
}

if take tah:300; then
  run_tah_unicorn
fi
if [[ -n "${VIRE_GC_SHARD:-}" && "$RAN_N" -eq 0 ]]; then
  echo "shard $VIRE_GC_SHARD ran no checks" >&2
  exit 1
fi
echo "native gc-kind check ok"
