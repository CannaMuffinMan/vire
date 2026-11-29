#!/usr/bin/env bash
# Host interpreter vs native ELF stdout on a small valid-program corpus.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
VIRE_DLL="$ROOT/bin/Release/net10.0/vire.dll"
if [[ ! -f "$VIRE_DLL" ]]; then
  dotnet build "$ROOT/vire.csproj" -c Release --nologo
fi
WORKDIR="$ROOT/data/fuzz-native-diff"
rm -rf "$WORKDIR"
mkdir -p "$WORKDIR"

hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import pathlib, sys
pathlib.Path(sys.argv[2]).write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
PY
}

SEEDS=(
  "$ROOT/tools/fuzz/corpus/diff-add.vire"
  "$ROOT/tools/fuzz/corpus/diff-say.vire"
  "$ROOT/tools/fuzz/corpus/diff-list.vire"
  "$ROOT/tests/fuzz/corpus/hello.vire"
)
N="${VIRE_FUZZ_NATIVE_ITERS:-4}"
ok=0
fail=0
i=0
while [[ $i -lt $N ]]; do
  seed="${SEEDS[$((i % ${#SEEDS[@]}))]}"
  guest="$WORKDIR/g$i.vire"
  cp "$seed" "$guest"
  rel="data/fuzz-native-diff/g$i.vire"
  host_out="$WORKDIR/g$i.host.out"
  set +e
  VIRE_BUDGET= dotnet exec "$VIRE_DLL" "$rel" >"$host_out" 2>"$WORKDIR/g$i.host.err"
  host_code=$?
  set -e
  hexrel="data/fuzz-native-diff/g$i.hex"
  set +e
  VIRE_BUDGET= dotnet exec "$VIRE_DLL" --compiler compile-native.vire "$rel" "$hexrel" >"$WORKDIR/g$i.compile.out" 2>"$WORKDIR/g$i.compile.err"
  compile_code=$?
  set -e
  if [[ $compile_code -ne 0 ]]; then
    echo "native compile g$i exit $compile_code (fail-closed compile is ok unless internal error)"
    if grep -q "internal error" "$WORKDIR/g$i.compile.err" "$WORKDIR/g$i.compile.out" 2>/dev/null; then
      echo "internal error compiling $rel" >&2
      fail=$((fail + 1))
    fi
    i=$((i + 1))
    continue
  fi
  hex_to_bin "$ROOT/$hexrel" "$WORKDIR/g$i.elf"
  chmod +x "$WORKDIR/g$i.elf"
  set +e
  native_out="$("$WORKDIR/g$i.elf" 2>"$WORKDIR/g$i.native.err")"
  native_code=$?
  set -e
  host_text="$(cat "$host_out")"
  echo "diff g$i host_code=$host_code native_code=$native_code"
  if [[ "$host_text" == "$native_out" && $host_code -eq $native_code ]]; then
    ok=$((ok + 1))
    echo "host==native g$i"
  else
    echo "MISMATCH g$i host=[$host_text] native=[$native_out]" >&2
    mkdir -p tests/fuzz/findings
    cp "$guest" "tests/fuzz/findings/native-diff-g$i.vire"
    fail=$((fail + 1))
  fi
  i=$((i + 1))
done
echo "native-diff ok=$ok fail=$fail"
if [[ $fail -ne 0 ]]; then
  exit 1
fi
