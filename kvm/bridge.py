"""One trusted device, one persistent user-space tunnel. STDIO only, no HTTP listener."""
import argparse
import asyncio
import base64
import json
from contextlib import AsyncExitStack, asynccontextmanager, suppress
import hashlib
import logging
import sys
import struct
import time

logging.disable(logging.CRITICAL)


class Blocked(Exception):
    pass


def fingerprint(serial):
    return hashlib.sha256(serial.upper().encode()).hexdigest()[:16]


def _txt_pairs(data):
    fields = {}
    while data:
        length = data[0]
        if length >= len(data):
            return {}
        key, sep, value = data[1:1+length].partition(b'=')
        if sep and key in (b'identifier', b'authTag'):
            fields[key.decode('ascii')] = value.decode('ascii', 'ignore')
        data = data[1+length:]
    return fields


def bonjour_peers(identifier):
    """Use the Windows Bonjour daemon, which already owns multicast on some PCs."""
    import ctypes as c
    import select
    import socket
    import ipaddress
    from types import SimpleNamespace
    from pymobiledevice3.remote import tunnel_service as ts
    keys = {i: r[ts.PEER_ALT_IRK_KEY] for i, _, r in ts.iter_remote_pair_records_by_identifier()
            if i == identifier and r.get(ts.PEER_ALT_IRK_KEY)}
    if not keys:
        return []
    dll = c.WinDLL('dnssd.dll', winmode=0x800)
    ptr, uint, word, string = c.c_void_p, c.c_uint32, c.c_uint16, c.c_char_p
    prefix = (ptr, uint, uint, c.c_int)
    dll.DNSServiceRefSockFD.argtypes = [ptr]
    dll.DNSServiceProcessResult.argtypes = [ptr]
    dll.DNSServiceRefDeallocate.argtypes = [ptr]
    dll.DNSServiceRefDeallocate.restype = None

    def collect(fn, args, signature, on_reply, seconds):
        ref = ptr()
        replies = []
        resolved_once = False
        def reply(_, flags, index, error, *payload):
            nonlocal resolved_once
            if on_reply is resolved:
                # Each resolve answers for one service, including unrelated iPads.
                resolved_once = True
            if error == 0:
                on_reply(replies, flags, index, *payload[:-1])
        callback = c.WINFUNCTYPE(None, *prefix, *signature, ptr)(reply)
        if fn(c.byref(ref), 0, *args, callback, None):
            return []
        try:
            fd = dll.DNSServiceRefSockFD(ref)
            end = time.monotonic()+seconds
            while fd >= 0 and time.monotonic() < end:
                wait = min(.08 if replies else seconds, end-time.monotonic())
                if wait <= 0 or not select.select([fd], [], [], wait)[0]:
                    break
                if dll.DNSServiceProcessResult(ref) or resolved_once:
                    break
        finally:
            dll.DNSServiceRefDeallocate(ref)
        return replies

    def found(out, flags, index, name, kind, domain):
        if flags & 2 and index and domain == b'local.':
            out.append((index, name, kind, domain))

    def resolved(out, flags, index, name, host, port, length, data):
        props = _txt_pairs(c.string_at(data, length))
        if ts._match_remote_pair_record(SimpleNamespace(properties=props), keys) == identifier:
            out.append((index, host, socket.ntohs(port)))

    def address(out, flags, index, host, addr, ttl):
        if not addr or not flags & 2:
            return
        family = word.from_address(addr).value
        if family == socket.AF_INET:
            ip = ipaddress.ip_address(c.string_at(addr+4, 4))
        elif family == socket.AF_INET6:
            ip = ipaddress.ip_address(c.string_at(addr+8, 16))
        else:
            return
        if not (ip.is_loopback or ip.is_multicast or ip.is_unspecified):
            out.append(str(ip)+(f'%{index}' if ip.version == 6 and ip.is_link_local else ''))

    services = collect(dll.DNSServiceBrowse, (0, b'_remotepairing._tcp', b'local.'),
                       (string, string, string), found, 2)
    peers = []
    for service in list(dict.fromkeys(services))[:12]:
        answers = collect(dll.DNSServiceResolve, service, (string, string, word, word, ptr), resolved, 1)
        for index, host, port in answers:
            addresses = collect(dll.DNSServiceGetAddrInfo, (index, 3, host), (string, ptr, uint), address, 1.5)
            peers.extend((ip, port) for ip in addresses)
    return list(dict.fromkeys(peers))


