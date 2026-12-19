#!/usr/bin/env python3
"""RFC 6455 checks for a loopback ws or wss peer.

server: Vire is the server. Cover echo, continuation, ping/pong, close,
unmasked client frames, 65537-byte payloads, and a 64-bit length whose
high bit is set (must close without reading the body).

client: this process is a small echo server. Modes are echo, masked
(server sends a masked frame), and huge (64-bit length, no body).
"""
import base64
import hashlib
import json
import os
import socket
import ssl
import struct
import sys
import time

GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
CAP = 65536


def fail(msg):
    print("FAIL", msg)
    raise SystemExit(1)


class Conn:
    def __init__(self, sock):
        self.s = sock
        self.buf = b""

    def send(self, data):
        self.s.sendall(data)

    def recv_exact(self, n, limit=None):
        if limit is not None and n > limit:
            fail("refusing to read %s bytes" % n)
        while len(self.buf) < n:
            chunk = self.s.recv(min(65536, n - len(self.buf)))
            if not chunk:
                fail("eof need %s have %s" % (n, len(self.buf)))
            self.buf += chunk
        out = self.buf[:n]
        self.buf = self.buf[n:]
        return out

    def recv_some(self, timeout):
        self.s.settimeout(timeout)
        try:
            chunk = self.s.recv(65536)
        except socket.timeout:
            return b""
        self.buf += chunk
        out = self.buf
        self.buf = b""
        return out


def mask_payload(payload, mask):
    return bytes(payload[i] ^ mask[i % 4] for i in range(len(payload)))


def frame(opcode, payload, fin=True, mask=True, length=None):
    b0 = (0x80 if fin else 0) | opcode
    n = len(payload) if length is None else length
    maskbit = 0x80 if mask else 0
    if n < 126 and length is None:
        hdr = bytes([b0, maskbit | n])
    elif n < 65536 and length is None:
        hdr = bytes([b0, maskbit | 126]) + struct.pack("!H", n)
    else:
        hdr = bytes([b0, maskbit | 127]) + struct.pack("!Q", n)
    if mask:
        m = b"\x37\xfa\x21\x3d"
        hdr += m
        if length is None:
            payload = mask_payload(payload, m)
    if length is not None:
        return hdr
    return hdr + payload


def handshake(conn, tls):
    key = base64.b64encode(b"0123456789abcdef").decode("ascii")
    host = "localhost" if tls else "127.0.0.1"
    req = (
        "GET / HTTP/1.1\r\nHost: %s\r\nUpgrade: websocket\r\n"
        "Connection: Upgrade\r\nSec-WebSocket-Key: %s\r\n"
        "Sec-WebSocket-Version: 13\r\n\r\n" % (host, key)
    )
    conn.send(req.encode("ascii"))
    data = b""
    while b"\r\n\r\n" not in data:
        data += conn.recv_exact(1)
        if len(data) > 8192:
            fail("handshake too long")
    if b"101" not in data.split(b"\r\n\r\n", 1)[0]:
        fail("no 101 %r" % data[:200])
    accept = base64.b64encode(hashlib.sha1((key + GUID).encode("ascii")).digest())
    if accept not in data:
        fail("bad accept")
    return data.split(b"\r\n\r\n", 1)[1]


def read_frame(conn, expect_masked=False):
    b0, b1 = conn.recv_exact(2)
    if b0 & 0x70:
        fail("rsv set")
    masked = (b1 & 0x80) != 0
    if masked != expect_masked:
        fail("mask bit %s" % masked)
    ln = b1 & 0x7F
    if ln < 126:
        n = ln
    elif ln == 126:
        n = struct.unpack("!H", conn.recv_exact(2))[0]
        if n < 126:
            fail("non-minimal 16")
    else:
        raw = conn.recv_exact(8)
        if raw[0] & 0x80:
            fail("length high bit")
        n = struct.unpack("!Q", raw)[0]
        if n > CAP:
            fail("peer accepted oversize %s" % n)
    if n > CAP:
        fail("oversize %s" % n)
    mask = conn.recv_exact(4) if masked else b""
    payload = conn.recv_exact(n)
    if masked:
        payload = mask_payload(payload, mask)
    return b0 & 0x0F, bool(b0 & 0x80), payload


