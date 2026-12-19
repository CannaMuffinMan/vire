#!/usr/bin/env python3
"""Pack listen-reply-extra.txt into the r4 applyextra overlay.

Header names and route rows are read from the contract file. The overlay is
appended after the original blob. Re-running strips only a tail that starts
with the marker below. The original applyextra at 0x4B43 stays in place:
code before it jumps into the bytes that follow.
"""
from __future__ import annotations

import sys
from pathlib import Path

from keystone import KS_ARCH_X86, KS_MODE_64, Ks

ROOT = Path(__file__).resolve().parents[1]
CONTRACT = ROOT / "tests" / "rebuild" / "contracts" / "listen-reply-extra.txt"
BLOB_NAMES = ("src/rt-net-r4-blob.txt", "data/src/rt-net-r4-blob.txt")
FIX_NAMES = ("src/rt-net-r4-fixes.txt", "data/src/rt-net-r4-fixes.txt")
APPLY_CALL = 0x37B5
APPLY_DISP = 0x37B6
APPLY_BODY = 0x37CD
AR_SENDHTTP = 0x37C6
SENDHTTP = 0x10D
HDR2_ID = 333
MAX_TAIL = 480
# jmp $+6, then four marker bytes. The original function at ORIG_APPLY has
# the same prologue as this overlay and a call to APPLY_BODY, so a call-target
# check alone would delete it and the functions packed after it.
TAIL_MARK = bytes([0xEB, 0x04, 0xA5, 0x5A, 0xC3, 0x3C])
ORIG_APPLY = 0x4B43
ORIG_SEND = 0x4FC3


def parse_contract(text):
    names = []
    routes = []
    for raw in text.splitlines():
        line = raw.split("#", 1)[0].strip()
        if not line:
            continue
        if line.startswith("name "):
            name = line[5:].strip()
            check_token(name)
            if name not in names:
                names.append(name)
            continue
        if line.startswith("route "):
            parts = line[6:].split(" ", 3)
            if len(parts) != 4:
                raise SystemExit("route needs method path name value: " + line)
            method, path, name, value = parts
            check_token(method)
            check_token(path)
            check_token(name)
            if name not in names:
                raise SystemExit("route name is not allowlisted: " + name)
            if any(c in value for c in "\r\n\x00"):
                raise SystemExit("route value has CR, LF, or NUL")
            value = value.strip()
            if value == "":
                raise SystemExit("route value is empty")
            if cors_name(name) == "access-control-allow-origin" and value == "*":
                raise SystemExit("Access-Control-Allow-Origin cannot be a wildcard")
            routes.append((method, path, name, value))
            continue
        raise SystemExit("bad contract line: " + line)
    if not names:
        raise SystemExit("contract has no names")
    for method, path, name, value in routes:
        if cors_name(name) != "access-control-allow-credentials":
            continue
        origin = ""
        for m2, p2, n2, v2 in routes:
            if m2 == method and p2 == path and cors_name(n2) == "access-control-allow-origin":
                origin = v2
        if origin == "" or origin == "*":
            raise SystemExit("credentials need a specific Access-Control-Allow-Origin")
    return names, routes


def cors_name(text):
    return text.lower()


def check_token(text):
    if text == "" or any(c in text for c in " \t\r\n\x00:"):
        raise SystemExit("bad token: " + repr(text))


def encode_table(names, routes):
    names_b = bytearray()
    for name in names:
        raw = name.encode("ascii")
        if len(raw) > 64:
            raise SystemExit("name too long")
        names_b.append(len(raw))
        names_b += raw
    names_b.append(0)
    routes_b = bytearray()
    for method, path, name, value in routes:
        for part in (method, path, name, value):
            raw = part.encode("ascii")
            if len(raw) > 180:
                raise SystemExit("field too long")
            routes_b.append(len(raw))
            routes_b += raw
    routes_b.append(0)
    return bytes(names_b), bytes(routes_b)