async def paired_peer(ts, identifier):
    try:
        endpoints = await asyncio.to_thread(bonjour_peers, identifier)
    except (OSError, AttributeError):
        endpoints = []
    if not endpoints:
        keys = {i: r[ts.PEER_ALT_IRK_KEY] for i, _, r in ts.iter_remote_pair_records_by_identifier()
                if i == identifier and r.get(ts.PEER_ALT_IRK_KEY)}
        async for service in ts.iter_browse_remotepairing(timeout=3):
            if ts._match_remote_pair_record(service, keys) == identifier:
                endpoints.extend((a.full_ip, service.port) for a in service.addresses)
                break
    if not endpoints:
        raise Blocked('Paired device not advertising RemotePairing on this network.')
    for host, port in endpoints:
        try:
            return await ts.create_core_device_tunnel_service_using_remotepairing(
                identifier, host, port, autopair=False, connect_timeout=2)
        except (OSError, asyncio.IncompleteReadError, UnicodeError):
            continue
    raise Blocked('Paired device discovered, but no LAN connection succeeded.')


async def usb_targets():
    from pymobiledevice3.usbmux import list_devices
    try:
        devices = await asyncio.wait_for(list_devices(), 2)
        return {fingerprint(d.serial) for d in devices if d.connection_type == "USB"}
    except Exception:
        # A PC with only a paired network peer may not be running Apple Devices.
        return set()


async def choose_route(args):
    if not args.auto:
        return
    if args.lan or not args.device:
        raise Blocked("Auto requires one selected device and no forced LAN flag.")
    if args.command in ('mount-ddi', 'pair-lan', 'reveal-setting'):
        raise Blocked("Setup requires USB")
    args.lan = args.device not in await usb_targets()


