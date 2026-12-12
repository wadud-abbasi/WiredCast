# USB and Apple protocol findings

## Path used

Apple Devices provides the USBMux listener on Windows. The USB client requires a single matching USB entry, opens lockdownd with automatic pairing disabled and checks the product class and existing trust. CoreDeviceProxy carries a TCP tunnel. A userspace network stack routes RSD and service sockets through that tunnel without adding a Windows adapter. The probe reads the AMFI DeveloperModeStatus and prints the advertised service names and surface usages. No USB interfaces are claimed through libusb.

The signed developer image supplied com.apple.coredevice.hid.indigo, com.apple.coredevice.hid.universalhid and com.apple.coredevice.hid.universalhidservice. Only the last endpoint was used for HID input. The first two were advertised, without separate execution tests. The device-info getlockstate feature returned an unimplemented action. RemoteNotificationProxyService.notify_get_state on com.apple.springboard.lockstate returned zero on the unlocked device. DeviceInfoService.get_display_info provided nativeSize and currentOrientation. The app checks for sleep, lock and rotation.

LAN is an independent opt-in path. RemotePairingLockdownService establishes a record over an already trusted USB connection. Bonjour discovery matches the peer to that record. RemotePairingTunnelService then needs a separate TCP listener on the iPad. No USB-to-Wi-Fi fallback exists.

## Pointer investigation

[The ipb protocol notes](https://github.com/ipbtools/ipb/blob/8c227a10710dad479852aa0203de729fed57471b/docs/protocol.md) and its Sources/action_sender.m, Sources/universalhid_glue.swift, Sources/universalhid_abi.S and Experiments/hid-descriptors/descriptors.txt distinguish UniversalHID service adapters from standalone keyboard and pointer sockets. HIDPointer and HIDKeyboard are framework protocols. UniversalHIDPointer and UniversalHIDKeyboard adapt them to a service. Do not search only for a socket named after each class.

ipb's send_coredevice_pointer_report builds a relative report via private Swift setters. Its documented PointerReport ID 5 is 17 bytes with relative X/Y, button mask, acceleration values and flags. Flag 1 means accelerated, with other bits unresolved. Its default target 0x501 is a gesture service. A zero-delta response cannot establish visible hover. The alternative conventional relative HID report tested here was ID 2 on a separate mouse. It did not demonstrate motion and was replaced in the production path. The native Windows bridge does not invoke those private macOS binaries.

| Surface | Observation on the tested iPad |
| --- | --- |
| 0x101 | Touchscreen, usage page 13. Never used for control. |
| 0x200 | Built-in keyboard entry. Kept separate from the app's keyboard. |
| 0x402, 0x500 | Main screen buttons and vendor surface. No input sent. |
| 0x501 | CoreDevice touchscreenGesture, Usage 2 on page 1, Trackpad hint, _CoreDevice_suppressMousePointer true. |
| 0x100003001 | Session mouse requested by the app. The device returned CD-WiredCast mouse. |
| 0x100002001 | Session keyboard requested by the app. |

The app lists existing devices, requests a virtual mouse with a Generic Desktop mouse collection enclosing the Apple absolute and scroll descriptors, and verifies the returned ID and product in connectedServices. The keyboard is created by pymobiledevice3. Report submission uses com.apple.coredevice.feature.remote.universalhidservice and the send dictionary with report bytes and UInt64 surface ID. removeService is a one-way request. Waiting for a reply left early experiments hanging. Subsequent tests confirmed both custom IDs disappeared on release.

AbsolutePointer ID 19 uses little-endian X and Y in bytes 1–8, normalized over 0–65535. Byte 9 carries button state, byte 10 is reserved and bytes 11–18 carry a timestamp. Keyboard ID 1 uses a held-usage bitmap and timestamp, 39 bytes total. A conventional keyboard snapshot in the Windows app is expanded into that bitmap. The release report contains no held usages. No digitizer ID 9 reports are generated.

## Scroll measurements

Using the owner's permission, local in-memory vertical-gradient correlations measured the displayed list in a 1321 × 918 preview. No screenshots were saved. The calibrated route uses a 21-byte report ID 7. Bytes 1–2 carry phase and momentum, 3–4 signed X/Y, 5–12 signed fixed-point acceleration fields and 13–20 a 24 MHz timestamp. The mouse is positioned before wheel submission. The acceleration scale of 1/40 is empirical.

| Sequence | Absolute preview pixel displacement in four alternating trials |
| --- | --- |
| Phased burst, 12 units | 19, 10, 13, 13 |
| Discrete, 8 units | 9, 9, 9, 9 |
| Discrete, 36 units | 40, 40, 40, 40 |
| Three discrete reports of 12 | 40, 40, 40, 40 |
| Three discrete reports of 24 | 81, 81, 81, 81 |

An earlier set included stationary samples. This table describes the measurements once the list was moving freely. It does not guarantee a particular distance across apps or at a scroll limit. The chosen mouse encoding uses phase zero without synthetic momentum. The default gain yields 36 units per 120 Windows wheel counts and no trailing animation. AirPlay video delay is separate from input submission.

## Optional wired hardware

A USB device-only controller needs a separate communication channel from Windows. RP2040 and RP2350 boards with native USB and a hardware UART are suitable candidates. An ESP32-S3 with its native USB port available to the iPad and an independent UART is another candidate. A single USB device port cannot simultaneously attach to two hosts. The tested native Apple path avoids this issue.

The source includes an untested Raspberry Pi Pico CircuitPython prototype in **firmware**. Use CircuitPython 10 and copy boot.py and code.py onto a dedicated board. Windows uses a separate 3.3 V USB-to-UART adapter at 115200 8N1, adapter RX to GP0, TX to GP1, shared ground and no adapter power lead. Connect the board's native USB to the iPad. Select the appropriate COM port and **Wired HID bridge**. The board presents an absolute USB mouse and keyboard. It sends IPADKVM1 acknowledgments and zeros held controls after a heartbeat timeout. iPadOS acceptance of this descriptor, lock handling and latency are unverified. The serial mode cannot query lock state or orientation. Manually select orientation in Layout.

See [TinyUSB's board list](https://docs.tinyusb.org/en/latest/reference/boards.html) and [CircuitPython's HID API](https://docs.circuitpython.org/en/latest/shared-bindings/usb_hid/index.html).
