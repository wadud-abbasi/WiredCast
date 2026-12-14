"""USB-only display inventory and short, explicitly requested media experiments."""
import argparse
import asyncio
import hashlib
import json
import logging
import re
import sys
from contextlib import AsyncExitStack, asynccontextmanager
from dataclasses import asdict, dataclass, replace
from typing import Optional


COMMANDS = ("probe-device", "list-services", "list-displays", "probe-display-streams",
            "test-external-display", "test-concurrent-streams")
STAGE_MODELS = {
    "iPad15,3": "iPad Air 11-inch (M3, Wi-Fi)",
    "iPad15,4": "iPad Air 11-inch (M3, Cellular)",
}


def fingerprint(serial):
    return hashlib.sha256(serial.upper().encode()).hexdigest()[:16]


def describe_error(exc):
    text = re.sub(r"(?i)\b(?:[a-f0-9]{8}-[a-f0-9]{16}|[a-f0-9]{40})\b", "[device]", str(exc))
    return f"{type(exc).__name__}: {text or 'no detail'}"


@dataclass(frozen=True)
class DisplaySession:
    device: str
    display_id: int
    kind: str
    external: bool
    primary: bool
    size: tuple
    hz: float
    orientation: str
    state: str
    stream_id: Optional[int] = None
    input_destination: Optional[str] = None
    preview_hwnd: Optional[int] = None

    @classmethod
    def from_device(cls, device, raw):
        mode = raw.get("currentMode") or {}
        size = tuple(mode.get("size") or (0, 0))
        if len(size) != 2:
            raise ValueError("Invalid display dimensions")
        return cls(device, int(raw["displayId"]), next(iter(raw.get("type", {})), "unknown"),
                   raw.get("external") is True, raw.get("primary") is True, size,
                   mode.get("refreshRate", 0), raw.get("currentOrientation", "unknown"),
                   "mode-present" if min(size) > 0 else "inactive")


async def inventory(info, device):
    response = await info.get_display_info()
    if response.get("current") is False:
        raise RuntimeError("getdisplayinfo did not return a current inventory")
    rows = [DisplaySession.from_device(device, item) for item in response["displays"]]
    if len(set(row.display_id for row in rows)) != len(rows):
        raise RuntimeError("Duplicate display IDs")
    return rows


@asynccontextmanager
async def usb(report, target):
    from pymobiledevice3.usbmux import list_devices
    from pymobiledevice3.lockdown import create_using_usbmux
    from pymobiledevice3.remote.tunnel_service import CoreDeviceTunnelProxy
    from pymobiledevice3.remote.userspace_tunnel import TunnelProvider, UserspaceRsdTunnel

    devices = [d for d in await list_devices() if d.connection_type == "USB"]
    report["usb_devices"] = [fingerprint(d.serial) for d in devices]
    matches = [d.serial for d in devices if not target or fingerprint(d.serial) == target]
    if len(matches) != 1:
        raise RuntimeError(f"Expected one matching USB device, found {len(matches)}. "
                           "Check Apple Devices or specify --device with one listed fingerprint.")
    serial = matches[0]
    async with await create_using_usbmux(serial=serial, connection_type="USB", autopair=False) as lock:
        model = lock.product_type
        report.update(device=fingerprint(serial), product=model, model=STAGE_MODELS.get(model, "unmapped"),
                      version=lock.product_version, build=lock.all_values.get("BuildVersion"), paired=lock.paired,
                      stage_manager_hardware=("external windows supported on iPadOS 26 or later, "
                                              "active setting unknown" if model in STAGE_MODELS else
                                              "unknown, check Apple's compatibility list"))
        if not lock.paired or not (model or "").startswith("iPad"):
            raise RuntimeError("Requires an unlocked, previously trusted iPad in Apple Devices.")
        report["developer_mode"] = await lock.get_value("com.apple.security.mac.amfi", "DeveloperModeStatus")

        async def provider():
            return TunnelProvider(await CoreDeviceTunnelProxy.create(lock))

        async with UserspaceRsdTunnel(provider_factory=provider) as rsd:
            if rsd.udid != serial:
                raise RuntimeError("USB and RSD identities differ")
            yield rsd


