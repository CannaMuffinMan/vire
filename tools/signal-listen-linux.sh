#!/usr/bin/env bash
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
more = Path("src/rt-more.vire").read_text()
assert "33554432" in rt and "33554432" in more
assert "itemCap = 1000000" in Path("src/rt-more.vire").read_text() or "1000000" in more
print("caps_src_ok arena=33554432")
PY

hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import pathlib, sys
pathlib.Path(sys.argv[2]).write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
PY
}

if [[ ! -f bin/Release/net10.0/vire.dll ]]; then
  dotnet build vire.csproj -c Release --nologo
fi
mkdir -p data/signal-listen
cp tests/rebuild/guests/signal-listen.vire data/signal-listen/signal-listen.vire
rm -f data/signal-listen/signal-listen.hex data/signal-listen/signal-listen.elf
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/signal-listen/signal-listen.vire data/signal-listen/signal-listen.hex
hex_to_bin data/signal-listen/signal-listen.hex data/signal-listen/signal-listen.elf
chmod +x data/signal-listen/signal-listen.elf

python3 - "$ROOT" <<'PY'
import os, re, signal, socket, subprocess, sys, time

root = sys.argv[1]
elf = os.path.join(root, "data/signal-listen/signal-listen.elf")
proc = subprocess.Popen([elf], cwd=root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
port = None
buf = ""
deadline = time.time() + 8
while time.time() < deadline:
    line = proc.stdout.readline()
    if not line:
        break
    buf += line
    m = re.search(r"listening on 127\.0\.0\.1:(\d+)", line)
    if m:
        port = int(m.group(1))
        break
if port is None:
    print("no_listen", buf)
    proc.kill()
    raise SystemExit(1)

req = b"GET / HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"

def read_full(sock):
    data = b""
    sock.settimeout(3)
    while b"\r\n\r\n" not in data:
        chunk = sock.recv(4096)
        if not chunk:
            raise ConnectionError("eof_headers")
        data += chunk
    head, rest = data.split(b"\r\n\r\n", 1)
    status = head.split(b"\r\n", 1)[0]
    if not status.startswith(b"HTTP/1.1 200"):
        raise AssertionError(status)
    cl = None
    for line in head.split(b"\r\n")[1:]:
        if line.lower().startswith(b"content-length:"):
            cl = int(line.split(b":", 1)[1].strip())
    if cl is None:
        raise AssertionError("no_cl")
    while len(rest) < cl:
        chunk = sock.recv(4096)
        if not chunk:
            raise ConnectionError("eof_body")
        rest += chunk
    body = rest[:cl]
    if body != b"ok":
        raise AssertionError(body)
    return True

full = 0
rst = False
last_ok = False
try:
    for _ in range(9):
        s = socket.create_connection(("127.0.0.1", port), timeout=3)
        s.sendall(req)
        read_full(s)
        s.close()
        full += 1
    s = socket.create_connection(("127.0.0.1", port), timeout=3)
    s.sendall(b"GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n")
    time.sleep(0.05)
    os.kill(proc.pid, signal.SIGTERM)
    time.sleep(0.05)
    s.sendall(b"Connection: close\r\n\r\n")
    read_full(s)
    s.close()
    last_ok = True
    full += 1
except (ConnectionResetError, ConnectionError, socket.timeout, BrokenPipeError, OSError) as exc:
    rst = True
    print("inflight_err", type(exc).__name__, exc)
except AssertionError as exc:
    print("inflight_bad", exc)

try:
    rc = proc.wait(timeout=5)
except subprocess.TimeoutExpired:
    proc.kill()
    rc = proc.wait(timeout=2)
    print("still_running", True)
print("full_gets", full, "last_complete", last_ok, "rst", rst, "exit", rc)
if full != 10 or not last_ok or rst or rc != 0:
    raise SystemExit(1)
print("pass_after signal_listen")
PY
