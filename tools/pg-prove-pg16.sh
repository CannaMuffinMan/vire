#!/usr/bin/env bash
# Native ELF against a real PostgreSQL 16 on loopback.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_BUDGET=5000000
export VIRE_HEADLESS=1
if [[ -z "${PGPASSWORD:-}" ]]; then
  echo "PGPASSWORD is required" >&2
  exit 1
fi
case "$PGPASSWORD" in
  *[!A-Za-z0-9]*) echo "PGPASSWORD must be alphanumeric" >&2; exit 1 ;;
esac
PGUSER="${PGUSER:-vire}"
PGDB="${PGDATABASE:-vire}"
PGHOST="${PGHOST:-127.0.0.1}"
PGPORT="${PGPORT:-5432}"
TLSPORT="${PG_TLS_PORT:-5433}"
if [[ "$PGHOST" != "127.0.0.1" ]]; then
  echo "PGHOST must be 127.0.0.1" >&2
  exit 1
fi
mkdir -p "$ROOT/data"
VIRE_DLL="$ROOT/bin/Release/net10.0/vire.dll"
if [[ ! -f "$VIRE_DLL" ]]; then
  dotnet build "$ROOT/vire.csproj" -c Release --nologo
fi

echo "pg16_rfc7677_start"
set +e
rfc_out="$(dotnet exec "$VIRE_DLL" pg-scram-plus-prove.vire)"
rfc_code=$?
set -e
printf '%s\n' "$rfc_out"
if [[ "$rfc_code" != "0" ]]; then
  echo "pg-scram-plus-prove exit $rfc_code" >&2
  exit 1
fi
if ! grep -Fq "RFC7677 i=4096 p PASS" <<<"$rfc_out"; then
  echo "missing RFC7677 i=4096 proof" >&2
  exit 1
fi
if ! grep -Fq "tls plain is downgrade REJECT auth downgrade" <<<"$rfc_out"; then
  echo "missing auth downgrade decision" >&2
  exit 1
fi
echo "pg16_rfc7677_ok"

PGBIN="${PGBIN:-/usr/lib/postgresql/16/bin}"
if [[ ! -x "$PGBIN/psql" ]] && ! command -v psql >/dev/null 2>&1; then
  echo "pg_install client"
  sudo apt-get update -y
  sudo DEBIAN_FRONTEND=noninteractive apt-get install -y postgresql-client
fi
INITDB="$PGBIN/initdb"
PGCTL="$PGBIN/pg_ctl"
PSQL="$PGBIN/psql"
if [[ ! -x "$PSQL" ]]; then
  INITDB="$(command -v initdb || true)"
  PGCTL="$(command -v pg_ctl || true)"
  PSQL="$(command -v psql || true)"
fi
if [[ ! -x "$PSQL" ]]; then
  echo "psql is missing" >&2
  exit 1
fi

CERT="$ROOT/data/pg16-certs"
rm -rf "$CERT"
mkdir -p "$CERT"
openssl req -x509 -newkey rsa:2048 -keyout "$CERT/ca.key" -out "$CERT/ca.pem" -days 1 -nodes -subj "/CN=vire-ci-ca" >/dev/null 2>&1
openssl req -newkey rsa:2048 -keyout "$CERT/server.key" -out "$CERT/server.csr" -nodes -subj "/CN=localhost" >/dev/null 2>&1
openssl x509 -req -in "$CERT/server.csr" -CA "$CERT/ca.pem" -CAkey "$CERT/ca.key" -CAcreateserial \
  -out "$CERT/server.crt" -days 1 \
  -extfile <(printf "subjectAltName=DNS:localhost,IP:127.0.0.1\n") >/dev/null 2>&1
chmod 600 "$CERT/server.key" "$CERT/ca.key"
cp "$CERT/ca.pem" "$ROOT/data/pg16-ca.pem"
export PGSSLROOTCERT="$ROOT/data/pg16-ca.pem"

MOCK_JSON="$ROOT/data/pg16-mock.json"
rm -f "$MOCK_JSON" "$MOCK_JSON.downgrade"
python3 "$ROOT/tools/pg-pg16-mock.py" "$MOCK_JSON" "$CERT/ca.pem" "$CERT/server.crt" "$CERT/server.key" \
  >/dev/null 2>&1 &
MOCK_PID=$!
cleanup() {
  if [[ -n "${TLS_DOCKER:-}" ]]; then
    docker rm -f "$TLS_DOCKER" >/dev/null 2>&1 || true
  fi
  if [[ -n "${PG_LOCAL:-}" && -x "${PGCTL:-}" ]]; then
    "$PGCTL" -D "$PG_LOCAL" -m fast -w stop >/dev/null 2>&1 || true
  fi
  if [[ -n "${TLS_LOCAL:-}" && -x "${PGCTL:-}" ]]; then
    "$PGCTL" -D "$TLS_LOCAL" -m fast -w stop >/dev/null 2>&1 || true
  fi
  if [[ -n "${MOCK_PID:-}" ]]; then
    kill "$MOCK_PID" >/dev/null 2>&1 || true
  fi
  rm -f "$ROOT/pg-pg16-run.vire"
}
trap cleanup EXIT
for _ in $(seq 1 50); do
  if [[ -f "$MOCK_JSON" ]]; then
    break
  fi
  sleep 0.1
