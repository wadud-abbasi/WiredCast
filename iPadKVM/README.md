# iPadKVM for WiredCast

Control the physical iPad with a Windows keyboard and mouse. The iPad runs its own apps. The Windows app uses the native iPadOS pointer. It does not install a virtual monitor, replace drivers, send touch gestures or use Bluetooth.

## Choose how to work

| Control through | How input changes hands |
| --- | --- |
| **WiredCast preview** | Bring WiredCast to the foreground and move over the live picture. The picture maps to the whole iPad. Move off the picture to use Windows again. Tabs, settings, black bars and other windows remain local. This mode leaves the Windows pointing arrow available for aiming. |
| **Physical iPad edge** | Drag the iPad next to the relevant screen under **Layout**. Push through the shared edge, then move back across the opposite iPad edge. The Windows cursor is confined and hidden during control. No receiver or mirroring session is required. |

Use **Stop** to change modes or settings, then **Start control**. No shortcut is needed to cross. To stop capture in an emergency press **Ctrl+Alt+Shift+Esc** while the iPad owns input, or use **Stop input** from the notification icon. F12 can replace Esc. The window close button minimizes to the tray. Use **Exit** on the icon to shut down. **Open at sign-in** opens settings without arming control.

### Universal Clipboard

Open **iPadKVM settings…** in WiredCast. If connected, choose **Stop**. Select the iPad, open **Clipboard**, check **Universal Clipboard**, and choose **Start control**. Sharing is off by default and tied to the selected device. It works in either control mode over USB or Paired LAN. Serial and mock links do not carry clipboard data.

Only new copies sync. Both clipboards can be replaced while connected, even when Windows has focus. A copy can contain passwords or private data. Stop control to pause sharing. To turn it off for subsequent sessions, uncheck it and start control again. The status line shows the last transfer or a reason for skipping the copy.

- Copy plain text in either direction. To transfer files, copy in Explorer or the iPad Files app, wait for the status to update, and paste into a writable folder on the other device.
- The limit is 32 regular files and 32 MiB per transfer including archive overhead. Copy folders as ZIP files. Windows sends common single files such as PDFs, images and Office documents directly. Other formats and multiple files travel in a ZIP that preserves their names. Open the ZIP in Files to extract it.
- Windows bitmaps and copied PNGs transfer as PNG. For a single supported picture from the iPad, Windows offers a file and image formats for pasting into an editor. HEIC-only and very large pictures may arrive as files only.
- Apps may supply only a local reference or a promise. The companion accepts supported inline data and never opens a path provided by the iPad. Plain text representations paste as text. Filenames may be assigned by the receiving app.
- Windows stages incoming files under `%LOCALAPPDATA%\WiredCast\iPadKVM\Clipboard`. Paste them elsewhere to keep them. On startup of a sharing session the companion removes staged copies older than 24 hours. The app does not log clipboard contents.

### Drag files between Windows and iPad

