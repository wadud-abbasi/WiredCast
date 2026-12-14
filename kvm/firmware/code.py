"""115200 8N1. Acknowledge after USB submission. Never echo a report."""
import board
import busio
import struct
import time
import usb_hid
import supervisor

uart = busio.UART(board.GP0, board.GP1, baudrate=115200, timeout=.01, receiver_buffer_size=256)
keyboard = next(d for d in usb_hid.devices if d.usage_page == 1 and d.usage == 6)
mouse = next(d for d in usb_hid.devices if d.usage_page == 1 and d.usage == 2)
x, y = 16384, 16384
last = None
held = False
packet = bytearray()
while True:
    try:
        if last is not None and time.monotonic()-last > 1:
            keyboard.send_report(bytes(8))
            if held:
                mouse.send_report(struct.pack('<BHHbb', 0, x, y, 0, 0))
            last = None
            held = False
        if not uart.in_waiting:
            time.sleep(.001)
            continue
        b = uart.read(1)
        if b != b'\n':
            if len(packet) < 24:
                packet.extend(b)
            continue
        line = bytes(packet).strip()
        packet = bytearray()
        if not supervisor.runtime.usb_connected:
            continue
        if line != b'P':
            data = bytes.fromhex(line.decode('ascii'))
            if len(data) == 9 and data[0] == 1:
                keyboard.send_report(data[1:])
            elif len(data) == 8 and data[0] == 2:
                mask, u, v, horizontal, vertical = struct.unpack('<BHHbb', data[1:])
                x, y, held = u >> 1, v >> 1, bool(mask)
                mouse.send_report(struct.pack('<BHHbb', mask & 7, x, y, vertical, horizontal))
            else:
                continue
        last = time.monotonic()
        uart.write(b'IPADKVM1\n')
    except (ValueError, RuntimeError, OSError):
        packet = bytearray()
        time.sleep(.01)
