#!/usr/bin/env bash
# Coverage-guided campaign: 10 minutes per target on all cores, then 500-program ELF diff.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
JOBS="${VIRE_FUZZ_JOBS:-$(nproc)}"
SEC="${VIRE_FUZZ_SECONDS:-600}"
SEED="${VIRE_FUZZ_SEED:-20261129}"
dotnet build "$ROOT/tools/fuzz/Vire.Fuzz/Vire.Fuzz.csproj" -c Release --nologo
FUZZ="$ROOT/tools/fuzz/Vire.Fuzz/bin/Release/net10.0/Vire.Fuzz.dll"
REPORT="$ROOT/tools/fuzz/CAMPAIGN-R4B.md"
echo "# Round-4b coverage-guided campaign" >"$REPORT"
echo >>"$REPORT"
echo "- utc: $(date -u +%Y-%m-%dT%H:%M:%SZ)" >>"$REPORT"
echo "- jobs: $JOBS" >>"$REPORT"
echo "- seconds_per_target: $SEC" >>"$REPORT"
echo "- seed: $SEED" >>"$REPORT"
echo >>"$REPORT"
echo "| Target | Execs | Edges | Findings | Seconds | Jobs |" >>"$REPORT"
echo "|---|---:|---:|---:|---:|---:|" >>"$REPORT"
for t in lexer http json dns tls handshake redis pg caps; do
  echo "=== $t ${SEC}s x ${JOBS} ==="
  set +e
  out=$(dotnet exec "$FUZZ" --target "$t" --seconds "$SEC" --jobs "$JOBS" --seed "$SEED")
  code=$?
  set -e
  echo "$out"
  execs=$(echo "$out" | sed -n 's/.*execs=\([0-9]*\).*/\1/p' | tail -1)
  edges=$(echo "$out" | sed -n 's/.*edges=\([0-9]*\).*/\1/p' | tail -1)
  findings=$(echo "$out" | sed -n 's/.*findings=\([0-9]*\).*/\1/p' | tail -1)
  echo "| $t | ${execs:-?} | ${edges:-?} | ${findings:-?} | $SEC | $JOBS |" >>"$REPORT"
  if [[ $code -ne 0 ]]; then
    echo "campaign target $t exit $code" >&2
    exit $code
  fi
done
python3 "$ROOT/tools/fuzz/gen-valid.py" 500 "$SEED"
export VIRE_FUZZ_NATIVE_ITERS=500
bash "$ROOT/tools/fuzz/diff-host-native.sh"
echo "campaign ok"