def asm_overlay(at, names_b, routes_b):
    data = bytearray()
    # placeholders filled after we know code length; assemble code first with
    # rip labels by including the data bytes in the same source.
    names_db = ",".join(str(b) for b in names_b)
    routes_db = ",".join(str(b) for b in routes_b)
    src = r"""
    mov rax, rcx
    mov r11, rbx
    cld
    lea rbx, [rip+0]
    mov qword ptr [rbx], 81
    lea rsi, [rip+0]
    lea rdi, [rbx + 8]
    mov ecx, 81
    rep movsb
    mov rbx, r11
    mov rcx, rax
    call 0x%x
    push rbx
    push r12
    push r13
    push r14
    push r15
    lea rbx, [rip+0]
    mov rax, qword ptr [rbp - 8]
    test rax, rax
    jz done
    mov r12, qword ptr [rax + 0x28]
    mov r13, qword ptr [rax + 0x30]
    test r12, r12
    jz done
    test r13, r13
    jz done
    mov rcx, qword ptr [r12]
    cmp rcx, 4096
    ja done
    mov rcx, qword ptr [r13]
    cmp rcx, 4096
    ja done
    lea r14, [rip+0]
walk:
    cmp byte ptr [r14], 0
    je done
    mov r11, r14
    movzx ecx, byte ptr [r14]
    mov rax, qword ptr [r12]
    cmp rax, rcx
    jne advance
    xor esi, esi
method_cmp:
    cmp esi, ecx
    je method_ok
    movzx eax, byte ptr [r14 + rsi + 1]
    cmp al, byte ptr [r12 + rsi + 8]
    jne advance
    inc esi
    jmp method_cmp
method_ok:
    lea rdx, [r14 + rcx + 1]
    movzx ecx, byte ptr [rdx]
    mov rax, qword ptr [r13]
    cmp rax, rcx
    jne advance
    xor esi, esi
path_cmp:
    cmp esi, ecx
    je path_ok
    movzx eax, byte ptr [rdx + rsi + 1]
    cmp al, byte ptr [r13 + rsi + 8]
    jne advance
    inc esi
    jmp path_cmp
path_ok:
    lea r10, [rdx + rcx + 1]
    movzx ecx, byte ptr [r10]
    lea rsi, [r10 + 1]
    call allow
    jne advance
    lea rdi, [r10 + rcx + 1]
    movzx edx, byte ptr [rdi]
    inc rdi
    call mutate
advance:
    mov r14, r11
    movzx ecx, byte ptr [r14]
    lea r14, [r14 + rcx + 1]
    movzx ecx, byte ptr [r14]
    lea r14, [r14 + rcx + 1]
    movzx ecx, byte ptr [r14]
    lea r14, [r14 + rcx + 1]
    movzx ecx, byte ptr [r14]
    lea r14, [r14 + rcx + 1]
    jmp walk
done:
    pop r15
    pop r14
    pop r13
    pop r12
    pop rbx
    ret
allow:
    lea r8, [rip+0]
allow_loop:
    movzx eax, byte ptr [r8]
    test al, al
    jz allow_no
    cmp eax, ecx
    jne allow_next
    xor r9d, r9d
allow_b:
    cmp r9d, ecx
    je allow_yes
    movzx eax, byte ptr [rsi + r9]
    cmp al, byte ptr [r8 + r9 + 1]
    jne allow_next
    inc r9d
    jmp allow_b
allow_next:
    movzx eax, byte ptr [r8]
    lea r8, [r8 + rax + 1]
    jmp allow_loop
allow_no:
    mov eax, 1
    ret
allow_yes:
    xor eax, eax
    ret
mutate:
    push r11
    mov r8, r10
    inc r8
    mov r9d, ecx
    mov r15d, edx
    mov rsi, rdi
    mov rax, qword ptr [rbx]
    cmp rax, %d
    ja mut_pop
    xor r10, r10
search:
    mov rax, r10
    add rax, r9
    add rax, 2
    cmp rax, qword ptr [rbx]
    ja not_found
    test r10, r10
    jz boundary_ok
    cmp byte ptr [rbx + r10 + 7], 0x0a
    jne search_next
boundary_ok:
    xor ecx, ecx
name_b:
    cmp ecx, r9d
    je name_ok
    movzx eax, byte ptr [r8 + rcx]
    lea r11, [rbx + r10 + 8]
    cmp al, byte ptr [r11 + rcx]
    jne search_next
    inc ecx
    jmp name_b
name_ok:
    mov rax, r10
    add rax, r9
    cmp byte ptr [rbx + rax + 8], 0x3a
    jne search_next
    cmp byte ptr [rbx + rax + 9], 0x20
    jne search_next
    add rax, 2
    mov r10, rax
    mov rcx, r10
find_cr:
    cmp rcx, qword ptr [rbx]
    jae mut_pop
    cmp byte ptr [rbx + rcx + 8], 0x0d
    je found_cr
    inc rcx
    jmp find_cr
found_cr:
    mov rdx, rcx
    sub rdx, r10
    mov r11, r15
    sub r11, rdx
    mov rax, qword ptr [rbx]
    add rax, r11
    cmp rax, %d
    ja mut_pop
    test r11, r11
    jz copy_val
    js shift_left
    mov rdi, r10
    add rdi, rdx
    mov rcx, qword ptr [rbx]
shift_r:
    cmp rcx, rdi
    jbe copy_val
    dec rcx
    lea r9, [rbx + rcx + 8]
    mov al, byte ptr [r9]
    lea r9, [r9 + r11]
    mov byte ptr [r9], al
    jmp shift_r
shift_left:
    mov rcx, r10
    add rcx, rdx
shift_l:
    cmp rcx, qword ptr [rbx]
    jae copy_val
    lea r9, [rbx + rcx + 8]
    mov al, byte ptr [r9]
    lea r9, [r9 + r11]
    mov byte ptr [r9], al
    inc rcx
    jmp shift_l
copy_val:
    xor ecx, ecx
copy_b:
    cmp ecx, r15d
    je copy_done
    mov al, byte ptr [rsi + rcx]
    push r11
    lea r11, [rbx + r10 + 8]
    mov byte ptr [r11 + rcx], al
    pop r11
    inc ecx
    jmp copy_b
copy_done:
    add qword ptr [rbx], r11
    jmp mut_pop
search_next:
    inc r10
    jmp search
not_found:
    mov rax, qword ptr [rbx]
    add rax, r9
    add rax, r15
    add rax, 4
    cmp rax, %d
    ja mut_pop
    mov rcx, qword ptr [rbx]
    cmp rcx, 2
    jb append_end
    cmp byte ptr [rbx + rcx + 6], 0x0d
    jne append_end
    cmp byte ptr [rbx + rcx + 7], 0x0a
    jne append_end
    mov rdi, rcx
    sub rdi, 2
    mov rdx, r9
    add rdx, r15
    add rdx, 4
    lea r10, [rbx + rcx + 6]
    mov al, byte ptr [r10]
    mov byte ptr [r10 + rdx], al
    mov al, byte ptr [r10 + 1]
    mov byte ptr [r10 + rdx + 1], al
    mov rdi, r10
    xor ecx, ecx
write_name:
    cmp ecx, r9d
    je write_colon
    mov al, byte ptr [r8 + rcx]
    mov byte ptr [rdi + rcx], al
    inc ecx
    jmp write_name
write_colon:
    mov byte ptr [rdi + rcx], 0x3a
    inc ecx
    mov byte ptr [rdi + rcx], 0x20
    inc rcx
    xor eax, eax
write_val:
    cmp eax, r15d
    je write_cr
    mov r10b, byte ptr [rsi + rax]
    mov byte ptr [rdi + rcx], r10b
    inc eax
    inc rcx
    jmp write_val
write_cr:
    mov byte ptr [rdi + rcx], 0x0d
    mov byte ptr [rdi + rcx + 1], 0x0a
    add qword ptr [rbx], rdx
    jmp mut_pop
append_end:
    mov rdi, qword ptr [rbx]
    lea rdi, [rbx + rdi + 8]
    xor ecx, ecx
end_name:
    cmp ecx, r9d
    je end_colon
    mov al, byte ptr [r8 + rcx]
    mov byte ptr [rdi + rcx], al
    inc ecx
    jmp end_name
end_colon:
    mov byte ptr [rdi + rcx], 0x3a
    inc ecx
    mov byte ptr [rdi + rcx], 0x20
    inc rcx
    xor eax, eax
end_val:
    cmp eax, r15d
    je end_cr
    mov r10b, byte ptr [rsi + rax]
    mov byte ptr [rdi + rcx], r10b
    inc eax
    inc rcx
    jmp end_val
end_cr:
    mov byte ptr [rdi + rcx], 0x0d
    mov byte ptr [rdi + rcx + 1], 0x0a
    mov rax, r9
    add rax, r15
    add rax, 4
    add qword ptr [rbx], rax
mut_pop:
    pop r11
    ret
""" % (APPLY_BODY, MAX_TAIL, MAX_TAIL, MAX_TAIL)
    ks = Ks(KS_ARCH_X86, KS_MODE_64)
    enc, _ = ks.asm(src, addr=at + len(TAIL_MARK))
    code = bytearray(TAIL_MARK) + bytearray(enc)
    def patch_rip(sig, target):
        found = []
        start = 0
        while True:
            at_sig = code.find(sig, start)
            if at_sig < 0:
                break
            found.append(at_sig)
            start = at_sig + 1
        if len(found) != 1:
            raise SystemExit("lea count %s %d" % (sig.hex(), len(found)))
        disp_at = found[0] + 3
        rel = target - (disp_at + 4)
        code[disp_at:disp_at + 4] = (rel & 0xFFFFFFFF).to_bytes(4, "little")
    names_at = len(code)
    routes_at = names_at + len(names_b)
    canon_at = routes_at + len(routes_b)
    patch_rip(b"\x4c\x8d\x35", routes_at)
    patch_rip(b"\x4c\x8d\x05", names_at)
    patch_rip(b"\x48\x8d\x35", canon_at)
    code += names_b
    code += routes_b
    code += hdr2_template()
    call_off = None
    for i in range(len(code) - 5):
        if code[i] != 0xE8:
            continue
        rel = int.from_bytes(code[i + 1:i + 5], "little", signed=True)
        dest = at + i + 5 + rel
        if dest == APPLY_BODY:
            call_off = i
            break
    if call_off is None:
        raise SystemExit("applyextra call missing from overlay")
    return bytes(code), call_off


