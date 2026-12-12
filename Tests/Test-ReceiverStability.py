"""Measure local AirPlay listener availability on an explicitly selected host address."""
import argparse
import socket
import time


def probe(address, port):
    with socket.create_connection((address, port), timeout=4) as client:
        client.sendall(b"OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n")
        return client.makefile("rb").readline(512).rstrip() == b"RTSP/1.0 200 OK"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("address")
    parser.add_argument("--port", type=int, default=7000)
    parser.add_argument("--minutes", type=float, default=15)
    args=parser.parse_args()
    if args.minutes <= 0:
        parser.error("minutes must be positive")
    start=time.monotonic()
    end=start + args.minutes*60
    passed=total=0
    while True:
        total+=1
        try:
            ok=probe(args.address,args.port)
        except OSError as error:
            print(type(error).__name__,flush=True)
            ok=False
        passed+=int(ok)
        print(f"{time.monotonic()-start:.1f}s RTSP {'OK' if ok else 'failed'} ({passed}/{total})",flush=True)
        if time.monotonic()>=end:
            break
        time.sleep(min(30,end-time.monotonic()))
    raise SystemExit(0 if passed==total else 1)
