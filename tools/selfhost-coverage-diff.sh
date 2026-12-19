#!/usr/bin/env bash
# Fail unless the sharded gc-kind list is the baseline list, once each,
# and check.yml still runs every pre-shard selfhost script.
# Optional argument: a directory of ran.txt files uploaded by the shards.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
yml="$ROOT/.github/workflows/check.yml"
base="$ROOT/tools/selfhost-gc-baseline.txt"
now="$(mktemp)"
trap 'rm -f "$now"' EXIT
bash "$ROOT/tools/native-gc-kind-check.sh" --list > "$now"
if ! diff -u "$base" "$now"; then
  echo "gc-kind --list differs from tools/selfhost-gc-baseline.txt" >&2
  exit 1
fi

python3 - <<'PY'
import re
from pathlib import Path
text = Path(".github/workflows/check.yml").read_text()
start = text.find("\n  selfhost-shard:\n")
end = text.find("\n  selfhost:\n", start)
if start < 0 or end < 0:
    raise SystemExit("selfhost-shard or selfhost job missing")
block = text[start:end]
nums = re.findall(r"shard:\s*\[([0-9,\s]+)\]", block)
if len(nums) != 1:
    raise SystemExit("selfhost-shard matrix missing")
shards = [int(x) for x in nums[0].replace(",", " ").split()]
if shards != list(range(len(shards))):
    raise SystemExit(f"shard matrix is not 0..n-1: {shards}")
print(f"matrix_shards {len(shards)}")
Path("/tmp/selfhost-shard-count").write_text(str(len(shards)))
PY
count="$(cat /tmp/selfhost-shard-count)"
python3 "$ROOT/tools/selfhost-gc-assign.py" --shards "$count" --audit

for script in \
  "bash tools/selfhost-check.sh" \
  "bash tools/native-arena-check.sh" \
  "bash tools/native-sec-emu-check.sh" \
  "bash tools/l1-residuals-check.sh" \
  "bash tools/gen2-emitfix-if-check.sh" \
  "bash tools/native-gc-kind-check.sh" \
  "bash tools/selfhost-compiler-build.sh" \
  "bash tools/selfhost-compiler-verify.sh" \
  "bash tools/selfhost-coverage-diff.sh" \
  "bash tools/gen1-size-cap.sh"
do
  if ! grep -F -q "$script" "$yml"; then
    echo "check.yml missing $script" >&2
    exit 1
  fi
done
if ! grep -E -q '^  selfhost:$' "$yml"; then
  echo "job selfhost missing" >&2
  exit 1
fi
if grep -E -q 'runs-on:.*self-hosted' "$yml"; then
  echo "self-hosted runner is not allowed" >&2
  exit 1
fi
for gate in tools/native-elf-selfhost.sh tools/selfhost-compiler-verify.sh tools/gen1-size-cap.sh; do
  if ! grep -F -q '999424' "$gate"; then
    echo "gen1 999424 size gate missing in $gate" >&2
    exit 1
  fi
done
if ! grep -F -q 'timeout --signal=KILL 300' tools/native-gc-kind-check.sh; then
  echo "tah 300s kill missing" >&2
  exit 1
fi
if ! grep -F -q '400000000' tools/native-gc-kind-check.sh; then
  echo "tah 400000000 instruction cap missing" >&2
  exit 1
fi

if [[ $# -ge 1 ]]; then
  ran_dir="$1"
  union="$(mktemp)"
  trap 'rm -f "$now" "$union"' EXIT
  find "$ran_dir" -type f -name 'ran.txt' | sort > /tmp/selfhost-ran-files
  nfiles=$(wc -l < /tmp/selfhost-ran-files)
  if [[ "$nfiles" -ne "$count" ]]; then
    echo "expected $count ran.txt files, found $nfiles" >&2
    exit 1
  fi
  : > "$union"
  while IFS= read -r file; do
    cat "$file" >> "$union"
  done < /tmp/selfhost-ran-files
  sort "$union" -o "$union"
  sort "$base" > /tmp/selfhost-base-sorted
  if ! diff -u /tmp/selfhost-base-sorted "$union"; then
    echo "shard ran.txt union differs from the baseline check list" >&2
    exit 1
  fi
  echo "shard union matches baseline ($count files)"
fi
echo "selfhost coverage diff ok"