done
if [[ ! -f "$MOCK_JSON" ]]; then
  echo "mock did not publish ports" >&2
  exit 1
fi

ready_port() {
  local port="$1"
  local mode="${2:-prefer}"
  PGSSLMODE="$mode" PGSSLROOTCERT="$ROOT/data/pg16-ca.pem" \
    "$PSQL" -h 127.0.0.1 -p "$port" -U "$PGUSER" -d "$PGDB" -v ON_ERROR_STOP=1 -c "SELECT 1" >/dev/null 2>&1
}

start_cluster() {
  local data="$1" port="$2" tls="$3"
  rm -rf "$data"
  "$INITDB" -D "$data" -U "$PGUSER" --auth=trust --auth-local=trust --no-sync --locale=C --encoding=UTF8 >/dev/null
  cat >> "$data/postgresql.conf" <<EOF
listen_addresses = '127.0.0.1'
port = $port
unix_socket_directories = '$ROOT/data'
password_encryption = scram-sha-256
scram_iterations = 4096
EOF
  if [[ "$tls" == "1" ]]; then
    cp "$CERT/server.crt" "$data/server.crt"
    cp "$CERT/server.key" "$data/server.key"
    chmod 600 "$data/server.key"
    cat >> "$data/postgresql.conf" <<EOF
ssl = on
ssl_cert_file = 'server.crt'
ssl_key_file = 'server.key'
ssl_min_protocol_version = 'TLSv1.2'
EOF
  fi
  cat > "$data/pg_hba.conf" <<EOF
local all all trust
host all all 127.0.0.1/32 trust
host all all ::1/128 reject
EOF
  "$PGCTL" -D "$data" -l "$data/pg.log" -w start
  "$PSQL" -h 127.0.0.1 -p "$port" -U "$PGUSER" -d postgres -v ON_ERROR_STOP=1 \
    -c "ALTER USER ${PGUSER} PASSWORD '${PGPASSWORD}';" >/dev/null
  "$PSQL" -h 127.0.0.1 -p "$port" -U "$PGUSER" -d postgres -v ON_ERROR_STOP=1 \
    -c "SELECT 1 FROM pg_database WHERE datname = '${PGDB}'" | grep -q 1 \
    || "$PSQL" -h 127.0.0.1 -p "$port" -U "$PGUSER" -d postgres -v ON_ERROR_STOP=1 \
      -c "CREATE DATABASE ${PGDB} OWNER ${PGUSER};" >/dev/null
  if [[ "$tls" == "1" ]]; then
    cat > "$data/pg_hba.conf" <<EOF
local all all trust
hostssl all all 127.0.0.1/32 scram-sha-256
host all all 127.0.0.1/32 reject
host all all ::1/128 reject
EOF
  else
    cat > "$data/pg_hba.conf" <<EOF
local all all trust
hostnossl all all 127.0.0.1/32 scram-sha-256
hostssl all all 127.0.0.1/32 reject
host all all ::1/128 reject
EOF
  fi
  "$PGCTL" -D "$data" reload
}

PG_LOCAL=""
TLS_LOCAL=""
TLS_DOCKER=""
if ready_port "$PGPORT"; then
  echo "pg_ready service 127.0.0.1:$PGPORT"
else
  if [[ ! -x "$INITDB" ]]; then
    echo "no postgres on $PGPORT and initdb is missing" >&2
    exit 1
  fi
  PG_LOCAL="$ROOT/data/pg16data"
  echo "pg_init local scram_iterations=4096"
  start_cluster "$PG_LOCAL" "$PGPORT" 0
fi

if ready_port "$TLSPORT"; then
  echo "pg_tls_ready 127.0.0.1:$TLSPORT"
else
  if [[ -x "$INITDB" ]]; then
    TLS_LOCAL="$ROOT/data/pg16tls"
    echo "pg_tls_init local"
    start_cluster "$TLS_LOCAL" "$TLSPORT" 1
  elif command -v docker >/dev/null 2>&1; then
    TLS_DOCKER="vire-pg16-tls-$$"
    docker rm -f "$TLS_DOCKER" >/dev/null 2>&1 || true
    cp "$CERT/server.key" "$CERT/docker.key"
    chmod 600 "$CERT/docker.key"
    sudo chown 999:999 "$CERT/docker.key"
    docker run -d --name "$TLS_DOCKER" -p "127.0.0.1:${TLSPORT}:5432" \
      -e POSTGRES_USER="$PGUSER" -e POSTGRES_PASSWORD="$PGPASSWORD" -e POSTGRES_DB="$PGDB" \
      -v "$CERT/server.crt:/certs/server.crt:ro" \
      -v "$CERT/docker.key:/certs/server.key:ro" \
      postgres:16 \
      -c ssl=on -c ssl_cert_file=/certs/server.crt -c ssl_key_file=/certs/server.key \
      -c ssl_min_protocol_version=TLSv1.2 >/dev/null
    echo "pg_tls_docker $TLS_DOCKER"
    ok=0
    for _ in $(seq 1 60); do
      if ready_port "$TLSPORT" require; then
        ok=1
        break
      fi
      sleep 1
    done
    if [[ "$ok" != "1" ]]; then
      echo "tls postgres did not become ready" >&2
      docker logs "$TLS_DOCKER" >&2 || true
      exit 1
    fi
  else
    echo "no tls postgres and neither initdb nor docker" >&2
    exit 1
  fi
