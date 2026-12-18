#!/usr/bin/env bash
# Native ELF one-line JSON log: ts RFC3339, level, msg, fields, no raw controls.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true

if [[ ! -f bin/Release/net10.0/vire.dll ]]; then
  dotnet build vire.csproj -c Release --nologo
fi

hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import os, pathlib, sys
out = pathlib.Path(sys.argv[2])
out.write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
os.chmod(out, 0o755)
PY
}

mkdir -p data
echo "=== log json host ==="
HOST_LOG="$(dotnet exec bin/Release/net10.0/vire.dll log-json-prove.vire API_TOKEN=supersecret)"
echo "$HOST_LOG"
python3 tools/ws_proto.py log-check "$(printf '%s\n' "$HOST_LOG" | tail -n 1)" supersecret

echo "=== log json elf ==="
mkdir -p data/src
cp src/rt-log.vire data/src/rt-log.vire
cp src/rt-clock.vire data/src/rt-clock.vire
cp log-json-prove.vire data/log-json-prove.vire
rm -f data/log-json.hex data/log-json.elf
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/log-json-prove.vire data/log-json.hex elf
hex_to_bin data/log-json.hex data/log-json.elf
ELF_LOG="$(./data/log-json.elf API_TOKEN=supersecret)"
echo "$ELF_LOG"
python3 tools/ws_proto.py log-check "$(printf '%s\n' "$ELF_LOG" | tail -n 1)" supersecret
echo "log_json_linux_ok"
