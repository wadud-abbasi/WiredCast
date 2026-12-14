# Runtime dependencies and acknowledgments

- [UxPlay aec205d](https://github.com/FDH2/UxPlay/tree/aec205d49302df8d4eb291b9e927ed428b2d0166) provides the AirPlay receiver.
- [uxplay-windows](https://github.com/leapbtw/uxplay-windows/releases/tag/2.0.0.1736) provides the supplemental playback, autodetect, level and volume plugins from its pinned Windows release.
- The [MSYS2 UCRT64 GStreamer plugins](https://packages.msys2.org/package/mingw-w64-ucrt-x86_64-gst-plugins-bad) provide the matching 1.28.3 Direct3D 11 decoder and support libraries.
- [USB Mirror v0.4.1](https://github.com/elghifari/USBMirror/tree/v0.4.1) provides the direct USB capture runtime and device driver utility.
- [iPhoneMirror v1.8.3](https://github.com/RayrenSX/iPhoneMirror/releases/tag/v1.8.3) supplies the Windows playback runtime. The build replaces the receiver with the patched UxPlay build.
- [USBMirror capture engine](https://github.com/elghifari/USBMirror/tree/dccb2bcd29f672d0c7b6af9997bde7b60c9ab025/third_party/capture-engine/src) supplies the AirPlay host and protocol source. [Build-Host.ps1](../scripts/Build-Host.ps1) verifies and adapts those sources.
- [pymobiledevice3](https://github.com/doronz88/pymobiledevice3/tree/0998aed47f98bf952f7b4bbc3369b73d2185f169) supplies the Apple transport used by KVM. See [pinned dependencies](../kvm/requirements.txt) and [KVM credits](../kvm/licenses/THIRD_PARTY_LICENSES.md) for details, including Mirrorly.
- [Apple Screen Mirroring](https://support.apple.com/en-us/102661) describes device-side discovery. [Microsoft Windows NAT](https://learn.microsoft.com/en-us/windows-server/virtualization/hyper-v/setup-nat-network) describes host networking constraints.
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

See also [KVM licenses](../kvm/licenses/THIRD_PARTY_LICENSES.md).
