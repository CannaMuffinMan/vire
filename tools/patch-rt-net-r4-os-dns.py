#!/usr/bin/env python3
import struct
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src"
DATA = ROOT / "data" / "src"
ASM = ROOT / "tools" / "dns-os-walk.s"


def parse_u16(s, i):
    return int(s[i : i + 2], 16) + int(s[i + 2 : i + 4], 16) * 256


def parse_u32(s, i):
    return parse_u16(s, i) + parse_u16(s, i + 4) * 65536


def pack_u16(n):
    return bytes([n & 255, (n >> 8) & 255])


def pack_u32(n):
    return pack_u16(n & 65535) + pack_u16((n >> 16) & 65535)


def pack_rec(off, idn):
    return pack_u32(off) + pack_u16(idn)


def names_r4(text):
    i = text.find("define netNamesR4")
    start = text.find("return [", i)
    end = text.find("]", start)
    inner = text[start + 8 : end]
    return [x.strip().strip('"') for x in inner.split(",") if x.strip()]


def load_recs(path):
    raw = path.read_text().strip()
    out = []
    i = 0
    while i + 11 < len(raw):
        out.append((parse_u32(raw, i), parse_u16(raw, i + 8)))
        i += 12
    return out


def save_recs(path, recs):
    path.write_text("".join(pack_rec(o, i).hex() for o, i in recs) + "\n")


def pin_off(pins, names, nm):
    idx = names.index(nm)
    for off, idn in pins:
        if idn == idx:
            return off
    raise SystemExit("missing pin " + nm)


def assemble():
    obj = Path("/tmp/dns-os-walk.o")
    blob = Path("/tmp/dns-os-walk.bin")
    subprocess.check_call(["as", "-o", str(obj), str(ASM)])
    subprocess.check_call(["objcopy", "-O", "binary", "-j", ".text", str(obj), str(blob)])
    text = bytearray(blob.read_bytes())
    relocs = []
    for line in subprocess.check_output(["readelf", "-rW", str(obj)], text=True).splitlines():
        parts = line.split()
        if len(parts) < 5 or not parts[0].startswith("0"):
            continue
        off = int(parts[0], 16)
        name = parts[4]
        relocs.append((off, name))
    syms = {}
    for line in subprocess.check_output(["readelf", "-sW", str(obj)], text=True).splitlines():
        parts = line.split()
        if len(parts) < 8:
            continue
        if parts[4] not in ("GLOBAL", "LOCAL", "WEAK"):
            continue
        if parts[6] == "UND":
            continue
        try:
            syms[parts[-1]] = int(parts[1], 16)
        except ValueError:
            continue
    return text, relocs, syms


SLURP = ROOT / "tools" / "dns-os-slurp.s"
MARKER = bytes([0x41, 0xBA, 0x22, 0x00, 0x00, 0x00])
READ = bytes.fromhex("488d7580ba78000000b8000000000f055a504889c7b8030000000f0558e9")
SCAN = bytes.fromhex("4189c0488d758031c9")
EDX_MASK_OLD = bytes.fromhex("89c181e1c000000081f9c0000000744285c9")
EDX_MASK_NEW = bytes.fromhex("89c281e2c000000081fac0000000744285d2")


def assemble_slurp():
    obj = Path("/tmp/dns-os-slurp.o")
    blob = Path("/tmp/dns-os-slurp.bin")
    subprocess.check_call(["as", "-o", str(obj), str(SLURP)])
    subprocess.check_call(["objcopy", "-O", "binary", "-j", ".text", str(obj), str(blob)])
    text = bytearray(blob.read_bytes())
    syms = {}
    for line in subprocess.check_output(["readelf", "-sW", str(obj)], text=True).splitlines():
        parts = line.split()
        if len(parts) < 8 or parts[6] == "UND":
            continue
        try:
            syms[parts[-1]] = int(parts[1], 16)
        except ValueError:
            continue
    holes = []
    i = 0
    while i + 5 <= len(text):
        if text[i] == 0xE9 and text[i + 1 : i + 5] == b"\x00\x00\x00\x00":
            holes.append(i)
            i += 5
            continue
        i += 1
    if len(holes) != 3:
        raise SystemExit("slurp jmp holes %s" % holes)
    return text, syms, holes


def link_jmp(buf, base, at, target):
    rel = (target - (base + at + 5)) & 0xFFFFFFFF
    buf[at + 1 : at + 5] = pack_u32(rel)


