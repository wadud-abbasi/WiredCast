# Validation record

## 1.0.2

The tray harness clicked all three Help links and inspected their launch requests. Each request used the Windows default HTTPS handler with the intended GitHub wiki URL. The harness also checked that the tray has no duplicate KVM settings item and that Stop all KVM input still reaches the managed controller.

## 1.0.1

The Windows form tests checked the USB reminder inside the preview, its timed fade and immediate removal when switching to Device 1. The hint did not block tab changes or close a detached window. The sign-in test checked the task identity and launch options without changing scheduled tasks. The [multi-USB study](Multi-USB.md) documents the separate experimental probe.

## 1.0.0

| Area | Evidence and scope |
| --- | --- |
| Windows receiver | The regression suite passed, including driver-state restoration. The panel harness rendered 14 screenshots from Windows forms using sample settings. It exercises device switching, window ownership and startup without using a private screen image. |
| Startup | The tray and standby forms stayed hidden in the harness. The shared menu delivered Stop to the managed KVM form. The logon task test checks the limited interactive definition in memory. A real sign-in after installation remains unverified. |
| Rotation | The 1.0 Windows runtime decoded all 48 synthetic frames across four successive frame sizes in each of avdec_h264, decodebin and d3d11h264dec. This tests the decoder separately from live AirPlay. |
| KVM | 54 simulated C# checks and 25 Python tests passed. The earlier physical USB trial confirmed automatic control on connection. The Messages document-paste change has offline coverage only. App support for pasted attachments varies. |
| Display diagnostics | 10 offline tests passed. On an M3 iPad Air two developer outputs showed the same apps. No independent desktop appeared. |
| Scope | One physical USB device and additional LAN listeners were exercised during development. Simultaneous physical streams on several devices, iPhone compatibility across models and an elevated 1.0 upgrade on a clean PC remain unverified. |

[Release notes](Release-1.0.md) · [Build and test commands](Build.md)

## 0.4.0 release candidate

| Area | Observed result |
| --- | --- |
| Concurrent receivers | Two LAN instances launched alongside the USB receiver. WiredCast-2 and WiredCast-3 opened separate listeners on TCP 18021 and 18031 with distinct AirPlay identities. This checks the host side only. |
| Preview and input | Windows form tests preserved the rendering handles and checked picture bounds during resize, detachment and return. The KVM reader selected each marked screen and ignored an unassigned screen. |
| Input and files | 45 simulated C# checks and 22 Python tests passed. During development, a USB Word document matched the original bytes in both drag directions using Windows OLE test windows. |
| Installation | A clean per-user environment installed the pinned dependencies and passed the Python suite. The host already had Python 3.12 and cached packages available. |

Still to verify on hardware are simultaneous live video and control from multiple iPads, moving a running native stream between monitors at different scale factors, and a full elevated upgrade on a clean Windows system. The number of supported window slots is a software limit, not a throughput measurement.

## Earlier hardware results

### WiredCast 0.3.0 validation

Tests used Windows x64 and an iPad Air (iPad15,3). Some tests used a build from the source checkout before the installer was exercised. A passing Windows listener test establishes reachability from the host. It does not establish a session from an iPad.

The first table describes the original 0.3.0 validation. The dated sections below record subsequent fixes and hardware retests.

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
| Simultaneous iPad video and internet over USB | The initial run lacked an overlapping iPad-side request. The December 10 retest below verified both Safari access and advancing AirPlay frames. |
| Recovery and coexistence | One deliberately terminated idle receiver was replaced; a second launcher did not produce a second steady-state receiver. The regression suite checked bounded retries and duplicate USB device IDs. |
| Install and settings | Program Files installation, uninstall registration and startup were observed. The regression suite verified saved settings, defaults, invalid settings recovery and typed USB registry restoration. |
| Decoding | The software, automatic and Direct3D 11 AirPlay pipelines each decoded all 12 synthetic H.264 frames. |

To repeat a live test, use the interface-specific commands in [Troubleshooting](Troubleshooting.md). During a sustained video test, leave the iPad awake, keep the same connection method selected and watch for counter resets.
## December 7 USB-C investigation

