#!/usr/bin/env python3
"""Append rt_net_locprefix to the 3-param listen blob.

A 307 JSON body keeps Content-Type, and the Location value is the
route's "location" field. Unsafe bytes yield no Location header.
"""
import re
from pathlib import Path

from keystone import Ks, KS_ARCH_X86, KS_MODE_64

ROOT = Path(__file__).resolve().parents[1]
ORIG = 11865
BLOB_NAMES = ("src/rt-net-blob.txt", "data/src/rt-net-blob.txt")
PIN_NAMES = ("src/rt-net-pins.txt", "data/src/rt-net-pins.txt")
FIX_NAMES = ("src/rt-net-fixes.txt", "data/src/rt-net-fixes.txt")

ASM = r"""
locprefix:
    push rbp
    mov rbp, rsp
    sub rsp, 0x80
    mov qword ptr [rbp - 8], rcx
    lea r10, [r13 + 16]
    lea r11, [r15 + 327680]
    cmp r10, r11
    jae guard_fail
    lea r11, [rip + 0]
    mov qword ptr [rbp - 0x10], r11
    mov rax, qword ptr [rbp - 8]
    mov r8, qword ptr [rax]
    mov rax, qword ptr [rbp - 0x10]
    mov r9, qword ptr [rax]
    cmp r8, r9
    jb miss
    xor eax, eax
    mov qword ptr [rbp - 0x18], rax
i_loop:
    mov rax, qword ptr [rbp - 8]
    mov rax, qword ptr [rax]
    mov rcx, qword ptr [rbp - 0x10]
    sub rax, qword ptr [rcx]
    cmp qword ptr [rbp - 0x18], rax
    ja miss
    xor ecx, ecx
    mov qword ptr [rbp - 0x20], rcx
j_loop:
    mov rax, qword ptr [rbp - 0x10]
    mov rax, qword ptr [rax]
    cmp qword ptr [rbp - 0x20], rax
    je found
    mov rax, qword ptr [rbp - 8]
    lea rax, [rax + 8]
    add rax, qword ptr [rbp - 0x18]
    add rax, qword ptr [rbp - 0x20]
    movzx edx, byte ptr [rax]
    mov rax, qword ptr [rbp - 0x10]
    lea rax, [rax + 8]
    add rax, qword ptr [rbp - 0x20]
    movzx eax, byte ptr [rax]
    cmp dl, al
    jne i_next
    inc qword ptr [rbp - 0x20]
    jmp j_loop
i_next:
    inc qword ptr [rbp - 0x18]
    jmp i_loop
found:
    mov rax, qword ptr [rbp - 0x18]
    mov rcx, qword ptr [rbp - 0x10]
    add rax, qword ptr [rcx]
    mov qword ptr [rbp - 0x28], rax
    mov qword ptr [rbp - 0x30], rax
scan:
    mov rax, qword ptr [rbp - 8]
    mov rax, qword ptr [rax]
    cmp qword ptr [rbp - 0x30], rax
    jae bad
    mov rax, qword ptr [rbp - 8]
    lea rax, [rax + 8]
    add rax, qword ptr [rbp - 0x30]
    movzx eax, byte ptr [rax]
    cmp al, 0x22
    je endq
    cmp al, 0x5c
    je bad
    cmp al, 0x0d
    je bad
    cmp al, 0x0a
    je bad
    test al, al
    je bad
    cmp al, 0x20
    jb bad
    inc qword ptr [rbp - 0x30]
    jmp scan
endq:
    mov rax, qword ptr [rbp - 0x30]
    sub rax, qword ptr [rbp - 0x28]
    mov qword ptr [rbp - 0x38], rax
    mov rcx, qword ptr [rbp - 8]
    mov qword ptr [r13], 2
    mov qword ptr [r13 + 8], rcx
    add r13, 16
    mov rcx, qword ptr [rbp - 0x38]
    add rcx, 16
    call alloc_slot
    or dword ptr [rax - 8], 1
    sub r13, 16
    mov rcx, qword ptr [r13 + 8]
    mov qword ptr [rbp - 8], rcx
    mov rcx, qword ptr [rbp - 0x38]
    mov qword ptr [rax], rcx
    mov qword ptr [rbp - 0x40], rax
    lea rcx, [rax + 8]
    mov rdx, qword ptr [rbp - 8]
    lea rdx, [rdx + 8]
    add rdx, qword ptr [rbp - 0x28]
    mov r8, qword ptr [rbp - 0x38]
    call memcpy_slot
    mov rcx, qword ptr [rbp - 0x40]
    mov qword ptr [r13], 2
    mov qword ptr [r13 + 8], rcx
    add r13, 16
    lea rcx, [rip + 0]
    mov rdx, qword ptr [r13 - 8]
    call cat_slot
    mov rcx, rdx
    sub r13, 16
    mov qword ptr [r13], 2
    mov qword ptr [r13 + 8], rcx
    add r13, 16
    mov rcx, qword ptr [r13 - 8]
    lea rdx, [rip + 0]
    call cat_slot
    sub r13, 16
    leave
    ret
guard_fail:
    nop
miss:
bad:
    xor edx, edx
    leave
    ret
alloc_slot:
memcpy_slot:
cat_slot:
    ret
"""


