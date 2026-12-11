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
echo "private brand check ok"