async def hid_surfaces(rsd):
    from pymobiledevice3.remote.core_device.hid_service import UniversalHIDServiceService
    if UniversalHIDServiceService.SERVICE_NAME not in rsd.peer_info["Services"]:
        return None
    try:
        async with UniversalHIDServiceService(rsd) as hid:
            response = await hid.list_connected_services()
            return sorted(int(s["_ServiceID"]) for s in response["connectedServices"] if "_ServiceID" in s)
    except Exception as exc:
        return {"error": describe_error(exc)}


def assess(rows, support):
    desc = support.get("supportedFeaturesDescription", "").casefold()
    return {
        "active_primary": [r.display_id for r in rows if r.primary and r.state == "mode-present"],
        "external_modes": [r.display_id for r in rows if r.external and r.state == "mode-present"],
        "virtual_output_advertised": "virtual external video output stream" in desc,
        "by_id_advertised": "video output stream by display id" in desc,
        "independent_capture": "unverified",
        "interactive_external_desktop": "unverified",
        "display_specific_hid": "unverified",
    }


async def read_device(args, report):
    from pymobiledevice3.remote.core_device.device_info import DeviceInfoService
    from pymobiledevice3.remote.core_device.display_service import DisplayService
    from pymobiledevice3.remote.core_device.screen_capture_service import ScreenCaptureService
    from pymobiledevice3.remote.core_device.hid_service import UniversalHIDServiceService

    async with usb(report, args.device) as rsd:
        services = rsd.peer_info["Services"]
        report["service_count"] = len(services)
        report["developer_services"] = {s.SERVICE_NAME: s.SERVICE_NAME in services for s in
                                        (DeviceInfoService, DisplayService, ScreenCaptureService,
                                         UniversalHIDServiceService)}
        if args.command == "list-services":
            report["services"] = sorted(services)
            return
        if args.command == "probe-device":
            return
        async with DeviceInfoService(rsd) as info:
            rows = await inventory(info, report["device"])
            report["displays"] = [asdict(row) for row in rows]
            if args.command == "list-displays":
                return
            if DisplayService.SERVICE_NAME not in services:
                raise RuntimeError("RSD does not advertise com.apple.coredevice.displayservice. "
                                   "Check Developer Mode, signed developer image and OS support.")
            async with DisplayService(rsd) as ds:
                support = await ds.get_media_support_info()
                report["media"] = support
                report["assessment"] = assess(rows, support)
                report["hid_ids"] = await hid_surfaces(rsd)
                status = await ds.get_media_stream_server_status()
                report["server"] = dict(running=status["running"], sessions=len(status["sessions"]))
                report["blockers"] = [
                    "A nonzero external mode may be a mirror. Independent native app placement is unverified.",
                    "No verified display-specific HID routing. Creation in WiredCast is disabled."
                ]
                if args.command.startswith("test-") and not args.live:
                    report["test"] = "Preflight only. Add --live to negotiate temporary media."
                if args.live:
                    if status["sessions"] or status["running"]:
                        raise RuntimeError("CoreDevice media server already in use. No streams changed.")
                    if args.display is None and not report["assessment"]["virtual_output_advertised"]:
                        raise RuntimeError("The device did not advertise virtual external video output.")
                    if ((args.display is not None or args.command == "test-concurrent-streams")
                            and not report["assessment"]["by_id_advertised"]):
                        raise RuntimeError("The device did not advertise display selection by ID.")
                    targets(args, rows)
                    report["started_test"] = True
                    await experiment(args, report, rsd, ds, info, rows)