def names():
    text = (ROOT / "src" / "rt-net.vire").read_text()
    match = re.search(r"define netNames\n  return \[(.*?)\]\nend", text, re.S)
    if match is None:
        raise SystemExit("netNames missing")
    return re.findall(r'"([^"]+)"', match.group(1))


def asm_code():
    ks = Ks(KS_ARCH_X86, KS_MODE_64)
    enc, _ = ks.asm(ASM, addr=0)
    return bytearray(enc)


def sites(code):
    """Displacements that the listen linker fills."""
    from capstone import Cs, CS_ARCH_X86, CS_MODE_64
    md = Cs(CS_ARCH_X86, CS_MODE_64)
    calls = []
    needle = pre = suf = None
    for ins in md.disasm(bytes(code), 0):
        if ins.mnemonic == "call":
            calls.append(ins.address)
        elif ins.mnemonic == "lea" and "rip" in ins.op_str:
            if ins.op_str.startswith("r11"):
                needle = ins.address
            elif ins.op_str.startswith("rcx"):
                pre = ins.address
            elif ins.op_str.startswith("rdx"):
                suf = ins.address
    if None in (needle, pre, suf) or len(calls) != 4:
        raise SystemExit("site scan needle %s pre %s suf %s calls %s" % (needle, pre, suf, calls))
    return {
        "needle": needle + 3,
        "pre": pre + 3,
        "suf": suf + 3,
        "alloc": calls[0] + 1,
        "memcpy": calls[1] + 1,
        "cat1": calls[2] + 1,
        "cat2": calls[3] + 1,
    }


def load_hex(path):
    return bytearray(bytes.fromhex(path.read_text().strip()))


def parse_recs(text):
    raw = text.strip()
    out = []
    i = 0
    while i + 12 <= len(raw):
        off = int.from_bytes(bytes.fromhex(raw[i:i + 8]), "little")
        idn = int.from_bytes(bytes.fromhex(raw[i + 8:i + 12]), "little")
        out.append((off, idn))
        i += 12
    return out


def pack_recs(recs):
    parts = []
    for off, idn in recs:
        parts.append(off.to_bytes(4, "little").hex())
        parts.append(idn.to_bytes(2, "little").hex())
    return "".join(parts)


def build():
    code = asm_code()
    tail = code.rfind(b"\x31\xd2\xc9\xc3")
    if tail < 0:
        raise SystemExit("miss epilogue missing")
    code = code[:tail + 4]
    found = sites(code)
    jae = code.find(b"\x0f\x83")
    if jae < 0:
        raise SystemExit("stack guard missing")
    jmp_at = len(code)
    code += b"\xe9\x00\x00\x00\x00"
    rel = jmp_at - (jae + 6)
    code[jae + 2:jae + 6] = (rel & 0xFFFFFFFF).to_bytes(4, "little")
    found["guard"] = jmp_at + 1
    for key in ("alloc", "memcpy", "cat1", "cat2", "needle", "pre", "suf"):
        code[found[key]:found[key] + 4] = b"\x00\x00\x00\x00"
    return code, found


