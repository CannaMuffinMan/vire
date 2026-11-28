#!/usr/bin/env python3
"""Disassemble PE DNS trampoline, dns_udp IAT sites, and pre-IAT stubs.

Reads data/dns-resolve-ok.hex (or argv[1]). Prints bytes at packed rt_resolve,
dns_udp+60/264/353, dns_r_save, dns_r_after, dns_pre_{sk,sd,rv}.
Fails if e8 wraps or epilogue order are wrong.
"""
from __future__ import annotations

import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]


def u32(b: bytes, i: int) -> int:
    return int.from_bytes(b[i : i + 4], "little", signed=True)


def hexb(b: bytes) -> str:
    return b.hex()


def load_pe(path: pathlib.Path) -> bytes:
    raw = path.read_bytes()
    text = raw.decode("ascii", "ignore").strip()
    if all(c in "0123456789abcdefABCDEF" for c in text) and len(text) >= 64:
        return bytes.fromhex(text)
    return raw


def main() -> int:
    src = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "data/dns-resolve-ok.hex"
    pe = load_pe(src)
    if pe[:2] != b"MZ":
        print("not MZ", src)
        return 1
    e_lfanew = int.from_bytes(pe[60:64], "little")
    opt = e_lfanew + 24
    entry_rva = int.from_bytes(pe[opt + 16 : opt + 20], "little")
    print("entry_rva", hex(entry_rva))
    text_va = 0x1000
    text = pe[0x200:]
    # Image .text starts at file 0x200, VA 0x1000 for this builder.
    def at(rva: int, n: int) -> bytes:
        off = rva - text_va
        return text[off : off + n]

    # Scan for trampoline: emitPro then test rsp,8 then jnz then push rbx/rsi/rdi/rax
    pro = bytes([0x55, 0x48, 0x89, 0xE5, 0x48, 0x81, 0xEC, 0x80, 0, 0, 0])
    test8 = bytes([0x48, 0xF7, 0xC4, 8, 0, 0, 0])
    hits = []
    i = 0
    while True:
        j = text.find(pro + test8, i)
        if j < 0:
            break
        hits.append(j)
        i = j + 1
    print("trampoline_pro_test_hits", [hex(text_va + h) for h in hits])
    if not hits:
        print("missing dns_r_save emitPro+test rsp,8")
        return 1
    t = hits[-1]
    tramp = text[t : t + 40]
    print("dns_r_save", hex(text_va + t), hexb(tramp))
    if tramp[18:20] != bytes([0x0F, 0x85]):
        print("51 must be jnz (after prologue RSP%16==0)")
        return 1
    if tramp[24:28] != bytes([0x53, 0x56, 0x57, 0x50]):
        print("expected push rbx/rsi/rdi/rax after probe")
        return 1
    if tramp[28] != 0xE9:
        print("expected jmp packed+11")
        return 1

    # dns_r_after epilogue pop rax/rdi/rsi/rbx; leave; ret
    epi = bytes([0x58, 0x5F, 0x5E, 0x5B, 0xC9, 0xC3])
    bad = bytes([0xC9, 0x58, 0x5F, 0x5E, 0x5B, 0xC3])
    if text.find(bad) >= 0:
        print("leave-before-pops still present (would drop rbx)")
        return 1
    k = text.find(epi)
    print("dns_r_after_epi", hex(text_va + k) if k >= 0 else "missing", hexb(epi))
    if k < 0:
        return 1

    # Callee-entry stubs: test rsp,8; jz (0f 84); sub rsp,0x28; ff15
    stub = bytes([0x48, 0xF7, 0xC4, 8, 0, 0, 0, 0x0F, 0x84])
    stub_hits = []
    i = 0
    while True:
        j = text.find(stub, i)
        if j < 0:
            break
        stub_hits.append(j)
        i = j + 1
    print("pre_iat_jz_hits", len(stub_hits), [hex(text_va + h) for h in stub_hits])
    if len(stub_hits) < 1:
        print("need socket callee-entry jz stub")
        return 1
    jnz = bytes([0x48, 0xF7, 0xC4, 8, 0, 0, 0, 0x0F, 0x85])
    # trampoline uses jnz; stubs must not
    for h in stub_hits:
        chunk = text[h : h + 24]
        print("pre_iat", hex(text_va + h), hexb(chunk))
        if chunk[7:9] != bytes([0x0F, 0x84]):
            print("stub must jz (entry RSP%16==8)")
            return 1
        if chunk[13:17] != bytes([0x48, 0x83, 0xEC, 0x28]):
            print("stub sub rsp,0x28 missing")
            return 1
        if chunk[17:19] != bytes([0xFF, 0x15]):
            print("stub missing ff15 IAT")
            return 1

    # packed dns_udp wraps: e8 .. nop at +60 +264 +353 relative to dns_udp pin.
    # Find sub rsp,0x100 after emitPro that precedes socket mov ecx,2
    udp_sig = bytes(
        [0x48, 0x81, 0xEC, 0x00, 0x01, 0, 0, 0x48, 0x89, 0x4D, 0xF8]
    )
    u = text.find(udp_sig)
    if u < 0:
        print("dns_udp body missing")
        return 1
    udp = u - 11
    print("dns_udp", hex(text_va + udp))
    for off, name, want_e8 in ((60, "socket", True), (264, "send", False), (353, "recv", False)):
        site = text[udp + off : udp + off + 6]
        print(f"dns_udp+{off}_{name}", hexb(site))
        if want_e8:
            if site[0] != 0xE8 or site[5] != 0x90:
                print(f"{name} site is not e8 rel32 + nop")
                return 1
        elif site[0] != 0xFF or site[1] != 0x15:
            print(f"{name} site is not ff15 IAT")
            return 1
    print("packed_dns_ok")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
