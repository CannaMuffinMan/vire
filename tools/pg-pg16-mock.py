#!/usr/bin/env python3
"""Loopback peers for malformed Postgres messages and a TLS auth downgrade."""
from __future__ import annotations

import json
import socket
import ssl
import struct
import sys
import threading
import time


def recvn(sock, n):
    buf = b""
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            raise ConnectionError("short")
        buf += chunk
    return buf


def read_startup(sock):
    hdr = recvn(sock, 4)
    ln = struct.unpack("!I", hdr)[0]
    if ln < 8 or ln > 1000000:
        raise ConnectionError("startup")
    recvn(sock, ln - 4)


def read_msg(sock):
    kind = recvn(sock, 1)
    ln = struct.unpack("!I", recvn(sock, 4))[0]
    if ln < 4 or ln > 1000000:
        raise ConnectionError("msg")
    body = recvn(sock, ln - 4)
    return kind, body


def trust_ready(sock):
    sock.sendall(b"R" + struct.pack("!I", 8) + struct.pack("!I", 0))
    sock.sendall(b"Z" + struct.pack("!I", 5) + b"I")


def serve_oversize(conn):
    try:
        read_startup(conn)
        trust_ready(conn)
        read_msg(conn)
        conn.sendall(b"D" + struct.pack("!I", 1000001))
        time.sleep(0.5)
    except Exception:
        pass
    finally:
        try:
            conn.close()
        except Exception:
            pass


def serve_trunc(conn):
    try:
        read_startup(conn)
        trust_ready(conn)
        read_msg(conn)
        conn.sendall(b"D" + struct.pack("!I", 20) + b"\x00\x01")
        conn.close()
    except Exception:
        pass


def sasl_plain_only():
    mech = b"SCRAM-SHA-256\x00\x00"
    payload = struct.pack("!I", 10) + mech
    return b"R" + struct.pack("!I", len(payload) + 4) + payload


def serve_downgrade(conn, ctx, flag_path):
    captured = b""
    try:
        recvn(conn, 8)
        conn.sendall(b"S")
        tls = ctx.wrap_socket(conn, server_side=True)
        read_startup(tls)
        tls.sendall(sasl_plain_only())
        tls.settimeout(3)
        try:
            captured = tls.recv(8192)
        except Exception:
            captured = b""
        try:
            tls.close()
        except Exception:
            pass
    except Exception:
        try:
            conn.close()
        except Exception:
            pass
    if b"n=" in captured or b"SCRAM-SHA-256\x00" in captured:
        with open(flag_path, "a", encoding="ascii") as fh:
            fh.write("client sent a SASL client-first\n")


def listen(handler, accepts):
    sock = socket.socket()
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    sock.bind(("127.0.0.1", 0))
    sock.listen(accepts)
    port = sock.getsockname()[1]

    def loop():
        for _ in range(accepts):
            try:
                sock.settimeout(120)
                conn, _ = sock.accept()
            except Exception:
                return
            handler(conn)
        try:
            sock.close()
        except Exception:
            pass

    threading.Thread(target=loop, daemon=True).start()
    return port


def main():
    if len(sys.argv) != 5:
        raise SystemExit("usage: pg-pg16-mock.py ports.json ca.pem cert.pem key.pem")
    ports_path, ca_pem, cert_pem, key_pem = sys.argv[1:]
    flag = ports_path + ".downgrade"
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx.minimum_version = ssl.TLSVersion.TLSv1_2
    ctx.load_cert_chain(cert_pem, key_pem)
    accepts = 2
    ports = {
        "over": listen(serve_oversize, accepts),
        "trunc": listen(serve_trunc, accepts),
        "down": listen(lambda c: serve_downgrade(c, ctx, flag), accepts),
        "ca": ca_pem,
    }
    with open(ports_path, "w", encoding="ascii") as fh:
        json.dump(ports, fh)
        fh.write("\n")
    time.sleep(180)


if __name__ == "__main__":
    main()
