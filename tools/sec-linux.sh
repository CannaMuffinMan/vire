#!/usr/bin/env bash
# Host interpreter and gen1 ELF for the security primitives.
# Does not raise the 32MB arena, the 100000 list cap, or the 5M step cap.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export VIRE_HEADLESS=1
export VIRE_BUDGET=5000000

if [[ ! -f bin/Release/net10.0/vire.dll ]]; then
  dotnet build vire.csproj -c Release --nologo
fi

hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import pathlib, sys
pathlib.Path(sys.argv[2]).write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
PY
}

run_host() {
  local src="$1"
  local needle="$2"
  local out
  out="$(dotnet exec bin/Release/net10.0/vire.dll "$src")"
  echo "$out"
  if [[ "$out" != *"$needle"* ]]; then
    echo "host $src missing $needle"
    exit 1
  fi
}

run_elf() {
  local name="$1"
  local needle="$2"
  shift 2
  mkdir -p data
  python3 - "$name" "$@" <<'PY'
import pathlib, sys
name = sys.argv[1]
parts = []
for path in sys.argv[2:]:
    parts.append(pathlib.Path(path).read_text())
text = "\n".join(parts)
text = text.replace('use "src/sec-sha512.vire"\n', "")
text = text.replace('use "src/sec-ed25519.vire"\n', "")
text = text.replace('use "src/sec-guard.vire"\n', "")
text = text.replace('use "src/sec-cid.vire"\n', "")
pathlib.Path("data/" + name + ".vire").write_text(text)
PY
  rm -f "data/${name}.hex" "data/${name}.elf"
  dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire "data/${name}.vire" "data/${name}.hex"
  hex_to_bin "data/${name}.hex" "data/${name}.elf"
  chmod +x "data/${name}.elf"
  local out
  out="$(./data/${name}.elf)"
  echo "$out"
  if [[ "$out" != *"$needle"* ]]; then
    echo "elf $name missing $needle"
    exit 1
  fi
}

run_host sec-sha-prove.vire "SHA512 PROVE pass"
run_host sec-guard-prove.vire "GUARD PROVE pass"
run_host sec-ed-prove.vire "ED25519 PROVE pass"
run_host sec-cid-prove.vire "CID PROVE pass"
run_host samples/sec-os-prove.vire "OS RANDOM pass"
unset VIRE_BUDGET || true
run_elf sec-sha "SHA512 PROVE pass" src/sec-sha512.vire sec-sha-prove.vire
run_elf sec-guard "GUARD PROVE pass" src/sec-guard.vire sec-guard-prove.vire
run_elf sec-ed "ED25519 PROVE pass" src/sec-sha512.vire src/sec-ed25519.vire sec-ed-prove.vire
run_elf sec-cid "CID PROVE pass" src/sec-cid.vire sec-cid-prove.vire
echo "SEC LINUX pass"
