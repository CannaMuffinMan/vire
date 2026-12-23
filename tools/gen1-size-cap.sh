#!/usr/bin/env bash
# Host-emit gen1 ELF and PE. Fail if either file is over the hard cap.
# The cap stays 999424. Measured gen1 on this tree is under that cap.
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
rm -f data/gen1-cap.elf data/gen1-cap.pe
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/compile-native.vire data/gen1-cap.elf elf
magic="$(dd if=data/gen1-cap.elf bs=4 count=1 2>/dev/null | od -An -tx1 | tr -d ' \n')"
if [[ "$magic" != "7f454c46" ]]; then
  echo "gen1 cap ELF is not ELF" >&2
  exit 1
fi
fail_if_over data/gen1-cap.elf elf
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/compile-native.vire data/gen1-cap.pe pe
magic="$(dd if=data/gen1-cap.pe bs=2 count=1 2>/dev/null | od -An -tx1 | tr -d ' \n')"
if [[ "$magic" != "4d5a" ]]; then
  echo "gen1 cap PE is not MZ" >&2
  exit 1
fi
fail_if_over data/gen1-cap.pe pe
echo "PASS_AFTER gen1 ELF and PE <= ${CAP}"
