#!/usr/bin/env bash
# github.com/CannaMuffinMan/vire and LICENSE are the GitHub-required exceptions.
set -euo pipefail
cd "$(dirname "$0")/.."
pat="$(printf '%s|%s|%s|%s|%s|%s' \
  'fc''g' \
  'forever''couchgang' \
  'couch'' gang' \
  'canna''muffin' \
  'railway''.internal' \
  'couch''station')"
hits="$(git grep -I -i -n -E "$pat" -- . ':!LICENSE' || true)"
bad="$(printf '%s\n' "$hits" | grep -v 'github.com/CannaMuffinMan/vire' | grep -v '^$' || true)"
if [ -n "$bad" ]; then
  printf '%s\n' "$bad"
  echo "private brand check failed"
  exit 1
fi
export BRAND_PAT="$pat"
python3 - << 'PY'
import os, re, subprocess, zipfile
from pathlib import Path
pat = re.compile(os.environ["BRAND_PAT"], re.I)
root = Path(".").resolve()
bad = []
for rel in subprocess.check_output(["git", "ls-files", "-z"]).split(b"\0"):
    if not rel:
        continue
    path = root / rel.decode()
    if not path.is_file() or path.name == "LICENSE":
        continue
    data = path.read_bytes()
    blobs = []
    text = data.strip().replace(b"\n", b"").replace(b"\r", b"")
    if len(text) >= 32 and len(text) % 2 == 0 and all(c in b"0123456789abcdefABCDEF" for c in text):
        try:
            blobs.append(bytes.fromhex(text.decode()))
        except ValueError:
            pass
    if path.suffix.lower() in {".pptx", ".docx", ".xlsx"}:
        try:
            with zipfile.ZipFile(path) as z:
                for name in z.namelist():
                    if name.endswith((".xml", ".rels", ".txt")):
                        blobs.append(z.read(name))
        except zipfile.BadZipFile:
            pass
    for blob in blobs:
        text = blob.decode("utf-8", "ignore").replace("github.com/CannaMuffinMan/vire", "")
        if pat.search(text):
            bad.append(rel.decode())
            break
if bad:
    print("\n".join(bad))
    raise SystemExit("private brand check failed")
PY
echo "private brand check ok"
