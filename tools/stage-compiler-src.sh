#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
mkdir -p "$ROOT/data/src"
cp "$ROOT/compile-native.vire" "$ROOT/data/compile-native.vire"
cp "$ROOT/src/asm.vire" "$ROOT/src/pe.vire" "$ROOT/src/rt.vire" "$ROOT/src/rt-more.vire" "$ROOT/src/rt-env.vire" "$ROOT/src/rt-net.vire" \
  "$ROOT/src/rt-ws.vire" "$ROOT/src/rt-dns.vire" "$ROOT/src/elf.vire" "$ROOT/src/rt-linux.vire" "$ROOT/src/rt-signal.vire" "$ROOT/src/rt-tls.vire" "$ROOT/src/rt-tls-pe.vire" "$ROOT/src/rt-tls-elf.vire" \
  "$ROOT/src/rt-tls-pe-blob.txt" "$ROOT/src/rt-tls-pe-pins.txt" "$ROOT/src/rt-tls-pe-fixes.txt" "$ROOT/src/rt-tls-pe-names.txt" \
  "$ROOT/src/rt-tls-elf-blob.txt" "$ROOT/src/rt-tls-elf-pins.txt" "$ROOT/src/rt-tls-elf-fixes.txt" "$ROOT/src/rt-crypto.vire" "$ROOT/src/rt-clock.vire" "$ROOT/src/rt-log.vire" \
  "$ROOT/src/rt-net-blob.txt" "$ROOT/src/rt-net-pins.txt" "$ROOT/src/rt-net-fixes.txt" \
  "$ROOT/src/rt-net-json-blob.txt" "$ROOT/src/rt-net-json-pins.txt" "$ROOT/src/rt-net-json-fixes.txt" \
  "$ROOT/src/rt-net-r4-blob.txt" "$ROOT/src/rt-net-r4-pins.txt" "$ROOT/src/rt-net-r4-fixes.txt" \
  "$ROOT/src/rt-more-blob.txt" "$ROOT/src/rt-more-pins.txt" "$ROOT/src/rt-more-fixes.txt" "$ROOT/src/rt-more-names.txt" \
  "$ROOT/data/src/"
python3 - <<PY
import hashlib, os
root = "$ROOT"
pairs = [
    ("compile-native.vire", "data/compile-native.vire"),
    ("src/asm.vire", "data/src/asm.vire"),
    ("src/pe.vire", "data/src/pe.vire"),
    ("src/rt.vire", "data/src/rt.vire"),
    ("src/rt-more.vire", "data/src/rt-more.vire"),
    ("src/rt-env.vire", "data/src/rt-env.vire"),
    ("src/rt-net.vire", "data/src/rt-net.vire"),
    ("src/rt-ws.vire", "data/src/rt-ws.vire"),
    ("src/rt-dns.vire", "data/src/rt-dns.vire"),
    ("src/elf.vire", "data/src/elf.vire"),
    ("src/rt-linux.vire", "data/src/rt-linux.vire"),
    ("src/rt-signal.vire", "data/src/rt-signal.vire"),
    ("src/rt-tls.vire", "data/src/rt-tls.vire"),
    ("src/rt-tls-pe.vire", "data/src/rt-tls-pe.vire"),
    ("src/rt-tls-elf.vire", "data/src/rt-tls-elf.vire"),
    ("src/rt-tls-pe-blob.txt", "data/src/rt-tls-pe-blob.txt"),
    ("src/rt-tls-pe-pins.txt", "data/src/rt-tls-pe-pins.txt"),
    ("src/rt-tls-pe-fixes.txt", "data/src/rt-tls-pe-fixes.txt"),
    ("src/rt-tls-pe-names.txt", "data/src/rt-tls-pe-names.txt"),
    ("src/rt-tls-elf-blob.txt", "data/src/rt-tls-elf-blob.txt"),
    ("src/rt-tls-elf-pins.txt", "data/src/rt-tls-elf-pins.txt"),
    ("src/rt-tls-elf-fixes.txt", "data/src/rt-tls-elf-fixes.txt"),
    ("src/rt-crypto.vire", "data/src/rt-crypto.vire"),
    ("src/rt-clock.vire", "data/src/rt-clock.vire"),
    ("src/rt-log.vire", "data/src/rt-log.vire"),
    ("src/rt-net-blob.txt", "data/src/rt-net-blob.txt"),
    ("src/rt-net-pins.txt", "data/src/rt-net-pins.txt"),
    ("src/rt-net-fixes.txt", "data/src/rt-net-fixes.txt"),
    ("src/rt-net-json-blob.txt", "data/src/rt-net-json-blob.txt"),
    ("src/rt-net-json-pins.txt", "data/src/rt-net-json-pins.txt"),
    ("src/rt-net-json-fixes.txt", "data/src/rt-net-json-fixes.txt"),
    ("src/rt-net-r4-blob.txt", "data/src/rt-net-r4-blob.txt"),
    ("src/rt-net-r4-pins.txt", "data/src/rt-net-r4-pins.txt"),
    ("src/rt-net-r4-fixes.txt", "data/src/rt-net-r4-fixes.txt"),
    ("src/rt-more-blob.txt", "data/src/rt-more-blob.txt"),
    ("src/rt-more-pins.txt", "data/src/rt-more-pins.txt"),
    ("src/rt-more-fixes.txt", "data/src/rt-more-fixes.txt"),
    ("src/rt-more-names.txt", "data/src/rt-more-names.txt"),
]
for a, b in pairs:
    ha = hashlib.sha256(open(os.path.join(root, a), "rb").read()).hexdigest()
    hb = hashlib.sha256(open(os.path.join(root, b), "rb").read()).hexdigest()
    if ha != hb:
        raise SystemExit("stage mismatch " + a + " " + b)
    print("staged", b, ha[:16])
print("stage-compiler-src ok")
PY
