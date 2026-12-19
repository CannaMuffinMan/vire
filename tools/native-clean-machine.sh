#!/usr/bin/env bash
# S6 clean-machine. After gen1 exists, compile hello with no dotnet on PATH.
# FAIL_BEFORE: tools/native-clean-machine.sh missing; command -v dotnet still
# required even when a gen1 ELF is present.
# PASS_AFTER: PATH without dotnet, ./data/gen1 compiles guest-hello, stdout
# "hello from stage", exit 0.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
unset DOTNET_ROOT || true
AFTER_SHA="$(git rev-parse HEAD)"
echo "pass_after_sha $AFTER_SHA"

PYTHON3="$(command -v python3)"
TR="$(command -v tr)"
RM="$(command -v rm)"
if [[ -z "$PYTHON3" || ! -x "$PYTHON3" ]]; then
  echo "python3 not found before PATH strip" >&2
  exit 1
fi
if [[ -z "$TR" || ! -x "$TR" ]]; then
  echo "tr not found before PATH strip" >&2
  exit 1
fi
if [[ -z "$RM" || ! -x "$RM" ]]; then
  echo "rm not found before PATH strip" >&2
  exit 1
fi

hex_to_bin() {
  "$PYTHON3" - "$1" "$2" <<'PY'
import os, pathlib, sys
out = pathlib.Path(sys.argv[2])
out.write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
os.chmod(out, 0o755)
PY
}

path_without_dotnet() {
  local out="" d
  local IFS=:
  for d in ${PATH-}; do
    [[ -n "$d" ]] || continue
    if [[ -x "$d/dotnet" || -x "$d/dotnet.exe" ]]; then
      continue
    fi
    if [[ -n "$out" ]]; then
      out="$out:$d"
    else
      out="$d"
    fi
  done
  printf '%s' "$out"
}

GEN1_SRC=""
if [[ -f "$ROOT/data/gen1" && -x "$ROOT/data/gen1" ]]; then
  GEN1_SRC="$ROOT/data/gen1"
elif [[ -f "$ROOT/data/gen1.elf" ]]; then
  GEN1_SRC="$ROOT/data/gen1.elf"
fi
if [[ -z "$GEN1_SRC" ]]; then
  echo "missing data/gen1 or data/gen1.elf; produce it with tools/native-elf-selfhost.sh first" >&2
  exit 1
fi

bash "$ROOT/tools/stage-compiler-src.sh"
mkdir -p "$ROOT/data"
cp "$ROOT/samples/guest-hello.vire" "$ROOT/data/guest-hello.vire"

WORKDIR="$(mktemp -d)"
cleanup() { "$RM" -rf "$WORKDIR"; }
trap cleanup EXIT

mkdir -p "$WORKDIR/data/src"
cp "$GEN1_SRC" "$WORKDIR/data/gen1"
chmod +x "$WORKDIR/data/gen1"
cp "$ROOT/data/guest-hello.vire" "$WORKDIR/data/guest-hello.vire"
cp -a "$ROOT/data/src/." "$WORKDIR/data/src/"
if [[ "${VIRE_CLEAN_MACHINE_REBUILD:-}" == "1" ]]; then
  cp "$ROOT/data/compile-native.vire" "$WORKDIR/data/compile-native.vire"
  mkdir -p "$WORKDIR/src"
  cp -a "$ROOT/data/src/." "$WORKDIR/src/"
fi

export PATH="$(path_without_dotnet)"
echo "clean_path $PATH"
if command -v dotnet >/dev/null 2>&1; then
  echo "dotnet still on PATH after strip: $(command -v dotnet)" >&2
  exit 1
fi
echo "dotnet_on_path no"

"$PYTHON3" - "$WORKDIR/data/gen1" <<'PY'
from pathlib import Path
import sys
b = Path(sys.argv[1]).read_bytes()
if b[:4] != bytes([0x7F, 0x45, 0x4C, 0x46]):
    raise SystemExit("gen1 is not ELF")
print("gen1_elf_ok")
print("gen1_exe_bytes", len(b))
PY

cd "$WORKDIR"
./data/gen1 data/guest-hello.vire data/clean-hello.hex
hex_to_bin data/clean-hello.hex data/clean-hello.elf
HELLO="$(./data/clean-hello.elf | "$TR" -d '\r')"
CODE=${PIPESTATUS[0]}
echo "$HELLO"
echo "clean_hello_exit $CODE"
if [[ "$CODE" -ne 0 || "$HELLO" != "hello from stage" ]]; then
  echo "clean-machine hello failed" >&2
  exit 1
fi
echo "step_clean_hello ok"

if [[ "${VIRE_CLEAN_MACHINE_REBUILD:-}" == "1" ]]; then
  ./data/gen1 data/compile-native.vire data/clean-gen2.hex
  "$PYTHON3" - <<'PY'
from pathlib import Path
p = Path("data/clean-gen2.hex")
text = p.read_text().strip()
assert len(text) > 0 and len(text) % 2 == 0
print("clean_gen2_hex_bytes", len(text) // 2)
PY
  echo "step_clean_rebuild ok"
fi

echo "PASS_AFTER at $AFTER_SHA PATH without dotnet, ./data/gen1 compiled hello"
echo "native clean-machine ok"
