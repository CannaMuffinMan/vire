#!/usr/bin/env bash
# Standalone gen1 compiles a .vire program that uses .ts and .js, with
# dotnet and python removed from PATH. The native program must print the
# expected lines.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
unset DOTNET_ROOT || true

if [[ ! -x "$ROOT/data/gen1.elf" && ! -x "$ROOT/data/gen1" ]]; then
  echo "missing gen1 ELF; run tools/native-elf-selfhost.sh first" >&2
  exit 1
fi
GEN1="$ROOT/data/gen1.elf"
if [[ -x "$ROOT/data/gen1" ]]; then
  GEN1="$ROOT/data/gen1"
fi

tool_path() {
  local dir="$1" t src
  mkdir -p "$dir"
  for t in bash chmod cp rm cmp tr wc mktemp cat mkdir; do
    src="$(command -v "$t")"
    if [[ -z "$src" ]]; then
      echo "missing $t before PATH strip" >&2
      exit 1
    fi
    ln -s "$src" "$dir/$t"
  done
  printf '%s' "$dir"
}

bash "$ROOT/tools/stage-compiler-src.sh"
WORKDIR="$(mktemp -d)"
cleanup() { rm -rf "$WORKDIR"; }
trap cleanup EXIT
mkdir -p "$WORKDIR/data/src" "$WORKDIR/data/poly"
cp "$GEN1" "$WORKDIR/data/gen1"
chmod +x "$WORKDIR/data/gen1"
cp -a "$ROOT/data/src/." "$WORKDIR/data/src/"
cp "$ROOT/data/compile-native.vire" "$WORKDIR/data/compile-native.vire"

cat > "$WORKDIR/data/poly/math.ts" <<'EOF'
function hidden(n: number): number {
  return n + 1;
}

export function add(a: number, b: number): number {
  return a + b;
}

export function greet(name: string): string {
  return `hi ${name}`;
}

export function scaled(n: number): number {
  return twice(n) + hidden(0);
}
EOF
cat > "$WORKDIR/data/poly/format.js" <<'EOF'
export function label(n) {
  return "n=" + text(n);
}
EOF
cat > "$WORKDIR/data/poly/prog.vire" <<'EOF'
use "math.ts"
use "format.js"

define twice with n
  return n * 2
end

define main
  say label with (add with 20, 22)
  say greet with "ada"
  say scaled with 3
end
EOF

export PATH="$(tool_path "$WORKDIR/tools-bin")"
if command -v dotnet >/dev/null 2>&1 || command -v python3 >/dev/null 2>&1 || command -v python >/dev/null 2>&1; then
  echo "runtime still on PATH" >&2
  exit 1
fi
echo "dotnet_on_path no"
echo "python_on_path no"

cd "$WORKDIR"
./data/gen1 data/poly/prog.vire data/poly/prog.elf
chmod +x data/poly/prog.elf
OUT="$(./data/poly/prog.elf | tr -d '\r')"
echo "$OUT"
WANT=$'n=42\nhi ada\n7'
if [[ "$OUT" != "$WANT" ]]; then
  echo "polyglot stdout mismatch" >&2
  exit 1
fi
echo "native polyglot ok"
