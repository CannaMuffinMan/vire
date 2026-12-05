#!/usr/bin/env python3
"""Report PE/ELF file, section, and padding sizes. Reviewers rerun this."""
from __future__ import annotations

import argparse
import struct
import sys
from pathlib import Path


def load_hex_or_bin(path: Path) -> bytes:
    raw = path.read_bytes()
    if path.suffix == ".hex":
        text = raw.decode("ascii").strip()
        if len(text) >= 8 and all(c in "0123456789abcdefABCDEF" for c in text[:8]):
            return bytes.fromhex(text)
    return raw


def pe_report(buf: bytes) -> dict:
    if buf[:2] != b"MZ":
        raise SystemExit("not a PE")
    e_lfanew = struct.unpack_from("<I", buf, 60)[0]
    if buf[e_lfanew : e_lfanew + 4] != b"PE\0\0":
        raise SystemExit("bad PE signature")
    coff = e_lfanew + 4
    nsec = struct.unpack_from("<H", buf, coff + 2)[0]
    opt = coff + 20
    magic = struct.unpack_from("<H", buf, opt)[0]
    if magic != 0x20B:
        raise SystemExit("not PE32+")
    size_of_code = struct.unpack_from("<I", buf, opt + 4)[0]
    size_of_init = struct.unpack_from("<I", buf, opt + 8)[0]
    entry = struct.unpack_from("<I", buf, opt + 16)[0]
    image_base = struct.unpack_from("<Q", buf, opt + 24)[0]
    sect_align = struct.unpack_from("<I", buf, opt + 32)[0]
    file_align = struct.unpack_from("<I", buf, opt + 36)[0]
    size_of_image = struct.unpack_from("<I", buf, opt + 56)[0]
    size_of_headers = struct.unpack_from("<I", buf, opt + 60)[0]
    # optional header size at coff+16
    opt_size = struct.unpack_from("<H", buf, coff + 16)[0]
    sec_off = opt + opt_size
    sections = []
    zero_tail = 0
    for i in range(nsec):
        off = sec_off + i * 40
        name = buf[off : off + 8].split(b"\0", 1)[0].decode("ascii")
        vsize, va, rsize, rptr = struct.unpack_from("<IIII", buf, off + 8)
        raw = buf[rptr : rptr + rsize]
        tail = 0
        while tail < len(raw) and raw[-(tail + 1)] == 0:
            tail += 1
        zero_tail += tail
        sections.append(
            {
                "name": name,
                "vsize": vsize,
                "va": va,
                "rsize": rsize,
                "rptr": rptr,
                "zero_tail": tail,
            }
        )
    return {
        "kind": "pe",
        "file": len(buf),
        "size_of_image": size_of_image,
        "size_of_headers": size_of_headers,
        "size_of_code": size_of_code,
        "size_of_init": size_of_init,
        "entry_rva": entry,
        "image_base": image_base,
        "section_align": sect_align,
        "file_align": file_align,
        "zero_tail_sum": zero_tail,
        "sections": sections,
    }


def elf_report(buf: bytes) -> dict:
    if buf[:4] != b"\x7fELF":
        raise SystemExit("not an ELF")
    (e_type, e_machine, e_version, e_entry, e_phoff, e_shoff, e_flags, e_ehsize, e_phentsize, e_phnum, e_shentsize, e_shnum, e_shstrndx) = struct.unpack_from(
        "<HHIQQQIHHHHHH", buf, 16
    )
    phdrs = []
    file_span = 0
    for i in range(e_phnum):
        off = e_phoff + i * e_phentsize
        p_type, p_flags, p_offset, p_vaddr, p_paddr, p_filesz, p_memsz, p_align = struct.unpack_from("<IIQQQQQQ", buf, off)
        raw = buf[p_offset : p_offset + p_filesz]
        tail = 0
        while tail < len(raw) and raw[-(tail + 1)] == 0:
            tail += 1
        end = p_offset + p_filesz
        if end > file_span:
            file_span = end
        phdrs.append(
            {
                "type": p_type,
                "flags": p_flags,
                "offset": p_offset,
                "vaddr": p_vaddr,
                "filesz": p_filesz,
                "memsz": p_memsz,
                "align": p_align,
                "zero_tail": tail,
            }
        )
    return {
        "kind": "elf",
        "file": len(buf),
        "entry": e_entry,
        "phnum": e_phnum,
        "file_span": file_span,
        "phdrs": phdrs,
        "zero_tail_sum": sum(p["zero_tail"] for p in phdrs),
    }


def print_pe(r: dict) -> None:
    print(f"kind pe file_bytes {r['file']}")
    print(f"size_of_image {r['size_of_image']} size_of_headers {r['size_of_headers']}")
    print(f"size_of_code {r['size_of_code']} size_of_init {r['size_of_init']}")
    print(f"file_align {r['file_align']} section_align {r['section_align']}")
    print(f"zero_tail_sum {r['zero_tail_sum']}")
    for s in r["sections"]:
        print(
            f"section {s['name']} vsize {s['vsize']} rsize {s['rsize']} rptr {s['rptr']} va {s['va']} zero_tail {s['zero_tail']}"
        )


def print_elf(r: dict) -> None:
    print(f"kind elf file_bytes {r['file']}")
    print(f"entry {r['entry']} phnum {r['phnum']} file_span {r['file_span']}")
    print(f"zero_tail_sum {r['zero_tail_sum']}")
    for p in r["phdrs"]:
        print(
            f"phdr type {p['type']} flags {p['flags']} off {p['offset']} vaddr {p['vaddr']} filesz {p['filesz']} memsz {p['memsz']} align {p['align']} zero_tail {p['zero_tail']}"
        )


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("path")
    args = ap.parse_args()
    path = Path(args.path)
    buf = load_hex_or_bin(path)
    if buf[:2] == b"MZ":
        print_pe(pe_report(buf))
    elif buf[:4] == b"\x7fELF":
        print_elf(elf_report(buf))
    else:
        print(f"kind unknown file_bytes {len(buf)} magic {buf[:4]!r}", file=sys.stderr)
        return 1
    print("ok")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
