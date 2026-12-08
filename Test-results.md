# WiredCast 0.3.0 validation

Tests used Windows x64 and an iPad Air (iPad15,3). Some tests used a build from the source checkout before the installer was exercised. A passing Windows listener test establishes reachability from the host. It does not establish a session from an iPad.

| Test | Observed result |
| --- | --- |
| Direct USB capture on the laptop Thunderbolt port | Live iPad home screen in the embedded USB preview. The on-screen sample reported 2360 × 1640, 42 fps and 8.4 ms. A separate renderer check observed the frame counter advance from 2700 to 3000. |
| Sustained direct video | The 15-minute test did not pass. The frame counter reached 7500 after two minutes of monitoring, then the renderer session restarted. A later test also encountered a gap without new frames. |
| Wi-Fi AirPlay discovery | Local Bonjour lookup and RTSP OPTIONS succeeded on Wi-Fi after scoped registration. Before the fix, the receiver could appear only on a virtual adapter. Remote Wi-Fi video was not independently verified in this run. |
| Ethernet AirPlay | Earlier host tests returned RTSP 200 on two Ethernet addresses. A current-version iPad video session over LAN Ethernet still needs verification. |
| Receiver availability through a rolling update | 29 of 31 local RTSP probes succeeded over 900 seconds. Two connection refusals occurred while the receiver builds were being changed. This was a host availability measurement. |
| USB network initialization | Windows brought the Apple CDC-NCM adapter up over the USB cable after a software mode transition. Its presence was intermittent. |
| Wi-Fi-to-USB ICS | Windows did not confirm either the public Wi-Fi role or the private USB role in separate trials. Reversing the order and restarting SharedAccess did not establish sharing. Rollback ran. |
| Ethernet-to-USB ICS | The iPad user previously confirmed Safari access with Wi-Fi off on an earlier build. This release needs a fresh iPad-side check. |
| WinNAT | Windows created an active temporary /24 NAT and removed it after the preflight. Synthetic DHCP offer and acknowledgement, client filtering and a Windows interface-scoped socket round trip passed. An iPad DHCP lease and internet access over WinNAT remain unverified. |
| Simultaneous iPad video and internet over USB | Not verified for this release. It requires both advancing AirPlay frames and an iPad-side internet request over the same USB network. |
| Recovery and coexistence | One deliberately terminated idle receiver was replaced; a second launcher did not produce a second steady-state receiver. The regression suite checked bounded retries and duplicate USB device IDs. |
| Install and settings | Program Files installation, uninstall registration and startup were observed. The regression suite verified saved settings, defaults, invalid settings recovery and typed USB registry restoration. |
| Decoding | The software, automatic and Direct3D 11 AirPlay pipelines each decoded all 12 synthetic H.264 frames. |

To repeat a live test, use the interface-specific commands in [Troubleshooting](Troubleshooting.md). During a sustained video test, leave the iPad awake, keep the same connection method selected and watch for counter resets.
