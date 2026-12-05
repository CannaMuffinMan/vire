#!/usr/bin/env python3
"""Parse L14-L18 contract JSON. Fail on secrets-shaped strings. No network."""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[4]
DIRS = [
    ROOT / "tests/rebuild/contracts/rpc-portal-go",
    ROOT / "tests/rebuild/contracts/edge-go",
    ROOT / "tests/rebuild/contracts/dev-portal-go",
    ROOT / "tests/rebuild/contracts/fcgbds-dashboard-go",
    ROOT / "tests/rebuild/contracts/pg",
]
SECRET = re.compile(
    r"(sk_live|rk_live|whsec_|AKIA[0-9A-Z]{16}|-----BEGIN |password\s*=\s*[^f])",
    re.I,
)
counts: dict[str, int] = {}
blocked_parse_only: list[str] = []
for d in DIRS:
    n = 0
    for p in sorted(d.glob("*.json")):
        text = p.read_text()
        if SECRET.search(text):
            raise SystemExit("secret-shaped bytes in %s" % p)
        if "PAYMENTS_ENABLED" in text and re.search(
            r'"PAYMENTS_ENABLED"\s*:\s*"(1|true|yes)"', text, re.I
        ):
            raise SystemExit("PAYMENTS_ENABLED on in %s" % p)
        doc = json.loads(text)
        if "cases" not in doc or not isinstance(doc["cases"], list) or not doc["cases"]:
            raise SystemExit("no cases in %s" % p)
        if doc.get("parse_only"):
            blocked_parse_only.append(str(p.relative_to(ROOT)))
        n += 1
        print("parsed", p.relative_to(ROOT), "cases", len(doc["cases"]))
    counts[d.name] = n
print("counts", json.dumps(counts, sort_keys=True))
print("parse_only", len(blocked_parse_only))
print("prove-parse ok")
sys.exit(0)
