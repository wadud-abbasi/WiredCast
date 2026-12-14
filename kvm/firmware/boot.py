"""CircuitPython 10, Raspberry Pi Pico. This board's native USB goes to the iPad."""
import usb_hid

# Absolute X/Y 0..32767, buttons, vertical wheel and AC Pan.
mouse = usb_hid.Device(
    report_descriptor=bytes.fromhex(
        '05 01 09 02 a1 01 85 02 09 01 a1 00 '
        '05 09 19 01 29 03 15 00 25 01 75 01 95 03 81 02 75 05 95 01 81 01 '
        '05 01 09 30 09 31 15 00 26 ff 7f 75 10 95 02 81 02 '
        '09 38 15 81 25 7f 75 08 95 01 81 06 05 0c 0a 38 02 81 06 c0 c0'),
    usage_page=1, usage=2, report_ids=(2,), in_report_lengths=(7,), out_report_lengths=(0,))
usb_hid.enable((usb_hid.Device.KEYBOARD, mouse))