Enable **Universal Clipboard** and start control on the selected iPad. The [Mirrorly workflow](https://github.com/AnasSAV/mirrorly/blob/main/docs/wiki/Files-and-Clipboard.md) inspired this design. Windows handles the drag gesture. The iPad receives clipboard items and, if configured, saved documents. The drop coordinates do not select an iPad app or folder.

- **To iPad** — Drag up to 32 local files (32 MiB total) from Explorer onto the live picture or **Drop files to send**. The button shows **Release to send** over a target. A drop replaces the iPad clipboard. For documents, use Paste in a writable Files folder or an app that accepts the format. Drops send separate items. Zip folders first.
- **Photos and videos** — Focus the destination on the iPad first. For a media-only drop, iPadKVM requests Paste with Command+V by default. The app decides whether to accept it. Turn off **Paste dropped photos and videos into the open iPad app** for manual paste.
- **Save documents by name** — The default is **Clipboard only**. To also save documents, choose **Stop**, open **Clipboard** and select **Find apps**, select an app that offers file sharing and choose **Start control**. Look under the selected app’s **WiredCast** folder in **On My iPad**. Existing files are kept and duplicates receive a suffix. If saving fails, check the folder before retrying.
- **To Windows** — Copy in Files or Photos. When the toolbar button changes to **Drag file from iPad** or shows a count, drag it into Explorer or another Windows app. Hover over the button to see the filename. When an app supplies only file bytes, a generated name such as `iPad-1.docx` identifies the first Word document. The same action appears along the bottom of iPadKVM. Drag before replacing the clipboard. The original stays on the iPad.

### Which input link?

| WiredCast picture | Select | Hardware status |
| --- | --- | --- |
| USB-C AirPlay over USB Ethernet | USB cable | Tested with the running 0.3.0 receiver and iPad15,3. |
| Direct USB capture | USB cable | Requires Apple's USBMux interface alongside capture. The picture and input have separate sessions. Simultaneous operation still needs testing. |
| LAN AirPlay over Ethernet or Wi-Fi, with USB disconnected | Paired LAN | Verified Ethernet discovery and HID session on iPad15,3. Requires Apple RemotePairing. |

USB mode uses only the Apple USB interface even when networking is enabled. It never tries a network peer. LAN input requires an explicit selection and never comes from AirPlay itself. The app cannot prove that an AirPlay sender matches a paired device. **Check that the picture shows the iPad you selected before starting.** Stop input before handing the receiver to another person. Use only a trusted PC and local network.

## First setup

1. Install Apple Devices on Windows 11 x64. Connect an unlocked iPad by USB-C, approve Trust on the iPad, and allow Windows to finish device discovery. Keep WiredCast's existing USB configuration.
2. Use the compiled iPadKVM folder or build it with the commands below. Keep the two executables and their files together. Choose **Set up input** in **Diagnostics** to download the verified uv archive and prepare Python with the pinned Apple connection libraries. This runs **Setup-Transport.ps1**. Run it as the user who will control the iPad. No administrator rights are needed by iPadKVM.
3. Run the probe. If Developer Mode is hidden, run the reveal command below. In the iPad’s **Privacy & Security** settings, find **Developer Mode**, turn it on, restart, unlock and confirm on the iPad. No Xcode is required for this tested path. Developer Mode changes the iPad's security posture. Only use it if you accept the warning on the device.
4. If UniversalHID is missing, the mount command below downloads developer assets and requests a device-specific signing ticket from Apple. This setup step sends personalization identifiers and a nonce. It is never performed by the normal input session. Recheck the mount after an OS update or reboot. The verified configuration is iPadOS 27.2.1, build 24B156. Other devices and OS versions may lack the necessary services.
5. Open **iPadKVM.exe** or **iPadKVM settings…** in the updated WiredCast build. Select the control surface, input link and trusted iPad. Review **Layout**, then choose **Start control**. The app stores preferences under `%LOCALAPPDATA%\WiredCast\iPadKVM\options.json`. The displayed device code is a truncated hash. The app does not print or copy Apple trust records.

From a source checkout in PowerShell, run

```powershell
cd .\iPadKVM
.\Setup-Transport.ps1
.\Build.ps1 -Test
cd .\bin
.\ipadbridge.exe list-devices
.\ipadbridge.exe probe
.\ipadbridge.exe list-services
```

Run these individually only when required, completing the iPad confirmation before mounting.

```powershell
.\ipadbridge.exe reveal-setting
.\ipadbridge.exe mount-ddi --apple-signing
.\ipadbridge.exe probe
.\iPadKVM.exe
```

The prebuilt folder already contains **Setup-Transport.ps1**, **Diagnostics.ps1** and both executables. Run setup there and omit the source build and directory change. The launcher is portable between folders on a prepared PC. Apple dependencies are installed separately.

### LAN setup

For automatic switching choose **Stop**, choose **Auto (USB first)**, select the trusted iPad, enable **Reconnect automatically**, then choose **Start control**. When the same device appears on USB, control reconnects over USB-C. After unplugging, it can reconnect over an existing LAN pairing. The keyboard, pointer and optional clipboard follow the active connection. Each new session waits for a new copy. Use **USB cable** for USB only or **Paired LAN** for LAN only. **Wired HID bridge** is only for separate serial hardware.

WiredCast's **Test link…** uses the saved device and input link. The equivalent command is `ipadbridge.exe test-link`. A test transfers random bytes using the iPad's temporary file service and removes its test file. The output names the selected route and reports upload, download and the second-lowest download sample in Mbps. No clipboard content is used.

With exactly one trusted USB iPad connected, select **Pair LAN over USB** in **Diagnostics**. Alternatively run `ipadbridge.exe pair-lan`. To select among multiple devices, add `--device` followed by the code from **list-devices**. The pairing is a separate authorization for local network control. On the same LAN with Bonjour discovery available, run `ipadbridge.exe list-devices --lan` to list **saved peers** and `ipadbridge.exe probe --lan` to test an actual connection. A saved peer can be offline. Select **Paired LAN** only after a successful network probe.

### Layout, input and calibration

Start positions the tablet edge as a percentage of monitor height or width. Length sets its size in the same units. For an iPad lower and to the left, try Left, Start 50 and Length 85. Only the common half of the edge connects. Ordinary monitor boundaries take priority. The speed setting adjusts normalized position updates in physical edge mode. Arming waits for held Windows keys and buttons to be released. Ctrl and Windows can exchange roles for Command shortcuts. iPadOS handles repeat. The keyboard report holds six ordinary keys and eight modifiers. Unsupported keys are suppressed during control.

Scroll speed defaults to 12. A Windows wheel notch becomes 36 raw scroll units. A finer wheel accumulates fractional input. Use **Invert scrolling** to reverse both axes. Absolute positioning corrects the next mouse update after touch, but the iPad does not return measured pointer coordinates. Allow normal iPadOS pointer auto-hide on return.

### Troubleshooting

- **No device** — Unlock, trust and check Apple Devices. Check the MI_01 device with **probe**. Stop other controllers. No automatic driver repair is attempted.
- **UniversalHID absent** — Check Developer Mode and run the explicitly authorized mount command. If the installed OS lacks lock notification state or display metadata the session fails closed.
- **Idle picture** — Keep the receiver visible and active. Move over the picture to request fresh frames. A changed aspect ratio, covered panel, inactive window, stopped stream or hidden tab prevents key capture. Try a slight scroll on the iPad if the picture remains still. Extra custom cropping or stretching can invalidate the coordinates.
- **LAN peer unavailable** — Confirm both devices share a network with local discovery enabled. An AirPlay connection alone does not prove availability of Apple's remote services.
- **Stuck input** — Use emergency release. If required, end iPadKVM in Task Manager. The edge guard releases a matching one-pixel clip on process death. Reconnect the iPad if it did not receive a final release report.
- **Setup changes** — Uncheck sign-in startup and start once to save, then stop and exit before removing the folder. To turn off Developer Mode use the same iPad setting. Removing the app does not revoke Apple trust, remove the developer image or delete existing pairing records.

See [hardware checks](docs/PHYSICAL_TESTS.md), [feasibility](docs/FEASIBILITY.md), [architecture](docs/ARCHITECTURE.md), [research](docs/USB_PROTOCOL_RESEARCH.md) and [licenses](licenses/THIRD_PARTY_LICENSES.md).
