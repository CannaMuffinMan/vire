#!/usr/bin/env bash
# L20 fail-before / pass-after: fcgbds health ts omitted or "now", then RFC3339.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true

AFTER_SHA="$(git rev-parse HEAD)"
VIRE_DLL="$ROOT/bin/Release/net10.0/vire.dll"
FAIL_SRC="$ROOT/tests/rebuild/guests/fcgbds-health.vire"
GOOD_SRC="$ROOT/tests/rebuild/guests/fcgbds-go-clock.vire"

dotnet build vire.csproj -c Release --nologo
mkdir -p data/src
cp "$ROOT/src/"*.vire "$ROOT/data/"
cp "$ROOT/src/rt-clock.vire" "$ROOT/data/src/rt-clock.vire"
cp "$ROOT/src/rt-linux.vire" "$ROOT/data/src/rt-linux.vire"

hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import pathlib, sys
pathlib.Path(sys.argv[2]).write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
PY
}

compile_listen_guest() {
  local src="$1"
  local stem="$2"
  python3 - "$src" "data/${stem}.vire" <<'PY'
from pathlib import Path
import sys
text = Path(sys.argv[1]).read_text()
text = text.replace("listen with 18080", "listen with 0")
Path(sys.argv[2]).write_text(text)
PY
  rm -f "data/${stem}.hex" "data/${stem}.elf"
  dotnet exec "$VIRE_DLL" --compiler compile-native.vire "data/${stem}.vire" "data/${stem}.hex"
  hex_to_bin "data/${stem}.hex" "data/${stem}.elf"
  chmod +x "data/${stem}.elf"
}

run_cmd() {
  local name="$1"
  shift
  local out="/tmp/vire-clock-${name}.out"
  rm -f "$out"
  "$@" >"$out" 2>&1 &
  local pid=$!
  local i
  for i in $(seq 1 200); do
    if grep -q "listening on 127.0.0.1:" "$out" 2>/dev/null; then
      break
    fi
    if ! kill -0 "$pid" 2>/dev/null; then
      cat "$out"
      echo "guest $name exited before listen"
      exit 1
    fi
    sleep 0.05
  done
  local port
  port="$(sed -n 's/.*listening on 127.0.0.1:\([0-9]*\).*/\1/p' "$out" | head -1)"
  if [[ -z "$port" ]]; then
    cat "$out"
    echo "no listen port for $name"
    kill "$pid" 2>/dev/null || true
    wait "$pid" 2>/dev/null || true
    exit 1
  fi
  echo "$pid $port"
}

stop_guest() {
  local pid="$1"
  kill "$pid" 2>/dev/null || true
  wait "$pid" 2>/dev/null || true
}

get_health() {
  local port="$1"
  python3 - "$port" <<'PY'
import json, socket, sys
port = int(sys.argv[1])
req = b"GET /health HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"
s = socket.create_connection(("127.0.0.1", port), 3)
s.sendall(req)
s.settimeout(3)
chunks = []
try:
    while True:
        data = s.recv(4096)
        if not data:
            break
        chunks.append(data)
except socket.timeout:
    pass
s.close()
raw = b"".join(chunks)
split = raw.find(b"\r\n\r\n")
body = raw[split + 4 :].decode("utf-8")
print(body)
PY
}

echo "=== L20 FAIL_BEFORE omit/now ts ==="
compile_listen_guest "$FAIL_SRC" "fcgbds-clock-fail"
ids="$(run_cmd fail "./data/fcgbds-clock-fail.elf")"
fpid="${ids%% *}"
fport="${ids##* }"
fail_body="$(get_health "$fport")"
stop_guest "$fpid"
echo "fail_body $fail_body"
python3 - "$fail_body" <<'PY'
import json, sys
body = sys.argv[1]
got = json.loads(body)
ts = got.get("ts", None)
if ts is None or ts == "now":
    print("FAIL_BEFORE ts omitted or now")
    raise SystemExit(0)
print("FAIL_BEFORE expected omitted or now ts, got", ts)
raise SystemExit(1)
PY
echo "FAIL_BEFORE at $AFTER_SHA as required"

echo "=== L20 PASS_AFTER RFC3339 ts host+ELF ==="
compile_listen_guest "$GOOD_SRC" "fcgbds-clock-good"
ids="$(run_cmd native "./data/fcgbds-clock-good.elf")"
npid="${ids%% *}"
nport="${ids##* }"
nbody="$(get_health "$nport")"
stop_guest "$npid"
ids="$(run_cmd host dotnet exec "$VIRE_DLL" "data/fcgbds-clock-good.vire")"
hpid="${ids%% *}"
hport="${ids##* }"
hbody="$(get_health "$hport")"
stop_guest "$hpid"
echo "native_body $nbody"
echo "host_body $hbody"
python3 - "$nbody" "$hbody" <<'PY'
import json, sys
from datetime import datetime, timezone

def check(label, body):
    got = json.loads(body)
    if got.get("ok") is not True:
        raise SystemExit(label + " ok")
    if got.get("service") != "fcgbds-core":
        raise SystemExit(label + " service")
    ts = got.get("ts")
    if ts is None or ts == "now":
        raise SystemExit(label + " ts missing or now")
    if ts.endswith("Z"):
        parsed = datetime.fromisoformat(ts[:-1] + "+00:00")
    else:
        parsed = datetime.fromisoformat(ts)
    if parsed.tzinfo is None:
        raise SystemExit(label + " ts not RFC3339 tz")
    now = datetime.now(timezone.utc)
    delta = abs((now - parsed.astimezone(timezone.utc)).total_seconds())
    if delta > 120:
        raise SystemExit(label + " ts too far from wall %s" % ts)
    print(label, "ts", ts)

check("native", sys.argv[1])
check("host", sys.argv[2])
print("PASS_AFTER RFC3339")
PY
echo "elf_bytes $(wc -c < data/fcgbds-clock-good.elf)"
file data/fcgbds-clock-good.elf || true
echo "PASS_AFTER at $AFTER_SHA"
echo "rebuild fcgbds clock diff ok"
