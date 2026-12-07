#!/usr/bin/env python3
"""Assemble src/rt-more-emit.vire emitMore into packed blob/pins/fixes."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src" / "rt-more-emit.vire"


def u32(n):
    n = int(n) & 0xFFFFFFFF
    return bytes((n & 255, (n >> 8) & 255, (n >> 16) & 255, (n >> 24) & 255))


class Asm:
    def __init__(self):
        self.image = bytearray()
        self.fixes = []
        self.labels = {}

    def emit_bytes(self, bs):
        self.image.extend(bs)

    def emit_u8(self, n):
        self.image.append(int(n) & 255)

    def emit_u32(self, n):
        self.image.extend(u32(n))

    def emit_rel(self, name, extra=0):
        self.fixes.append((len(self.image), name, int(extra) & 0xFFFF))
        self.image.extend(b"\x00\x00\x00\x00")

    def pin(self, name):
        self.labels[name] = len(self.image)

    def emit_pro(self):
        self.emit_bytes(bytes([85, 72, 137, 229, 72, 129, 236, 128, 0, 0, 0]))

    def emit_epi(self):
        self.emit_bytes(bytes([201, 195]))

    def emit_call_to(self, name):
        self.emit_bytes(bytes([232]))
        self.emit_rel(name)

    def emit_jmp_to(self, name):
        self.emit_bytes(bytes([233]))
        self.emit_rel(name)

    def emit_fail(self, name):
        self.emit_bytes(bytes([72, 141, 13]))
        self.emit_rel(name)
        self.emit_call_to("rt_fail")

    def emit_pop2(self):
        self.emit_bytes(
            bytes(
                [
                    73,
                    131,
                    237,
                    16,
                    77,
                    139,
                    69,
                    0,
                    77,
                    139,
                    77,
                    8,
                    73,
                    131,
                    237,
                    16,
                    73,
                    139,
                    69,
                    0,
                    73,
                    139,
                    85,
                    8,
                ]
            )
        )

    def emit_pop1(self):
        self.emit_bytes(bytes([73, 131, 237, 16, 73, 139, 69, 0, 73, 139, 85, 8]))

    def emit_push_tag(self, tag):
        self.emit_bytes(bytes([73, 199, 69, 0]))
        self.emit_u32(tag)
        self.emit_bytes(bytes([73, 137, 85, 8, 73, 131, 197, 16]))

    def emit_stack_guard(self):
        self.emit_bytes(bytes([77, 141, 85, 16, 77, 141, 159]))
        self.emit_u32(327680)
        self.emit_bytes(bytes([77, 57, 218, 15, 131]))
        self.emit_rel("park_full")

    def emit_park_rcx(self):
        self.emit_stack_guard()
        self.emit_bytes(bytes([73, 199, 69, 0]))
        self.emit_u32(2)
        self.emit_bytes(bytes([73, 137, 77, 8, 73, 131, 197, 16]))

    def emit_unpark_rcx(self):
        self.emit_bytes(bytes([73, 131, 237, 16, 73, 139, 77, 8]))

    def emit_park_slot(self, disp):
        self.emit_bytes(bytes([72, 139, 77, int(disp) & 255]))
        self.emit_park_rcx()

    def emit_unpark_slot(self, disp):
        self.emit_unpark_rcx()
        self.emit_bytes(bytes([72, 137, 77, int(disp) & 255]))


def parse_funcs(text):
    funcs = {}
    cur = None
    body = []
    for line in text.splitlines():
        raw = line.strip()
        if raw.startswith("define "):
            if cur:
                funcs[cur] = body
            cur = raw.split()[1]
            body = []
            continue
        if raw == "end":
            if cur:
                funcs[cur] = body
                cur = None
                body = []
            continue
        if cur:
            if raw.startswith("~") or raw == "":
                continue
            body.append(raw)
    if cur:
        funcs[cur] = body
    return funcs


def assemble():
    if not SRC.exists():
        raise SystemExit("missing " + str(SRC))
    funcs = parse_funcs(SRC.read_text())
    a = Asm()

    def exec_fn(name):
        if name not in funcs:
            raise SystemExit("no function " + name)
        for stmt in funcs[name]:
            exec_stmt(stmt)

    def exec_stmt(stmt):
        if stmt == "return image":
            return
        if stmt.startswith("let image be "):
            stmt = stmt[len("let image be ") :]
        if stmt.startswith("emitList with image, ["):
            inner = stmt[stmt.index("[") + 1 : stmt.rindex("]")]
            nums = []
            for part in inner.split(","):
                part = part.strip()
                if not part:
                    continue
                nums.append(int(part) & 255)
            a.emit_bytes(bytes(nums))
            return
        if stmt.startswith("emitU32 with image, "):
            a.emit_u32(int(stmt.split(",", 1)[1].strip()))
            return
        if stmt.startswith("emitU8 with image, "):
            rest = stmt.split(",", 1)[1].strip()
            a.emit_u8(int(rest) if rest != "op" else 0)
            return
        if stmt.startswith("emitRel with image, fixes, "):
            name = stmt.split(",", 2)[2].strip().strip('"')
            a.emit_rel(name)
            return
        if stmt.startswith("pin with labels, "):
            name = stmt.split(",", 1)[1].split(",")[0].strip().strip('"')
            a.pin(name)
            return
        if stmt.startswith("emitLeaf with image"):
            a.emit_bytes(bytes([131, 72, 248, 1]))
            return
        if stmt.startswith("emitKindHdr with image"):
            a.emit_bytes(bytes([129, 72, 248, 0, 0, 0, 4]))
            return
        if stmt.startswith("emitKindPairs with image"):
            a.emit_bytes(bytes([129, 72, 248, 0, 0, 0, 8]))
            return
        if stmt.startswith("emitPro with image"):
            a.emit_pro()
            return
        if stmt.startswith("emitEpi with image"):
            a.emit_epi()
            return
        if stmt.startswith("emitCallTo with image, fixes, "):
            name = stmt.split(",", 2)[2].strip().strip('"')
            a.emit_call_to(name)
            return
        if stmt.startswith("emitJcc with image, fixes, "):
            rest = stmt.split(",", 2)[2].strip()
            op_s, name_s = rest.split(",", 1)
            a.emit_u8(15)
            a.emit_u8(int(op_s.strip()))
            a.emit_rel(name_s.strip().strip('"'))
            return
        if stmt.startswith("emitJmpTo with image, fixes, "):
            name = stmt.split(",", 2)[2].strip().strip('"')
            a.emit_jmp_to(name)
            return
        if stmt.startswith("emitFail with image, fixes, "):
            name = stmt.split(",", 2)[2].strip().strip('"')
            a.emit_fail(name)
            return
        if stmt.startswith("emitPop2 with image"):
            a.emit_pop2()
            return
        if stmt.startswith("emitPop1 with image"):
            a.emit_pop1()
            return
        if stmt.startswith("emitPushTag with image, "):
            a.emit_push_tag(int(stmt.split(",")[-1].strip()))
            return
        if stmt.startswith("emitParkSlot with image, fixes, "):
            a.emit_park_slot(int(stmt.split(",")[-1].strip()))
            return
        if stmt.startswith("emitUnparkSlot with image, "):
            a.emit_unpark_slot(int(stmt.split(",")[-1].strip()))
            return
        if stmt.startswith("emitParkRcx with image, fixes"):
            a.emit_park_rcx()
            return
        if stmt.startswith("emitUnparkRcx with image"):
            a.emit_unpark_rcx()
            return
        if stmt.startswith("emitUnparkRdx with image"):
            a.emit_bytes(bytes([73, 131, 237, 16, 73, 139, 85, 8]))
            return
        if stmt.startswith("emitStackGuard with image, fixes"):
            a.emit_stack_guard()
            return
        if stmt.startswith("emitSha with image"):
            exec_fn("emitSha")
            return
        if stmt.startswith("emitHmac with image"):
            exec_fn("emitHmac")
            return
        raise SystemExit("unhandled: " + stmt)

    exec_fn("emitMore")
    names = []
    for _, n, _ in a.fixes:
        if n not in names:
            names.append(n)
    for n in a.labels:
        if n not in names:
            names.append(n)
    idx = {n: i for i, n in enumerate(names)}
    pin_raw = b"".join(u32(off) + bytes((idx[n] & 255, (idx[n] >> 8) & 255)) for n, off in a.labels.items())
    extras = any(extra for _, _, extra in a.fixes)
    if extras:
        raise SystemExit("emitMore produced nonzero RIP tail extras")
    fix_raw = b"".join(
        u32(at) + bytes((idx[n] & 255, (idx[n] >> 8) & 255)) for at, n, extra in a.fixes
    )
    return bytes(a.image), pin_raw, fix_raw, names, a


def write_lf_ascii(path, text):
    path.write_bytes(text.encode("ascii"))


def write_packed(blob, pin_raw, fix_raw, names):
    blob_hex = blob.hex()
    for dest in (ROOT / "src", ROOT / "data" / "src"):
        dest.mkdir(parents=True, exist_ok=True)
        write_lf_ascii(dest / "rt-more-blob.txt", blob_hex)
        write_lf_ascii(dest / "rt-more-pins.txt", pin_raw.hex())
        write_lf_ascii(dest / "rt-more-fixes.txt", fix_raw.hex())
        write_lf_ascii(dest / "rt-more-names.txt", "\n".join(names) + "\n")


def check_packed():
    blob, pin_raw, fix_raw, names, a = assemble()
    want = {
        "rt-more-blob.txt": blob.hex(),
        "rt-more-pins.txt": pin_raw.hex(),
        "rt-more-fixes.txt": fix_raw.hex(),
        "rt-more-names.txt": "\n".join(names) + "\n",
    }
    bad = []
    for dest in (ROOT / "src", ROOT / "data" / "src"):
        for name, text in want.items():
            path = dest / name
            raw = path.read_bytes() if path.exists() else b""
            if b"\r" in raw or raw.startswith(b"\xef\xbb\xbf"):
                bad.append(str(path.relative_to(ROOT)))
                continue
            got = raw.decode("ascii") if raw else ""
            if got != text:
                bad.append(str(path.relative_to(ROOT)))
    if bad:
        raise SystemExit("blob!=pack(source): " + ", ".join(bad))
    print("blob==pack(source) ok", "blob_bytes", len(blob), "pins", len(a.labels), "fixes", len(a.fixes))


def run():
    blob, pin_raw, fix_raw, names, a = assemble()
    write_packed(blob, pin_raw, fix_raw, names)
    print("blob_bytes", len(blob), "pins", len(a.labels), "fixes", len(a.fixes), "names", len(names))


if __name__ == "__main__":
    import sys

    if len(sys.argv) > 1 and sys.argv[1] == "--check":
        check_packed()
    else:
        run()
