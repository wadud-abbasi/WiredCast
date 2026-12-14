"""Research only. Two trusted iPads, one isolated USB tunnel per process.

No changes to the receiver, network, drivers or pairing records. No video by
default. With --live, both devices must pass the preflight before either starts.
"""
import argparse
import asyncio
import json
import logging
import multiprocessing as mp
import sys
import time
from threading import BrokenBarrierError

import display_probe as display


def targets(devices):
    keys = sorted(display.fingerprint(d.serial) for d in devices if d.connection_type == "USB")
    if len(keys) != 2 or len(set(keys)) != 2:
        raise ValueError("Connect exactly two distinct USB devices.")
    return keys


def primary(rows):
    candidates = [r.display_id for r in rows if r.primary and not r.external and r.state == "mode-present"]
    if len(candidates) != 1:
        raise ValueError("No unique active built-in display.")
    return candidates[0]


def overlap(results):
    # Require a complete shared clock interval containing video from both workers.
    if len(results) != 2 or any(r.get("state") != "closed" for r in results):
        return []
    return sorted(set(results[0]["intervals"]) & set(results[1]["intervals"]))


async def sample(rsd, panel, gate, result):
    from pymobiledevice3.remote.core_device.display_service import DisplayService
    from pymobiledevice3.remote.userspace_tunnel import UserspaceUdp

    peer = rsd.service.address[0]
    async with DisplayService(rsd) as stream:
        udp = UserspaceUdp()
        task = None
        try:
            result["started"] = True
            answer = await stream.start_video_stream(udp.local_ip, udp.port, peer, display_id=panel, timeout=5)
            conn = answer["connection"]
            if conn["source"].get("videoFromDisplayID", {}).get("displayID") != panel:
                raise ValueError("Unexpected display")
            counts = {"packets": 0, "markers": 0}
            task = asyncio.create_task(display.receive(udp, peer, conn["streamConfig"], counts, None))
            await asyncio.to_thread(gate.wait, 9)
            # Windows monotonic time is shared between processes. Ignore partial seconds.
            boundary = int(time.monotonic()) + 1
            intervals = result["intervals"] = []
            for second in range(boundary, boundary + 4):
                await asyncio.sleep(max(0, second - time.monotonic()))
                if task.done():
                    await task
                    raise RuntimeError("Video receiver exited")
                if time.monotonic() - second > 0.1:
                    raise TimeoutError("Sampling stalled")
                if second > boundary and counts["packets"] > last:
                    intervals.append(second - 1)
                last = counts["packets"]
            result["packets"] = counts["packets"]
        finally:
            if task:
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)
            udp.close()


async def inspect(key, live, gate, result):
    from pymobiledevice3.remote.core_device.device_info import DeviceInfoService
    from pymobiledevice3.remote.core_device.display_service import DisplayService

    info = {}
    async with display.usb(info, key) as rsd:
        result["tunnel"] = True
        if DisplayService.SERVICE_NAME not in rsd.peer_info["Services"]:
            result["state"] = "missing display service"
            return
        async with DeviceInfoService(rsd) as device, DisplayService(rsd) as control:
            rows = await display.inventory(device, key)
            panel = primary(rows)
            status = await control.get_media_stream_server_status()
            if status["running"] or status["sessions"]:
                result["state"] = "busy"
                return
            if not display.assess(rows, await control.get_media_support_info())["by_id_advertised"]:
                result["state"] = "display selection unavailable"
                return
            result["state"] = "ready"
            await asyncio.to_thread(gate.wait, 20)
            if live:
                await sample(rsd, panel, gate, result)


async def idle(key):
    from pymobiledevice3.remote.core_device.display_service import DisplayService

    async with display.usb({}, key) as rsd, DisplayService(rsd) as service:
        for _ in range(6):
            status = await service.get_media_stream_server_status()
            if not status["sessions"] and not status["running"]:
                return True
            await asyncio.sleep(1)
    return False


def worker(key, live, gate, pipe):
    logging.disable(logging.CRITICAL)
    result = {"state": "starting", "tunnel": False, "started": False}
    try:
        asyncio.run(asyncio.wait_for(inspect(key, live, gate, result), 55))
        if result["state"] == "ready":
            result["state"] = "sampled" if live else "ready"
        else:
            gate.abort()
    except Exception as exc:
        gate.abort()
        result["state"] = "peer unavailable" if isinstance(exc, BrokenBarrierError) else type(exc).__name__
    finally:
        if result["started"]:
            try:
                result["idle"] = asyncio.run(asyncio.wait_for(idle(key), 18))
            except Exception:
                result["idle"] = False
            if result["idle"] and result["state"] == "sampled":
                result["state"] = "closed"
        pipe.send(result)
        pipe.close()


def pair(keys, live=False, run=worker):
    if len(keys) != 2 or len(set(keys)) != 2:
        raise ValueError("Two distinct devices required")
    context = mp.get_context("spawn")
    gate = context.Barrier(2)
    jobs = []
    try:
        for key in keys:
            reader, writer = context.Pipe(duplex=False)
            proc = context.Process(target=run, args=(key, live, gate, writer))
            proc.start()
            writer.close()
            jobs.append((proc, reader))
        deadline = time.monotonic() + 85
        for proc, _ in jobs:
            proc.join(max(0, deadline - time.monotonic()))
        if any(p.exitcode != 0 or not pipe.poll() for p, pipe in jobs):
            raise RuntimeError("USB worker did not finish. Check sharing indicators.")
        return [pipe.recv() for _, pipe in jobs]
    finally:
        for proc, pipe in jobs:
            pipe.close()
            if proc.is_alive():
                proc.terminate()
                proc.join(3)


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--live", action="store_true", help="count video packets for a few seconds")
    args = parser.parse_args()
    logging.disable(logging.CRITICAL)
    from pymobiledevice3.usbmux import list_devices
    try:
        results = pair(targets(asyncio.run(list_devices())), args.live)
    except Exception as exc:
        print("Cannot complete two-device check:", type(exc).__name__, file=sys.stderr)
        return 2
    common = overlap(results)
    print(json.dumps(dict(live=args.live, workers=results, shared_seconds=len(common)), indent=2))
    ok = len(common) >= 2 if args.live else all(r["state"] == "ready" for r in results)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