@asynccontextmanager
async def tunnel(args):
    from pymobiledevice3.usbmux import list_devices
    from pymobiledevice3.lockdown import create_using_usbmux
    from pymobiledevice3.remote import tunnel_service as ts, userspace_tunnel as ut
    from pymobiledevice3.remote.remote_service_discovery import RemoteServiceDiscoveryService
    ts.USE_USERSPACE_TUNNEL = True
    if args.lan:
        if args.command in ('mount-ddi','pair-lan','reveal-setting'):
            raise Blocked('Setup requires USB')
        matches = [i for i, _, _ in ts.iter_remote_pair_records_by_identifier()
                   if not args.device or fingerprint(i) == args.device]
        if len(matches) != 1:
            raise Blocked('Select one LAN peer. Run pair-lan over USB first.')
        peer = await paired_peer(ts, matches[0])
        try:
            async with peer.start_tcp_tunnel() as link:
                link.client.tun.set_peer(link.address)
                async with ut.UserspaceDialPlane(link.client.tun, link.address) as plane:
                    async with RemoteServiceDiscoveryService(
                            (link.address, link.port), open_connection=plane.dial,
                            auxiliary_metadata=link.auxiliary_metadata) as rsd:
                        if not rsd.product_type.startswith(('iPad', 'iPhone')) or rsd.udid != matches[0]:
                            raise Blocked('Paired device mismatch')
                        print('RemotePairing', fingerprint(matches[0]), rsd.product_type, rsd.product_version)
                        yield rsd
        finally:
            await peer.close()
        return
    kind = 'USB'
    devices = [d for d in await list_devices() if d.connection_type == kind]
    if args.device:
        devices = [d for d in devices if fingerprint(d.serial) == args.device]
    if len(devices) != 1:
        raise Blocked(f'Expected one matching {kind} device, found {len(devices)}. Check Apple Devices and trust.')
    d = devices[0]
    async with await create_using_usbmux(serial=d.serial, connection_type=kind, autopair=False) as lock:
        print(kind, fingerprint(d.serial), lock.product_type, lock.product_version,
              lock.all_values.get('BuildVersion'), 'paired', lock.paired)
        if not lock.paired or not lock.product_type.startswith(('iPad', 'iPhone')):
            raise Blocked('Unlock and trust a device in Apple Devices first.')
        dev = await lock.get_value('com.apple.security.mac.amfi', 'DeveloperModeStatus')
        print('Developer Mode', dev)
        if args.command == 'reveal-setting':
            from pymobiledevice3.services.amfi import AmfiService
            await AmfiService(lock).reveal_developer_mode_option_in_ui()
            print('Requested Developer Mode in Privacy & Security settings.')
            yield None
            return
        if args.command == 'pair-lan':
            from pymobiledevice3.exceptions import RemotePairingCompletedError
            peer = await ts.RemotePairingLockdownService.create(lock)
            try:
                with suppress(RemotePairingCompletedError):
                    await peer.connect(autopair=True)
            finally:
                await peer.close()
            if not any(i == lock.udid for i, _, _ in ts.iter_remote_pair_records_by_identifier()):
                raise Blocked('RemotePairing record missing')
            print('LAN record available')
            yield None
            return
        proxy = await ts.CoreDeviceTunnelProxy.create(lock)
        async with proxy.start_tcp_tunnel() as link:
            tun = link.client.tun
            tun.set_peer(link.address)
            async with ut.UserspaceDialPlane(tun, link.address) as plane:
                async with RemoteServiceDiscoveryService(
                        (link.address, link.port), open_connection=plane.dial,
                        auxiliary_metadata=link.auxiliary_metadata) as rsd:
                    print('CoreDeviceProxy connected, RSD services', len(rsd.peer_info['Services']))
                    if args.command == 'mount-ddi':
                        if not dev or not args.apple_signing:
                            raise Blocked('Requires USB, Developer Mode and --apple-signing')
                        from pymobiledevice3.services.mobile_image_mounter import auto_mount
                        await auto_mount(rsd)
                        print('Mount request completed. Reprobe in a new tunnel.')
                        yield None
                        return
                    if rsd.udid != d.serial or not rsd.product_type.startswith(('iPad', 'iPhone')):
                        raise Blocked('USB device mismatch')
                    yield rsd


FEATURE = 'com.apple.coredevice.feature.remote.universalhidservice'
MOUSE_ID = 0x100003001
KEY_ID = 0x100002001
# Generic Desktop Mouse wrapping UniversalHID AbsolutePointer and Scroll collections.
# Descriptor field layout from ipb/Experiments/hid-descriptors (MIT, see notices).
MOUSE = bytes.fromhex('05 01 09 02 a1 01 09 01 a1 00 85 13 05 01 09 30 09 31 15 00 '
                      '27 ff ff 00 00 75 20 95 02 81 02 75 08 95 01 81 06 75 08 95 01 81 06 '
                      '06 00 ff 0a 02 01 15 00 26 ff 00 75 08 95 08 81 02 c0 '
                      '05 01 09 38 a1 01 85 07 a1 02 75 08 95 02 81 02 05 01 09 30 09 31 '
                      '15 81 25 7f 75 08 95 02 81 06 75 20 95 02 81 06 c0 06 00 ff 0a 02 01 '
                      '15 00 26 ff 00 75 08 95 08 81 02 c0 c0')


def stamp():
    # Apple Silicon's mach_absolute_time advances at 24 MHz.
    return time.monotonic_ns()*3//125


def pointer(x, y, buttons=0):
    return struct.pack('<BiiBBQ', 19, x, y, buttons, 0, stamp())


def scroll(phase, dx=0, dy=0):
    return struct.pack('<BBBbbiiQ', 7, phase, 0, dx, dy, round(dx*65536/40), round(dy*65536/40), stamp())


