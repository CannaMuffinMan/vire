#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
unset FCG_API_TOKEN || true
unset JWT_SECRET || true

VIRE_DLL="$ROOT/bin/Release/net10.0/vire.dll"
STAGE="$ROOT/data/portal-location"
mkdir -p "$STAGE"

dotnet build vire.csproj -c Release --nologo
bash "$ROOT/tools/stage-compiler-src.sh"

hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import pathlib, sys
pathlib.Path(sys.argv[2]).write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
PY
}

cp "$ROOT/src/http-client.vire" "$ROOT/src/rt-crypto.vire" "$ROOT/src/dist-static.vire" "$ROOT/src/portal-jwt.vire" \
  "$ROOT/tests/rebuild/guests/dev-portal-go.vire" "$ROOT/tests/rebuild/guests/location-field-go.vire" "$STAGE/"
python3 - "$ROOT/tests/rebuild/guests/landing-go.vire" "$STAGE/landing-go.vire" <<'PY'
from pathlib import Path
import sys
text = Path(sys.argv[1]).read_text()
text = text.replace("listen with 18080", "listen with 0")
Path(sys.argv[2]).write_text(text)
PY

compile_guest() {
  local stem="$1"
  rm -f "$STAGE/${stem}.hex" "$STAGE/${stem}.elf"
  dotnet exec "$VIRE_DLL" --compiler compile-native.vire "data/portal-location/${stem}.vire" "data/portal-location/${stem}.hex"
  hex_to_bin "$STAGE/${stem}.hex" "$STAGE/${stem}.elf"
  chmod +x "$STAGE/${stem}.elf"
}

compile_guest dev-portal-go
compile_guest landing-go
compile_guest location-field-go

run_listen() {
  local name="$1"
  shift
  local out="/tmp/vire-loc-${name}.out"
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
  kill "$1" 2>/dev/null || true
  wait "$1" 2>/dev/null || true
}

check_cases() {
  python3 - "$@" <<'PY'
import json, socket, sys
from pathlib import Path

port = int(sys.argv[1])
label = sys.argv[2]
doc = json.loads(Path(sys.argv[3]).read_text())
only = set(sys.argv[4].split(",")) if len(sys.argv) > 4 and sys.argv[4] else None
bad = []

def http_get(path):
    req = f"GET {path} HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n".encode("ascii")
    s = socket.create_connection(("127.0.0.1", port), 8)
    s.sendall(req)
    s.settimeout(8)
    data = b""
    while True:
        try:
            chunk = s.recv(4096)
        except socket.timeout:
            break
        if not chunk:
            break
        data += chunk
    s.close()
    raw = data.decode("utf-8", "replace")
    if not raw.startswith("HTTP/"):
        raise SystemExit("empty/bad http " + label + " " + path + " " + raw[:80])
    head, _, body = raw.partition("\r\n\r\n")
    status = int(head.split(" ")[1])
    headers = {}
    loc_lines = []
    for line in head.split("\r\n")[1:]:
        if ":" not in line:
            continue
        k, v = line.split(":", 1)
        key = k.strip().lower()
        headers[key] = v.strip()
        if key == "location":
            loc_lines.append(line)
    return status, headers, body, loc_lines, head

for case in doc["cases"]:
    name = case["name"]
    if only is not None and name not in only:
        continue
    status, headers, body, loc_lines, head = http_get(case["path"])
    if status != case["status"] or body != case["body"]:
        bad.append(f"{label} {name} got {status} {body!r} want {case['status']} {case['body']!r}\n{head}")
        continue
    if case.get("noLocation"):
        if loc_lines:
            bad.append(f"{label} {name} Location lines {loc_lines!r} want none\n{head}")
        continue
    want = case.get("headers", {}).get("location")
    if want is None:
        continue
    if len(loc_lines) != 1 or headers.get("location") != want:
        bad.append(
            f"{label} {name} Location lines {loc_lines!r} want one {want!r}\n{head}"
        )
if bad:
    print("\n".join(bad))
    sys.exit(1)
print("match", label, Path(sys.argv[3]).name)
PY
}

read DEV_PID DEV_PORT < <(run_listen dev "$STAGE/dev-portal-go.elf")
check_cases "$DEV_PORT" native "$ROOT/tests/rebuild/contracts/dev-portal-go-auth.json" "session_login_redirect"
stop_guest "$DEV_PID"

read LAND_PID LAND_PORT < <(run_listen land "$STAGE/landing-go.elf")
check_cases "$LAND_PORT" native "$ROOT/tests/rebuild/contracts/landing-go/redirects.json" "get_sop_checkin,get_sop_report,get_partnership,get_sop_media-lab"
stop_guest "$LAND_PID"

read FIELD_PID FIELD_PORT < <(run_listen field "$STAGE/location-field-go.elf")
check_cases "$FIELD_PORT" native "$ROOT/tests/rebuild/contracts/location-field-go.json"
stop_guest "$FIELD_PID"

echo "PASS portal location ELF"
