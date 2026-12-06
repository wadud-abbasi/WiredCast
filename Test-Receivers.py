"""Check the live Windows receivers. Run while the iPad screen is awake."""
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


def check_airplay():
    query = ("@(Get-NetIPAddress -AddressFamily IPv4 | Where-Object {"
             "(Get-NetAdapter -InterfaceIndex $_.InterfaceIndex -ErrorAction SilentlyContinue).MediaType -eq '802.3' "
             "-and (Get-NetRoute -DestinationPrefix '0.0.0.0/0' -InterfaceIndex $_.InterfaceIndex -ErrorAction SilentlyContinue)} "
             "| Select-Object InterfaceIndex,IPAddress) | ConvertTo-Json -Compress")
    data = ps(query)
    adapters = json.loads(data or "[]")
    if isinstance(adapters, dict):
        adapters = [adapters]
    browse = records("-B", "_airplay._tcp", "local.")
    ports = set(ps("Get-Process uxplay -ErrorAction SilentlyContinue | ForEach-Object {"
                   "(Get-NetTCPConnection -OwningProcess $_.Id -State Listen).LocalPort}").split())
    passed = set()
    for name in set(re.findall(r"_airplay\._tcp\.\s+(.+)", browse)):
        info = records("-L", name.strip(), "_airplay._tcp", "local.")
        for port, index in re.findall(r"can be reached at [^\s]+:(\d+) \(interface (\d+)\)", info):
            if port not in ports:
                continue
            for adapter in adapters:
                if adapter["InterfaceIndex"] != int(index):
                    continue
                with socket.create_connection((adapter["IPAddress"], int(port)), timeout=3) as connection:
                    connection.sendall(b"OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n")
                    status = connection.recv(1024).split(b"\r\n")[0]
                print("Ethernet", adapter["IPAddress"], name.strip(), status.decode(errors="replace"))
                if status.startswith((b"RTSP/1.0 200 ", b"RTSP/1.0 409 ")):
                    passed.add(int(index))
    return bool(adapters) and passed == {a["InterfaceIndex"] for a in adapters}


def check_video():
    log = Path(os.environ["LOCALAPPDATA"], "USBMirror", "Logs", "capture.log")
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
                        print("USB preview advanced:", frames[-2:])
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
    check_usb_network()
    net = check_airplay()
    usb = check_video()
    print("Host Ethernet discovery and RTSP:", net, "| Live USB video:", usb)
    sys.exit(0 if net and usb else 1)
