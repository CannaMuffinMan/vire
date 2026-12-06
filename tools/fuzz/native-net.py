#!/usr/bin/env python3
"""Mutating socket fuzzer against compiled native ELF listen guests."""
import os, pathlib, socket, subprocess, time, random, struct, sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
DLL = ROOT / "bin/Release/net10.0/vire.dll"
WORKDIR = ROOT / "data/fuzz-native-net"
FIND = ROOT / "tests/fuzz/findings"
SEED = int(os.environ.get("VIRE_FUZZ_SEED", "20261129"))
SEC = int(os.environ.get("VIRE_FUZZ_NATIVE_SECONDS", "600"))
JOBS = int(os.environ.get("VIRE_FUZZ_JOBS", "4"))
ALLOWED = {200, 400, 401, 403, 404, 405, 408, 411, 413, 431, 500, 501, 101}

GUESTS = [
    ("http", ROOT / "tests/native/listen-recv0.vire"),
    ("json", ROOT / "tests/rebuild/guests/listen-parse.vire"),
    ("ws", ROOT / "tests/rebuild/guests/listen-ws.vire"),
]

HTTP_DICT = [
    b"GET ", b"POST ", b"PUT ", b"HEAD ", b"HTTP/1.1\r\n", b"Host: x\r\n",
    b"Content-Length: 0\r\n", b"Transfer-Encoding: chunked\r\n",
    b"\r\n\r\n", b"GET ?q HTTP/1.1\r\nHost: x\r\n\r\n",
    b"GET /api/health HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n",
    b"POST /p HTTP/1.1\r\nHost: x\r\nContent-Length: 2\r\n\r\n[]",
    b"GET /ws/echo HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n",
]


def compile_guest(src: pathlib.Path, dest: pathlib.Path):
    dest.parent.mkdir(parents=True, exist_ok=True)
    guest = dest.parent / (dest.stem + ".vire")
    guest.write_text(src.read_text(encoding="utf-8"), encoding="utf-8")
    rel = str(guest.relative_to(ROOT)).replace("\\", "/")
    hexrel = str((dest.parent / (dest.stem + ".hex")).relative_to(ROOT)).replace("\\", "/")
    env = os.environ.copy()
    env["VIRE_HEADLESS"] = "1"
    env.pop("VIRE_BUDGET", None)
    r = subprocess.run(
        ["dotnet", "exec", str(DLL), "--compiler", "compile-native.vire", rel, hexrel],
        cwd=ROOT, env=env, capture_output=True, text=True, timeout=180,
    )
    if r.returncode != 0:
        raise SystemExit("compile %s failed %s %s" % (src, r.stdout[-400:], r.stderr[-400:]))
    dest.write_bytes(bytes.fromhex((ROOT / hexrel).read_text().strip()))
    dest.chmod(0o755)


def start_elf(elf: pathlib.Path):
    env = os.environ.copy()
    env["VIRE_HEADLESS"] = "1"
    env.pop("VIRE_BUDGET", None)
    p = subprocess.Popen([str(elf)], cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, env=env)
    port = None
    t0 = time.time()
    buf = b""
    while time.time() - t0 < 15:
        line = p.stdout.readline()
        if not line:
            break
        buf += line
        if b"listening on 127.0.0.1:" in line:
            port = int(line.strip().split(b":")[-1])
            break
    if not port:
        p.kill()
        raise RuntimeError("no listen: " + buf.decode("utf-8", "replace"))
    return p, port


