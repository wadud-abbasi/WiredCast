# Troubleshooting

| Main-page observation | What to check |
| --- | --- |
| Alt+Enter does nothing | Choose **Open in another window** first. Activate the separate window, then press **Alt+Enter**. Use **Esc** to return to windowed mode. |
| Pointer feels late | Use **Mirrored picture** on the matching iPad. On **Connection**, choose 500 Hz for the shortest motion interval. The timing line measures input dispatch. It excludes video encoding, decoding and display refresh. |
| Link test is missing | Open **KVM settings…**, choose **Clipboard**, then **Test link…**. Select an iPad on **Connection** first. |
| Repeated administrator prompt on USB | In the latest setup, choose **Yes** for **WiredCast USB sharing**. Use the same Windows account to install and open WiredCast. Select **Automatic connection** under **USB connection…**. Explicit changes to drivers and USB modes still require approval. |
| USB service is stopped | Normal between requests. If automatic sharing fails, check %ProgramData%\WiredCast-Network\mode.log and select **Retry**. |
| USB driver Code 22 | Choose **Enable iPad…** and approve the Windows prompt. This operation targets the iPad alone and preserves its mode configuration. |
| USB driver Code 10 | Windows detected the iPad and could not start its driver. In **USB connection…**, select **Return to direct USB capture** to restore the saved configuration. Check the child interfaces as well as the composite parent. |
| iPad absent | Complete any iPadOS update and unlock the device. Accept **Trust This Computer** if the iPad offers it. Windows can retain disconnected device entries from earlier ports. |
| USB network detected, preview empty | Choose the receiver from **Screen Mirroring** in **Control Center** on the iPad. Check the route in the header and open **Connection details** to check the USB address. |
| Screen Mirroring connects and closes within seconds | If the capture log reports non-H.264 video or a missing multi-codec feature, open **Receiver settings…** and set **Width** to **1920** and **Height** to **1080**. Choose **Apply**, then select WiredCast again on the iPad. This restarts the video receiver while keeping the USB internet-sharing session alive. |
| Bonjour missing | Check the actual interface shown in the header. A response on a WSL or VirtualBox interface does not establish discovery on Wi-Fi or USB. Campus networks can restrict multicast or communication between clients. |
| Sharing error `0x80040201` | Windows reported an unsuccessful ICS event notification. Check the actual public and private sharing roles, then the USB adapter's IPv4 address. WiredCast retries and verifies the roles. An unchanged role means that sharing failed. |
| Host internet works, iPad internet unknown | Turn off alternate internet paths on the iPad and request a fresh page in Safari. A Windows default route, USB address or receiver response alone cannot verify this. |
| Direct video stalls | Open the USB tab and check whether the frame count advances. Check the latest capture failure stage. Retry after the driver or trust state changes. |

## Reconnecting and changing ports

When switching docks, leave **Share internet from** set to **Automatic** in Receiver settings. Wait for Windows to obtain an IPv4 gateway, then check **Connection details** for the new upstream adapter and DHCP. A manually chosen adapter stays pinned. If Windows already has another NAT or an unrelated sharing assignment, WiredCast preserves it. Check `%ProgramData%\WiredCast-Network\mode.log` for the reason before choosing **Retry**.

Keep the iPad unlocked, approve the Windows prompt and wait for **ICS and DHCP** or **WinNAT and DHCP**. Select WiredCast in Screen Mirroring. For a repeatability check, load a fresh page in Safari with iPad Wi-Fi and cellular disabled and check that the USB-C frame count advances. Repeat on the other port, then switch back. Record the physical location path and adapter name for each run. A Thunderbolt port can enumerate the iPad as a USB device.

If mirroring works but Safari is offline, check the USB address and the SharedAccess listener with `Get-NetUDPEndpoint -LocalPort 67`. Use **Retry** when DHCP is missing. A saved ICS pair can survive after forwarding stops. WiredCast verifies DHCP on the selected USB address during setup. Leave the Windows WinNAT service running. Use only one sharing engine on the cable at a time.

## Logs and tests

The default logs are under `%LocalAppData%\WiredCast\Logs`. The native runtime writes **capture.log**, the connection manager writes **connections.log**, and the elevated helper records the physical USB path, transition ID, filter repair, mode response, adapter state and sharing result in **mode.log**. Logs may include device identifiers and local addresses.

Run these commands in the source folder or extracted setup ZIP.

```powershell
.\Tests\Test-Regression.ps1
python Tests\Test-AirPlayDecoder.py "$env:ProgramFiles\WiredCast\1.0.2\AirPlay" --require-gpu
python Tests\Test-Receivers.py --interface "Wi-Fi" --discovery-only
python Tests\Test-Receivers.py --interface "Wi-Fi"
python Tests\Test-VideoStability.py --minutes 15
.\Tests\Test-UsbStability.ps1 -Minutes 30
```

The decoder test requires FFmpeg. The discovery test requires Bonjour's dns-sd utility. Substitute the actual USB Ethernet interface alias to test the cable. The live tests need an awake, streaming iPad. Keep the same session active during the sustained frame test. Changing connection methods starts a new renderer session.
