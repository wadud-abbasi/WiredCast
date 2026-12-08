# Troubleshooting

| Main-page observation | What to check |
| --- | --- |
| USB driver Code 22 | Choose **Enable iPad…** and approve the Windows prompt. This operation targets the iPad alone and preserves its mode configuration. |
| USB driver Code 10 | Windows detected the iPad and could not start its driver. Use **USB mode → Return to direct USB capture** to restore the saved configuration. Check the child interfaces as well as the composite parent. |
| iPad absent | Complete any iPadOS update and unlock the device. Accept **Trust This Computer** if the iPad offers it. Windows can retain disconnected device entries from earlier ports. |
| USB network detected, preview empty | Choose the receiver under **Control Center → Screen Mirroring** on the iPad. Look in the AirPlay tab. |
| Bonjour missing | Check the actual interface shown in the header. A response on a WSL or VirtualBox interface does not establish discovery on Wi-Fi or USB. Campus networks can restrict multicast or communication between clients. |
| Sharing error `0x80040201` | Windows reported an unsuccessful ICS event notification. Check the actual public and private sharing roles, then the USB adapter's IPv4 address. WiredCast retries and verifies the roles. An unchanged role means that sharing failed. |
| Host internet works, iPad internet unknown | Turn off alternate internet paths on the iPad and request a fresh page in Safari. A Windows default route, USB address or receiver response alone cannot verify this. |
| Direct video stalls | Open the USB tab and check whether the frame count advances. Check the latest capture failure stage. Retry after the driver or trust state changes. |

## Logs and tests

The default logs are under `%LocalAppData%\WiredCast\Logs`. The native runtime writes **capture.log**, the connection manager writes **connections.log**, and the elevated helper writes failures to **mode.log**. Logs may include device identifiers and local addresses.

Run these commands in the source folder or extracted setup ZIP.

```powershell
.\Test-Regression.ps1
python Test-AirPlayDecoder.py "$env:ProgramFiles\WiredCast\0.3.0\AirPlay" --require-gpu
python Test-Receivers.py --interface "Wi-Fi" --discovery-only
python Test-Receivers.py --interface "Wi-Fi"
python Test-VideoStability.py --minutes 15
```

The decoder test requires FFmpeg. The discovery test requires Bonjour's dns-sd utility. Substitute the actual USB Ethernet interface alias to test the cable. The live tests need an awake, streaming iPad. Keep the same session active during the sustained frame test. Changing connection methods starts a new renderer session.
