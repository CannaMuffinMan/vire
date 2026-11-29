#!/usr/bin/env bash
# Regression: compile-native PE hex for json-map and parse-array, then ELF run.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
dotnet build vire.csproj -c Release --nologo
mkdir -p data
cp tests/fuzz/findings/native-pe-json-map.vire data/json-map.vire
cp tests/fuzz/findings/native-pe-parse-array.vire data/parse-array.vire
rm -f data/json-map.hex data/parse-array.hex
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/json-map.vire data/json-map.hex pe
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/parse-array.vire data/parse-array.hex pe
python3 - <<'PY'
from pathlib import Path
for name in ("json-map.hex", "parse-array.hex"):
    hx = Path("data") / name
    t = hx.read_text().strip()
    assert t.lower().startswith("4d5a"), name
    print(name, "mz_ok", len(t))
PY
if python3 -c "import unicorn" 2>/dev/null; then
  python3 tools/native-pe-emu.py data/json-map.hex | tee /tmp/json-map-emu.out
  grep -q 'EXIT 0' /tmp/json-map-emu.out
  grep -q '{"a":2}' /tmp/json-map-emu.out
  python3 tools/native-pe-emu.py data/parse-array.hex | tee /tmp/parse-array-emu.out
  grep -q 'EXIT 0' /tmp/parse-array-emu.out
fi
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/json-map.vire data/json-map-elf.hex
python3 -c "from pathlib import Path; Path('data/json-map.elf').write_bytes(bytes.fromhex(Path('data/json-map-elf.hex').read_text().strip()))"
chmod +x data/json-map.elf
out="$(./data/json-map.elf)"
echo "$out"
echo "$out" | tr -d ' \n' | grep -qx '{"a":2}'
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/parse-array.vire data/parse-array-elf.hex
python3 -c "from pathlib import Path; Path('data/parse-array.elf').write_bytes(bytes.fromhex(Path('data/parse-array-elf.hex').read_text().strip()))"
chmod +x data/parse-array.elf
./data/parse-array.elf
echo "PASS_AFTER json-map and parse-array compile-native PE hex + ELF"