def wheel_packets(x, y):
    """Discrete, unaccelerated phase-0 input. No trailing animation or inertia."""
    x, y = x*3, y*3
    while x or y:
        dx, dy = (max(-127, min(127, n)) for n in (x, y))
        yield scroll(0, dx, dy)
        x, y = x-dx, y-dy


async def request(hid, op, arg):
    return await hid.service.send_receive_request({
        'featureIdentifier': FEATURE, 'messageType': 'Request', 'payload': {op: {'_0': arg}}})


async def surfaces(hid):
    response = await hid.list_connected_services()
    if 'connectedServices' not in response:
        raise Blocked('No connectedServices response')
    return {int(s['_ServiceID']): s for s in response['connectedServices'] if '_ServiceID' in s}


async def create_mouse(hid):
    from pymobiledevice3.remote.xpc_message import XpcInt64Type as I, XpcUInt64Type as U
    pair = {'DeviceUsagePage': I(1), 'DeviceUsage': I(2)}
    values = {'PrimaryUsagePage': I(1), 'PrimaryUsage': I(2), 'VendorID': I(0), 'ProductID': I(2)}
    storage = {k: {'int': v} for k, v in values.items()}
    storage.update({'Product': {'string': 'WiredCast mouse'}, 'Manufacturer': {'string': 'WiredCast'},
                    'Transport': {'string': 'USB'}, 'ReportDescriptor': {'data': MOUSE},
                    'UniversalControlVirtualService': {'bool': True}, '_ServiceID': {'uint': U(MOUSE_ID)},
                    'DeviceUsagePairs': {'array': [{'dictionary': {k: {'int': v} for k, v in pair.items()}}]}})
    reply = await request(hid, 'createService', dict(values, PrimaryUsagePage=U(1), PrimaryUsage=U(2),
                          DeviceUsagePairs=[pair], Product='WiredCast mouse', _ServiceID=U(MOUSE_ID),
                          _CoreDevice_codablePropertyStorage=storage))
    await asyncio.sleep(.35)
    return int(reply.get('serviceID', MOUSE_ID))


def usages(report):
    return [224+i for i in range(8) if report[0] & (1 << i)] + [k for k in report[2:] if k]


