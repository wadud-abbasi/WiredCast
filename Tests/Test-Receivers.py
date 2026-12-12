"""Check the live Windows receivers. Run while the iPad screen is awake."""
import argparse
import json
import os
from pathlib import Path
import re
import socket
import subprocess
import sys
import time


def ps(command):
    return subprocess.check_output(["powershell.exe", "-NoProfile", "-Command", command], text=True).strip()


def records(*args):
    try:
        return subprocess.run(["dns-sd", *args], capture_output=True, timeout=3).stdout.decode(errors="replace")
    except subprocess.TimeoutExpired as exc:
        return (exc.stdout or b"").decode(errors="replace")


def check_airplay(receiver, interface):
    query = ("Get-NetIPAddress -AddressFamily IPv4 | Where-Object {"
             "$_.AddressState -eq 'Preferred' -and $_.IPAddress -ne '127.0.0.1'} "
            "| Select-Object InterfaceIndex,InterfaceAlias,IPAddress | ConvertTo-Json -Compress")
    data = ps(query)
    adapters = json.loads(data or "[]")
    if isinstance(adapters, dict):
        adapters = [adapters]
    browse = records("-B", "_airplay._tcp", "local.")
    ports = set(ps("Get-Process uxplay -ErrorAction SilentlyContinue | ForEach-Object {"
                   "(Get-NetTCPConnection -OwningProcess $_.Id -State Listen).LocalPort}").split())
    passed = set()
    for name in set(re.findall(r"_airplay\._tcp\.\s+(.+)", browse)):
        if name.strip() != receiver:
            continue
        info = records("-L", name.strip(), "_airplay._tcp", "local.")
        for port, index in re.findall(r"can be reached at [^\s]+:(\d+) \(interface (\d+)\)", info):
            if port not in ports:
                continue
            for adapter in adapters:
                if adapter["InterfaceIndex"] != int(index) or (interface and adapter["InterfaceAlias"] != interface):
                    continue
                try:
                    with socket.create_connection((adapter["IPAddress"], int(port)), timeout=3) as connection:
                        connection.sendall(b"OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n")
                        status = connection.recv(1024).split(b"\r\n")[0]
                except OSError as error:
                    print(adapter["InterfaceAlias"], adapter["IPAddress"], error)
                    continue
                print(adapter["InterfaceAlias"], adapter["IPAddress"], name.strip(), status.decode(errors="replace"))
                if status.startswith(b"RTSP/1.0 200 "):
                    passed.add(int(index))
    return bool(passed)


def check_video():
    log = Path(os.environ["LOCALAPPDATA"], "WiredCast", "Logs", "capture.log")
    frames = []
    with log.open(encoding="utf-8", errors="replace") as stream:
        stream.seek(0, 2)
        deadline = time.monotonic() + 35
        while time.monotonic() < deadline:
            for line in stream:
                hit = re.search(r"d3d_preview render=(\d+)", line)
                if hit:
                    frames.append(int(hit[1]))
                    if len(frames) >= 2 and frames[-1] > frames[-2]:
                        print("WiredCast preview advanced:", frames[-2:])
                        return True
            time.sleep(0.25)
    print("No advancing preview counter in 35 seconds.")
    return False


def check_usb_network():
    # Normal Windows network adapters have an interface index and IP bindings.
    # A USB capture interface alone cannot be selected as an ICS client link.
    names = ps("Get-NetAdapter -IncludeHidden | Where-Object {"
               "$_.Status -eq 'Up' -and ($_.PnPDeviceID -like 'USB\\VID_05AC*' "
               "-or $_.InterfaceDescription -match 'Apple Mobile Device Ethernet|Thunderbolt.*Network|USB4.*(P2P|Network)')} "
               "| Select-Object -ExpandProperty Name")
    if names:
        print("Candidate USB network adapters:", names.replace("\n", ", "))
        print("Verify on the iPad with other network connections off. Host enumeration cannot prove internet access.")
    else:
        print("No active Apple USB or Thunderbolt network adapter detected for Windows internet sharing.")


if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--interface", help="Require discovery and RTSP on this Windows interface alias")
    parser.add_argument("--name", default="WiredCast")
    parser.add_argument("--discovery-only", action="store_true")
    args=parser.parse_args()
    check_usb_network()
    net = check_airplay(args.name, args.interface)
    usb = check_video() if not args.discovery_only else None
    print("Host discovery and RTSP:", net, "| Live preview:", usb)
    sys.exit(0 if net and usb is not False else 1)