async def inspect_device(args, report):
    from pymobiledevice3.remote.core_device.device_info import DeviceInfoService
    from pymobiledevice3.remote.core_device.display_service import DisplayService

    try:
        await read_device(args, report)
    except Exception as exc:
        report["error"] = describe_error(exc)
    if report.get("started_test"):
        # Verify from a new control channel after our transport has fully unwound.
        # Do not tear down streams owned by other applications.
        async with usb({}, report["device"]) as check, DisplayService(check) as service, DeviceInfoService(check) as info:
            for _ in range(6):
                status = await service.get_media_stream_server_status()
                if not status["sessions"] and not status["running"]:
                    break
                await asyncio.sleep(1)
            report["remaining_sessions"] = len(status["sessions"])
            report["after"] = [asdict(r) for r in await inventory(info, report["device"])]
            if status["sessions"] or status["running"]:
                raise RuntimeError("Media server still active after local close. Check the iPad sharing indicator.")
            if "error" not in report:
                if not report["all_received_video_packets"]:
                    raise RuntimeError("At least one requested source delivered no video RTP in the sampling interval.")
                if args.command == "test-concurrent-streams" and (
                        report["server_sessions_during"] < 2 or not all(report["packets_in_common_interval"])):
                    raise RuntimeError("Two active video streams were not confirmed during the same interval.")


def virtual_options(options, mode):
    from pymobiledevice3.remote.xpc_message import XpcInt64Type
    options.pop("VideoStreamForDisplayID")
    options.update(CoreDeviceVideoDisplayMode={"string": mode},
                   VideoStreamDisplayWidth={"int": XpcInt64Type(1280)},
                   VideoStreamDisplayHeight={"int": XpcInt64Type(800)})


def virtual_service(mode):
    from pymobiledevice3.remote.core_device.display_service import DisplayService

    class VirtualService(DisplayService):
        async def invoke(self, feature_identifier=None, input_=None, action_identifier=None):
            if feature_identifier == "com.apple.coredevice.feature.startmediastream":
                virtual_options(input_["options"], mode)
            return await super().invoke(feature_identifier, input_, action_identifier)
    return VirtualService


class Preview:
    """One local, view-only diagnostic window. Never attach the KVM to this HWND."""

    def __init__(self, orientation):
        import av
        import tkinter as tk
        from PIL import ImageTk
        self.tk = tk.Tk()
        self.tk.title("WiredCast  |  Virtual output test  |  View only  |  R rotates")
        self.angle = {"rot90": -90, "rot180": 180, "rot270": 90}.get(orientation, 0)
        self.tk.bind("<Key-r>", self.rotate)
        self.tk.geometry("860x560")
        self.tk.configure(bg="black")
        self.closed = False
        self.tk.protocol("WM_DELETE_WINDOW", self.request_close)
        self.label = tk.Label(self.tk, bg="black", fg="white", text="Waiting for a decodable frame")
        self.label.pack(fill="both", expand=True)
        self.codec = av.CodecContext.create("hevc", "r")
        self.codec.thread_count = 1
        self.image_type = ImageTk.PhotoImage
        self.buffer = bytearray()
        self.nals = []
        self.last_seq = None
        self.skip = False
        self.frame = None
        self.last_size = None
        self.tk.update()

    def rotate(self, event):
        self.angle = (self.angle + 90) % 360
        self.last_size = None

    def request_close(self):
        self.closed = True

    def accept(self, packet, payload, seq, metrics):
        import av
        from pymobiledevice3.remote.core_device.screen_stream import depacketize_hevc
        if self.last_seq is not None and seq != (self.last_seq + 1) % 65536:
            self.skip = True
            self.buffer.clear()
            self.nals.clear()
        self.last_seq = seq
        if len(payload) >= 3 and not self.skip:
            depacketize_hevc(payload, self.buffer, self.nals)
        if not packet[1] & 128:
            return
        if self.nals and not self.skip:
            data = b"".join(b"\0\0\0\1" + nal for nal in self.nals)
            try:
                for frame in self.codec.decode(av.Packet(data)):
                    metrics["decoded"] += 1
                    metrics["frame_size"] = [frame.width, frame.height]
                    self.frame = frame
                    self.last_size = None
            except av.error.InvalidDataError:
                metrics["decode_errors"] += 1
        self.skip = False
        self.nals.clear()
        self.buffer.clear()

    def refresh(self):
        self.tk.update()
        size = (self.label.winfo_width(), self.label.winfo_height())
        if self.frame is None or min(size) < 2 or size == self.last_size:
            return
        frame = self.frame
        w, h = size[::-1] if self.angle % 180 else size
        ratio = min(w / frame.width, h / frame.height)
        image = frame.reformat(width=max(1, int(frame.width * ratio)),
                               height=max(1, int(frame.height * ratio)), format="rgb24").to_image()
        self.label.image = self.image_type(image.rotate(self.angle, expand=True))
        self.label.configure(image=self.label.image, text="")
        self.last_size = size