def expect_close(conn):
    data = b""
    conn.s.settimeout(2)
    deadline = time.time() + 2
    while time.time() < deadline and b"\x88" not in data:
        try:
            chunk = conn.s.recv(256)
        except socket.timeout:
            break
        if not chunk:
            break
        data += chunk
    if not data or data[0] != 0x88:
        fail("expected close got %r" % data[:16])
    return data


def open_conn(port, tls, ca):
    raw = socket.create_connection(("127.0.0.1", port), 5)
    raw.settimeout(3)
    if not tls:
        return Conn(raw)
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    ctx.minimum_version = ssl.TLSVersion.TLSv1_2
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_REQUIRED
    ctx.load_verify_locations(ca)
    sock = ctx.wrap_socket(raw, server_hostname="localhost")
    sock.settimeout(3)
    return Conn(sock)


def server_suite(port, tls, ca):
    c = open_conn(port, tls, ca)
    rest = handshake(c, tls)
    c.buf = rest
    c.send(frame(1, b"hello-ws"))
    op, fin, pay = read_frame(c)
    if not fin or op != 1 or pay != b"hello-ws":
        fail("echo %s %s %r" % (op, fin, pay))
    print("echo ok")
    c.send(frame(1, b"hel", fin=False))
    c.send(frame(0, b"lo", fin=True))
    op, fin, pay = read_frame(c)
    if pay != b"hello":
        fail("frag %r" % pay)
    print("frag ok")
    one = frame(1, b"ab")
    for i in range(len(one)):
        c.send(one[i : i + 1])
    op, fin, pay = read_frame(c)
    if pay != b"ab":
        fail("split %r" % pay)
    print("split ok")
    c.send(frame(9, b"z"))
    op, fin, pay = read_frame(c)
    if op != 10 or pay != b"z":
        fail("pong %s %r" % (op, pay))
    print("pong ok")
    c.send(frame(8, b""))
    expect_close(c)
    print("close ok")
    c.s.close()

    c = open_conn(port, tls, ca)
    handshake(c, tls)
    c.send(frame(1, b"no", mask=False))
    expect_close(c)
    print("unmasked rejected")
    c.s.close()

    c = open_conn(port, tls, ca)
    handshake(c, tls)
    c.send(frame(1, b"a" * (CAP + 1)))
    expect_close(c)
    print("oversize rejected")
    c.s.close()

    c = open_conn(port, tls, ca)
    handshake(c, tls)
    c.send(frame(1, b"A" * 40000, fin=False))
    c.send(frame(0, b"B" * 40000, fin=True))
    expect_close(c)
    print("frag cap rejected")
    c.s.close()

    c = open_conn(port, tls, ca)
    handshake(c, tls)
    c.send(frame(1, b"", length=(1 << 63) | 1))
    expect_close(c)
    print("huge length rejected")
    c.s.close()

    c = open_conn(port, tls, ca)
    handshake(c, tls)
    c.send(frame(1, b"still"))
    op, fin, pay = read_frame(c)
    if pay != b"still":
        fail("alive %r" % pay)
    print("alive ok")
    c.s.close()
    c = open_conn(port, tls, ca)
    handshake(c, tls)
    c.send(frame(1, b"again"))
    op, fin, pay = read_frame(c)
    if pay != b"again":
        fail("reaccept %r" % pay)
    print("reaccept ok")
    c.s.close()
    print("server_suite_ok", "wss" if tls else "ws")


def accept_handshake(conn):
    data = b""
    while b"\r\n\r\n" not in data:
        chunk = conn.s.recv(1024)
        if not chunk:
            fail("client handshake eof")
        data += chunk
        if len(data) > 8192:
            fail("client handshake long")
    head, rest = data.split(b"\r\n\r\n", 1)
    lines = head.decode("latin1").split("\r\n")
    key = ""
    for line in lines[1:]:
        if line.lower().startswith("sec-websocket-key:"):
            key = line.split(":", 1)[1].strip()
    accept = base64.b64encode(hashlib.sha1((key + GUID).encode("ascii")).digest())
    conn.send(
        b"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\n"
        b"Connection: Upgrade\r\nSec-WebSocket-Accept: " + accept + b"\r\n\r\n"
    )
    conn.buf = rest


