# WiredCast for Windows

Mirror an iPhone or iPad on your PC over USB-C, Ethernet or Wi-Fi. Use your Windows keyboard and mouse on the mirrored picture, or move the pointer across a monitor edge to control the physical device.

[Download for Windows x64](https://github.com/wadud-abbasi/WiredCast/releases/download/v1.0.2/WiredCast-Setup-1.0.2-x64.exe) · [ZIP and checksums](https://github.com/wadud-abbasi/WiredCast/releases/tag/v1.0.2) · [Quick start](#quick-start) · [User guide](https://github.com/wadud-abbasi/WiredCast/wiki)

<img src="docs/images/receiver.png" width="760" alt="WiredCast showing the receiver name and the three steps to start mirroring">

## How WiredCast compares

Use the same keyboard and mouse whether you're looking at the Windows preview or the device beside your monitor. On a supported iPad, one USB-C cable can carry the picture, input and your PC's internet connection.

✅ Documented support · 🟡 Related feature or partial support · — Not documented in the linked guides

| Windows feature for iPhone or iPad | WiredCast | [iPhoneMirror](https://github.com/RayrenSX/iPhoneMirror)<br>([Mirract](https://github.com/RayrenSX/iPhoneMirror/blob/main/docs/en/USER_GUIDE.md)) | [Mirrorly](https://github.com/AnasSAV/mirrorly/blob/HEAD/README.md) | [ZenLink](https://github.com/zenvyzenshiro/zenlink/blob/HEAD/README.md) | [iPhone Link](https://github.com/kelvindaniyar/iphone-link/blob/HEAD/README.md) |
| :--- | :---: | :---: | :---: | :---: | :---: |
| Screen mirroring over both USB and Wi-Fi | ✅ | ✅ | ✅ | ✅ | ✅ |
| Keyboard and mouse in the mirrored window | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Screen-edge KVM](kvm/README.md#choose-how-to-work) without mirroring | ✅ | — | — | — | — |
| [Per-device edge layout](docs/images/layout.png) with adjustable position and resistance | ✅ | — | — | — | — |
| [Separate windows for multiple devices](docs/Architecture.md#independent-receivers) at once | ✅ | ✅ | — | — | — |
| USB video on one device alongside LAN receivers | ✅ | — | — | — | — |
| [Wired Ethernet setup](https://github.com/wadud-abbasi/WiredCast/wiki/Connections) | ✅ | — | — | — | — |
| [Share PC internet over USB](docs/Architecture.md#automatic-usb-sharing) while mirroring | ✅ | — | — | — | — |
| Automatic USB and Wi-Fi switching for input | ✅ | — | ✅ | — | — |
| Two-way text clipboard | ✅ | ✅ | ✅ | 🟡 OCR | 🟡 OCR |
| Two-way image clipboard | ✅ | ✅ | ✅ | — | — |
| [Document clipboard](kvm/README.md#universal-clipboard) for PDFs and Word files | ✅ | — | ✅ | — | — |
| Drop files onto the mirrored window | ✅ | ✅ | ✅ | ✅ | — |
| [Video tuning UI](https://github.com/wadud-abbasi/WiredCast/wiki/Video-and-audio) for resolution, frame rate and decoder | ✅ | ✅ | — | — | — |
| [Developer tuning UI](docs/images/video.png) for custom AirPlay flags | ✅ | — | — | — | — |
| Live [KVM queue and send times](kvm/docs/FEASIBILITY.md#latency) at p50, p95 and p99 | ✅ | — | — | — | — |
| [Two-way speed test](https://github.com/wadud-abbasi/WiredCast/wiki/Clipboard-and-files#test-transfer-speeds) with an AirPlay recommendation | ✅ | — | — | — | — |

The columns link to the project guides reviewed on December 14, 2026. OCR reads visible text from the screen. A shared clipboard transfers the item you copied.

WiredCast has eight receiver slots. [Tests covered](docs/Test-results.md) one USB device alongside two LAN listeners. Eight simultaneous live streams remain unverified. USB internet sharing is experimental and depends on the device.

## Quick start

<img align="right" src="docs/images/tray.png" width="209" alt="WiredCast tray menu with Open WiredCast, Stop all KVM input and Help">

1. Run the Windows installer. For USB or keyboard control, install Apple Devices too.
2. Open WiredCast from Start or the tray. Connect both devices to the same local network, or use a supported USB data cable.
3. On the iPhone or iPad, open Control Center, tap Screen Mirroring and choose WiredCast.

[Installation and upgrades](https://github.com/wadud-abbasi/WiredCast/wiki/Installation) · [USB and LAN setup](https://github.com/wadud-abbasi/WiredCast/wiki/Connections)

<br clear="right">

## Work across devices

1. [Open separate windows](https://github.com/wadud-abbasi/WiredCast/wiki/Windows-and-startup) for up to eight receivers. Device 1 supports USB video. Additional devices use LAN. Press Alt+Enter for full screen.
2. [Set up KVM](https://github.com/wadud-abbasi/WiredCast/wiki/KVM) to click, drag, scroll and type. Apple input requires Developer Mode. Mirroring alone works without it.
3. [Share the clipboard](https://github.com/wadud-abbasi/WiredCast/wiki/Clipboard-and-files) to transfer text, images and files with one device at a time.

[Frequently asked questions](https://github.com/wadud-abbasi/WiredCast/wiki/Frequently-asked-questions) · [Documentation](https://github.com/wadud-abbasi/WiredCast/wiki/Documentation) · [Troubleshooting](docs/Troubleshooting.md) · [Build](docs/Build.md) · [Credits](docs/Dependencies.md)
