# Runtime dependencies and acknowledgments

- [UxPlay](https://github.com/FDH2/UxPlay) provides the AirPlay receiver.
- [uxplay-windows](https://github.com/leapbtw/uxplay-windows) provides the supplemental playback, autodetect, level and volume plugins from its pinned Windows release.
- The [MSYS2 UCRT64 GStreamer plugins](https://packages.msys2.org/package/mingw-w64-ucrt-x86_64-gst-plugins-bad) provide the matching 1.28.3 Direct3D 11 decoder and support libraries.
- [USB Mirror v0.4.1](https://github.com/elghifari/USBMirror/tree/v0.4.1) provides the direct USB capture runtime and device driver utility.
- [iPhoneMirror v1.8.3](https://github.com/RayrenSX/iPhoneMirror/releases/tag/v1.8.3) provides the matching AirPlay host protocol, host source and UxPlay runtime. scripts/Build-Host.ps1 reproduces the WiredCast customizations using hash-verified upstream source.
- [Windows USB reverse-tethering experiment](https://github.com/0xaander/iphone-usb-reverse-tethering-windows) and [Microsoft's USB composite interface enumeration documentation](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/support-for-interface-collections) informed the separate USB networking mode.

### Source and license review for USB-C mirroring

| Reviewed source | License at reviewed revision | Use in WiredCast |
| --- | --- | --- |
| [EthUsbTether b4ce4d5](https://github.com/Kihamda/EthUsbTether/tree/b4ce4d5) | MIT | Compared the documented ICS error 0x80040201 with local HomeNet roles. The helper verifies adapter identity and private-role ownership before any repair. |
| [Windows reverse tethering 583e10b](https://github.com/0xaander/iphone-usb-reverse-tethering-windows/tree/583e10b) | MIT | Reviewed configuration switching and composite enumeration. WiredCast derives configuration indices from the attached device descriptors. |
| [MirrorDock a9ac769](https://github.com/bestkakkoii/MirrorDock/tree/a9ac769) | GPLv3 at repository root | Reviewed direct capture as a separate operating mode. |
| [iPhoneMirror 6ad1317](https://github.com/RayrenSX/iPhoneMirror/tree/6ad1317) | GPLv3 at repository root, component-specific terms apply | Reviewed receiver and host design. The build uses the pinned host described above. The optional iUsbBridge is excluded. |
| [usbmuxd 78a75a3](https://github.com/libimobiledevice/usbmuxd/tree/78a75a3) | Choice of GPLv2 or GPLv3, with LGPL terms for utility files | Reviewed Apple USB multiplexing. CDC-NCM carries the IP traffic. |
| [UxPlay aec205d](https://github.com/FDH2/UxPlay/tree/aec205d) | GPLv3, with individual source notices | The build patches transport and multicast interface selection and packages the corresponding source. |

See also [iPadKVM licenses](../iPadKVM/licenses/THIRD_PARTY_LICENSES.md).
