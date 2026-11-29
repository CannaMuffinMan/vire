#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
unset VIRE_BUDGET || true
JOBS="${VIRE_FUZZ_JOBS:-$(nproc)}"
HOST_SEC="${VIRE_FUZZ_SECONDS:-900}"
SEED="${VIRE_FUZZ_SEED:-20261129}"
dotnet build "$ROOT/vire.csproj" -c Release --nologo
dotnet build "$ROOT/tools/fuzz/IlInstrument/IlInstrument.csproj" -c Release --nologo
dotnet build "$ROOT/tools/fuzz/Vire.Fuzz/Vire.Fuzz.csproj" -c Release --nologo
INST="$ROOT/data/ilcov-instrumented"
mkdir -p "$INST"
dotnet exec "$ROOT/tools/fuzz/IlInstrument/bin/Release/net10.0/IlInstrument.dll" \
  "$ROOT/bin/Release/net10.0/vire.dll" "$INST/vire.dll" --smoke
cp "$INST/vire.dll" "$ROOT/tools/fuzz/Vire.Fuzz/bin/Release/net10.0/vire.dll"
FUZZ="$ROOT/tools/fuzz/Vire.Fuzz/bin/Release/net10.0/Vire.Fuzz.dll"
REPORT="$ROOT/tools/fuzz/CAMPAIGN-R4C.md"
echo "# Round-4c IL-coverage campaign" >"$REPORT"
echo >>"$REPORT"
echo "- utc: $(date -u +%Y-%m-%dT%H:%M:%SZ)" >>"$REPORT"
echo "- jobs: $JOBS" >>"$REPORT"
echo "- host_seconds: $HOST_SEC" >>"$REPORT"
echo "- seed: $SEED" >>"$REPORT"
echo >>"$REPORT"
echo "| Target | Execs | Edges before | Edges after | Corpus in | Corpus out | Findings | Seconds | Jobs |" >>"$REPORT"
echo "|---|---:|---:|---:|---:|---:|---:|---:|---:|" >>"$REPORT"
for t in lexer http json dns tls handshake redis pg caps; do
  echo "=== $t ${HOST_SEC}s x ${JOBS} IL ==="
  set +e
  out=$(dotnet exec "$FUZZ" --target "$t" --seconds "$HOST_SEC" --jobs "$JOBS" --seed "$SEED")
  code=$?
  set -e
  echo "$out"
  execs=$(echo "$out" | sed -n 's/.*execs=\([0-9]*\).*/\1/p' | tail -1)
  eb=$(echo "$out" | sed -n 's/.*edges_before=\([0-9]*\).*/\1/p' | tail -1)
  ea=$(echo "$out" | sed -n 's/.*edges_after=\([0-9]*\).*/\1/p' | tail -1)
  ci=$(echo "$out" | sed -n 's/.*corpus_in=\([0-9]*\).*/\1/p' | tail -1)
  co=$(echo "$out" | sed -n 's/.*corpus_out=\([0-9]*\).*/\1/p' | tail -1)
  findings=$(echo "$out" | sed -n 's/.*findings=\([0-9]*\).*/\1/p' | tail -1)
  echo "| $t | ${execs:-?} | ${eb:-?} | ${ea:-?} | ${ci:-?} | ${co:-?} | ${findings:-?} | $HOST_SEC | $JOBS |" >>"$REPORT"
  if [[ $code -ne 0 ]]; then
    echo "campaign target $t exit $code" >&2
    exit $code
  fi
done
echo "host campaign ok"
