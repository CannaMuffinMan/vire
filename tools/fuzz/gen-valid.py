#!/usr/bin/env python3
"""Grammar-aware generator of tiny valid Vire programs for host==native ELF diff."""
from pathlib import Path
import random
import sys

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "tools" / "fuzz" / "corpus" / "valid"
N = int(sys.argv[1]) if len(sys.argv) > 1 else 500
SEED = int(sys.argv[2]) if len(sys.argv) > 2 else 20261129

rng = random.Random(SEED)
OUT.mkdir(parents=True, exist_ok=True)

def expr():
    k = rng.randint(0, 7)
    if k == 0:
        return str(rng.randint(0, 20))
    if k == 1:
        return '"t%s"' % rng.randint(0, 9)
    if k == 2:
        return "(%s + %s)" % (rng.randint(0, 9), rng.randint(0, 9))
    if k == 3:
        return "(length with \"abcd\")"
    if k == 4:
        return "([1, 2] at 0)"
    if k == 5:
        return "(1 * 2)"
    if k == 6:
        return "\"a\" + \"b\""
    return "(text with %s)" % rng.randint(0, 9)

def prog(i):
    lines = ["define main"]
    n = 1 + rng.randint(0, 4)
    for _ in range(n):
        lines.append("  say %s" % expr())
    lines.append("end")
    lines.append("")
    return "\n".join(lines)

for i in range(N):
    (OUT / ("p%04d.vire" % i)).write_text(prog(i), encoding="utf-8")
print("wrote %s programs seed=%s dir=%s" % (N, SEED, OUT))
