#!/usr/bin/env bash
# Print the sha256 of host-compiler inputs plus the dotnet and unicorn versions.
# The workflow uses this as the actions/cache key. No restore-keys prefix.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
python3 - <<'PY'
import hashlib
import os
import subprocess
import sys
from pathlib import Path

root = Path(".").resolve()
files = []
for name in (
    "global.json",
    "vire.csproj",
    "compiler.vire",
    "compile-native.vire",
    "tools/native-pe-emu.py",
    "tools/native-elf-selfhost.sh",
    "tools/selfhost-compiler-key.sh",
    "tools/selfhost-compiler-build.sh",
    "tools/selfhost-compiler-verify.sh",
):
    files.append(Path(name))
files.extend(sorted(root.glob("*.cs")))
for folder in (root / "src", root / "data" / "src"):
    files.extend(p for p in folder.rglob("*") if p.is_file())

lines = []
seen = set()
for path in files:
    rel = path.resolve().relative_to(root).as_posix()
    if rel in seen:
        continue
    seen.add(rel)
    if not path.is_file():
        raise SystemExit(f"compiler input missing: {rel}")
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    lines.append(f"{rel} {digest}")
lines.sort()

dotnet = subprocess.check_output(["dotnet", "--version"], text=True).strip()
unicorn = subprocess.check_output(
    [
        sys.executable,
        "-c",
        "import importlib.metadata as m; print(m.version('unicorn'))",
    ],
    text=True,
).strip()
blob = "dotnet " + dotnet + "\nunicorn " + unicorn + "\n" + "\n".join(lines) + "\n"
sys.stdout.write(hashlib.sha256(blob.encode()).hexdigest())
PY
