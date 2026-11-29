#!/usr/bin/env bash
# One-command round-4 fuzz. Fixed time budget + seed. Replay:
#   VIRE_FUZZ_SECONDS=30 VIRE_FUZZ_SEED=20261129 bash tools/fuzz/run.sh
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"
export PATH="${HOME}/.dotnet:${PATH:-}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export VIRE_HEADLESS=1
export VIRE_FUZZ_SECONDS="${VIRE_FUZZ_SECONDS:-30}"
export VIRE_FUZZ_SEED="${VIRE_FUZZ_SEED:-20261129}"
export VIRE_FUZZ_ITERS="${VIRE_FUZZ_ITERS:-2000000}"
unset VIRE_BUDGET || true
echo "fuzz-r4 root=$ROOT seconds=$VIRE_FUZZ_SECONDS seed=$VIRE_FUZZ_SEED"
dotnet build tests/Vire.Tests/Vire.Tests.csproj -c Release --nologo
dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release --nologo --no-build \
  --filter "FullyQualifiedName~Fuzz"
bash "$ROOT/tools/fuzz/diff-host-native.sh"
echo "fuzz-r4 ok"
