#!/usr/bin/env bash
# L24 AES vault guest. FAIL_BEFORE: rpc-vault.vire missing on rollup SHA. PASS_AFTER: host=ELF seal/open. Test fixture key only.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
export VIRE_BUDGET=5000000
AFTER_SHA="$(git rev-parse HEAD)"
BEFORE_SHA="${VAULT_FAIL_BEFORE_SHA:-$(git rev-parse origin/cursor/vire-4h-rollup 2>/dev/null || git rev-parse cursor/vire-4h-rollup)}"
GUEST="$ROOT/tests/rebuild/guests/rpc-vault.vire"
VIRE_DLL="$ROOT/bin/Release/net10.0/vire.dll"
FIXTURE="$ROOT/data/rebuild-vault-fixture.json"

echo "fail_before_sha $BEFORE_SHA"
echo "pass_after_sha $AFTER_SHA"

python3 - <<'PY'
from pathlib import Path
rt = Path("src/rt.vire").read_text()
cs = Path("Vire.cs").read_text()
assert "33554432" in rt
assert "100000" in cs
assert "5000000" in cs
assert "1000000" in cs
print("caps_src_ok arena=33554432 list=100000 steps=5000000 itemCap=1000000")
PY

if git cat-file -e "${BEFORE_SHA}:tests/rebuild/guests/rpc-vault.vire" 2>/dev/null; then
  echo "FAIL_BEFORE unexpectedly found rpc-vault.vire at $BEFORE_SHA"
  exit 1
fi
echo "FAIL_BEFORE at $BEFORE_SHA: no tests/rebuild/guests/rpc-vault.vire"

if [[ ! -f "$GUEST" ]]; then
  echo "missing $GUEST on HEAD"
  exit 1
fi
if ! grep -q "TEST KEY" "$GUEST"; then
  echo "guest must label the fixture TEST KEY"
  exit 1
fi

dotnet build vire.csproj -c Release --nologo
mkdir -p data

python3 - "$FIXTURE" <<'PY'
import json, sys
from pathlib import Path
path = Path(sys.argv[1])
doc = {
    "label": "TEST KEY generated for L24 rpc-vault guest only. Not a production secret. Not an admin password.",
    "key_hex": "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f",
    "nonce_hex": "101112131415161718191a1b",
    "aad": "l24-test-aad",
    "plaintext": "fixture vault payload",
}
path.write_text(json.dumps(doc, separators=(",", ":")), encoding="utf-8")
print("wrote", path)
PY

python3 - "$FIXTURE" <<'PY'
import json, sys
from pathlib import Path
doc = json.loads(Path(sys.argv[1]).read_text())
for banned in ("password", "admin", "secret"):
    if banned in doc:
        raise SystemExit("fixture has banned key " + banned)
if "TEST KEY" not in doc.get("label", ""):
    raise SystemExit("fixture missing TEST KEY label")
print("fixture_keys_ok")
PY

assert_closed() {
  local name="$1"
  local out="$2"
  local code="$3"
  out="$(printf '%s' "$out" | tr -d '\r')"
  if printf '%s\n' "$out" | grep -F -q "fixture vault payload"; then
    echo "$name leaked fixture plaintext"
    exit 1
  fi
  local line got
  for line in \
    "PLAINTEXT BLOB REJECT authentication failed" \
    "TAG STRIPPED REJECT authentication failed" \
    "CT TAMPER REJECT authentication failed" \
    "TAG TAMPER REJECT authentication failed" \
    "NONCE TAMPER REJECT authentication failed" \
    "TRUNCATED BLOB REJECT truncated blob"
  do
    got="$(printf '%s\n' "$out" | grep -x -F "$line" || true)"
    if [[ "$got" != "$line" ]]; then
      echo "$name missing exact line '$line'"
      exit 1
    fi
  done
  if [[ "$code" -ne 0 ]]; then
    echo "$name rpc-vault failed"
    exit 1
  fi
  local needle
  for needle in "VAULT ROUNDTRIP PASS" "VAULT GUEST PASS"; do
    if [[ "$out" != *"$needle"* ]]; then
      echo "$name missing $needle"
      exit 1
    fi
  done
}

cp "$GUEST" "$ROOT/rpc-vault-run.vire"
cleanup_run() { rm -f "$ROOT/rpc-vault-run.vire"; }
trap cleanup_run EXIT
set +e
HOST_OUT="$(dotnet exec "$VIRE_DLL" rpc-vault-run.vire)"
HOST_CODE=$?
set -e
echo "$HOST_OUT"
echo "vault_host_exit $HOST_CODE"
assert_closed host "$HOST_OUT" "$HOST_CODE"

hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import pathlib, sys
pathlib.Path(sys.argv[2]).write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
PY
}

unset VIRE_BUDGET || true
python3 - <<'PY'
from pathlib import Path
lib = Path("src/rt-aes.vire").read_text()
lines = []
for line in Path("tests/rebuild/guests/rpc-vault.vire").read_text().splitlines(True):
    if line.startswith('use "src/rt-aes.vire"'):
        continue
    lines.append(line)
Path("data/rpc-vault.vire").write_text(lib + "\n" + "".join(lines))
PY
rm -f data/rpc-vault.hex data/rpc-vault.elf
dotnet exec "$VIRE_DLL" --compiler compile-native.vire data/rpc-vault.vire data/rpc-vault.hex
hex_to_bin data/rpc-vault.hex data/rpc-vault.elf
python3 - <<'PY'
from pathlib import Path
b = Path("data/rpc-vault.elf").read_bytes()
assert b[:4] == b"\x7fELF", b[:4]
assert len(b) <= 999424, len(b)
print("elf_magic", b[:4])
print("elf_bytes", len(b))
PY
chmod +x data/rpc-vault.elf
set +e
ELF_OUT="$(./data/rpc-vault.elf)"
ELF_CODE=$?
set -e
echo "$ELF_OUT"
echo "vault_elf_exit $ELF_CODE"
assert_closed elf "$ELF_OUT" "$ELF_CODE"
HOST_NORM="$(printf '%s' "$HOST_OUT" | tr -d '\r')"
ELF_NORM="$(printf '%s' "$ELF_OUT" | tr -d '\r')"
if [[ "$HOST_NORM" != "$ELF_NORM" ]]; then
  echo "HOST_ELF_MISMATCH"
  exit 1
fi
echo "PASS_AFTER at $AFTER_SHA host and gen1 ELF roundtrip; plaintext, tag-stripped, flipped ct, flipped tag, and truncated blobs fail closed"
echo "rebuild vault diff ok"
