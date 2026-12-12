# Physical checks

Use an unlocked test iPad, an empty note and a long non-sensitive list. Stop the live controller before running a second HID client. The first group records observations on one device. Open boxes identify checks that are still needed.

- [x] Probe a trusted physical iPad over USB. Confirm Developer Mode and UniversalHID after an authorized image mount.
- [x] Observe a native pointer on the iPad moving left to right without a CoreDevice media session. Confirm the iPad's physical display, not just a preview overlay.
- [x] Observe Shift+A arriving as uppercase A in a blank note.
- [x] Run the USB-C AirPlay preview. Confirm pointing, clicking, dragging, typing and return to Windows off the picture.
- [x] Measure repeat vertical scrolling on a free-moving list. Record the findings in USB_PROTOCOL_RESEARCH.md.
- [x] Verify RemotePairing record creation over trusted USB.
- [x] Disconnect USB and verify paired Ethernet discovery, the RemotePairing tunnel and native pointer movement during LAN AirPlay.
- [x] Observe Windows ownership after a secure desktop transition.
- [x] Over paired Ethernet, verify Unicode text and ZIP bytes through the CoreDevice pasteboard service. Paste the ZIP into Files, copy it back, verify its contents and register it as a Windows file drop.
- [x] Verify a Word file copied back from Files against the original bytes, and test PNG and DIB clipboard formats on Windows over paired Ethernet.
- [x] Test the saved automatic route with the paired iPad attached via USB-C. Confirm the USB route, validated two-way speed samples, input registration and clipboard channel startup.
- [x] Save the same sample document twice over USB into a file-sharing app's WiredCast folder. Verify two distinct names and byte-for-byte contents, then remove the test files.
- [x] Use a Windows OLE drag source to drop a sample Word file onto the running USB-C AirPlay picture. Verify the iPad pasteboard bytes. Republish the sample through the iPad pasteboard service and drag the resulting toolbar item to a Windows OLE test target. Verify the bytes again.
- [ ] Repeat with Explorer and Files by hand over Paired LAN, including a multiple-file drop.
- [ ] Confirm automatic media paste in a compatible foreground iPad app and verify manual paste with the option off.
- [ ] Exercise an automatic live transition in each direction while monitoring key release and connection recovery.
- [ ] Repeat clipboard transfers with direct USB and USB Ethernet mirroring. Check copies from third-party file providers.

## Repeatable acceptance tests

- [ ] With other network paths and radios off if practical, close mirroring. Run **ipadbridge.exe test-pointer --dx 100 --dy 0** and **ipadbridge.exe test-pointer --dx 0 --dy 100**. Watch for a horizontal and vertical sweep through the center with no touch or click. Verify hovering over icons and editable text outside Notes.
- [ ] Only with a safe target at screen center run **test-click**. In a blank note run **test-keyboard**. In a list away from both ends run **test-scroll** and **test-scroll --horizontal**. Repeat with a wheel, free-spinning wheel and touchpad. Confirm no delayed scrolling after stopping.
- [ ] In physical edge mode cross the shared section and return by the opposite edge. Verify corresponding Y or X, cooldown and no capture on adjacent Windows screens. Try portrait, negative desktop positions, mixed scaling and a different monitor. Test moving while holding Ctrl or a mouse button.
- [ ] Test right click, middle click, click-and-drag, key repeat, Shift+arrows, Command shortcuts and Ctrl swapping. Leave the picture with a key held. Verify neither host has a stuck key.
- [ ] Rotate during control. Lock, sleep, then unlock. Disconnect USB during a drag and reconnect. Verify safe release and reconnection with no input replay. Restart the device and check whether the image must be mounted again.
- [ ] Check emergency release, process termination while clipped, Windows UAC and sign-in startup. Keep a second local input device available during recovery tests.
- [ ] Repeat preview tests under direct capture, verifying USBMux remains available. Then disconnect USB and test **probe --lan** on the paired local network before using LAN AirPlay. Confirm preview switching, minimization and loss of frames.
- [ ] Measure Windows event-to-submission and actual physical response separately with a high-speed camera or equivalent external instrumentation.
