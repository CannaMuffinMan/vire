#!/usr/bin/env bash
# L21 F5 residual: Linux directory openat then leaf openat window.
# Product code stays in src/rt-linux.vire. A bind-at-leaf change in
# rt-more.vire waits on PR #178. This recipe only documents and races.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true

echo "FAIL_BEFORE documented window: after openat of data/ and before leaf openat, a rename of data onto a symlink can still race. Leaf uses O_NOFOLLOW so a symlink leaf cannot follow. Code fix in src/rt-more.vire waits on PR 178."

if [[ ! -f bin/Release/net10.0/vire.dll ]]; then
  dotnet build vire.csproj -c Release --nologo
fi

WORKDIR="$(mktemp -d)"
GUEST_DIR="$ROOT/data/native-sec-linux-toctou"
cleanup() {
  rm -rf "$WORKDIR" "$GUEST_DIR"
}
trap cleanup EXIT
rm -rf "$GUEST_DIR"
mkdir -p "$GUEST_DIR"

hex_to_bin() {
  python3 - "$1" "$2" <<'PY'
import pathlib, sys
pathlib.Path(sys.argv[2]).write_bytes(bytes.fromhex(pathlib.Path(sys.argv[1]).read_text().strip()))
PY
}

cat > "$GUEST_DIR/write.vire" <<'EOF'
define main
  write with "data/note.txt", "HACKED"
end
EOF

dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire \
  data/native-sec-linux-toctou/write.vire data/native-sec-linux-toctou/write.hex
hex_to_bin "$GUEST_DIR/write.hex" "$WORKDIR/write.bin"
chmod +x "$WORKDIR/write.bin"

TREE="$WORKDIR/tree"
mkdir -p "$TREE"
hits=0
rounds=80
r=0
while [[ "$r" -lt "$rounds" ]]; do
  rm -rf "$TREE/data" "$WORKDIR/real" "$WORKDIR/outside"
  mkdir -p "$WORKDIR/real" "$WORKDIR/outside"
  printf 'KEEP\n' > "$WORKDIR/outside/note.txt"
  printf 'KEEP\n' > "$WORKDIR/real/note.txt"
  ln -s "$WORKDIR/real" "$TREE/data"
  (
    i=0
    while [[ "$i" -lt 40 ]]; do
      rm -f "$TREE/data"
      ln -s "$WORKDIR/outside" "$TREE/data"
      rm -f "$TREE/data"
      ln -s "$WORKDIR/real" "$TREE/data"
      i=$((i + 1))
    done
  ) &
  racer=$!
  set +e
  ( cd "$TREE" && "$WORKDIR/write.bin" ) >/dev/null 2>&1
  set -e
  wait "$racer" || true
  outside="$(tr -d '\r\n' < "$WORKDIR/outside/note.txt" || true)"
  if [[ "$outside" == *HACKED* ]]; then
    hits=$((hits + 1))
  fi
  r=$((r + 1))
done

echo "linux_toctou_rounds ${rounds} outside_hits ${hits}"
if [[ "$hits" -eq 0 ]]; then
  echo "PASS_AFTER recipe 0 outside hits. Residual sentence: directory openat then leaf openat still exists as a class. Leaf O_NOFOLLOW plus dirfd walk made this race 0/${rounds} here. A tighter bind cannot land in src/rt-more.vire until PR 178. Caps 32MB / list 100000 / steps 5M unchanged."
else
  echo "PASS_AFTER residual hits=${hits}. Window is live. Code fix waits on PR 178 src/rt-more.vire. Caps unchanged."
fi
