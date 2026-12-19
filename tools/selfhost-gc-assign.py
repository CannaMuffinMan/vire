#!/usr/bin/env python3
"""Assign native gc-kind checks to shards.

The check list comes from tools/native-gc-kind-check.sh --list.
Weights are measured seconds in tools/selfhost-gc-weights.tsv.
Heaviest checks are placed first. Equal load picks the lower shard index.
"""
import argparse
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def check_ids():
    out = subprocess.check_output(
        ["bash", str(ROOT / "tools" / "native-gc-kind-check.sh"), "--list"],
        text=True,
    )
    ids = [line.strip() for line in out.splitlines() if line.strip()]
    if len(ids) != len(set(ids)):
        raise SystemExit("duplicate id in native-gc-kind-check.sh --list")
    return ids


def load_weights(ids):
    weights = {}
    path = ROOT / "tools" / "selfhost-gc-weights.tsv"
    for line in path.read_text(encoding="utf-8").splitlines():
        if not line or line.startswith("#"):
            continue
        ident, sec = line.split("\t")
        weights[ident] = float(sec)
    known = [weights[i] for i in ids if i in weights]
    default = max(known) if known else 1.0
    return [weights.get(i, default) for i in ids], default


def assign(shards):
    ids = check_ids()
    weights, _default = load_weights(ids)
    order = sorted(range(len(ids)), key=lambda i: (-weights[i], i))
    bins = [[] for _ in range(shards)]
    load = [0.0] * shards
    for i in order:
        shard = min(range(shards), key=lambda s: (load[s], s))
        bins[shard].append(ids[i])
        load[shard] += weights[i]
    return ids, bins, load


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--shards", type=int, required=True)
    parser.add_argument("--shard", type=int)
    parser.add_argument("--audit", action="store_true")
    args = parser.parse_args()
    if args.shards < 1:
        raise SystemExit("shards must be >= 1")
    ids, bins, load = assign(args.shards)
    if args.audit:
        flat = [ident for shard in bins for ident in shard]
        if sorted(flat) != sorted(ids) or len(flat) != len(set(flat)):
            raise SystemExit("shard union does not equal the check list")
        for shard, (members, seconds) in enumerate(zip(bins, load)):
            print(f"shard {shard} checks={len(members)} weight_s={seconds:.0f}")
        print(f"checks {len(ids)} max_weight_s {max(load):.0f}")
        return
    if args.shard is None:
        raise SystemExit("pass --shard or --audit")
    if args.shard < 0 or args.shard >= args.shards:
        raise SystemExit(f"shard {args.shard} outside 0..{args.shards - 1}")
    for ident in bins[args.shard]:
        print(ident)


if __name__ == "__main__":
    main()
