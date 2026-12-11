#!/usr/bin/env bash
# Resolve one.one.one.one and an NXDOMAIN name with the OS resolver.
# Does not set VIRE_DNS and does not write data/vire-dns.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
unset VIRE_DNS || true
rm -f data/vire-dns

dotnet build vire.csproj -c Release --nologo
mkdir -p data
rm -f data/dns-public.hex data/dns-public.elf
cp tests/native/dns-public.vire data/dns-public.vire
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/dns-public.vire data/dns-public.hex
python3 - <<'PY'
from pathlib import Path
Path("data/dns-public.elf").write_bytes(bytes.fromhex(Path("data/dns-public.hex").read_text().strip()))
PY
chmod +x data/dns-public.elf
if [[ -f data/vire-dns ]]; then
  echo "public DNS must not use data/vire-dns"
  exit 1
fi
HOST_OUT="$(dotnet exec bin/Release/net10.0/vire.dll data/dns-public.vire || true)"
ELF_OUT="$(./data/dns-public.elf || true)"
printf '%s\n' "$HOST_OUT" > /tmp/vire-dns-public-host.out
printf '%s\n' "$ELF_OUT" > /tmp/vire-dns-public-elf.out
echo "host_out $HOST_OUT"
echo "elf_out $ELF_OUT"
python3 - <<'PY'
import re
from pathlib import Path
host = Path("/tmp/vire-dns-public-host.out").read_text().strip().splitlines()
elf = Path("/tmp/vire-dns-public-elf.out").read_text().strip().splitlines()
ip = re.compile(r"^[0-9A-Fa-f:.]+$")

def check(lines, who):
    if len(lines) < 2:
        raise SystemExit(who + " expected an address and an error, got " + repr(lines))
    if not ip.match(lines[0]) or ("." not in lines[0] and ":" not in lines[0]):
        raise SystemExit(who + " address " + lines[0])
    if lines[1] != "no such name":
        raise SystemExit(who + " error " + lines[1])
    if "nx-missed" in lines:
        raise SystemExit(who + " missed NXDOMAIN")

check(host, "host")
check(elf, "elf")
print("HOST_ELF_PUBLIC_OK")
PY
echo "native_elf_dns_public ok"
