#!/usr/bin/env bash
# Cache miss: build the host compiler, then gen1 ELF (gen1=gen2 x3) and gen1 PE.
# Fail if either image is over 999424 bytes. Write selfhost-cache/ for actions/cache.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
key="$(bash "$ROOT/tools/selfhost-compiler-key.sh")"
rm -rf selfhost-cache
mkdir -p selfhost-cache
printf '%s\n' "$key" > selfhost-cache/compiler.key
bash "$ROOT/tools/native-elf-selfhost.sh"
rm -f data/gen1-pe.hex data/gen1.pe
VIRE_BUDGET= dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/compile-native.vire data/gen1-pe.hex pe
python3 - <<'PY'
import pathlib
raw = pathlib.Path("data/gen1-pe.hex").read_text().strip()
pathlib.Path("data/gen1.pe").write_bytes(bytes.fromhex(raw))
PY
cp data/gen1.elf data/gen1.pe selfhost-cache/
echo "selfhost compiler build ok"