def widen(blob):
    blob = bytearray(blob)
    at = blob.find(EDX_MASK_OLD)
    if at >= 0:
        blob[at : at + len(EDX_MASK_NEW)] = EDX_MASK_NEW
    scan = blob.find(SCAN)
    if scan < 0:
        raise SystemExit("dns_scan head missing")
    sc_body = scan + 7
    if blob[sc_body:sc_body + 2] != b"\x31\xc9":
        raise SystemExit("scan body is not xor ecx at %x" % sc_body)
    if MARKER in blob:
        gate = bytes.fromhex("488b75f8e9")
        at = blob.find(gate)
        if at < 0:
            raise SystemExit("slurp scan jmp missing")
        link_jmp(blob, 0, at + 4, sc_body)
        return blob
    read_at = blob.find(READ)
    if read_at < 0:
        raise SystemExit("resolv read site missing")
    if blob.find(READ, read_at + 1) >= 0:
        raise SystemExit("resolv read site is not unique")
    tail = read_at + len(READ)
    if blob[tail + 4 : tail + 9] != b"\x90" * 5 or blob[tail + 9 : tail + 12] != b"\x5b\xc9\xc3":
        raise SystemExit("resolv tail shape %s" % blob[tail : tail + 12].hex())
    epi = tail + 9
    code, syms, holes = assemble_slurp()
    base = len(blob)
    slurp_at = base + syms["dns_slurp"]
    fini_at = base + syms["slurp_fini"]
    link_jmp(code, base, holes[0], sc_body)
    link_jmp(code, base, holes[1], epi)
    link_jmp(code, base, holes[2], epi)
    span = (tail + 9) - read_at
    jmp = bytearray(b"\xe9" + pack_u32((slurp_at - (read_at + 5)) & 0xFFFFFFFF))
    jmp += b"\x90" * (span - 5)
    blob[read_at : read_at + span] = jmp
    end = scan + 0x200
    n = 0
    i = scan
    while i + 5 <= end:
        if blob[i] == 0xE9:
            rel = int.from_bytes(blob[i + 1 : i + 5], "little", signed=True)
            if i + 5 + rel == epi:
                link_jmp(blob, 0, i, fini_at)
                n += 1
                i += 5
                continue
        i += 1
    if n != 2:
        raise SystemExit("scanner epi jumps %d" % n)
    blob += code
    if MARKER not in blob:
        raise SystemExit("slurp marker missing after append")
    return blob


def write_blob(blob):
    text = blob.hex() + "\n"
    for folder in (SRC, DATA):
        (folder / "rt-net-r4-blob.txt").write_text(text)


