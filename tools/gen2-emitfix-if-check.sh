#!/usr/bin/env bash
# Linux: pin FAIL_BEFORE SHA and in-tree fixture. PE gen2 is Windows-only.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
FAIL=103f189e54630f11a127907a84b91faa1b59375c
FIX=tests/native/fixtures/gc-tagged-walk
echo "fail_before_sha $FAIL"
echo "FAIL_BEFORE at $FAIL: rt-more is untagged (no rt_gc_mark_pin/rt_gc_fwd_one) and emits 33554432."
if git show "$FAIL:src/rt-more.vire" | grep -F -q 'rt_gc_mark_pin'; then echo "FAIL_BEFORE pin already tagged" >&2; exit 1; fi
if git show "$FAIL:src/rt-more.vire" | grep -F -q 'rt_gc_fwd_one'; then echo "FAIL_BEFORE pin already has fwd" >&2; exit 1; fi
git show "$FAIL:src/rt-more.vire" | grep -F -q 'emitU32 with image, 33554432' || { echo "FAIL_BEFORE missing 33554432" >&2; exit 1; }
test -f "$FIX/rt-ws.vire"
test -f "$FIX/compile-native.vire"
ws=$(sha256sum "$FIX/rt-ws.vire" | awk '{print $1}')
cn=$(sha256sum "$FIX/compile-native.vire" | awk '{print $1}')
test "$ws" = "2a0d152692b18feb9458f6220900081827b3344b748639f603011997e322f2e3"
test "$cn" = "498b2b1d1fc07c9c6b22c9f402119eb1f4a4550a3f924ef2a4b90fc71d0e6a83"
grep -q 'rt_gc_mark_pin' src/rt-more.vire
grep -q 'rt_gc_fwd_one' src/rt-more.vire
grep -q 'emitKindHdr' src/rt-more.vire
grep -q 'try_zero_loop' src/rt-more.vire
cmp -s src/rt-more.vire data/src/rt-more.vire
cmp -s compile-native.vire data/compile-native.vire
echo "PASS_AFTER linux sources synced; fixture SHAs pinned; Windows owns FAIL_BEFORE diverge and gen1=gen2"
