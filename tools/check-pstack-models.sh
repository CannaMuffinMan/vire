#!/usr/bin/env bash
# Fail if a pstack role names Claude, Opus, Fable, or Gemini.
# The Grok-only warning is a full-line comment and is the one place those names may appear.
set -euo pipefail
ROOT="$(git rev-parse --show-toplevel)"
file="$ROOT/.cursor/rules/pstack-models.mdc"
if [[ ! -f "$file" ]]; then
  echo "missing .cursor/rules/pstack-models.mdc" >&2
  exit 1
fi
if grep -Evi '^[[:space:]]*#' "$file" | grep -Eiq 'claude|opus|fable|gemini'; then
  echo "pstack-models.mdc names claude, opus, fable, or gemini" >&2
  exit 1
fi
echo "pstack models stay on the parent model"