async def receive(udp, peer, cfg, metrics, view):
    from pymobiledevice3.remote.core_device.rtp import (
        extend_sequence, rtcp_receiver_report, rtcp_sdes, rtp_payload)
    loop = asyncio.get_running_loop()
    highest = 0
    last_report = loop.time()
    while True:
        data = await udp.recv()
        if len(data) < 12 or data[0] >> 6 != 2 or data[1] & 127 != cfg["TxPayloadType"]:
            continue
        payload = rtp_payload(data)
        if not payload:
            continue
        seq = int.from_bytes(data[2:4], "big")
        highest = extend_sequence(highest, seq)
        metrics["packets"] += 1
        metrics["markers"] += int(bool(data[1] & 128))
        if view:
            view.accept(data, payload, seq, metrics)
        if loop.time() - last_report >= 1:
            host = cfg["RemoteSSRC"]
            rr = rtcp_receiver_report(host, cfg["LocalSSRC"], highest) + rtcp_sdes(host)
            await udp.sendto(rr, peer, cfg["SourcePort"])
            last_report = loop.time()
        if metrics["packets"] % 32 == 0:
            await asyncio.sleep(0)


def correlate(before, during, display_id, source):
    if display_id is not None:
        if source.get("videoFromDisplayID", {}).get("displayID") != display_id:
            return None
        return next((r for r in during if r.display_id == display_id), None)
    size = source.get("videoVirtualExternalDisplay", {}).get("size")
    if not size:
        return None
    previous = {r.display_id for r in before if r.state == "mode-present"}
    matches = [r for r in during if r.external and r.size == tuple(size) and r.display_id not in previous]
    return matches[0] if len(matches) == 1 else None


def targets(args, rows):
    active = [r for r in rows if r.state == "mode-present"]
    primary = [r for r in active if r.primary and not r.external]
    if len(primary) != 1:
        raise RuntimeError("Expected one active integrated display")
    if args.display is not None and not any(r.display_id == args.display for r in active):
        raise RuntimeError("Requested ID has no active mode")
    if args.command == "test-concurrent-streams":
        if args.display == primary[0].display_id:
            raise RuntimeError("Cannot use the primary twice")
        return [primary[0].display_id, args.display]
    return [args.display]