def prove(code, found):
    from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
    from unicorn.x86_const import (
        UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_RSP,
        UC_X86_REG_RBP, UC_X86_REG_R8, UC_X86_REG_R13, UC_X86_REG_R15,
    )

    base = 0x400000
    fn = base
    heap = 0x200000
    stack = 0x700000
    vm = heap + 70000
    needle = 0x210000
    pre = 0x220000
    suf = 0x230000
    bump = 0x280000

    def text_bytes(raw):
        data = raw.encode("ascii")
        buf = bytearray(16 + len(data) + 1)
        buf[0:8] = len(data).to_bytes(8, "little")
        buf[8:8 + len(data)] = data
        return bytes(buf)

    patched = bytearray(code)
    def patch(at, dest):
        rel = dest - (fn + at + 4)
        patched[at:at + 4] = (rel & 0xFFFFFFFF).to_bytes(4, "little")

    alloc_at = fn + len(code) + 16
    copy_at = alloc_at + 32
    cat_at = copy_at + 32
    guard_at = cat_at + 32
    patch(found["needle"], needle)
    patch(found["pre"], pre)
    patch(found["suf"], suf)
    patch(found["alloc"], alloc_at)
    patch(found["memcpy"], copy_at)
    patch(found["cat1"], cat_at)
    patch(found["cat2"], cat_at)
    patch(found["guard"], guard_at)

    uc = Uc(UC_ARCH_X86, UC_MODE_64)
    uc.mem_map(base, 0x10000)
    uc.mem_map(heap, 0x100000)
    uc.mem_map(stack, 0x10000)
    uc.mem_write(fn, bytes(patched))
    uc.mem_write(needle, text_bytes('"location":"'))
    uc.mem_write(pre, text_bytes("Content-Type: application/json\r\nLocation: "))
    uc.mem_write(suf, text_bytes("\r\nContent-Length: "))
    uc.mem_write(alloc_at, b"\xc3")
    uc.mem_write(copy_at, b"\xc3")
    uc.mem_write(cat_at, b"\xc3")
    uc.mem_write(guard_at, b"\x0f\x0b")

    state = {"bump": bump, "copied": 0}

    def read_text(addr):
        raw = bytes(uc.mem_read(addr, 8 + 400))
        n = int.from_bytes(raw[0:8], "little")
        return raw[8:8 + n]

    def on_code(uc, address, size, _):
        if address == alloc_at:
            size_n = uc.reg_read(UC_X86_REG_RCX)
            addr = state["bump"]
            state["bump"] += (size_n + 15) & ~15
            uc.mem_write(addr - 8, b"\x00" * 8)
            uc.mem_write(addr, b"\x00" * size_n)
            uc.reg_write(UC_X86_REG_RAX, addr)
        elif address == copy_at:
            dest = uc.reg_read(UC_X86_REG_RCX)
            src = uc.reg_read(UC_X86_REG_RDX)
            n = uc.reg_read(UC_X86_REG_R8)
            if n:
                uc.mem_write(dest, bytes(uc.mem_read(src, n)))
            state["copied"] += 1
        elif address == cat_at:
            left = read_text(uc.reg_read(UC_X86_REG_RCX))
            right = read_text(uc.reg_read(UC_X86_REG_RDX))
            merged = left + right
            addr = state["bump"]
            state["bump"] += 16 + len(merged) + 16
            buf = bytearray(16 + len(merged) + 1)
            buf[0:8] = len(merged).to_bytes(8, "little")
            buf[8:8 + len(merged)] = merged
            uc.mem_write(addr, bytes(buf))
            uc.reg_write(UC_X86_REG_RDX, addr)

    uc.hook_add(UC_HOOK_CODE, on_code)

    def run(body):
        state["bump"] = bump
        state["copied"] = 0
        uc.mem_write(0x240000, text_bytes(body))
        done = stack + 0x9000
        uc.mem_write(done, b"\x90")
        rsp = stack + 0x8000
        uc.mem_write(rsp, done.to_bytes(8, "little"))
        uc.reg_write(UC_X86_REG_RCX, 0x240000)
        uc.reg_write(UC_X86_REG_R13, vm)
        uc.reg_write(UC_X86_REG_R15, heap)
        uc.reg_write(UC_X86_REG_RSP, rsp)
        uc.emu_start(fn, done, count=200000)
        if uc.reg_read(UC_X86_REG_R13) != vm:
            raise SystemExit("vm stack unbalanced for " + body)
        rdx = uc.reg_read(UC_X86_REG_RDX)
        if rdx == 0:
            return None
        return read_text(rdx)

    pre_s = "Content-Type: application/json\r\nLocation: "
    suf_s = "\r\nContent-Length: "
    cases = {
        '{"status":307,"location":"/login"}': pre_s + "/login" + suf_s,
        '{"status":307,"location":"/sop"}': pre_s + "/sop" + suf_s,
        '{"status":307,"location":"/partners"}': pre_s + "/partners" + suf_s,
        '{"status":307,"location":"/sop/access?next=/sop/media-lab"}': pre_s + "/sop/access?next=/sop/media-lab" + suf_s,
        '{"status":307,"x":"1","location":"/login"}': pre_s + "/login" + suf_s,
        '{"status":307,"location":""}': pre_s + suf_s,
    }
    for body, want in cases.items():
        got = run(body)
        if got != want.encode("ascii"):
            raise SystemExit("locprefix %r -> %r" % (body, got))
    for body in (
        '{"status":307}',
        '{"status":307,"location":"/a\r\nb"}',
        '{"status":307,"location":"/a\\b"}',
        '{"status":307,"location":"/a\nb"}',
    ):
        got = run(body)
        if got is not None:
            raise SystemExit("locprefix kept unsafe %r %r" % (body, got))
    print("locprefix unicorn ok", len(code), "bytes")
    return code, found