class Apple:
    def __init__(self, hid):
        self.hid = hid
        self.ids = {}
        self.last = None
        self.keys = []
        self.ready_to_paste = None
        self.block_v = False
        self.keyboard_lock = asyncio.Lock()

    async def mouse(self, packet):
        await self.hid.send_report(self.ids[2], packet)

    async def attach(self, index):
        before = await surfaces(self.hid)
        if (KEY_ID if index == 1 else MOUSE_ID) in before:
            raise Blocked('Service ID in use. Close other CoreDevice controllers.')
        product = 'WiredCast keyboard' if index == 1 else 'WiredCast mouse'
        sid = (await self.hid.create_keyboard_service(KEY_ID, product, 'WiredCast', 0, 1)
               if index == 1 else await create_mouse(self.hid))
        entry = (await surfaces(self.hid)).get(sid, {})
        if sid in before or entry.get('Product') not in (product, 'CD-'+product):
            raise Blocked(product + ' registration not confirmed')
        self.ids[index] = sid
        print(product, 'registered', hex(sid))

    async def send(self, index, data):
        if index == 1:
            async with self.keyboard_lock:
                keys = usages(data)
                if 0x19 not in keys:
                    self.block_v = False
                elif (not self.block_v and 0x19 not in self.keys and self.ready_to_paste
                      and (0xE3 in keys or 0xE7 in keys)):
                    self.block_v = not await self.ready_to_paste()
                self.keys = [k for k in keys if k != 0x19] if self.block_v else keys
                await self.hid.send_keyboard(self.ids[1], self.keys)
        else:
            buttons, x, y, h, v = struct.unpack('<BHHbb', data)
            if self.last != (x, y, buttons) or h or v:
                self.last = (x, y, buttons)
                await self.mouse(pointer(x, y, buttons))
            for packet in wheel_packets(h, v):
                await self.mouse(packet)

    async def paste_attachments(self):
        async with self.keyboard_lock:
            if self.keys or (self.last and self.last[2]):
                return False
            try:
                # Match a physical Command+V chord. Never send Return or tap Send.
                await self.hid.send_keyboard(self.ids[1], [0xE3])
                await asyncio.sleep(.02)
                await self.hid.send_keyboard(self.ids[1], [0xE3, 0x19])
                await asyncio.sleep(.04)
                await self.hid.send_keyboard(self.ids[1], [0xE3])
            finally:
                await self.hid.send_keyboard(self.ids[1], [])
            return True

    async def check_display(self):
        if await self.notifications.notify_get_state('com.apple.springboard.lockstate'):
            raise Blocked('Unlock the device.')
        displays = (await self.info.get_display_info())['displays']
        screen = next(d for d in displays if d.get('primary'))
        if screen.get('backlightState') == 'off':
            raise Blocked('Device is asleep.')
        angle = screen['currentOrientation']
        size = tuple(map(int, screen['nativeSize']))
        if len(size) != 2 or min(size) < 100 or max(size) > 16384:
            raise Blocked('Invalid primary display size')
        if hasattr(self, 'angle') and angle != self.angle:
            # Force a new absolute report even if the coordinates are unchanged.
            self.last = None if not self.last or not self.last[2] else self.last
        self.angle = angle
        self.size = size[::-1] if angle in ('rot90', 'rot270') else size

    async def ping(self):
        if hasattr(self, 'notifications'):
            await self.check_display()
        current = await surfaces(self.hid)
        if not all(sid in current for sid in self.ids.values()):
            raise Blocked('HID device lost')

    async def close(self):
        from pymobiledevice3.remote.xpc_message import XpcUInt64Type
        for index, sid in self.ids.items():
            with suppress(Exception):
                if index == 1:
                    await asyncio.wait_for(self.send(1, bytes(8)), .4)
                elif self.last and self.last[2]:
                    await self.hid.send_report(sid, pointer(*self.last[:2]))
                await asyncio.wait_for(self.hid.service.send_request({
                    'featureIdentifier': FEATURE, 'messageType': 'Request',
                    'payload': {'removeService': {'_0': XpcUInt64Type(sid)}}}), .4)


async def watch(link):
    while True:
        await asyncio.sleep(.16)
        await asyncio.wait_for(link.check_display(), .9)


async def watch_usb(device):
    while True:
        await asyncio.sleep(2)
        if device in await usb_targets():
            raise Blocked("USB-C attached. Reconnecting to the same device.")


async def monitor_session(link, usb_device):
    checks = [asyncio.create_task(watch(link))]
    if usb_device:
        checks.append(asyncio.create_task(watch_usb(usb_device)))
    try:
        done, _ = await asyncio.wait(checks, return_when=asyncio.FIRST_COMPLETED)
        for check in done:
            await check
    finally:
        for check in checks:
            check.cancel()
        await asyncio.gather(*checks, return_exceptions=True)


async def serve(link, rsd=None, usb_device=None):
    monitor = asyncio.create_task(monitor_session(link, usb_device))
    clipboard = None
    sync = None
    try:
        if rsd is not None:
            # -I omits the script directory. Load only the bundled sibling.
            import runpy
            from pathlib import Path
            try:
                clipboard = runpy.run_path(str(Path(__file__).with_name("clipboard_sync.py")))["Sync"]()
                clipboard.paste = link.paste_attachments
                link.ready_to_paste = clipboard.ready_to_paste
                sync = asyncio.create_task(clipboard.run(rsd))
                monitor.add_done_callback(lambda _: sync.cancel())
            except Exception:
                clipboard = False
        await process_input(link, monitor, clipboard, sync)
    finally:
        monitor.cancel()
        if sync:
            sync.cancel()
        await asyncio.gather(*(t for t in (monitor, sync) if t), return_exceptions=True)