async def experiment(args, report, rsd, ds, info, rows):
    from pymobiledevice3.remote.core_device.display_service import DisplayService
    from pymobiledevice3.remote.userspace_tunnel import UserspaceUdp

    ids = targets(args, rows)
    peer = rsd.service.address[0]
    streams = report["streams"] = []
    assignments = []
    tasks = []
    loop = asyncio.get_running_loop()
    mode = "SecondaryVirtualDisplay" if args.secondary else "VirtualExternalDisplay"
    async with AsyncExitStack() as stack:
        reference = next(r for r in rows if (r.primary if args.display is None else r.display_id == args.display))
        view = Preview(reference.orientation) if args.preview else None
        if view:
            stack.callback(view.tk.destroy)
        try:
            for index, display in enumerate(ids):
                kind = virtual_service(mode) if display is None else DisplayService
                service = await stack.enter_async_context(kind(rsd))
                udp = UserspaceUdp()
                stack.callback(udp.close)
                result = dict(requested=display if display is not None else mode, packets=0, markers=0)
                streams.append(result)
                kwargs = {} if display is None else {"display_id": display}
                answer = await service.start_video_stream(udp.local_ip, udp.port, peer, timeout=5, **kwargs)
                conn = answer["connection"]
                cfg = conn["streamConfig"]
                result.update(source=conn["source"], negotiated=[cfg["CustomWidth"], cfg["CustomHeight"]])
                window = view if index == len(ids) - 1 else None
                if window:
                    result.update(decoded=0, decode_errors=0)
                assignments.append((display, int(cfg["LocalSSRC"]), window.tk.winfo_id() if window else None))
                tasks.append(asyncio.create_task(receive(udp, peer, cfg, result, window)))
            await asyncio.sleep(.25)
            during = await inventory(info, report["device"])
            report["during"] = [asdict(r) for r in during]
            report["hid_ids_during"] = await hid_surfaces(rsd)
            for result, (display, stream_id, hwnd) in zip(streams, assignments):
                matched = correlate(rows, during, display, result["source"])
                if matched is not None:
                    result["session"] = asdict(replace(matched, stream_id=stream_id, preview_hwnd=hwnd,
                                                       state="negotiated"))
            report["server_sessions_during"] = len((await ds.get_media_stream_server_status())["sessions"])
            baseline = [s["packets"] for s in streams]
            until = loop.time() + (120 if view else 2)
            while loop.time() < until:
                for task in tasks:
                    if task.done():
                        task.result()
                if view:
                    view.refresh()
                    if view.closed:
                        break
                await asyncio.sleep(.025)
            report["all_received_video_packets"] = all(r["packets"] > 0 for r in streams)
            report["packets_in_common_interval"] = [s["packets"] - n for s, n in zip(streams, baseline)]
            if view and not streams[-1]["decoded"]:
                raise RuntimeError("No decodable HEVC frames in the diagnostic window.")
        finally:
            for task in tasks:
                task.cancel()
            await asyncio.gather(*tasks, return_exceptions=True)
            # Close only these sockets and service channels. Never issue a device-wide stop.


def parse(argv):
    p = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    p.add_argument("command", choices=COMMANDS)
    p.add_argument("--device", help="16-character KVM fingerprint")
    p.add_argument("--live", action="store_true", help="start temporary video streams without storing content")
    p.add_argument("--preview", action="store_true", help="show the final stream locally for up to 120 seconds")
    p.add_argument("--display", type=int, help="select an existing active display ID instead of requesting a virtual mode")
    p.add_argument("--secondary", action="store_true", help="try SecondaryVirtualDisplay instead of VirtualExternalDisplay")
    args = p.parse_args(argv)
    if not args.live and (args.preview or args.secondary or args.display is not None):
        p.error("stream options require --live")
    if args.secondary and args.display is not None:
        p.error("choose one stream source")
    if args.live and not args.command.startswith("test-"):
        p.error("--live requires a test command")
    return args


def main():
    logging.disable(logging.CRITICAL)
    args = parse(sys.argv[1:])
    report = dict(command=args.command, transport="USB only", live=args.live,
                  requires="Apple Devices trust. Developer services may require Developer Mode and signed DDI.",
                  extended_desktop_verified=False)
    try:
        asyncio.run(asyncio.wait_for(inspect_device(args, report), 165 if args.preview else 50))
    except Exception as exc:
        report["cleanup_error" if "error" in report else "error"] = describe_error(exc)
    print(json.dumps(report, indent=2))
    return int("error" in report)


if __name__ == "__main__":
    sys.exit(main())