Times below are Eastern. These observations are from this iPad and host. Adapter names and configuration indices are observations, not defaults to apply to another device.

| Time | Evidence and result |
| --- | --- |
| Baseline | Ubuntu on WSL 2 reached HTTPS with HTTP 200. HomeNet retained an ICS private role on Ethernet 10 even though Get-NetAdapter -IncludeHidden did not list it. Its connection GUID mapped to an absent Apple CDC-NCM child in the registry. Ethernet 4 already held the public role. |
| Initial USB audit | The composite parent used usbccgp, AppleLowerFilter below it and libusb0 above it. Separate UsbNcm, Netaapl and WPD children reported Code 10. The NCM data child reported Code 28. No present device had Code 22. SetupAPI recorded Windows selecting oem120.inf for the ungrouped MI_02 child. |
| First combined session | GET_MODE returned 3.3.3.0 with four configurations. SET_MODE 3 exposed a fifth, with two NCM control/data pairs and no Valeria interface. The primary grouped function came up as Ethernet 13, interface 5. Targeted HomeNet repair succeeded without restarting SharedAccess. The host acquired 192.168.137.1. |
| 20:05–20:07 | The user returned an iPad Safari screenshot showing a Cloudflare response at 20:05:35. UxPlay had USB-scoped IPv6 connections on TCP 7000 and 7100 and the first rendered frame at 20:05:55. The frame count reached 1200. The timestamp in the screenshot preceded video by 20 seconds. A fresh overlapping internet request still needs independent verification. |
| Stability attempt | The 30-minute monitor stopped early after 60 seconds without a new logged counter. The renderer logs sample every 300 frames. The log gap alone does not identify a stall on a stationary iPad screen. |
| Reconnect failure | The iPad returned to its initial descriptor set on reset while Windows retained the appended configuration index. The composite parent then reported Code 10. Kernel-PnP event 225 named AppleMobileDeviceProcess as the process vetoing several software restarts. |
| Rollback and direct fallback | Restored the saved driver settings and verified that the original public and private HomeNet GUIDs returned. WSL again returned HTTP 200. Direct capture decoded more than 2600 frames at 2360 × 1640. ICS left a manual address on the disconnected target NIC, so full rollback was not yet established. |
| 20:16–20:18 | A repeat reached USB Ethernet but the sharing preflight stopped at that retained address. A later attempt failed earlier, with parent Code 10 before sharing started. Added separate logging for restart, descriptor settling, SET_MODE acknowledgement, grouped adapter arrival, upstream sharing and rollback. |

## December 10 reconnect investigation

The iPad user reported continuous playback beyond 30 minutes in the December 7 test. The automated log stopped during a 35-second interval with a stationary counter, so the duration is user-confirmed. Do not infer a 30-minute automated pass from that file.

| Stage | Observation | Outcome |
| --- | --- | --- |
| Older reconnect attempts | On December 8 and 10, Ethernet 13 reached Up before the helper rejected a different selected uplink and restored the driver. Later attempts stopped at the missing parent filter. | Two independent failure paths. |
| 21:06–21:07 Eastern | On the non-Thunderbolt port, the installed, signed libusb0 driver was absent from the composite parent filter list. Scoped repair restored GET_MODE and grouped USB Ethernet. HomeNet still reported public Ethernet 4 and private Ethernet 13. | The iPad mirrored while Safari reported offline. The host had no UDP 67 listener and the DNS query to the USB gateway timed out. |
| 21:09–21:12 Eastern | Rebinding the selected pair brought back the SharedAccess DHCP socket on 192.168.137.1 and DNS replies. The iPad user confirmed a fresh Safari page with Wi-Fi and cellular off during mirroring. UxPlay used TCP 7000 and 7100 on USB interface 5. The new preview advanced from 300 to 1,200 frames. | Simultaneous Safari internet and USB AirPlay confirmed after routing repair. WSL Ubuntu HTTPS returned 200 before and after. |
| WinNAT | The earlier preflight created and removed a temporary NAT. The December 10 inventory showed WSL on HNS ICS, no NetNat object, and no WiredCast DHCP helper. | Windows WinNAT service running. No live WinNAT iPad lease established. |

