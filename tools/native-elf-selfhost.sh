#!/usr/bin/env bash
# Linux native self-host: host gen1 ELF, gen1 hello, gen1 gen2, sha256 match.
# Default compiler output is a raw ELF. A path ending in .hex still writes hex.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
AFTER_SHA="$(git rev-parse HEAD)"
echo "pass_after_sha $AFTER_SHA"
bash "$ROOT/tools/stage-compiler-src.sh"
dotnet build vire.csproj -c Release --nologo
mkdir -p data
cp samples/guest-hello.vire data/guest-hello.vire

CAP=999424

rm -f data/gen1.elf
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/compile-native.vire data/gen1.elf
chmod +x data/gen1.elf
magic="$(dd if=data/gen1.elf bs=4 count=1 2>/dev/null | od -An -tx1 | tr -d ' \n')"
if [[ "$magic" != "7f454c46" ]]; then
  echo "gen1 is not ELF" >&2
  exit 1
fi
echo "gen1_elf_ok"
n="$(wc -c < data/gen1.elf)"
n="${n// /}"
echo "gen1_elf_bytes $n cap $CAP"
if [[ "$n" -gt "$CAP" ]]; then
  echo "FAIL gen1 ELF $n > $CAP" >&2
  exit 1
fi

rm -f data/gen1.pe
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/compile-native.vire data/gen1.pe pe
magic="$(dd if=data/gen1.pe bs=2 count=1 2>/dev/null | od -An -tx1 | tr -d ' \n')"
if [[ "$magic" != "4d5a" ]]; then
  echo "gen1 PE is not MZ" >&2
  exit 1
fi
n="$(wc -c < data/gen1.pe)"
n="${n// /}"
echo "gen1_pe_bytes $n cap $CAP"
if [[ "$n" -gt "$CAP" ]]; then
  echo "FAIL gen1 PE $n > $CAP" >&2
  exit 1
fi

rm -f data/gen1-hello.elf
./data/gen1.elf data/guest-hello.vire data/gen1-hello.elf
chmod +x data/gen1-hello.elf
HELLO="$(./data/gen1-hello.elf)"
echo "$HELLO"
if [[ "$HELLO" != "hello from stage" ]]; then
  echo "gen1 hello stdout mismatch"
  exit 1
fi
echo "step_gen1_hello ok"

H1=""
for round in 1 2 3; do
  rm -f data/gen2.elf
  ./data/gen1.elf data/compile-native.vire data/gen2.elf
  H2="$(sha256sum data/gen2.elf | awk '{print $1}')"
  if [[ -z "$H1" ]]; then
    H1="$(sha256sum data/gen1.elf | awk '{print $1}')"
    echo "gen1_sha256 $H1"
  fi
  echo "gen2_round${round}_sha256 $H2"
  if [[ "$H1" != "$H2" ]]; then
    echo "gen1/gen2 SHA-256 differ on round $round"
    exit 1
  fi
  cmp -s data/gen1.elf data/gen2.elf
done

rm -f data/gen2.pe
./data/gen1.elf data/compile-native.vire data/gen2.pe pe
magic="$(dd if=data/gen2.pe bs=2 count=1 2>/dev/null | od -An -tx1 | tr -d ' \n')"
if [[ "$magic" != "4d5a" ]]; then
  echo "gen2 PE is not MZ" >&2
  exit 1
fi
echo "gen1_pe_sha256 $(sha256sum data/gen1.pe | awk '{print $1}')"
echo "gen2_pe_sha256 $(sha256sum data/gen2.pe | awk '{print $1}')"
if ! cmp -s data/gen1.pe data/gen2.pe; then
  echo "gen1/gen2 PE bytes differ" >&2
  exit 1
fi
echo "gen1_pe_eq_gen2_pe"

echo "PASS_AFTER at $AFTER_SHA sha256(gen1)==sha256(gen2) x3"
echo "native elf selfhost ok"
