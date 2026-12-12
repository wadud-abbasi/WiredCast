# WiredCast for Windows

Mirror an iPad over USB-C, Ethernet or Wi-Fi. Open each preview in its own window, then use iPadKVM to work in the active picture with your Windows keyboard and mouse. The iPad continues running its own apps.

**[Download the Windows x64 installer](https://github.com/wadud-abbasi/WiredCast/releases/download/v0.4.0-rc.1/WiredCast-Setup-0.4.0-x64.exe)** · [Prerelease notes and ZIP](https://github.com/wadud-abbasi/WiredCast/releases/tag/v0.4.0-rc.1) · [Troubleshooting](docs/Troubleshooting.md)

## Install and connect

1. Use a 64-bit Windows PC with .NET Framework 4.8. Install **Apple Devices** for USB trust and input. Connect to the internet for setup. The installer downloads and verifies about 500 MB of dependencies.
2. Close WiredCast and choose **Exit** on the iPadKVM notification icon if you are updating. Run the installer and approve the Windows administrator prompt. The prerelease is unsigned. Check the release checksums before running it.
3. Open **WiredCast** from Start. Choose a connection below. You can mirror without enabling keyboard control or Developer Mode.
4. For AirPlay, open **Control Center** on your iPad.
5. Tap **Screen Mirroring**.
6. Select the exact receiver name shown in the preview.

| Connection | What to do |
| --- | --- |
| Ethernet or Wi-Fi | Join the same local network as the PC. Disconnect USB for automatic LAN selection on the first receiver. Allow local Bonjour discovery. |
| USB-C with PC internet sharing | Use a data cable, unlock the iPad, trust the PC and approve the sharing prompt. Wait for the USB network to become ready, then select WiredCast in Screen Mirroring. USB networking is experimental and currently targets Apple product ID 12AB. |
| Direct USB capture | Open **USB mode…** and select **Return to direct USB capture**. Unlock the trusted iPad and select it if prompted. This video-only mode uses the USB capture driver and does not share PC internet. |

The receiver header shows the active connection, network and USB driver state. The bottom line reports the next step or live frame statistics. **Retry** restarts a failed connection. If Safari is offline while USB video works, see [USB sharing recovery](docs/Troubleshooting.md).

![Main receiver with the USB-C and LAN tabs, connection status and preview controls](docs/images/receiver.png)

## Open a separate preview

1. Choose **Open preview window**. Keep its receiver window open.
2. Move or resize the preview on any monitor. In **WiredCast preview** mode, iPadKVM follows the picture automatically.
3. Close the preview or select **Return preview** to put it back.

![Detached preview with the receiver name and iPad connection instructions](docs/images/preview.png)

## Use more than one iPad

1. Choose **Add iPad…** on the main toolbar. A separate LAN receiver opens with a name such as **WiredCast-2**.
2. On the next iPad, select that numbered name in **Screen Mirroring**. Repeat for each additional device. The first receiver can use USB or LAN. Additional receivers use LAN for video.
3. Open **iPadKVM settings…** from each receiver. Choose **WiredCast preview**, assign a different trusted iPad to each window, and start control. Check the device code before typing. AirPlay names and trusted device codes are separate.
4. Click the window you want to control and move over the picture. Leaving it returns control to Windows. Close a numbered receiver to end that session. Closing the main receiver ends the group.

![Second receiver showing the distinct WiredCast-2 destination and its own iPadKVM button](docs/images/additional.png)

**Prerelease limits** — Up to eight receiver windows can open. Available bandwidth and decoding capacity determine how many streams run smoothly. Separate listeners and window routing have been tested. Simultaneous video and input with several physical iPads still need [hardware verification](docs/Test-results.md).

## Set up keyboard and mouse control

### Diagnostics and first use

1. Open **iPadKVM settings…** and select **Diagnostics**.
2. Choose **Set up input…**. This prepares Python and the Apple connection libraries for your account. No separate Git, Xcode or Bluetooth setup is required.
3. Attach one unlocked iPad over USB and trust this computer. Under **Connection**, select **USB cable**, choose **Discover** and select its device code. Record which iPad the code identifies.
4. Return to **Diagnostics** and choose **Check connection**. If the Developer Mode setting is hidden on the iPad, choose **Show Developer Mode…**.
5. On the iPad, open **Settings** and select **Privacy & Security**.
6. Enable **Developer Mode**, review Apple's warning, restart and confirm.
7. If the input service is still missing, choose **Mount image…** in Diagnostics. This downloads a signed developer image and sends personalization identifiers and a nonce to Apple for a signing ticket. Check the connection again after the mount.
8. For network control, choose **Pair LAN over USB** while attached. This authorizes the PC to control that iPad on the local network. Repeat the device steps for each iPad. **Test pointer** moves the pointer without clicking.

![Diagnostics panel with input setup, Developer Mode, developer image and LAN pairing controls](docs/images/diagnostics.png)

### Connection and shortcuts

Choose **Auto (USB first)** to prefer a cable and fall back to the same paired iPad on LAN. Select **USB cable** or **Paired LAN** to lock the control link to one route. A saved LAN code can appear even when the device is offline.

Choose **Start control** to save and connect. Choose **Stop** to edit settings. **Ctrl+Alt+Shift+Esc** releases captured input. **Swap Ctrl and Command** lets Windows Ctrl shortcuts act as Command shortcuts on iPadOS.

![Connection settings for preview control, device selection, scrolling and emergency release](docs/images/connection.png)

### Clipboard and file transfers

**Universal Clipboard** is optional. Only one iPad can share the Windows clipboard at a time. New copies can replace clipboard contents even when another window is active. Stop sharing before copying sensitive material.

- **To iPad** — Drag local files onto the live picture or **Drop files to send**. Paste in Files. Choose **Find apps** to also save named documents in the **WiredCast** folder inside the selected app under **On My iPad**. Media-only drops can request Paste in the open app.
- **To Windows** — Copy in Files or Photos, then drag **Drag file from iPad** into Explorer. Hover for the filename. A name such as `iPad-1.docx` means the source app supplied Word document data without a usable filename. It is the first staged item in that copy.
- **Limits** — Up to 32 files and 32 MiB per transfer. Zip folders first. Save incoming files outside the temporary cache to keep them.

![Clipboard options for sharing files, selecting a document destination and pasting photos](docs/images/clipboard.png)

### Physical edge layout

1. On the first receiver, choose **Physical iPad edge** to work directly on the iPad without a preview.
2. Drag the teal iPad next to a monitor. **Start** and **Length** place the shared edge on that monitor.
3. Choose **Start control** and push the pointer through the shared edge. Cross back to return. Increase resistance if the pointer crosses accidentally.

![Layout panel placing the physical iPad to the left of the Windows monitors](docs/images/layout.png)

## Tune video and recovery

### Video and audio

**Test link…** measures transfers to and from the selected iPad using temporary data. It recommends a video request based on the control link, which may differ from the video route. The iPad chooses the actual bitrate. Open **Settings…** and select **Video and audio** to choose up to 1080p at 60 fps, adjust volume or try GPU decoding. Applying changes restarts the receiver.

![AirPlay resolution, frame rate, audio synchronization, volume and decoder settings](docs/images/video.png)

### Connection and recovery

Set the AirPlay name, internet uplink, USB behavior and retry policy here. Choose **Verbose** when investigating a problem. Logs are under `%LOCALAPPDATA%\WiredCast\Logs`. Numbered receivers use separate log files. Return to **Connection changes** for everyday use.

![Connection and recovery options with a description of the selected receiver name](docs/images/recovery.png)

## Help and development

The screenshots show actual Windows forms with example settings and idle previews. Device names, monitor arrangements and connection details vary.

- [Input setup, file formats and troubleshooting](iPadKVM/README.md)
- [Network and driver troubleshooting](docs/Troubleshooting.md)
- [Build instructions and repository layout](docs/Build.md)
- [Architecture](docs/Architecture.md) · [Test results](docs/Test-results.md) · [Sources and notices](docs/Dependencies.md)

### Uninstall

1. Close WiredCast and exit iPadKVM from the notification area.
2. Open **Windows Settings** and select **Apps**.
3. Open **Installed apps**, find **WiredCast** and choose **Uninstall**.

Uninstalling does not revoke iPad trust or remove pairing records.
