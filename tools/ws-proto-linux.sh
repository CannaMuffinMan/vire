#!/usr/bin/env bash
# Native ELF: ws and wss echo, continuation, ping/pong, close, and rejection
# of unmasked, oversized, and huge 64-bit client frames. Then the Vire client
# over ws and wss (tls_wrap). Caps unchanged.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true

python3 - <<'PY'
from pathlib import Path
rt = Path("src/rt.vire").read_text()
assert "33554432" in rt
assert "999424" in Path("tools/gen1-size-cap.sh").read_text()
print("caps_src_ok")
PY

hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import os, pathlib, sys
out = pathlib.Path(sys.argv[2])
out.write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
os.chmod(out, 0o755)
PY
}

if [[ ! -f bin/Release/net10.0/vire.dll ]]; then
  dotnet build vire.csproj -c Release --nologo
fi

mkdir -p data
openssl req -x509 -newkey rsa:2048 \
  -keyout data/ws-ci-key.pem -out data/ws-ci-cert.pem \
  -days 1 -nodes -subj "/CN=localhost" \
  -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" >/dev/null 2>&1
chmod 600 data/ws-ci-key.pem

compile_elf() {
  local src="$1" stem="$2"
  local staged="data/$(basename "$src")"
  cp "$src" "$staged"
  rm -f "data/${stem}.hex" "data/${stem}.elf"
  dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire "$staged" "data/${stem}.hex" elf
  hex_to_bin "data/${stem}.hex" "data/${stem}.elf"
}

mkdir -p data/src
cp src/ws-client.vire data/src/ws-client.vire
compile_elf tests/native/ws-echo.vire ws-echo
compile_elf tests/native/ws-wss-echo.vire ws-wss-echo
compile_elf ws-client-prove.vire ws-client-prove

PIDS=()
cleanup() {
  for p in "${PIDS[@]:-}"; do
    kill "$p" 2>/dev/null || true
  done
}
trap cleanup EXIT

wait_port() {
  local out="$1"
  local i
  for i in $(seq 1 200); do
    if grep -q "listening on 127.0.0.1:" "$out" 2>/dev/null; then
      sed -n 's/.*listening on 127.0.0.1:\([0-9]*\).*/\1/p' "$out" | head -1
      return
    fi
    sleep 0.05
  done
  echo "no listen line" >&2
  cat "$out" >&2 || true
  return 1
}

echo "=== ws server elf ==="
./data/ws-echo.elf >data/ws-echo.out 2>&1 &
PIDS+=($!)
WS_PORT="$(wait_port data/ws-echo.out)"
python3 tools/ws_proto.py server-suite "$WS_PORT" 0 ""

echo "=== wss server elf ==="
./data/ws-wss-echo.elf >data/ws-wss-echo.out 2>&1 &
PIDS+=($!)
WSS_PORT="$(wait_port data/ws-wss-echo.out)"
python3 tools/ws_proto.py server-suite "$WSS_PORT" 1 data/ws-ci-cert.pem

run_client() {
  local bin="$1" mode="$2" port="$3" tls="$4"
  if [[ "$tls" == "1" ]]; then
    "$bin" "$mode" "$port" 1 data/ws-ci-cert.pem
  else
    "$bin" "$mode" "$port" 0
  fi
}

start_py() {
  local mode="$1" tls="$2" file="$3"
  python3 tools/ws_proto.py serve "$mode" "$tls" data/ws-ci-cert.pem data/ws-ci-key.pem "$file" >/dev/null 2>&1 &
  echo $! >"$file.pid"
  PIDS+=($!)
  local i
  for i in $(seq 1 100); do
    if [[ -s "$file" ]]; then
      cat "$file"
      return
    fi
    sleep 0.05
  done
  echo "python server did not bind" >&2
  return 1
}

for tls in 0 1; do
  tag="ws"
  if [[ "$tls" == "1" ]]; then tag="wss"; fi
  pf="$(mktemp)"
  echo "=== client $tag ==="
  port="$(start_py echo "$tls" "$pf")"
  run_client ./data/ws-client-prove.elf echo "$port" "$tls"
  kill "$(cat "$pf.pid")" 2>/dev/null || true
  rm -f "$pf" "$pf.pid"
  pf="$(mktemp)"
  port="$(start_py masked "$tls" "$pf")"
  run_client ./data/ws-client-prove.elf reject-mask "$port" "$tls"
  kill "$(cat "$pf.pid")" 2>/dev/null || true
  rm -f "$pf" "$pf.pid"
  pf="$(mktemp)"
  port="$(start_py huge "$tls" "$pf")"
  run_client ./data/ws-client-prove.elf reject-huge "$port" "$tls"
  kill "$(cat "$pf.pid")" 2>/dev/null || true
  rm -f "$pf" "$pf.pid"
done

echo "ws_proto_linux_ok"