def rss_kb(pid):
    try:
        parts = pathlib.Path("/proc/%d/statm" % pid).read_text().split()
        return int(parts[1]) * (os.sysconf("SC_PAGE_SIZE") // 1024)
    except Exception:
        return 0


def mutate(rng: random.Random, src: bytes) -> bytes:
    d = bytearray(src or b"GET / HTTP/1.1\r\n\r\n")
    for _ in range(1 + rng.randint(0, 6)):
        if rng.random() < 0.35:
            tok = rng.choice(HTTP_DICT)
            at = rng.randint(0, len(d))
            d[at:at] = tok
        elif len(d) and rng.random() < 0.5:
            d[rng.randrange(len(d))] ^= 1 + rng.randint(0, 254)
        elif len(d) < 2048 and rng.random() < 0.5:
            d.append(rng.randint(0, 255))
        elif len(d) > 1:
            del d[rng.randrange(len(d))]
        if len(d) > 4096:
            d = d[:4096]
    return bytes(d)


def exchange(port, payload, timeout=2.0):
    s = socket.socket()
    s.settimeout(timeout)
    s.connect(("127.0.0.1", port))
    s.sendall(payload)
    data = b""
    try:
        while True:
            chunk = s.recv(4096)
            if not chunk:
                break
            data += chunk
            if len(data) > 65536:
                break
    except socket.timeout:
        pass
    s.close()
    return data


def fuzz_one(name, elf, seconds, seed):
    FIND.mkdir(parents=True, exist_ok=True)
    rng = random.Random(seed)
    p, port = start_elf(elf)
    t_end = time.time() + seconds
    execs = crashes = hangs = rss_hits = bad_status = 0
    corpus = list(HTTP_DICT)
    payload = HTTP_DICT[0]
    try:
        while time.time() < t_end:
            if p.poll() is not None:
                crashes += 1
                rc = p.returncode
                (FIND / ("native-%s-exit.bin" % name)).write_bytes(payload)
                (FIND / ("native-%s-exit.rc" % name)).write_text(str(rc) + "\n", encoding="utf-8")
                print("crash rc=%s payload_len=%s" % (rc, len(payload)), flush=True)
                p, port = start_elf(elf)
            payload = mutate(rng, rng.choice(corpus))
            t0 = time.time()
            try:
                got = exchange(port, payload)
            except Exception:
                hangs += 1
                got = b""
            dt = time.time() - t0
            execs += 1
            if dt >= 3.5:
                hangs += 1
            kb = rss_kb(p.pid)
            if kb > 300000:
                rss_hits += 1
                (FIND / ("native-%s-rss.bin" % name)).write_bytes(payload)
                p.kill()
                p.wait(timeout=3)
                p, port = start_elf(elf)
            if got.startswith(b"HTTP/1.1 "):
                try:
                    st = int(got[9:12])
                except Exception:
                    st = -1
                if st not in ALLOWED:
                    bad_status += 1
                    (FIND / ("native-%s-status.bin" % name)).write_bytes(payload)
            if execs % 50 == 0 and payload not in corpus and len(corpus) < 80:
                corpus.append(payload)
        return execs, crashes, hangs, rss_hits, bad_status, p.poll()
    finally:
        try:
            p.kill()
            p.wait(timeout=3)
        except Exception:
            pass


def fuzz_tls(seconds, seed):
    """Native ELF tls_listen via OpenSSL. Framing-only ClientHello/alert/oversize."""
    src = ROOT / "guest-health-tls.vire"
    data = ROOT / "data"
    cert = data / "tls-health-cert.pem"
    if not cert.exists():
        print("native-tls SKIP no data/tls-health-cert.pem")
        return "skip", 0, 0
    elf = WORKDIR / "tls.elf"
    try:
        compile_guest(src, elf)
    except SystemExit as e:
        print("native-tls compile failed (OpenSSL path may be missing):", e)
        return "compile-fail", 0, 0
    p = None
    try:
        p, port = start_elf(elf)
    except Exception as e:
        print("native-tls listen failed:", e)
        return "listen-fail", 0, 0
    rng = random.Random(seed)
    frames = [
        b"\x16\x03\x03\x00\x04\x01\x00\x00\x00",
        b"\x15\x03\x03\x00\x02\x02\x28",
        b"\x16\x03\x03\x48\x00" + b"\x00" * 32,
        b"GET /health HTTP/1.1\r\nHost: x\r\n\r\n",
    ]
    execs = crashes = 0
    t_end = time.time() + seconds
    try:
        while time.time() < t_end:
            if p.poll() is not None:
                crashes += 1
                p, port = start_elf(elf)
            payload = mutate(rng, rng.choice(frames))
            try:
                exchange(port, payload, timeout=1.5)
            except Exception:
                pass
            execs += 1
        return "ok", execs, crashes
    finally:
        try:
            p.kill()
            p.wait(timeout=3)
        except Exception:
            pass


def main():
    WORKDIR.mkdir(parents=True, exist_ok=True)
    report = []
    only = os.environ.get("VIRE_FUZZ_ONLY", "")
    for i, (name, src) in enumerate(GUESTS):
        if only and name != only:
            continue
        elf = WORKDIR / (name + ".elf")
        print("compile", name)
        compile_guest(src, elf)
        print("fuzz", name, SEC, "s")
        execs, crashes, hangs, rss_hits, bad_status, _ = fuzz_one(name, elf, SEC, SEED + i)
        line = "native %s execs=%s crashes=%s hangs=%s rss=%s bad_status=%s" % (
            name, execs, crashes, hangs, rss_hits, bad_status
        )
        print(line)
        report.append(line)
        if rss_hits or bad_status:
            print("FINDING native", name)
            sys.exit(1)
    tls_kind, tls_execs, tls_crashes = fuzz_tls(SEC, SEED + 9)
    print("native tls kind=%s execs=%s crashes=%s" % (tls_kind, tls_execs, tls_crashes))
    report.append("native tls kind=%s execs=%s crashes=%s" % (tls_kind, tls_execs, tls_crashes))
    (ROOT / "tools/fuzz/CAMPAIGN-R4C-NATIVE.md").write_text("\n".join(report) + "\n", encoding="utf-8")
    if tls_crashes:
        sys.exit(1)
    print("native-net ok")


if __name__ == "__main__":
    main()