def parse_fixes(text):
    raw = text.strip()
    out = []
    i = 0
    while i + 12 <= len(raw):
        off = int.from_bytes(bytes.fromhex(raw[i:i + 8]), "little")
        idn = int.from_bytes(bytes.fromhex(raw[i + 8:i + 12]), "little")
        out.append((off, idn))
        i += 12
    return out


def pack_fixes(recs):
    parts = []
    for off, idn in recs:
        parts.append(off.to_bytes(4, "little").hex())
        parts.append(idn.to_bytes(2, "little").hex())
    return "".join(parts)


def load_blob(path):
    return bytearray(bytes.fromhex(path.read_text().strip()))


def unwrap(blob, fixes):
    if blob[APPLY_CALL] != 0xE8:
        raise SystemExit("applyextra call is not e8")
    rel = int.from_bytes(blob[APPLY_DISP:APPLY_DISP + 4], "little", signed=True)
    wrapper = (APPLY_DISP + 4 + rel) & 0xFFFFFFFF
    if wrapper < len(blob) and blob[wrapper:wrapper + len(TAIL_MARK)] == TAIL_MARK:
        blob = blob[:wrapper]
        apply_rel = (ORIG_APPLY - (APPLY_DISP + 4)) & 0xFFFFFFFF
        blob[APPLY_CALL:APPLY_CALL + 5] = b"\xe8" + apply_rel.to_bytes(4, "little")
        send_rel = (ORIG_SEND - (AR_SENDHTTP + 5)) & 0xFFFFFFFF
        blob[AR_SENDHTTP:AR_SENDHTTP + 7] = b"\xe9" + send_rel.to_bytes(4, "little") + b"\x90\x90"
        fixes = [(off, idn) for off, idn in fixes if off < wrapper]
        return blob, fixes
    if wrapper != ORIG_APPLY:
        raise SystemExit("applyextra target %#x is not the packed tail or the original" % wrapper)
    if blob[AR_SENDHTTP] != 0xE9:
        raise SystemExit("sendhttp jmp is not e9")
    send_rel = int.from_bytes(blob[AR_SENDHTTP + 1:AR_SENDHTTP + 5], "little", signed=True)
    if AR_SENDHTTP + 5 + send_rel != ORIG_SEND:
        raise SystemExit("sendhttp target is not the original stub")
    return blob, fixes