async def process_input(link, monitor, clipboard, sync):
    print('READY', *link.size, flush=True)
    while True:
        line = await asyncio.to_thread(sys.stdin.buffer.readline, 65536)
        if not line or line.strip() == b'Q':
            break
        if monitor.done():
            await monitor
        if line.startswith(b'DROP '):
            job = json.loads(base64.b64decode(line[5:].strip(), validate=True))
            accepted = sync and not sync.done() and clipboard.queue_drop(job)
            print('ACCEPTED' if accepted else 'BUSY', flush=True)
            continue
        if line.strip() != b'P':
            data = bytes.fromhex(line.decode('ascii'))
            if not data or len(data) != {1: 9, 2: 8}.get(data[0]):
                raise Blocked('Invalid report')
            await asyncio.wait_for(link.send(data[0], data[1:]), .9)
        if line.strip() == b'P':
            status = ''
            if clipboard is not None:
                status = clipboard.status if sync and not sync.done() else 'unavailable'
            if clipboard and clipboard.result:
                status = 'drop finished\t' + base64.b64encode(clipboard.result.encode()).decode()
                clipboard.result = None
            # Reply in-band so a change cannot consume an input acknowledgement.
            print('DISPLAY', *link.size, status.replace('\r', ' ').replace('\n', ' '), sep='\t', flush=True)
        else:
            print('OK', flush=True)


async def test(link, args):
    if args.command == 'test-pointer':
        x, y = args.dx, args.dy
        if not 0 < max(abs(x), abs(y)) <= 2000:
            raise Blocked('Specify a nonzero delta up to 2000 counts')
        for i in range(61):
            px, py = (max(0, min(65535, round(32768 + n * 65535 * (i/60-.5) / size)))
                      for n, size in zip((x, y), link.size))
            await link.send(2, struct.pack('<BHHbb', 0, px, py, 0, 0))
            await asyncio.sleep(.016)
    elif args.command == 'test-scroll':
        await link.send(2, struct.pack('<BHHbb', 0, 32768, 32768, 12 if args.horizontal else 0, 0 if args.horizontal else -12))
    elif args.command == 'test-click':
        await link.send(2, struct.pack('<BHHbb', 0, 32768, 32768, 0, 0))
        await asyncio.sleep(.25)
        await link.send(2, struct.pack('<BHHbb', 1, 32768, 32768, 0, 0))
        await asyncio.sleep(.08)
        await link.send(2, struct.pack('<BHHbb', 0, 32768, 32768, 0, 0))
    elif args.command == 'test-keyboard':
        await link.send(1, bytes([2, 0, 4, 0, 0, 0, 0, 0]))
        await asyncio.sleep(.08)
        await link.send(1, bytes(8))
    await link.ping()
    print('Reports submitted. Check physical device. Native behavior unverified.')


async def measure_link(rsd):
    """Measure actual verified payload rates on the selected Apple tunnel."""
    import os
    import statistics
    import uuid
    from pymobiledevice3.remote.core_device.file_service import FileServiceService, Domain
    from pymobiledevice3.services.notification_proxy import RemoteNotificationProxyService
    async with RemoteNotificationProxyService(rsd) as notifications:
        if await notifications.notify_get_state('com.apple.springboard.lockstate'):
            raise Blocked('Unlock the device before testing.')
    payload = os.urandom(512 * 1024)
    name = "WiredCast-" + uuid.uuid4().hex + ".tmp"
    upload, download = [], []
    import runpy
    from pathlib import Path
    bulk = runpy.run_path(str(Path(__file__).with_name("clipboard_sync.py")))
    async with FileServiceService(rsd, Domain.TEMPORARY) as files:
        # Use the same bounded reassembly as clipboard transfers. Otherwise
        # the test mostly measures Python copying partial XPC replies.
        bulk["buffer_replies"](files.service)
        # Flags belong to Darwin, not the host. O_RDWR | O_CREAT | O_EXCL.
        fd = await files.open_file(name, 0x0002 | 0x0200 | 0x0800, 0o600)
        try:
            async with asyncio.timeout(16):
                for n in range(6):
                    block = payload if n else payload[:65536]
                    start = time.perf_counter()
                    await files.write_file(fd, 0, block)
                    mid = time.perf_counter()
                    actual = await files.read_file(fd, 0, len(block))
                    end = time.perf_counter()
                    if actual != block:
                        raise Blocked("Transfer validation failed")
                    if n:  # exclude cold start
                        upload.append(8e-6 * len(block) / (mid - start))
                        download.append(8e-6 * len(block) / (end - mid))
        finally:
            try:
                await files.close_file(fd)
            finally:
                await files.remove_file(name)
    print("SPEED", round(statistics.median(upload), 1), round(statistics.median(download), 1),
          round(sorted(download)[1], 1), flush=True)


