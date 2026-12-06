# WiredCast for Windows

WiredCast starts two receivers from one window. Use **Screen Mirroring** on the iPad to reach UxPlay over a shared Ethernet LAN. Plug a trusted iPad into a USB data port for USB Mirror. The Windows computer displays the iPad screen.

## Set up

1. Install [uxplay-windows](https://github.com/leapbtw/uxplay-windows) in its default folder, including Bonjour. This launcher was tested against wrapper 1.72.1-3 and UxPlay 1.72.
2. Install [Apple Devices](https://apps.microsoft.com/detail/9NP83LWLPZ9K). Connect and unlock the iPad and accept **Trust** when asked.
3. Clone this repository with `git clone --recurse-submodules`, or download the WiredCast release ZIP and extract it. From that folder run `.\Build.ps1` in PowerShell. The build uses the Windows x64 .NET Framework compiler and obtains [USB Mirror 0.4.1](https://github.com/elghifari/USBMirror/releases/tag/v0.4.1), checking its SHA-256 before use.
4. On first use open USB Mirror, select **Tools → Driver setup** and install the capture filter for your device if prompted. Reconnect the unlocked iPad after installation. An administrator must approve changes to the driver.
5. Open **WiredCast.exe**. It reuses running receivers. It requests USB capture when USB Mirror enables Connect for one detected device. With multiple devices, choose one in USB Mirror and press **Connect USB**. The receiver provides its own preview, device selection, audio controls and reconnect behavior. Closing WiredCast leaves the receiver applications available. Use their own quit controls to end them.

The launcher integrates the two unmodified receiver programs. USB automation targets the native controls in the pinned USB Mirror version. To copy the launcher, binaries, documentation and pinned USB Mirror source beside an existing UxPlay installation, build from a recursive clone, then run **Install-ProjectCopy.ps1** from that checkout in an administrator PowerShell. Its destination is the new **WiredCast** subfolder of the installation.

## Connections

| Mode | Required path | How to verify |
| --- | --- | --- |
| AirPlay | Both devices can reach each other and discover Bonjour services on the LAN | Select the receiver on the iPad and look for moving video in the UxPlay window. |
| Direct USB capture | Apple device support, trusted USB data connection, loaded capture filter | Look for advancing frames in USB Mirror Preview with iPad Wi-Fi off. |
| Internet on iPad over Ethernet | A working network interface on the iPad, such as its own USB-C Ethernet adapter connected to the switch | Disable iPad Wi-Fi and cellular, then load a fresh site on the iPad. |

USB capture carries video and audio using Apple's USB capture interface. It does not configure IP routing. A Thunderbolt connector alone does not establish an IP network adapter between the iPad and Windows. Windows can briefly enumerate Apple Ethernet or NCM functions while the device switches USB configurations. A device entry alone does not establish a route for iPad internet traffic. WiredCast leaves Windows Internet Connection Sharing and network bridge settings alone. Apple's Personal Hotspot shares cellular service in the iPad-to-PC direction. [Apple Personal Hotspot](https://support.apple.com/en-gb/111785) · [Apple USB-C Ethernet adapters](https://support.apple.com/en-gb/108894)

## Verify a build

Run `python Test-Receivers.py` on Windows with Python 3, Bonjour's `dns-sd.exe`, both receivers running and the iPad unlocked and streaming. It resolves AirPlay advertisements on gateway-connected Ethernet interfaces, checks that the port belongs to UxPlay, sends an RTSP OPTIONS request, and watches for two new, increasing preview render counts. Exit code zero requires both checks to pass. The Ethernet check originates on Windows. Use an iPad on the actual LAN to test switch discovery and remote video. The test reads the local capture log without sending its contents elsewhere.

If USB Mirror sees the iPad but video stalls, look in `%LOCALAPPDATA%\USBMirror\Logs\capture.log`. A successful interface claim followed by a bulk-read timeout or “no PING” means the handshake stopped before any video arrived. Unlock the iPad, reconnect with a known-working data cable or port and use **Connect USB** to retry. If a filter was just installed, unplugging and reconnecting loads it into the active device stack.

## Source

**WiredCast.cs** contains the launcher. **Build.ps1** builds the Windows executable and prepares the pinned USB receiver. The **upstream/USBMirror** Git submodule references the upstream source and its license. Install UxPlay from the distributor linked above.
