#!/usr/bin/env python3
from __future__ import annotations

import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]

REST = bytes([0xC9, 0x59, 0x5F, 0x5E, 0x5B, 0x90, 0x90, 0x90, 0x90, 0x90, 0xC3])
OLD_LEA_POP_RAX = bytes([0xC9, 0x48, 0x8D, 0x65, 0x08, 0x58])
OLD_LEA_POP_RCX = bytes([0xC9, 0x48, 0x8D, 0x65, 0x08, 0x59])
OLD_LEAVE_POPS_RET = bytes([0xC9, 0x58, 0x5F, 0x5E, 0x5B, 0xC3])
OLD_DOUBLE_LEAVE = bytes([0xC9, 0xC9, 0x59, 0x5F, 0x5E, 0x5B])

RET_SENTINEL = 0xA11A11A11A11A11A
CALLER_RBP = 0xB100B100B100B100
SAVE_RBX = 0xBB00000000000001
SAVE_RSI = 0x5100000000000002
SAVE_RDI = 0xD100000000000003
ENTRY_RAX = 0xAA00000000000004
RESULT_RAX = 0xEE00000000000005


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


def simulate_restore(rest: bytes) -> tuple[int, int, int, int, int, int]:
    mem: dict[int, int] = {}
    rsp = 0x1010
    rbp = CALLER_RBP
    rax = ENTRY_RAX
    rbx = SAVE_RBX
    rsi = SAVE_RSI
    rdi = SAVE_RDI
    rcx = 0

    def push(v: int) -> None:
        nonlocal rsp
        rsp -= 8
        mem[rsp] = v & 0xFFFFFFFFFFFFFFFF

    def pop() -> int:
        nonlocal rsp
        if rsp not in mem:
            raise SystemExit("pop from unmapped rsp " + hex(rsp))
        v = mem[rsp]
        rsp += 8
        return v

    # call rt_resolve
    push(RET_SENTINEL)
    call_ret_slot = rsp

    # dns_r_save
    push(rbx)
    push(rsi)
    push(rdi)
    push(rax)
    push(rbp)
    rbp = rsp
    rbp_t = rbp
    rsp -= 0x80
    # packed+0 is jmp save, so packed emitPro is gone. +11 is only sub rsp,0x400.
    rsp -= 0x400

    rax = RESULT_RAX
    after_leave_rsp = None
    leaves = 0

    i = 0
    while i < len(rest):
        op = rest[i]
        if op == 0x90:
            i += 1
            continue
        if op == 0xC9:
            rsp = rbp
            rbp = pop()
            leaves += 1
            if leaves == 1:
                after_leave_rsp = rsp
            i += 1
            continue
        if op == 0xC3:
            rip = pop()
            if leaves != 1:
                raise SystemExit("restore must use exactly one leave")
            if after_leave_rsp != rbp_t + 8:
                raise SystemExit("after leave rsp is not rbp_t+8")
            if mem[after_leave_rsp + 32] != RET_SENTINEL:
                raise SystemExit("5th slot after leave is not the return address")
            return rip, rax, rbx, rsi, rdi, rbp
        if op == 0x58:
            rax = pop()
            i += 1
            continue
        if op == 0x59:
            rcx = pop()
            i += 1
            continue
        if op == 0x5B:
            rbx = pop()
            i += 1
            continue
        if op == 0x5E:
            rsi = pop()
            i += 1
            continue
        if op == 0x5F:
            rdi = pop()
            i += 1
            continue
        if rest[i : i + 4] == bytes([0x48, 0x8D, 0x65, 0x08]):
            rsp = rbp + 8
            i += 4
            continue
        if rest[i : i + 4] == bytes([0x48, 0x8D, 0x65, 0x10]):
            rsp = rbp + 16
            i += 4
            continue
        raise SystemExit("unhandled restore opcode " + hexb(rest[i : i + 8]))
    raise SystemExit("restore did not ret")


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

    for name, pat in (
        ("old_lea_pop_rax", OLD_LEA_POP_RAX),
        ("old_lea_pop_rcx", OLD_LEA_POP_RCX),
        ("old_leave_pops_ret", OLD_LEAVE_POPS_RET),
        ("old_double_leave", OLD_DOUBLE_LEAVE),
    ):
        if text.find(pat) >= 0:
            print("stale restore", name)
            return 1

    k = text.find(REST)
    print("dns_r_rest", hex(text_va + k) if k >= 0 else "missing", hexb(REST))
    if k < 0:
        return 1

    rip, rax, rbx, rsi, rdi, rbp = simulate_restore(REST)
    print(
        "sim_ret",
        hex(rip),
        "sim_rax",
        hex(rax),
        "sim_rbx",
        hex(rbx),
        "sim_rsi",
        hex(rsi),
        "sim_rdi",
        hex(rdi),
        "sim_rbp",
        hex(rbp),
    )
    if rip != RET_SENTINEL:
        print("ret does not pop the caller's return slot")
        return 1
    if rax != RESULT_RAX:
        print("restore clobbers rax")
        return 1
    if rbx != SAVE_RBX or rsi != SAVE_RSI or rdi != SAVE_RDI:
        print("restore missed rbx/rsi/rdi")
        return 1
    if rbp != CALLER_RBP:
        print("restore missed caller rbp")
        return 1
    print("sim_ret_slot_ok")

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

    clobber = bytes.fromhex("89c181e1c000000081f9c0000000")
    edx_mask = bytes.fromhex("89c281e2c000000081fac0000000")
    if text.find(clobber) >= 0:
        print("dns_skip mask clobbers rcx (buffer base)")
        return 1
    k = text.find(edx_mask)
    print("dns_skip_mask_edx", hex(text_va + k) if k >= 0 else "missing")
    if k < 0:
        print("dns_skip must and/cmp edx,0xc0")
        return 1
    print("packed_dns_ok")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
