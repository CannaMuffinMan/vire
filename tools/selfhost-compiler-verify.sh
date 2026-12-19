#!/usr/bin/env bash
# Check a restored or just-built compiler cache.
# Hash, gen1 ELF/PE size <= 999424, ELF and PE magic, and gen1 hello.
# A mismatch fails the job. This script does not rebuild.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
cache="$ROOT/selfhost-cache"
test -f "$cache/compiler.key"
test -f "$cache/gen1.elf"
test -f "$cache/gen1.pe"
got="$(tr -d '[:space:]' < "$cache/compiler.key")"
want="$(bash "$ROOT/tools/selfhost-compiler-key.sh")"
if [[ "$got" != "$want" ]]; then
  echo "compiler cache key mismatch" >&2
  echo "cached $got" >&2
  echo "source $want" >&2
  exit 1
fi

if [[ ! -f "$cache/SHA256SUMS" ]]; then
  python3 - <<'PY'
import hashlib
from pathlib import Path
root = Path(".").resolve()
paths = [root / "selfhost-cache" / name for name in ("compiler.key", "gen1.elf", "gen1.pe")]
bin_dir = root / "bin" / "Release" / "net10.0"
paths.extend(p for p in bin_dir.rglob("*") if p.is_file())
lines = []
for path in sorted(paths):
    rel = path.relative_to(root).as_posix()
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    lines.append(f"{digest}  {rel}")
Path("selfhost-cache/SHA256SUMS").write_text("\n".join(lines) + "\n")
PY
fi
sha256sum -c selfhost-cache/SHA256SUMS

python3 - <<'PY'
from pathlib import Path
limit = 999424
elf = Path("selfhost-cache/gen1.elf").read_bytes()
pe = Path("selfhost-cache/gen1.pe").read_bytes()
if elf[:4] != b"\x7fELF":
    raise SystemExit("cached gen1.elf is not an ELF")
if pe[:2] != b"MZ":
    raise SystemExit("cached gen1.pe is not a PE")
for name, blob in (("gen1.elf", elf), ("gen1.pe", pe)):
    n = len(blob)
    if n < 64 or n > limit:
        raise SystemExit(f"{name} {n} outside 64..{limit}")
    print(f"{name} {n} <= {limit}")
PY

cp "$cache/gen1.elf" data/gen1.elf
chmod +x data/gen1.elf
mkdir -p data
cp samples/guest-hello.vire data/guest-hello.vire
rm -f data/cache-hello.hex data/cache-hello.elf
./data/gen1.elf data/guest-hello.vire data/cache-hello.hex
python3 - <<'PY'
import pathlib
pathlib.Path("data/cache-hello.elf").write_bytes(
    bytes.fromhex(pathlib.Path("data/cache-hello.hex").read_text().strip())
)
PY
chmod +x data/cache-hello.elf
hello="$(./data/cache-hello.elf)"
printf '%s\n' "$hello"
if [[ "$hello" != "hello from stage" ]]; then
  echo "cached gen1 hello stdout mismatch" >&2
  exit 1
fi
echo "selfhost compiler cache ok"
