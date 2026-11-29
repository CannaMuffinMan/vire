#!/usr/bin/env python3
from __future__ import annotations

import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]

LEA_RESTS = bytes([0xC9, 0x48, 0x8D, 0x65, 0x08, 0x59, 0x5F, 0x5E, 0x5B, 0xC9, 0xC3])
POP_RAX_REST = bytes([0xC9, 0x48, 0x8D, 0x65, 0x08, 0x58])
LEAVE_POPS_RET = bytes([0xC9, 0x58, 0x5F, 0x5E, 0x5B, 0xC3])


def hexb(b: bytes) -> str:
    return b.hex()


def load_pe(path: pathlib.Path) -> bytes:
    raw = path.read_bytes()
    text = raw.decode("ascii", "ignore").strip()
    if all(c in "0123456789abcdefABCDEF" for c in text) and len(text) >= 64:
        return bytes.fromhex(text)
    return raw


def image_view(pe: bytes) -> tuple[int, bytes]:
    e_lfanew = int.from_bytes(pe[60:64], "little")
    opt = e_lfanew + 24
    size_of_headers = int.from_bytes(pe[opt + 60 : opt + 64], "little")
    soh = int.from_bytes(pe[e_lfanew + 20 : e_lfanew + 22], "little")
    sec = e_lfanew + 24 + soh
    va = int.from_bytes(pe[sec + 12 : sec + 16], "little")
    return va, pe[size_of_headers:]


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
    text_va, text = image_view(pe)

    save = bytes(
        [0x53, 0x56, 0x57, 0x50, 0x55, 0x48, 0x89, 0xE5, 0x48, 0x81, 0xEC, 0x80, 0, 0, 0]
    )
    test8 = bytes([0x48, 0xF7, 0xC4, 8, 0, 0, 0])
    hits = []
    i = 0
    while True:
        j = text.find(save + test8, i)
        if j < 0:
            break
        hits.append(j)
        i = j + 1
    print("trampoline_save_hits", [hex(text_va + h) for h in hits])
    if not hits:
        print("missing dns_r_save pushes+emitPro+test rsp,8")
        return 1
    t = hits[-1]
    tramp = text[t : t + 32]
    print("dns_r_save", hex(text_va + t), hexb(tramp))
    if tramp[22:24] != bytes([0x0F, 0x85]):
        print("51 must be jnz rel32")
        return 1
    if tramp[28] != 0xE9:
        print("expected jmp packed+11")
        return 1

    if text.find(LEAVE_POPS_RET) >= 0:
        print("restore is leave;pops;ret (skips caller rbp)")
        return 1
    if text.find(POP_RAX_REST) >= 0:
        print("restore pops rax over the return value")
        return 1
    k = text.find(LEA_RESTS)
    print("dns_r_rest", hex(text_va + k) if k >= 0 else "missing", hexb(LEA_RESTS))
    if k < 0:
        return 1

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
    for h in stub_hits:
        chunk = text[h : h + 20]
        print("pre_iat", hex(text_va + h), hexb(chunk))
        if chunk[13:17] != bytes([0x48, 0x83, 0xEC, 0x28]):
            print("stub sub rsp,0x28 missing")
            return 1
        if chunk[17:19] != bytes([0xFF, 0x15]):
            print("stub missing ff15 IAT")
            return 1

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

    sub400 = bytes([0x48, 0x81, 0xEC, 0x00, 0x04, 0, 0])
    p11 = -1
    i = 0
    while True:
        j = text.find(sub400, i)
        if j < 0:
            break
        if j >= 11 and text[j - 11] == 0xE9:
            p11 = j
        i = j + 1
    if p11 < 0:
        print("packed+11 sub rsp,0x400 missing")
        return 1
    packed = p11 - 11
    print("rt_resolve", hex(text_va + packed), hexb(text[packed : packed + 5]))
    if text[packed] != 0xE9:
        print("packed+0 is not jmp dns_r_save")
        return 1
    at200 = packed + 200
    print("packed+200", hex(text_va + at200), hexb(text[at200 : at200 + 5]))
    if text[at200] != 0xE9:
        print("packed+200 is not jmp dns_r_after")
        return 1
    body = text[packed : packed + 220]
    leave_ret = bytes([0xC9, 0xC3])
    lr = body.find(leave_ret)
    print("packed_leave_ret", lr)
    if lr >= 0:
        print("packed rt_resolve still has leave; ret")
        return 1
    print("packed_dns_ok")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