def find_lea_rbx(code):
    needle = b"\x48\x8d\x1d"
    found = []
    start = 0
    while True:
        at = code.find(needle, start)
        if at < 0:
            break
        found.append(at + 3)
        start = at + 1
    if len(found) != 2:
        raise SystemExit("expected two lea rbx, [rip]")
    return found


LOC_CMP = bytes([0x3D, 0x33, 0x30, 0x37, 0x00])
LOC_CMP_AT = 0x3122
LOC_BRANCH_AT = 0x312D
LOC_BRANCH_END = 0x3148
LOC_ARM_AT = 0x3171
LOC_ARM_END = 0x3195
LOC_DROP_FIXES = {
    0x3134, 0x313F, 0x3144,
    0x3174, 0x3179, 0x3180, 0x3185, 0x318C, 0x3191,
}


def location_names(text):
    import re
    match = re.search(r'define netNamesR4 \n  return \[(.*?)\]\nend', text, re.S)
    if match is None:
        raise SystemExit("netNamesR4 missing")
    return re.findall(r'"([^"]+)"', match.group(1))


def drop_canned_location(blob, fixes):
    names = location_names((ROOT / "src" / "rt-net.vire").read_text())
    keep = names.index("land_ct_keep")
    if blob[LOC_CMP_AT:LOC_CMP_AT + len(LOC_CMP)] != LOC_CMP:
        raise SystemExit("307 compare moved")
    already = blob[LOC_BRANCH_AT] == 0xE9 and any(off == LOC_BRANCH_AT + 1 and idn == keep for off, idn in fixes)
    if not already:
        blob[LOC_BRANCH_AT:LOC_BRANCH_END] = b"\xe9\x00\x00\x00\x00" + (b"\x90" * (LOC_BRANCH_END - LOC_BRANCH_AT - 5))
        blob[LOC_ARM_AT:LOC_ARM_END] = b"\x90" * (LOC_ARM_END - LOC_ARM_AT)
        fixes = [(off, idn) for off, idn in fixes if off not in LOC_DROP_FIXES and off != LOC_BRANCH_AT + 1]
        fixes.append((LOC_BRANCH_AT + 1, keep))
    else:
        fixes = [(off, idn) for off, idn in fixes if off not in LOC_DROP_FIXES]
    for off, idn in fixes:
        if names[idn] in ("txt_hdrs_locs", "txt_hdrs_locp", "txt_hdrs_locm", "land_ct_locs", "land_ct_locp", "land_ct_locm"):
            raise SystemExit("canned location reloc remains at %#x %s" % (off, names[idn]))
    return blob, fixes


