#!/usr/bin/env bash
# Host-emit gen1 ELF and PE. Fail if either file is over the hard cap.
# Do not raise 999424.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
CAP=999424
bash "$ROOT/tools/stage-compiler-src.sh"
if [[ ! -f bin/Release/net10.0/vire.dll ]]; then
  dotnet build vire.csproj -c Release --nologo
fi
mkdir -p data
hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import pathlib, sys
pathlib.Path(sys.argv[2]).write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
PY
}
fail_if_over() {
  local path="$1"
  local kind="$2"
  local n
  n="$(wc -c < "$path")"
  n="${n// /}"
  echo "gen1_${kind}_bytes ${n} cap ${CAP}"
  if [[ "$n" -gt "$CAP" ]]; then
    echo "FAIL gen1 ${kind} ${n} > ${CAP}"
    exit 1
  fi
}
rm -f data/gen1-cap.elf.hex data/gen1-cap.pe.hex
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/compile-native.vire data/gen1-cap.elf.hex elf
hex_to_bin data/gen1-cap.elf.hex data/gen1-cap.elf
python3 - <<'PY'
from pathlib import Path
b = Path("data/gen1-cap.elf").read_bytes()
assert b[:4] == b"\x7fELF"
PY
fail_if_over data/gen1-cap.elf elf
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/compile-native.vire data/gen1-cap.pe.hex pe
hex_to_bin data/gen1-cap.pe.hex data/gen1-cap.pe
python3 - <<'PY'
from pathlib import Path
b = Path("data/gen1-cap.pe").read_bytes()
assert b[:2] == b"MZ"
PY
fail_if_over data/gen1-cap.pe pe
echo "PASS_AFTER gen1 ELF and PE <= ${CAP}"