def main():
    table = names()
    need = ["rt_net_locprefix", "txt_k_loc", "txt_loc_pre", "txt_loc_suf", "rt_alloc", "rt_memcpy", "rt_text_cat", "park_full"]
    ids = {name: table.index(name) for name in need}
    code, found = build()
    code, found = prove(code, found)
    blob = load_hex(ROOT / BLOB_NAMES[0])[:ORIG]
    pins = [(off, idn) for off, idn in parse_recs((ROOT / PIN_NAMES[0]).read_text()) if off < ORIG and idn != ids["rt_net_locprefix"]]
    fixes = [(off, idn) for off, idn in parse_recs((ROOT / FIX_NAMES[0]).read_text()) if off < ORIG]
    pins.append((ORIG, ids["rt_net_locprefix"]))
    base = ORIG
    for key, name in (
        ("needle", "txt_k_loc"),
        ("pre", "txt_loc_pre"),
        ("suf", "txt_loc_suf"),
        ("alloc", "rt_alloc"),
        ("memcpy", "rt_memcpy"),
        ("cat1", "rt_text_cat"),
        ("cat2", "rt_text_cat"),
        ("guard", "park_full"),
    ):
        fixes.append((base + found[key], ids[name]))
    fixes.sort()
    blob += code
    hex_blob = blob.hex()
    for name in BLOB_NAMES:
        (ROOT / name).write_text(hex_blob + "\n")
    packed_pins = pack_recs(pins)
    packed_fixes = pack_recs(fixes)
    for name in PIN_NAMES:
        (ROOT / name).write_text(packed_pins + "\n")
    for name in FIX_NAMES:
        (ROOT / name).write_text(packed_fixes + "\n")
    print("packed locprefix", len(code), "at", hex(ORIG))


if __name__ == "__main__":
    main()
