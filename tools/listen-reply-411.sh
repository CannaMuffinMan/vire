#!/usr/bin/env bash
# 4-param native listen: GET /api/capabilities keeps the contract cache
# header, and a later POST with no body is 411 with Cache-Control: no-store.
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
mkdir -p data/listen-reply-411
cat > data/listen-reply-411/cap.vire <<'EOF'
define route with method, path, body, head
  if path == "/api/capabilities"
    return "{\"node\":false}"
  end
  return "{\"ok\":true}"
end

define main
  listen with 0
end
EOF
rm -f data/listen-reply-411/cap.hex data/listen-reply-411/cap.elf
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/listen-reply-411/cap.vire data/listen-reply-411/cap.hex elf
python3 - <<'PY'
import pathlib
hexpath = pathlib.Path("data/listen-reply-411/cap.hex")
pathlib.Path("data/listen-reply-411/cap.elf").write_bytes(bytes.fromhex(hexpath.read_text().strip()))
PY
chmod +x data/listen-reply-411/cap.elf
python3 - <<'PY'
import re, socket, subprocess, time
proc = subprocess.Popen(["data/listen-reply-411/cap.elf"], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
port = None
deadline = time.time() + 8
while time.time() < deadline:
    line = proc.stdout.readline()
    if not line:
        break
    m = re.search(r"listening on 127\.0\.0\.1:(\d+)", line)
    if m:
        port = int(m.group(1))
        break
if port is None:
    proc.kill()
    raise SystemExit("no listen port")

def once(req):
    sock = socket.create_connection(("127.0.0.1", port), 3)
    sock.sendall(req)
    sock.settimeout(3)
    data = b""
    try:
        while True:
            chunk = sock.recv(4096)
            if not chunk:
                break
            data += chunk
    except socket.timeout:
        pass
    sock.close()
    return data

def cache(raw):
    head = raw.split(b"\r\n\r\n", 1)[0].decode()
    status = head.split("\r\n", 1)[0]
    line = next(x for x in head.split("\r\n") if x.lower().startswith("cache-control:"))
    return status, line

got = cache(once(b"GET /api/capabilities HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n"))
post = cache(once(b"POST /api/capabilities HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n"))
again = cache(once(b"GET /api/capabilities HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n"))
proc.send_signal(15)
proc.wait(timeout=3)
if got[0] != "HTTP/1.1 200 OK" or got[1] != "Cache-Control: private, max-age=5":
    raise SystemExit("GET capabilities " + repr(got))
if post[0] != "HTTP/1.1 411 Length Required" or post[1] != "Cache-Control: no-store":
    raise SystemExit("POST 411 " + repr(post))
if again[1] != "Cache-Control: private, max-age=5":
    raise SystemExit("second GET " + repr(again))
print("pass_after listen_reply_411")
PY