## Reconnect and LAN verification, December 10–11

| Test | Windows observation | iPad observation |
| --- | --- | --- |
| Same USB-C port, December 10 | Ethernet 13 returned with a live SharedAccess DHCP binding. After a transient socket error 10049, the receiver recovered and rendered over 600 frames. | User confirmed both Safari and mirroring after reconnecting. |
| Move to Thunderbolt | Session c401ad07 enumerated through USB root port 2. Ethernet 13 reached Up, reused the live DHCP binding, and carried TCP 7000 and 7100. | User confirmed the session worked on Thunderbolt. |
| Unplug and use LAN | Ethernet 4 passed discovery and RTSP with the cable out. The public and private HomeNet roles matched the pre-unplug snapshot. | User confirmed live mirroring over the Windows mobile hotspot. |
| December 11 reconnect after receiver update | Session ff7c0528 reached Ethernet 13 on interface 5 at 16:44:27 Eastern. SharedAccess held the DHCP binding. At 16:47 both AirPlay TCP connections used link-local addresses scoped to interface 5. The Direct3D preview had rendered 2,100 frames. WSL Ubuntu HTTPS returned 200. | Device-side browsing and sleep/wake observations pending for this round. |

The host and iPad evidence for simultaneous internet and video is recorded in the December 10 repair above. The 30-minute duration was reported by the user. The optional WinNAT path has only a host preflight and DHCP tests. Complete rollback still requires comparing the restored private adapter address with its pre-test snapshot.

## December 11 reboot and sleep/wake retest

Windows last booted at 08:31 Eastern. At 17:11 both AirPlay connections were on USB interface 5. Ethernet 4 returned HTTP 200 and SharedAccess had DHCP bound to the USB gateway. A DNS query to the gateway from Windows failed while the same query succeeded against the upstream router. At 17:13 the selected ICS pair was rebound and DHCP returned. The Windows-to-gateway DNS probe still failed afterward. That probe alone cannot confirm the outcome for an iPad DNS client. WSL returned HTTP 200 after the repair.

The installed InternetMode.ps1 and Uninstall.ps1 matched the workspace rollback scripts after the administrator update. The laptop supports Modern Standby. Use Kernel-Power events 506 and 507 to identify sleep entry and exit, then match subsequent USB sockets and rendered frames to a fresh Safari request on the iPad.

At 17:16 the dock re-enumerated the iPad in Mode 3 and Ethernet 13 returned. The iPad at 192.168.137.130 answered IPv4 ping, AirPlay used USB IPv6 and the preview advanced to 3,600 frames. The user reported Safari still failed with Airplane Mode on and with Airplane Mode off and Wi-Fi disabled. The iPad Settings sidebar showed no Ethernet control. The limited DHCP trace captured two host-originated packets and no iPad DHCP options. A destination-specific trace did not establish forwarding from the iPad. Rebinding ICS based on a Windows-to-gateway DNS probe did not resolve this failure, so the revised script reserves forced rebinds for an explicit repair.

## December 11 evening test with the dock uplink

Ethernet 4 used the ASIX USB Ethernet controller on the dock. The iPad was on controller 1400, root port 2, previously identified as the laptop Thunderbolt port. The two devices had different USB paths. The USB network was CDC-NCM Mode 3. At 21:51 the iPad answered IPv4 ping while the user reported Safari offline. The host DHCP listener and active IPv6 AirPlay session were insufficient to establish internet access.

The live handoff suspended only the journaled private role and waited for SharedAccess to release port 67. The first trial exposed a gateway address lost on adapter restart. The helper restored ICS, then the corrected build restarted the adapter before assigning the gateway and waited for the Preferred address state.

At 21:55 the USB DHCP server acknowledged 192.168.226.2. The user confirmed a fresh Cloudflare page on the mirrored screen. Both receiver connections used USB interface 5 and the renderer reached 600 frames. At 21:57 the receiver restarted with a new process ID and selected WinNAT automatically. A second session issued another lease. Ubuntu HTTPS returned 200. WiredCast has no WSL runtime dependency.
