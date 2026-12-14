# USB display diagnostics

The probe checks the iPad side of a display connection. It never changes USB configurations, installs drivers, enables Developer Mode, mounts images, pairs devices or switches to a network-paired iPad. It does not capture input or write video. Its optional diagnostic window can show private on-screen content to people nearby.

## Build and run

1. Use Windows x64 and .NET Framework 4.8. In a checkout, open PowerShell at the repository root.
2. For device commands, use the existing KVM runtime. If it is missing, use **Set up input** under **Diagnostics** in KVM. This separate setup downloads the pinned dependencies. The two Windows network commands need no Python. USB Bonjour resolution requires the Windows Bonjour library.
3. Connect and unlock an already trusted iPad. Developer services require an appropriate signed developer image and Developer Mode on the tested device. CoreDeviceProxy is the iOS 17.4+ USB path. The pinned streaming client requires OS 27 or newer. A missing service or image is a blocker. No automatic setup is attempted.
4. Build the standalone probe and run its offline tests. A regular source build also puts this executable under the runtime's KVM directory.

~~~powershell
.\probe\Build.ps1 -Test
$probe = ".\probe\WiredCast.Probe.exe"
& $probe probe-device
& $probe probe-usb-network
& $probe list-services
& $probe list-displays
& $probe probe-airplay-extension
& $probe probe-display-streams
& $probe test-external-display
& $probe test-concurrent-streams
~~~

| Command | Interpretation |
| --- | --- |
| probe-device | USB fingerprints, trust, product, OS, developer mode and service presence. The Stage Manager hardware lookup covers iPad15,3 and iPad15,4 only. Unknown hardware needs a check against [Apple's list](https://support.apple.com/en-ie/105075). Active multitasking settings are not inferred. |
| probe-usb-network | Apple composite functions, current driver status codes, USB video devices, network adapters and established UxPlay TCP sockets. Compare the local USB addresses and interface index. Other receiver processes may also be listed. |
| list-services | Service names from this USB RSD connection. A name alone does not establish permission to invoke it. |
| list-displays | Current numeric IDs, type, active mode, primary flag, rotation and refresh. An inactive slot can have a cached native size. |
| probe-airplay-extension | Resolve the receiver on the selected Apple NCM interface only. Supply `--receiver "My receiver"` if renamed. A local TXT record verifies publication, not sender-side discovery or extension. |
| probe-display-streams | Service support description, raw feature value, server state, HID service IDs and blockers. |
| test-external-display | Preflight by default. With --live, request one temporary virtual output or capture a specified active ID. |
| test-concurrent-streams | Preflight by default. With --live, request primary and virtual or another active ID over the same tunnel. Check packet counts within the common interval. |

Device commands accept **--device** with the 16-character fingerprint printed by probe-device. They refuse ambiguous matches. The network probes require one active supported Apple NCM adapter. Review reports before sharing because they include local addresses, device fingerprints, adapter names and error messages. JSON exit code 0 means the requested inspection completed. A blocker or a failed live check returns 1. Invalid arguments return a nonzero status. The field **extended_desktop_verified** stays false even when media is flowing.

## Temporary experiments

Close other CoreDevice screen-sharing tools first. Keep WiredCast mirroring. Avoid sensitive content and camera or microphone use. Live tests can trigger the system screen-sharing indicator and temporarily affect those sensors. A busy media server blocks the test. The probe closes only its own sockets and control channels, then checks server status through a new USB connection. The daemon can take time to reclaim the session. Check the sharing indicator if a timeout, cable removal or process termination prevents verification.

~~~powershell
& $probe test-external-display --live
& $probe test-concurrent-streams --live
& $probe test-external-display --live --preview
& $probe test-external-display --live --secondary --preview
~~~

The two virtual requests use a fixed 1280 × 800 test mode. **--secondary** changes the requested mode string. Inspect the returned source before drawing conclusions. Packet sampling lasts approximately two seconds. **--preview** uses PyAV, Pillow and Tk to decode only the final stream into a view-only window for up to 120 seconds. Move, resize or maximize it normally. Press R to rotate and close the window to end the test. No KVM input is forwarded there. The existing Ctrl+Alt+Shift+Esc release remains available in KVM.

## Physical-device acceptance test

1. Record the current active IDs, USB adapter and receiver ports. Select USB-C explicitly on the main receiver. Confirm the primary picture updates and the iPad can see the receiver. Stop if a LAN path is selected.
2. Open two non-sensitive native apps, such as Clock and Calculator. Enable Windowed Apps or Stage Manager on the iPad. Check for an arrangement control and a move command before and during each preview test.
3. Move one app to the candidate display. Change the other app independently. Check the actual tablet, the original preview and the candidate simultaneously. Treat identical content or an app's presentation mode as failure.
4. Verify focus, pointer traversal, clicking and typing only on a genuine independent workspace with a verified input backend. The current probe intentionally cannot complete this step.
5. Close the candidate. Verify app return on the tablet, active IDs back to baseline, no test sessions, continued primary video and emergency release. Record any interruption. Never stop all media sessions to clean up a single test.
6. For a real connected monitor, first confirm the monitor shows a distinct app and a new nonzero physical mode. If USB data is still available, substitute its actual ID in the examples below. A disconnected USB data path is an inconclusive test. Never use an idle slot or assume the wired ID is always 2.

~~~powershell
$externalId = Read-Host "Active external display ID"
& $probe test-external-display --live --display $externalId --preview
& $probe test-concurrent-streams --live --display $externalId
~~~

This selects CoreDevice capture. A separate Valeria test requires a compatible direct-capture configuration and independent evidence that the physical monitor remains active. Do not change modes during a live sharing session. See [feasibility](../FEASIBILITY.md) and [protocol notes](../EXTERNAL_DISPLAY_RESEARCH.md).
