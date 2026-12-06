#!/usr/bin/env bash
# Linux source pin only. Runtime FAIL_BEFORE/PASS_AFTER is tools/gen2-emitfix-if-windows.ps1.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
FAIL=103f189e54630f11a127907a84b91faa1b59375c
FIX=tests/native/fixtures/gc-tagged-walk
echo "source_pin_sha $FAIL"
# Read the blob to completion. `git show | grep -q` under pipefail exits 141 when
# grep stops at the first hit and git show is still writing (SIGPIPE). That
# false-failed as "SOURCE_PIN_ONLY missing 33554432" even though this commit
# spells the 32MB rt_alloc bound as `emitU32 with image, 33554432`.
old=$(git show "$FAIL:src/rt-more.vire") || { echo "SOURCE_PIN_ONLY cannot read $FAIL:src/rt-more.vire" >&2; exit 1; }
case "$old" in
  *rt_gc_mark_pin*) echo "SOURCE_PIN_ONLY pin already tagged" >&2; exit 1 ;;
esac
case "$old" in
  *rt_gc_fwd_one*) echo "SOURCE_PIN_ONLY pin already has fwd" >&2; exit 1 ;;
esac
case "$old" in
  *'emitU32 with image, 33554432'*) ;;
  *) echo "SOURCE_PIN_ONLY missing emitU32 with image, 33554432" >&2; exit 1 ;;
esac
echo "SOURCE_PIN_ONLY at $FAIL: rt-more is untagged (no rt_gc_mark_pin/rt_gc_fwd_one) and emits 33554432."
echo "SOURCE_PIN_ONLY arena_emit=emitU32 with image, 33554432"
test -f "$FIX/rt-ws.vire"
test -f "$FIX/compile-native.vire"
ws=$(sha256sum "$FIX/rt-ws.vire" | awk '{print $1}')
cn=$(sha256sum "$FIX/compile-native.vire" | awk '{print $1}')
test "$ws" = "2a0d152692b18feb9458f6220900081827b3344b748639f603011997e322f2e3"
test "$cn" = "498b2b1d1fc07c9c6b22c9f402119eb1f4a4550a3f924ef2a4b90fc71d0e6a83"
grep -q 'rt_gc_mark_pin' src/rt-more-emit.vire
grep -q 'rt_gc_fwd_one' src/rt-more-emit.vire
grep -q 'emitKindHdr' src/rt-more.vire
grep -q 'try_zero_loop' src/rt-more-emit.vire
grep -q 'data/src/rt-more-blob.txt' src/rt-more.vire
cmp -s src/rt-more.vire data/src/rt-more.vire
cmp -s compile-native.vire data/compile-native.vire
echo "PASS_AFTER linux sources synced; fixture SHAs pinned; Windows owns FAIL_BEFORE diverge and gen1=gen2"