def hdr2_template():
    # applyextra's empty-extra result is the parked hdr2 bytes, length 81.
    raw = (
        "\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\n"
        "Cache-Control: no-store\r\n\r\n"
    ).encode("ascii")
    if len(raw) != 81:
        raise SystemExit("hdr2 length %d" % len(raw))
    return raw


def prove(code, call_off, names, routes):
    from unicorn import Uc, UC_ARCH_X86, UC_MODE_64
    from unicorn.x86_const import (
        UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_RBX,
        UC_X86_REG_RSP, UC_X86_REG_RBP, UC_X86_REG_RSI, UC_X86_REG_RDI,
        UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_R10, UC_X86_REG_R11,
        UC_X86_REG_R12, UC_X86_REG_R13, UC_X86_REG_R14, UC_X86_REG_R15,
        UC_X86_REG_RIP,
    )
    from unicorn import UC_HOOK_CODE

    base = 0x400000
    wrapper = base + 0x8000
    hdr = 0x600000
    stack = 0x7F0000
    ctx = 0x500000
    method_addr = 0x510000
    path_addr = 0x520000
    patched = bytearray(code)
    for lea_at in find_lea_rbx(code):
        disp = hdr - (wrapper + lea_at + 4)
        patched[lea_at:lea_at + 4] = (disp & 0xFFFFFFFF).to_bytes(4, "little")
    # call inside the overlay targets blob 0x37cd. Point this copy at a ret.
    assert patched[call_off] == 0xE8
    stub = wrapper + len(patched) + 16
    rel = stub - (wrapper + call_off + 5)
    patched[call_off + 1:call_off + 5] = (rel & 0xFFFFFFFF).to_bytes(4, "little")

    uc = Uc(UC_ARCH_X86, UC_MODE_64)
    uc.mem_map(base, 0x20000)
    uc.mem_map(0x500000, 0x30000)
    uc.mem_map(0x600000, 0x10000)
    uc.mem_map(stack - 0x10000, 0x20000)
    uc.mem_write(wrapper, bytes(patched))
    uc.mem_write(stub, b"\xc3")

    def plant(method, path, reset=True):
        if reset:
            blob = bytearray(8 + 600)
            raw = hdr2_template()
            blob[0:8] = (81).to_bytes(8, "little")
            blob[8:8 + len(raw)] = raw
            uc.mem_write(hdr, bytes(blob))
        def text_at(addr, text):
            b = text.encode("ascii")
            buf = bytearray(16 + len(b))
            buf[0:8] = len(b).to_bytes(8, "little")
            buf[8:8 + len(b)] = b
            uc.mem_write(addr, bytes(buf))
        text_at(method_addr, method)
        text_at(path_addr, path)
        ctxb = bytearray(0x40)
        ctxb[0x28:0x30] = method_addr.to_bytes(8, "little")
        ctxb[0x30:0x38] = path_addr.to_bytes(8, "little")
        uc.mem_write(ctx, bytes(ctxb))
        uc.mem_write(stack + 0x100, b"\x00" * 8)  # [rbp-8] lives below rbp
        rbp = stack + 0x108
        uc.mem_write(rbp - 8, ctx.to_bytes(8, "little"))
        uc.reg_write(UC_X86_REG_RBP, rbp)
        rsp = stack + 0x8000
        uc.mem_write(rsp, (0x40E000).to_bytes(8, "little"))
        uc.reg_write(UC_X86_REG_RSP, rsp)
        for reg in (
            UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_RBX,
            UC_X86_REG_RSI, UC_X86_REG_RDI, UC_X86_REG_R8, UC_X86_REG_R9,
            UC_X86_REG_R10, UC_X86_REG_R11, UC_X86_REG_R12, UC_X86_REG_R13,
            UC_X86_REG_R14, UC_X86_REG_R15,
        ):
            uc.reg_write(reg, 0)
        # callee-saved sentinels
        uc.reg_write(UC_X86_REG_RBX, 0x1111)
        uc.reg_write(UC_X86_REG_R12, 0x1212)
        uc.reg_write(UC_X86_REG_R13, 0x1313)
        uc.reg_write(UC_X86_REG_R14, 0x1414)
        uc.reg_write(UC_X86_REG_R15, 0x1515)
        uc.reg_write(UC_X86_REG_RCX, 0x530000)

    seen = {}

    def on_code(uc, address, size, user):
        if address == stub:
            seen["rcx"] = uc.reg_read(UC_X86_REG_RCX)

    uc.hook_add(UC_HOOK_CODE, on_code)

    def run(method, path, reset=True):
        seen.clear()
        plant(method, path, reset)
        uc.emu_start(wrapper, 0x40E000, count=200000)
        if seen.get("rcx") != 0x530000:
            raise SystemExit("applyextra lost guest extra rcx %s" % hex(seen.get("rcx", 0)))
        data = uc.mem_read(hdr, 8 + 500)
        length = int.from_bytes(data[0:8], "little")
        body = bytes(data[8:8 + length])
        for reg, val in (
            (UC_X86_REG_RBX, 0x1111), (UC_X86_REG_R12, 0x1212),
            (UC_X86_REG_R13, 0x1313), (UC_X86_REG_R14, 0x1414),
            (UC_X86_REG_R15, 0x1515),
        ):
            got = uc.reg_read(reg)
            if got != val:
                raise SystemExit("clobbered reg %s %x" % (reg, got))
        return body

    hit = None
    for method, path, name, value in routes:
        if method == "GET" and path == "/api/capabilities":
            hit = (name, value)
    if hit is None:
        raise SystemExit("contract has no GET /api/capabilities row")
    cap = run("GET", "/api/capabilities")
    needle = (hit[0] + ": " + hit[1] + "\r\n").encode("ascii")
    if needle not in cap:
        raise SystemExit("capabilities tail " + repr(cap))
    if b"no-store" in cap:
        raise SystemExit("capabilities still no-store " + repr(cap))
    if not cap.endswith(b"\r\n\r\n"):
        raise SystemExit("capabilities tail ending " + repr(cap[-8:]))
    other = run("GET", "/")
    if b"Cache-Control: no-store\r\n" not in other:
        raise SystemExit("default tail " + repr(other))
    for name in names:
        if any(row[2] == name for row in routes):
            continue
        raw = b"\n" + name.encode("ascii") + b": "
        if raw in cap or raw in other:
            raise SystemExit("emitted allowlisted name with no route row")
    post = run("POST", "/api/capabilities")
    if b"no-store" not in post:
        raise SystemExit("POST capabilities changed " + repr(post))
    # The parked tail is shared. A later route must see the original template.
    run("GET", "/api/capabilities")
    again = run("GET", "/health", reset=False)
    if b"Cache-Control: no-store\r\n" not in again:
        raise SystemExit("sticky tail " + repr(again))
    print("unicorn ok", "names", len(names), "routes", len(routes), "tail", len(cap))


