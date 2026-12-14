# Can two devices mirror over USB at once?

WiredCast 1.0 supports one USB video source. Other tabs receive LAN video. Two independent USB connections were possible on the test PC. Two simultaneous video streams remain unverified.

## What we measured

1. Windows reported two distinct Apple USB devices. Both were already trusted. Each appeared once in the USB multiplexer's inventory.
2. Two Python processes opened separate CoreDevice tunnels concurrently. Each tunnel reported the identity of its selected USB device. The iPad advertised the display service. The second device had Developer Mode off and did not advertise that service.
3. The test stopped at service discovery. No video was requested, no driver or sharing configuration was changed, and the second device was left alone. These results establish simultaneous transport only.
4. The offline suite passed 16 tests, including six multi-device checks. These exercise actual Windows child processes with synthetic endpoints and verify cancellation and overlap accounting. They do not validate hardware throughput.

## Three possible routes

| Route | What limits it today | Next engineering step |
| --- | --- | --- |
| AirPlay over USB networking | [NetworkStatus](../src/NetworkStatus.cs) rejects multiple active matching adapters. [InternetMode](../scripts/InternetMode.ps1) requires one supported USB parent. [WinNat](../scripts/WinNat.ps1) manages one private adapter, one DHCP lease and one rollback record. | Keep one owner for internet sharing. First prove a second, isolated local-only interface can be discovered and bound by a separate receiver, including mDNS, media and return traffic. Test unplug and reconnect without changing the first route. |
| Direct USB capture | [Capture](../src/Capture.cs) selects an ID but also takes a machine-wide USB capture mutex. If the preferred device disappears it can fall back to the only remaining device. That would risk displaying the wrong screen in a multi-device session. | Audit native capture and configuration changes for device-specific handles. Require an exact ID for every session and refuse fallback on unplug. Keep the global lock until two independent native sessions and driver cleanup are proven. |
| CoreDevice display streams | The pinned [userspace tunnel](https://github.com/doronz88/pymobiledevice3/blob/0998aed47f98bf952f7b4bbc3369b73d2185f169/pymobiledevice3/remote/userspace_tunnel.py#L286-L296) uses a process-wide PyTCP stack. Each device needs a trusted developer connection and the [display service](https://github.com/doronz88/pymobiledevice3/blob/0998aed47f98bf952f7b4bbc3369b73d2185f169/pymobiledevice3/remote/core_device/display_service.py). | Use one process per device. Test primary display streams independently of AirPlay and USB sharing. This is the route prototyped here. |

Microsoft documents [one Windows NAT network per host](https://learn.microsoft.com/en-us/windows-server/virtualization/hyper-v/setup-nat-network). That constraint rules out creating a separate WinNAT network for every tab. It does not limit the number of USB cables. Existing WSL, Docker and other networking must remain intact.

## Branch-only experiment

[The probe](../probe/multi_usb.py) uses the existing iPad-only display diagnostics. It accepts exactly two USB devices, identifies each by a distinct fingerprint, rechecks the identity inside its tunnel and requires one active built-in display per device. The two processes can use identical numeric display IDs. No data is routed by the order of Windows adapters.

1. Use this branch and the [probe prerequisites](Display-probe.md). Connect exactly two trusted, unlocked iPads with developer services available. Close other CoreDevice screen capture tools. Do not use sensitive content.
2. Run the default preflight in PowerShell from the repository root. It checks both services and refuses a busy media server. It does not start video.

```powershell
$python = "$env:LOCALAPPDATA\WiredCast\kvm\runtime\Scripts\python.exe"
& $python -B .\probe\multi_usb.py
```

3. Only with both devices ready and permission to share both screens, run the temporary video test. It may briefly display screen-sharing indicators or affect access to cameras and microphones.

```powershell
& $python -B .\probe\multi_usb.py --live
```

4. Check both results for `closed` and `shared_seconds` of at least 2. The probe counts RTP payloads in overlapping one-second intervals. It saves no frames and sends no keyboard or pointer input. It closes its own streams and checks each media server again. A timeout or failure to confirm closure requires checking both sharing indicators.
5. Run the offline tests without accessing any devices.

```powershell
& $python -B -m unittest discover -s probe -p "test*.py"
```

Even a successful live run would establish concurrent packet delivery only. Before shipping, verify independent decoding, rotation, pointer routing, stable frame rates and recovery when either cable is removed. The installed Windows release has no multi-USB switch.