def main():
    text_src = (SRC / "rt-net.vire").read_text()
    names = names_r4(text_src)
    extra = ["dns_parse_ip", "dns_init", "dns_take", "msg_nx"]
    for nm in extra:
        if nm not in names:
            names.append(nm)
    blob = bytearray(bytes.fromhex((SRC / "rt-net-r4-blob.txt").read_text().strip()))
    if blob[10590:10592] == b"\x0f\x31":
        grown = widen(blob)
        if grown != blob:
            write_blob(grown)
            print("widened", len(blob), "->", len(grown))
        else:
            print("already patched")
        return
    if len(blob) != 20459:
        raise SystemExit("blob length %d" % len(blob))
    pins = load_recs(SRC / "rt-net-r4-pins.txt")
    fixes = load_recs(SRC / "rt-net-r4-fixes.txt")
    old_names = names_r4(text_src)
    def old_pin(nm):
        return pin_off(pins, old_names, nm)

    dns_ns = old_pin("dns_ns")
    dns_skip = old_pin("dns_skip")
    dns_fmta = old_pin("dns_fmta")
    dns_r_fail = old_pin("dns_r_fail")
    dns_r_id = old_pin("dns_r_id")
    rt_resolve = old_pin("rt_resolve")
    dns_ns_win = old_pin("dns_ns_win")
    id_site = dns_r_id - 6
    ok_site = rt_resolve + 200
    epi = dns_ns_win - 3
    bind_back = 0x2626
    if blob[epi:epi + 3] != b"\x5b\xc9\xc3":
        raise SystemExit("epilogue mismatch at %x" % epi)
    if blob[id_site:id_site + 6] != b"\x31\xc0\x90\x90\x90\x90":
        raise SystemExit("id site mismatch %s" % blob[id_site:id_site + 6].hex())
    if blob[0x28F8:0x28F8 + 10] != bytes([0xB8, 0x7F, 0, 0, 1, 0xBA, 0x35, 0, 0, 0]):
        raise SystemExit("resolv tail mismatch")
    if blob[0x28DF:0x28E4] != b"\xba\x40\x00\x00\x00":
        raise SystemExit("resolv read size mismatch")
    if blob[0x2773:0x2778] != b"\xba\x40\x00\x00\x00":
        raise SystemExit("fixture read size moved")
    if blob[0x261E:0x2626] != b"\x48\x8b\x4d\xd0\x48\x8d\x55\xb0":
        raise SystemExit("bind setup mismatch")
    if blob[10709] != 0xE8:
        raise SystemExit("parse call is not e8")
    win_old = bytes.fromhex("b87f000001ba350000005bc9c3")
    win_new = bytes.fromhex("31c031d29090909090905bc9c3")
    if blob[dns_ns_win : dns_ns_win + len(win_old)] != win_old:
        raise SystemExit("dns_ns_win is not the loopback epilogue")
    blob[dns_ns_win : dns_ns_win + len(win_new)] = win_new

    code, relocs, syms = assemble()
    base = len(blob)
    abs_sym = {
        "blob_ns": dns_ns,
        "blob_skip": dns_skip,
        "blob_fmta": dns_fmta,
        "blob_fail": dns_r_fail,
        "blob_bind": bind_back,
        "blob_id": id_site,
        "blob_ok": ok_site,
        "blob_epi": epi,
    }
    fix_names = {"rt_alloc", "rt_push", "rt_fail", "msg_nx"}
    for off, sym in relocs:
        if sym in abs_sym:
            target = abs_sym[sym]
            disp_at = base + off
            rel = (target - (disp_at + 4)) & 0xFFFFFFFF
            code[off : off + 4] = pack_u32(rel)
        elif sym in fix_names:
            if code[off : off + 4] != b"\x00\x00\x00\x00":
                raise SystemExit("fix disp not zero for " + sym)
        else:
            raise SystemExit("unexpected reloc " + sym)

    blob[id_site : id_site + 6] = b"\x0f\x31\x90\x90\x90\x90"
    blob[0x28E0] = 0x78
    scan_at = base + syms["dns_scan"]
    rel = (scan_at - (0x28F8 + 5)) & 0xFFFFFFFF
    blob[0x28F8 : 0x28F8 + 10] = b"\xe9" + pack_u32(rel) + b"\x90" * 5
    bind_at = base + syms["dns_bindfix"]
    rel = (bind_at - (0x261E + 5)) & 0xFFFFFFFF
    blob[0x261E : 0x2626] = b"\xe9" + pack_u32(rel) + b"\x90" * 3
    blob[10709] = 0xE9

    body = blob[rt_resolve:ok_site]
    a_at = body.find(b"\x41\xb8\x01\x00\x00\x00")
    b_at = body.find(b"\x41\xb9\x01\x00\x00\x00")
    if a_at < 0 or b_at < 0:
        raise SystemExit("qtype immediates missing")
    blob[rt_resolve + a_at : rt_resolve + a_at + 6] = b"\x44\x8b\x45\xa0\x90\x90"
    blob[rt_resolve + b_at : rt_resolve + b_at + 6] = b"\x44\x8b\x4d\xa0\x90\x90"

    timeout_at = base + syms["dns_timeout"]
    jle_disp = 10682
    rel = (timeout_at - (jle_disp + 4)) & 0xFFFFFFFF
    blob[jle_disp : jle_disp + 4] = pack_u32(rel)

    dns_ns_id = old_names.index("dns_ns")
    dns_parse_id = old_names.index("dns_parse")
    init_id = names.index("dns_init")
    take_id = names.index("dns_take")
    new_fixes = []
    saw_ns = saw_parse = dropped = 0
    for off, idn in fixes:
        if off == jle_disp and idn == old_names.index("dns_r_fail"):
            dropped += 1
            continue
        if off == 10580 and idn == dns_ns_id:
            idn = init_id
            saw_ns += 1
        elif off == 10710 and idn == dns_parse_id:
            idn = take_id
            saw_parse += 1
        new_fixes.append((off, idn))
    if saw_ns != 1 or saw_parse != 1 or dropped != 1:
        raise SystemExit("fix retarget ns=%d parse=%d drop=%d" % (saw_ns, saw_parse, dropped))
    for off, sym in relocs:
        if sym in fix_names:
            new_fixes.append((base + off, names.index(sym)))

    blob += code
    blob = widen(blob)
    new_pins = list(pins)
    new_pins.append((base + syms["parse_ip"], names.index("dns_parse_ip")))
    new_pins.append((base + syms["dns_init"], init_id))
    new_pins.append((base + syms["dns_take"], take_id))

    needle = bytes([0xC6, 0x45, 0xB4, 0x7F, 0xC6, 0x45, 0xB5, 0, 0xC6, 0x45, 0xB6, 0, 0xC6, 0x45, 0xB7, 1])
    if needle not in blob:
        raise SystemExit("loopback bind bytes dropped")
    banned = bytes([0xC6, 0x45, 0xB4, 0, 0xC6, 0x45, 0xB5, 0, 0xC6, 0x45, 0xB6, 0, 0xC6, 0x45, 0xB7, 0])
    if banned in blob:
        raise SystemExit("INADDR_ANY bind sequence appeared")

    r4 = text_src.find("define netNamesR4")
    if "dns_parse_ip" not in names_r4(text_src):
        marker = '"cl_blockgate"]'
        at = text_src.find(marker, r4)
        if at < 0:
            raise SystemExit("netNamesR4 tail missing")
        repl = '"cl_blockgate", "dns_parse_ip", "dns_init", "dns_take", "msg_nx"]'
        text_src = text_src[:at] + repl + text_src[at + len(marker) :]
        (SRC / "rt-net.vire").write_text(text_src)

    write_blob(blob)
    for folder in (SRC, DATA):
        save_recs(folder / "rt-net-r4-pins.txt", new_pins)
        save_recs(folder / "rt-net-r4-fixes.txt", new_fixes)
    print("appended", len(code), "blob", len(blob), "fixes", len(new_fixes), "pins", len(new_pins))
    print("dns_scan", scan_at, "dns_take", base + syms["dns_take"], "dns_init", base + syms["dns_init"])


if __name__ == "__main__":
    main()
