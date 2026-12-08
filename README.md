# WiredCast for Windows

WiredCast mirrors an iPad in one Windows window. USB-C and AirPlay have separate preview tabs. The USB engine runs inside WiredCast. A background UxPlay process supplies video and audio to the AirPlay tab.

## Install

Download **WiredCast-Setup-0.3.0-x64.exe** from [Releases](https://github.com/wadud-abbasi/WiredCast/releases), close any running copy and launch setup. Approve the Windows administrator prompt, then open **WiredCast** from Start. Run the same installer to update or repair the installation. The ZIP provides the same setup through **Install.cmd**, together with the source, compiled application and tests. Use **Settings → Apps → Installed apps → WiredCast** to uninstall. The installer retrieves pinned dependencies and checks SHA-256 digests. Allow about 500 MB for the first download. The app requires Windows x64, Apple Devices and .NET Framework.

The application, USB driver helper, AirPlay host, GStreamer plugins, and third-party notices live under **%ProgramFiles%\WiredCast\0.3.0**. The Start menu shortcut points there. Build downloads and capture logs live under **%LOCALAPPDATA%\WiredCast**. Display settings are per user under **HKCU\Software\WiredCast**. The source checkout contains WiredCast code and setup scripts. The release includes the compiled AirPlay host. Building the same host from source requires Visual Studio C++ Build Tools with C++20 support. Run **Build.ps1** for a local build or **Install.cmd** for a machine installation.

## Connect

| How the iPad connects | What WiredCast does |
| --- | --- |
| USB-C cable to a USB or Thunderbolt port | The installed app offers administrator elevation to share the laptop's Ethernet or Wi-Fi uplink with the supported iPad. Once the USB network comes up, choose **WiredCast** in iPad **Control Center → Screen Mirroring**. Video and internet use the same cable. |
| Ethernet, Wi-Fi or a laptop hotspot with no USB cable | Choose **WiredCast** under **Screen Mirroring**. The iPad keeps its existing network connection. |
| Direct USB capture | Choose **USB mode → Return to direct USB capture**. To make this the default, select **DirectCaptureOnly** in **Advanced → Connection and recovery → USB-C connection**. Unlock and trust the iPad. Its preview opens on the USB-C tab. |

USB networking is experimental and device-specific (Apple product ID 12AB). The app monitors it separately from direct capture. If setup fails, it attempts to restore the previous driver values and resume capture. Check the driver, frame counter and internet status independently. Host-side sharing does not prove that the iPad is using it. To check on the iPad, turn off other network paths and load a fresh web page. Approve any Apple trust prompt on the iPad.

If Windows refuses ICS, **USB mode → Test WinNAT sharing over USB…** tries a private IPv4 subnet and a single DHCP lease on the Apple USB interface. Use this option with a connected, unlocked iPad. It requires administrator approval and a default Ethernet or Wi-Fi uplink. It stops if an existing WinNAT configuration, DHCP server or subnet would conflict. Closing WiredCast ends the trial. An iPad internet check and a live mirroring session are still needed to validate this method on your hardware.

## Advanced settings

Click **Advanced…** to choose AirPlay resolution, frame rate, video/audio synchronization and extra UxPlay arguments. The frame rate also controls the USB preview cap. Applying settings restarts the receivers.

- **Direct USB decoder** offers Automatic, Prefer GPU and Software compatibility.
- **AirPlay decoder → Prefer GPU when available** lets GStreamer select a compatible H.264 decoder, including Direct3D 11 on Windows. This applies to AirPlay over Ethernet, Wi-Fi and a USB network link. Leave it unchecked for the bundled software decoder.
- **Playback volume** applies to both transports. Set it to zero to mute.

The **Connection and recovery** tab controls receiver name, preferred internet-sharing uplink, direct USB projection mode, renderer color, automatic reconnection, preview selection and connection logging. Use **Windows audio output** for Windows per-app playback routing. **Restore defaults** previews the defaults; **Apply** saves them. The embedded renderer reports resolution, frame count, measured FPS and latency when available.

## Diagnostics

**%LOCALAPPDATA%\WiredCast\Logs\capture.log** records device discovery, USB handshake, AirPlay startup, and frame counters. Run **Test-Receivers.py** with a live source, Python 3 and Bonjour's dns-sd.exe for discovery, RTSP and video checks. An empty preview in USB network mode should be tested through iPad Screen Mirroring. In direct capture mode, unlock the iPad and use **Retry** after a handshake failure.

If the header reports **Windows Code 22**, the iPad USB device is disabled. Choose **Enable iPad…** and approve the administrator prompt. After direct capture is restored, you can switch back to sharing PC internet if desired.

To test AirPlay decoding independently of an iPad, run `python Test-AirPlayDecoder.py "C:\Program Files\WiredCast\0.3.0\AirPlay" --require-gpu` with FFmpeg on your PATH. It sends a 12-frame H.264 clip through software, automatic and Direct3D 11 decoding and checks the frame data for the preview. Omit `--require-gpu` on PCs without a compatible GPU.

See [Architecture](Architecture.md) for transport selection and recovery, [Troubleshooting](Troubleshooting.md) for driver and sharing errors, and [hardware test results](Test-results.md) for the tested paths and limitations.

## References

- [UxPlay](https://github.com/FDH2/UxPlay) provides the AirPlay receiver.
- [uxplay-windows](https://github.com/leapbtw/uxplay-windows) provides the supplemental playback, autodetect, level and volume plugins from its pinned Windows release.
- The [MSYS2 UCRT64 GStreamer plugins](https://packages.msys2.org/package/mingw-w64-ucrt-x86_64-gst-plugins-bad) provide the matching 1.28.3 Direct3D 11 decoder and support libraries.
- [USB Mirror v0.4.1](https://github.com/elghifari/USBMirror/tree/v0.4.1) provides the direct USB capture runtime and device driver utility.
- [iPhoneMirror v1.8.3](https://github.com/RayrenSX/iPhoneMirror/releases/tag/v1.8.3) provides the matching AirPlay host protocol, host source and UxPlay runtime. Build-Host.ps1 reproduces the WiredCast customizations using hash-verified upstream source.
- [Windows USB reverse-tethering experiment](https://github.com/0xaander/iphone-usb-reverse-tethering-windows) and [Microsoft's USB composite interface enumeration documentation](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/support-for-interface-collections) informed the separate USB networking mode.