async def main(args):
    if args.command == 'list-devices':
        if args.auto:
            for device in sorted(await usb_targets()):
                print('USB', device)
        if args.lan or args.auto:
            from pymobiledevice3.remote.tunnel_service import iter_remote_pair_records_by_identifier
            for i, _, _ in iter_remote_pair_records_by_identifier():
                print('LAN', fingerprint(i))
            return
        from pymobiledevice3.usbmux import list_devices
        for d in await list_devices():
            print(d.connection_type, fingerprint(d.serial))
        return
    await choose_route(args)
    from pymobiledevice3.remote.core_device.hid_service import UniversalHIDServiceService as HID
    async with AsyncExitStack() as stack:
        async with asyncio.timeout(180 if args.command == 'mount-ddi' else 30):
            rsd = await stack.enter_async_context(tunnel(args))
            if rsd is None:
                return
            print('ROUTE', 'LAN' if args.lan else 'USB-C', flush=True)
            if args.command == "test-link":
                return await measure_link(rsd)
            if args.command == "destinations":
                import runpy
                from pathlib import Path
                module = runpy.run_path(str(Path(__file__).with_name("clipboard_sync.py")))
                print("APPS", json.dumps(await module["destinations"](rsd), ensure_ascii=True))
                return
            names = sorted(rsd.peer_info['Services'])
            for name in names:
                if args.command == 'list-services' or any(s in name.lower() for s in ('hid', 'cryptex', 'displayservice')):
                    print(name)
            if HID.SERVICE_NAME not in names:
                print('UniversalHID absent. Check Developer Mode and developer image.')
                if args.command in ('probe', 'list-services'):
                    return
                raise Blocked('No UniversalHID service. No input submitted.')
            from pymobiledevice3.remote.core_device.device_info import DeviceInfoService
            from pymobiledevice3.services.notification_proxy import RemoteNotificationProxyService
            hid = await stack.enter_async_context(HID(rsd))
            for sid, s in (await surfaces(hid)).items():
                print('Surface', hex(sid), 'page', s.get('PrimaryUsagePage'), 'usage', s.get('PrimaryUsage'))
            link = Apple(hid)
            link.info = await stack.enter_async_context(DeviceInfoService(rsd))
            link.notifications = await stack.enter_async_context(RemoteNotificationProxyService(rsd))
            await link.check_display()
            print('Unlocked', *link.size, link.angle)
            if args.command in ('probe', 'list-services'):
                return
            stack.push_async_callback(link.close)
            if args.command != 'test-keyboard':
                await link.attach(2)
            if args.command in ('serve', 'test-keyboard'):
                await link.attach(1)
            if args.command != 'serve':
                return await test(link, args)
        await serve(link, rsd if args.clipboard else None,
                    args.device if args.auto and args.lan and not args.no_handoff else None)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('command', choices=['probe', 'list-devices', 'list-services', 'mount-ddi', 'reveal-setting', 'pair-lan',
                        'test-pointer', 'test-scroll', 'test-keyboard', 'test-click', 'test-link', 'destinations', 'serve'])
    for flag in ('lan', 'auto', 'no-handoff', 'apple-signing', 'horizontal', 'clipboard'):
        parser.add_argument('--'+flag, action='store_true')
    for axis in ('dx', 'dy'):
        parser.add_argument('--'+axis, type=int, default=0)
    parser.add_argument('--device', default='')
    args = parser.parse_args()
    try:
        asyncio.run(main(args))
    except Exception as exc:
        print('ERROR', str(exc) if isinstance(exc, Blocked) else type(exc).__name__, flush=True)
        sys.exit(2)