def restore_stub(stub_at, canon_at):
    """Call sendhttp, then put the canonical 81-byte tail back.

    Route replies mutate the shared txt_hdr2. Error sends (411) call
    sendhttp directly and would otherwise keep that value.
    """
    call_next = stub_at + 5
    rel_send = (SENDHTTP - call_next) & 0xFFFFFFFF
    out = bytearray(b"\xe8" + rel_send.to_bytes(4, "little") + b"\xfc")
    rsi_rip = stub_at + len(out) + 7
    rel_canon = (canon_at - rsi_rip) & 0xFFFFFFFF
    out += b"\x48\x8d\x35" + rel_canon.to_bytes(4, "little")
    disp_at = stub_at + len(out) + 3
    out += b"\x48\x8d\x3d\x00\x00\x00\x00"
    out += b"\x48\xc7\x07\x51\x00\x00\x00"
    out += b"\x48\x83\xc7\x08"
    out += b"\xb9\x51\x00\x00\x00"
    out += b"\xf3\xa4\xc9\xc3"
    return bytes(out), disp_at


def prove_restore(stub, stub_at, canon_at, disp_at):
    from unicorn import Uc, UC_ARCH_X86, UC_MODE_64
    from unicorn.x86_const import UC_X86_REG_RSP, UC_X86_REG_RBP

    base = 0x400000
    hdr = 0x600000
    stack = 0x7F0000
    mutated = bytearray(8 + 200)
    mutated[0:8] = (40).to_bytes(8, "little")
    mutated[8:48] = b"Cache-Control: sticky-tail\r\n\r\n"
    uc = Uc(UC_ARCH_X86, UC_MODE_64)
    uc.mem_map(base, 0x20000)
    uc.mem_map(hdr, 0x1000)
    uc.mem_map(stack - 0x1000, 0x2000)
    patched = bytearray(stub)
    # lea rdi disp; next instruction is 4 bytes after the disp
    rel = hdr - (base + disp_at + 4)
    patched[disp_at - stub_at:disp_at - stub_at + 4] = (rel & 0xFFFFFFFF).to_bytes(4, "little")
    uc.mem_write(base + stub_at, bytes(patched))
    uc.mem_write(base + canon_at, hdr2_template())
    uc.mem_write(hdr, bytes(mutated))
    rbp = stack
    uc.reg_write(UC_X86_REG_RBP, rbp)
    uc.reg_write(UC_X86_REG_RSP, rbp - 0x20)
    uc.emu_start(base + stub_at + 5, base + stub_at + len(stub) - 2, count=1000)
    data = uc.mem_read(hdr, 8 + 90)
    length = int.from_bytes(data[0:8], "little")
    body = bytes(data[8:8 + length])
    if body != hdr2_template():
        raise SystemExit("restore stub left " + repr(body))
    print("restore stub ok")