fi

run_mode() {
  local mode="$1"
  MODE="$mode" python3 - <<PY
import json, os
from pathlib import Path
root = Path("$ROOT")
ports = json.loads((root / "data/pg16-mock.json").read_text())
lib = (root / "src/rt-pg.vire").read_text()
guest = (root / "tests/native/pg-pg16.vire").read_text()
repl = {
    "@@PORT@@": "$PGPORT",
    "@@TLS_PORT@@": "$TLSPORT",
    "@@USER@@": "$PGUSER",
    "@@DB@@": "$PGDB",
    "@@SECRET@@": "$PGPASSWORD",
    "@@TLS_NAME@@": "localhost",
    "@@TLS_CA@@": "data/pg16-ca.pem",
    "@@DOWN_PORT@@": str(ports["down"]),
    "@@OVER_PORT@@": str(ports["over"]),
    "@@TRUNC_PORT@@": str(ports["trunc"]),
    "@@MODE@@": os.environ["MODE"],
}
for key, val in repl.items():
    if key not in guest:
        raise SystemExit("missing placeholder " + key)
    guest = guest.replace(key, val)
text = lib + "\n" + guest
(root / "pg-pg16-run.vire").write_text(text)
(root / "data/pg-pg16.vire").write_text(text)
PY
  echo "pg16_host_start mode $mode"
  set +e
  dotnet exec "$VIRE_DLL" pg-pg16-run.vire > "$ROOT/data/pg16-host-$mode.out"
  local host_code=$?
  set -e
  cat "$ROOT/data/pg16-host-$mode.out"
  echo "pg16_host_exit $host_code"
  if [[ "$host_code" != "0" ]]; then
    exit 1
  fi
  echo "pg16_elf_compile_start mode $mode"
  set +e
  local saved_budget="${VIRE_BUDGET:-}"
  unset VIRE_BUDGET || true
  local compile_out
  compile_out="$(dotnet exec "$VIRE_DLL" --compiler compile-native.vire data/pg-pg16.vire data/pg-pg16.hex elf)"
  local compile_code=$?
  if [[ -n "$saved_budget" ]]; then export VIRE_BUDGET="$saved_budget"; fi
  set -e
  printf '%s\n' "$compile_out"
  if [[ "$compile_code" != "0" ]]; then
    echo "compile exit $compile_code" >&2
    exit 1
  fi
  python3 - <<PY
from pathlib import Path
hx = Path("$ROOT/data/pg-pg16.hex").read_text().strip()
Path("$ROOT/data/pg-pg16.elf").write_bytes(bytes.fromhex(hx))
print("pg16_elf_bytes", Path("$ROOT/data/pg-pg16.elf").stat().st_size)
PY
  chmod +x "$ROOT/data/pg-pg16.elf"
  set +e
  "$ROOT/data/pg-pg16.elf" > "$ROOT/data/pg16-elf-$mode.out"
  local elf_code=$?
  set -e
  cat "$ROOT/data/pg16-elf-$mode.out"
  echo "pg16_elf_exit $elf_code"
  if [[ "$elf_code" != "0" ]]; then
    exit 1
  fi
  if ! cmp -s "$ROOT/data/pg16-host-$mode.out" "$ROOT/data/pg16-elf-$mode.out"; then
    echo "HOST_ELF_MISMATCH mode $mode" >&2
    exit 1
  fi
}

run_mode 1
run_mode 2

python3 - <<PY
import json
from pathlib import Path
root = Path("$ROOT")
text = (root / "data/pg16-host-1.out").read_text() + (root / "data/pg16-host-2.out").read_text()
doc = json.loads((root / "tests/rebuild/contracts/pg/probe-roundtrip.json").read_text())
for case in doc["cases"]:
    expect = case["expect"]
    if expect not in text:
        raise SystemExit("contract miss %s" % case["name"])
    print("contract", case["name"])
if "PG16 SQL pass" not in text or "PG16 TLS pass" not in text:
    raise SystemExit("missing pass line")
print("contracts_ok", len(doc["cases"]))
PY

if [[ -s "$MOCK_JSON.downgrade" ]]; then
  echo "auth downgrade client sent a mechanism" >&2
  cat "$MOCK_JSON.downgrade" >&2
  exit 1
fi
python3 "$ROOT/tests/rebuild/contracts/pg/prove-parse.py"
echo "pg16 prove ok"
