# WiredCast for Windows

WiredCast mirrors an iPad in one Windows window. USB-C and AirPlay have separate preview tabs. The USB engine runs inside WiredCast. A background UxPlay process supplies video and audio to the AirPlay tab.

## Install

Download the Windows setup ZIP from [Releases](https://github.com/wadud-abbasi/WiredCast/releases), extract it, and run **Install.cmd**. Approve the administrator prompt. Launch **WiredCast** from Start. Use **Settings → Apps → Installed apps → WiredCast** to uninstall. The setup downloads pinned dependencies and verifies their SHA-256 digests. Allow about 500 MB of downloads on the first installation. Windows x64, Apple Devices, and the Microsoft .NET Framework are required.

The application, USB driver helper, AirPlay host, GStreamer plugins, and third-party notices live under **%ProgramFiles%\WiredCast\0.2.0**. The Start menu shortcut points there. Build downloads and capture logs live under **%LOCALAPPDATA%\WiredCast**. Display settings are per user under **HKCU\Software\WiredCast**. The source checkout contains WiredCast code and setup scripts. The release includes the compiled AirPlay host. Building the same host from source requires Visual Studio C++ Build Tools with C++20 support. Run **Build.ps1** for a local build or **Install.cmd** for a machine installation.

## Connect

- **USB-C capture.** Connect and unlock a trusted iPad. Enable **USB capture**. When exactly one device is available, WiredCast selects it automatically. Use the device picker when several devices are attached. On first use open **Driver setup** to install the device-specific capture filter, then unplug and reconnect the iPad.
- **AirPlay on Ethernet or Wi-Fi.** Join the same local network and choose **WiredCast** in the iPad’s Control Center under **Screen Mirroring**. Windows Firewall allows the installed receiver on the local subnet.
- **Internet and mirroring over one USB cable.** On the tested iPad Air M3, choose **USB mode → Share PC internet over USB**. Approve elevation and follow the reconnect prompt. Windows shares its preferred Ethernet or Wi-Fi uplink over the iPad’s USB Ethernet adapter. Use the **AirPlay** tab and iPad Screen Mirroring while sharing. To switch back, choose **USB mode → Return to direct USB capture** and reconnect when prompted. Switching modes interrupts the current stream.

The network header reports the USB sharing configuration and iPad peer address first, followed by the laptop’s Ethernet and Wi-Fi LAN addresses. The default route identifies Windows’ preferred uplink. A lease confirms local addressing. To verify internet access from the iPad, turn off Wi-Fi and cellular and open a fresh site in Safari.

USB networking is experimental and limited to the tested Apple USB product ID 12AB. Setup uses the installed device-specific USB filter, Windows CDC-NCM driver and Internet Connection Sharing. It saves the affected device settings for restoration. A different existing ICS configuration is preserved. Switch back to direct capture before uninstalling if you enabled USB networking. A USB capture session and USB networking use different device configurations.

## Advanced settings

Click **Advanced…** to choose AirPlay resolution, frame rate, video/audio synchronization and extra UxPlay arguments. The FPS setting also controls the USB preview cap. Applying settings restarts the receivers. Supported extra arguments include overscan, BT.709, software decoding, audio latency and window/session behavior. WiredCast owns video/audio routing to its embedded previews.

## Diagnostics

**%LOCALAPPDATA%\WiredCast\Logs\capture.log** records device discovery, USB handshake, AirPlay startup, and frame counters. Run **Test-Receivers.py** with a live source, Python 3 and Bonjour's dns-sd.exe for discovery, RTSP and video checks. An empty preview in USB network mode should be tested through iPad Screen Mirroring. In direct capture mode, unlock the iPad and use **Retry** after a handshake failure.

## References

- [UxPlay](https://github.com/FDH2/UxPlay) provides the AirPlay receiver.
- [uxplay-windows](https://github.com/leapbtw/uxplay-windows) provides the supplemental playback, autodetect, level and volume plugins from its pinned Windows release.
- [USB Mirror v0.4.1](https://github.com/elghifari/USBMirror/tree/v0.4.1) provides the direct USB capture runtime and device driver utility.
- [iPhoneMirror v1.8.3](https://github.com/RayrenSX/iPhoneMirror/releases/tag/v1.8.3) provides the matching AirPlay host protocol, host source and UxPlay runtime. Build-Host.ps1 reproduces the WiredCast customizations using hash-verified upstream source.
- [Windows USB reverse-tethering experiment](https://github.com/0xaander/iphone-usb-reverse-tethering-windows) and [Microsoft's USB composite interface enumeration documentation](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/support-for-interface-collections) informed the separate USB networking mode.
