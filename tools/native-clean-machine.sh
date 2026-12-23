#!/usr/bin/env bash
# Clean-machine proof. After gen1 exists, compile hello and rebuild the compiler
# with dotnet, python, and python3 removed from PATH.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
unset DOTNET_ROOT || true
AFTER_SHA="$(git rev-parse HEAD)"
echo "pass_after_sha $AFTER_SHA"

# A directory that holds python3 also holds chmod and cmp, so dropping that
# directory would remove the shell tools. Link only the commands this proof uses.
tool_path() {
  local dir="$1" t src
  mkdir -p "$dir"
  for t in bash chmod cp rm cmp dd od tr wc mktemp cat mkdir; do
    src="$(command -v "$t")"
    if [[ -z "$src" ]]; then
      echo "missing $t before PATH strip" >&2
      exit 1
    fi
    ln -s "$src" "$dir/$t"
  done
  printf '%s' "$dir"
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
cleanup() { rm -rf "$WORKDIR"; }
trap cleanup EXIT

mkdir -p "$WORKDIR/data/src"
cp "$GEN1_SRC" "$WORKDIR/data/gen1"
chmod +x "$WORKDIR/data/gen1"
cp "$ROOT/data/guest-hello.vire" "$WORKDIR/data/guest-hello.vire"
cp -a "$ROOT/data/src/." "$WORKDIR/data/src/"
cp "$ROOT/data/compile-native.vire" "$WORKDIR/data/compile-native.vire"
mkdir -p "$WORKDIR/src"
cp -a "$ROOT/data/src/." "$WORKDIR/src/"

TOOLDIR="$WORKDIR/tools-bin"
export PATH="$(tool_path "$TOOLDIR")"
echo "clean_path $PATH"
if command -v dotnet >/dev/null 2>&1; then
  echo "dotnet still on PATH after strip: $(command -v dotnet)" >&2
  exit 1
fi
if command -v python >/dev/null 2>&1 || command -v python3 >/dev/null 2>&1; then
  echo "python still on PATH after strip" >&2
  exit 1
fi
echo "dotnet_on_path no"
echo "python_on_path no"

magic="$(dd if="$WORKDIR/data/gen1" bs=4 count=1 2>/dev/null | od -An -tx1 | tr -d ' \n')"
if [[ "$magic" != "7f454c46" ]]; then
  echo "gen1 is not ELF" >&2
  exit 1
fi
echo "gen1_elf_ok"
echo "gen1_exe_bytes $(wc -c < "$WORKDIR/data/gen1")"

cd "$WORKDIR"
./data/gen1 data/guest-hello.vire data/clean-hello.elf
chmod +x data/clean-hello.elf
HELLO="$(./data/clean-hello.elf | tr -d '\r')"
CODE=${PIPESTATUS[0]}
echo "$HELLO"
echo "clean_hello_exit $CODE"
if [[ "$CODE" -ne 0 || "$HELLO" != "hello from stage" ]]; then
  echo "clean-machine hello failed" >&2
  exit 1
fi
echo "step_clean_hello ok"

./data/gen1 data/compile-native.vire data/clean-gen2.elf
if ! cmp -s data/gen1 data/clean-gen2.elf; then
  echo "clean-machine gen2 differs from gen1" >&2
  exit 1
fi
echo "clean_gen2_bytes $(wc -c < data/clean-gen2.elf)"
echo "step_clean_rebuild ok"

echo "PASS_AFTER at $AFTER_SHA PATH without dotnet or python, ./data/gen1 compiled hello and rebuilt itself"
echo "native clean-machine ok"
