#!/usr/bin/env bash
# Host compile-native + Unicorn: gc-kind-stress and gc-churn.
# gc-churn needs a high insn cap; bump after a successful collection is << 32MB.
# SHARD_INDEX / SHARD_TOTAL select a disjoint subset of the 52 cases (default 0/1 = all).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

if [[ "${1:-}" == --verify-union ]]; then
  python3 - "$ROOT" "${2:?union dir}" <<'PY'
import pathlib, subprocess, sys
root, union = sys.argv[1], pathlib.Path(sys.argv[2])
script = pathlib.Path(root) / "tools" / "native-gc-kind-check.sh"
env = dict(**{k: v for k, v in __import__("os").environ.items()})
env["LIST_ONLY"] = "1"
env["SHARD_INDEX"] = "0"
env["SHARD_TOTAL"] = "1"
want = subprocess.check_output(["bash", str(script)], env=env, text=True)
expected = []
on = False
for line in want.splitlines():
    if line.strip() == "CASE_LIST_BEGIN":
        on = True
        continue
    if line.strip() == "CASE_LIST_END":
        on = False
        continue
    if on and line.strip():
        expected.append(line.strip())
got = []
for path in sorted(union.rglob("*")):
    if path.is_file():
        for line in path.read_text(encoding="utf-8").splitlines():
            s = line.strip()
            if s:
                got.append(s)
if len(got) != len(set(got)):
    dup = sorted({c for c in got if got.count(c) > 1})
    raise SystemExit(f"duplicate cases across shards: {dup}")
if sorted(got) != sorted(expected):
    missing = sorted(set(expected) - set(got))
    extra = sorted(set(got) - set(expected))
    raise SystemExit(f"union mismatch missing={missing} extra={extra} got={len(got)} want={len(expected)}")
if len(expected) != 52:
    raise SystemExit(f"expected {len(expected)} cases, want 52")
print(f"gc-kind union ok: {len(got)} cases, no duplicates")
PY
  exit 0
fi

SHARD_INDEX="${SHARD_INDEX:-0}"
SHARD_TOTAL="${SHARD_TOTAL:-1}"
LIST_ONLY="${LIST_ONLY:-0}"
if ! [[ "$SHARD_INDEX" =~ ^[0-9]+$ && "$SHARD_TOTAL" =~ ^[0-9]+$ ]]; then
  echo "SHARD_INDEX and SHARD_TOTAL must be integers" >&2
  exit 1
fi
if (( SHARD_TOTAL < 1 || SHARD_INDEX < 0 || SHARD_INDEX >= SHARD_TOTAL )); then
  echo "SHARD_INDEX=$SHARD_INDEX SHARD_TOTAL=$SHARD_TOTAL out of range" >&2
  exit 1
fi

CASES=()
CASES+=(gc-kind-stress gc-split-nopressure)
for keep in 300 470 478 482 490; do
  for kind in textcat replace hex take_arg split to_text add keys extend; do
    CASES+=("${kind}-${keep}")
  done
done
for keep in 300 470; do
  CASES+=("tt-${keep}" "mt-${keep}")
done
CASES+=(tah-300)

SHARD_CASES=()
i=0
for c in "${CASES[@]}"; do
  if (( i % SHARD_TOTAL == SHARD_INDEX )); then
    SHARD_CASES+=("$c")
  fi
  i=$((i + 1))
done

echo "SHARD ${SHARD_INDEX}/${SHARD_TOTAL} cases (${#SHARD_CASES[@]} of ${#CASES[@]}):"
echo CASE_LIST_BEGIN
printf '%s\n' "${SHARD_CASES[@]}"
echo CASE_LIST_END
if [[ -n "${CASE_LIST_PATH:-}" ]]; then
  printf '%s\n' "${SHARD_CASES[@]}" >"$CASE_LIST_PATH"
fi
if [[ "$LIST_ONLY" == 1 ]]; then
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

run_one() {
  local id="$1"
  case "$id" in
    gc-kind-stress)
      run_guest gc-kind-stress "$ROOT/tests/native/gc-kind-stress.vire" 200000000 "gc-kind-stress ok" 0x200000
      ;;
    gc-split-nopressure)
      run_guest gc-split-nopressure "$ROOT/tests/native/gc-split-nopressure.vire" 200000000 "split ok" 0x600000
      ;;
    textcat-*)
      run_textcat "${id#textcat-}"
      ;;
    replace-*)
      run_nearfull replace "$ROOT/tests/native/gc-replace-nearfull.vire" "${id#replace-}"
      ;;
    hex-*)
      run_nearfull hex "$ROOT/tests/native/gc-hex-nearfull.vire" "${id#hex-}"
      ;;
    take_arg-*)
      run_nearfull take_arg "$ROOT/tests/native/gc-takearg-nearfull.vire" "${id#take_arg-}"
      ;;
    split-*)
      run_nearfull split "$ROOT/tests/native/gc-split-nearfull.vire" "${id#split-}"
      ;;
    to_text-*)
      run_nearfull to_text "$ROOT/tests/native/gc-to_text-nearfull.vire" "${id#to_text-}"
      ;;
    add-*)
      run_nearfull add "$ROOT/tests/native/gc-add-nearfull.vire" "${id#add-}"
      ;;
    keys-*)
      run_nearfull keys "$ROOT/tests/native/gc-keys-nearfull.vire" "${id#keys-}"
      ;;
    extend-*)
      run_nearfull extend "$ROOT/tests/native/gc-extend-nearfull.vire" "${id#extend-}"
      ;;
    tt-*)
      run_nearfull tt "$ROOT/tests/native/gc-list-totext-nearfull.vire" "${id#tt-}"
      ;;
    mt-*)
      run_nearfull mt "$ROOT/tests/native/gc-map-totext-nearfull.vire" "${id#mt-}"
      ;;
    tah-*)
      run_nearfull tah "$ROOT/tests/native/gc-tah-nearfull.vire" "${id#tah-}"
      ;;
    *)
      echo "unknown gc-kind case $id" >&2
      exit 1
      ;;
  esac
}

for id in "${SHARD_CASES[@]}"; do
  run_one "$id"
done
echo "native gc-kind check ok"