def echo_loop(conn):
    acc = b""
    acc_op = None
    while True:
        b0, b1 = conn.recv_exact(2)
        masked = (b1 & 0x80) != 0
        ln = b1 & 0x7F
        if ln == 127:
            raw = conn.recv_exact(8)
            n = struct.unpack("!Q", raw)[0]
            if n > CAP or (raw[0] & 0x80):
                return
        elif ln == 126:
            n = struct.unpack("!H", conn.recv_exact(2))[0]
        else:
            n = ln
        if n > CAP:
            return
        mask = conn.recv_exact(4) if masked else b"\x00\x00\x00\x00"
        payload = mask_payload(conn.recv_exact(n), mask) if masked else conn.recv_exact(n)
        op = b0 & 0x0F
        fin = bool(b0 & 0x80)
        if op == 8:
            conn.send(frame(8, payload[:2], mask=False))
            return
        if op == 9:
            conn.send(frame(10, payload, mask=False))
            continue
        if op == 10:
            continue
        if op in (1, 2):
            acc = payload
            acc_op = op
        elif op == 0:
            acc += payload
        else:
            conn.send(frame(8, b"\x03\xea", mask=False))
            return
        if fin and acc_op is not None:
            conn.send(frame(acc_op, acc, mask=False))
            acc = b""
            acc_op = None


def serve(mode, tls, cert, key, portfile):
    raw = socket.socket()
    raw.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    raw.bind(("127.0.0.1", 0))
    raw.listen(8)
    if tls:
        ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        ctx.minimum_version = ssl.TLSVersion.TLSv1_2
        ctx.load_cert_chain(cert, key)
        def wrap(sock):
            return ctx.wrap_socket(sock, server_side=True)
    else:
        def wrap(sock):
            return sock
    with open(portfile, "w") as f:
        f.write(str(raw.getsockname()[1]))
    while True:
        client, _ = raw.accept()
        client.settimeout(5)
        try:
            sock = wrap(client)
            conn = Conn(sock)
            accept_handshake(conn)
            if mode == "echo":
                echo_loop(conn)
            elif mode == "masked":
                conn.send(frame(1, b"nope", mask=True))
                time.sleep(0.5)
            elif mode == "huge":
                conn.send(frame(1, b"", length=(1 << 63) | 9, mask=False))
                time.sleep(0.5)
            else:
                fail("bad mode " + mode)
        except SystemExit:
            raise
        except Exception:
            pass
        try:
            client.close()
        except Exception:
            pass


def main():
    cmd = sys.argv[1]
    if cmd == "server-suite":
        port = int(sys.argv[2])
        tls = sys.argv[3] == "1"
        ca = sys.argv[4] if tls else ""
        server_suite(port, tls, ca)
        return
    if cmd == "serve":
        serve(sys.argv[2], sys.argv[3] == "1", sys.argv[4], sys.argv[5], sys.argv[6])
        return
    if cmd == "log-check":
        line = sys.argv[2]
        token = sys.argv[3]
        if "\n" in line or "\r" in line:
            fail("log record not one line")
        if token in line:
            fail("token leaked")
        for ch in line:
            if ord(ch) < 32:
                fail("raw control %s" % ord(ch))
        obj = json.loads(line)
        for key in ("ts", "level", "msg", "fields"):
            if key not in obj:
                fail("missing " + key)
        if not isinstance(obj["ts"], str) or len(obj["ts"]) < 20 or not obj["ts"].endswith("Z"):
            fail("ts %r" % obj["ts"])
        if obj["ts"][4] != "-" or obj["ts"][10] != "T":
            fail("ts shape %r" % obj["ts"])
        if obj["level"] != "info":
            fail("level")
        if obj["msg"] != "probe token=***\n\x01end":
            fail("msg %r" % obj["msg"])
        if obj["fields"]["note"] != "k=***":
            fail("field %r" % obj["fields"])
        if obj["fields"].get("a\rb") != "line\ntwo":
            fail("field key %r" % obj["fields"])
        if obj["fields"].get("p***") != "z":
            fail("field name %r" % obj["fields"])
        if obj["fields"].get("session_token") != "***":
            fail("secret field %r" % obj["fields"])
        if "visible-secret" in line:
            fail("secret field leaked")
        print("log_json_ok")
        return
    fail("usage")


if __name__ == "__main__":
    main()