def main():
    names, routes = parse_contract(CONTRACT.read_text())
    names_b, routes_b = encode_table(names, routes)
    blob_path = ROOT / BLOB_NAMES[0]
    fix_path = ROOT / FIX_NAMES[0]
    blob = load_blob(blob_path)
    fixes = parse_fixes(fix_path.read_text())
    blob, fixes = unwrap(blob, fixes)
    blob, fixes = drop_canned_location(blob, fixes)
    code, call_off = asm_overlay(len(blob), names_b, routes_b)
    leas = find_lea_rbx(code)
    prove(code, call_off, names, routes)
    wrapper = len(blob)
    canon_at = wrapper + code.find(hdr2_template())
    stub_at = wrapper + len(code)
    stub, disp_at = restore_stub(stub_at, canon_at)
    prove_restore(stub, stub_at, canon_at, disp_at)
    code += stub
    rel = wrapper - (APPLY_DISP + 4)
    blob += code
    blob[APPLY_CALL] = 0xE8
    blob[APPLY_DISP:APPLY_DISP + 4] = (rel & 0xFFFFFFFF).to_bytes(4, "little")
    jmp_rel = (stub_at - (AR_SENDHTTP + 5)) & 0xFFFFFFFF
    blob[AR_SENDHTTP:AR_SENDHTTP + 7] = b"\xe9" + jmp_rel.to_bytes(4, "little") + b"\x90\x90"
    fixes = [(off, idn) for off, idn in fixes if off != APPLY_DISP and off != AR_SENDHTTP + 1]
    for lea in leas:
        fixes.append((wrapper + lea, HDR2_ID))
    fixes.append((disp_at, HDR2_ID))
    fixes.sort()
    hex_blob = blob.hex()
    hex_fix = pack_fixes(fixes)
    for name in BLOB_NAMES:
        (ROOT / name).write_text(hex_blob + "\n")
    for name in FIX_NAMES:
        (ROOT / name).write_text(hex_fix + "\n")
    print("packed", len(code), "bytes at", hex(wrapper), "lea", [hex(wrapper + n) for n in leas])


if __name__ == "__main__":
    main()
