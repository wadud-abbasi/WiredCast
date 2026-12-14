# WiredCast 1.0 for Windows

Mirror an iPhone or iPad on Windows. Use Device 1 for USB-C or LAN and add more devices over LAN. KVM lets you control the active picture with your Windows keyboard and mouse.

**[Download the Windows x64 installer](https://github.com/wadud-abbasi/WiredCast/releases/download/v1.0.0/WiredCast-Setup-1.0.0-x64.exe)** · [Release notes and ZIP](https://github.com/wadud-abbasi/WiredCast/releases/tag/v1.0.0) · [Troubleshooting](docs/Troubleshooting.md)

## Multi-USB research branch

[Read the test results and run the two-device probe](docs/Multi-USB.md). This experiment is separate from the 1.0 installer. Additional tabs still use LAN video.

## What you can do

| Goal | How WiredCast helps |
| --- | --- |
| Mirror a device | Use AirPlay over Ethernet, Wi-Fi or a supported USB network. Direct USB capture also works without AirPlay on compatible devices. |
| Watch multiple devices | Give each receiver its own name and window. Use USB video on Device 1 and LAN video on the other tabs. |
| Work with a keyboard and mouse | Control the picture under the pointer or move across a monitor edge to a physical device. Save the trusted input destination for each tab. |
| Move files | Share text, images and files with one device. Drop documents onto a picture or drag a copied file back into Explorer. |
| Adjust playback | Link width and height, choose a frame rate and decoder, adjust sound and switch a window to full screen. |
| Run in the background | Start at sign-in, reopen the main menu from the tray and opt into on-demand USB internet sharing. |

Video and KVM use separate connections. A LAN picture can use a USB input link. Only Apple-based KVM requires Developer Mode. WiredCast does not require Bluetooth.

[What's new and known limits](docs/Release-1.0.md) · [Apple's Screen Mirroring guide](https://support.apple.com/en-us/102661)

## Install and connect

1. Use a 64-bit Windows PC with .NET Framework 4.8. Install **Apple Devices** for USB trust and input. Connect to the internet for setup. The installer downloads and verifies about 500 MB of dependencies.
2. When updating, right-click the WiredCast notification icon and select **Exit WiredCast**. Exit any standalone KVM sessions. Run the installer and approve the Windows administrator prompt. When asked about **WiredCast USB sharing**, select **Yes** for automatic USB connections or **No** to approve sharing each time. The installer is unsigned. Check the release checksums before running it.
3. Open **WiredCast** from Start. Choose a connection below. You can mirror without enabling keyboard control or Developer Mode.
4. For AirPlay, open **Control Center** on your device.
5. Tap **Screen Mirroring**.
6. Select the exact receiver name shown in the preview.

| Connection | What to do |
| --- | --- |
| Ethernet or Wi-Fi | Join the same local network as the PC. Disconnect USB for automatic LAN selection on the first receiver. Allow local Bonjour discovery. |
| USB-C with PC internet sharing | Use a data cable, unlock the iPad, trust the PC and approve the sharing prompt if requested. Wait for the USB network to become ready, then select WiredCast in Screen Mirroring. USB networking is experimental and currently targets Apple product ID 12AB. |
| Direct USB capture | Open **USB connection…** and select **Return to direct USB capture**. Unlock the trusted iPad and select it if prompted. This video-only mode uses the USB capture driver and does not share PC internet. |

The optional **WiredCast USB sharing** service runs only during automatic USB network setup. The Windows account that approves installation can start it. Manual changes to USB modes, drivers or system settings can still require an administrator. Run setup again and choose **No** to remove the service. The uninstaller also removes it.

The preview follows the active connection automatically. The header names the route. Select **Connection details** to see network addresses, sharing status and USB driver information. The bottom line reports the next step or live frame statistics. **Retry** restarts a failed connection. If Safari is offline while USB video works, see [USB sharing recovery](docs/Troubleshooting.md).

![Main receiver with the active route, connection details and preview controls](docs/images/receiver.png)

## Startup and the notification area

1. WiredCast starts in the notification area at Windows sign-in. Setup adds a sign-in task for the installing account. It runs without administrator rights and checks the Windows Startup apps setting. Windows can delay the regular startup entry. Only one receiver starts.
2. Right-click the WiredCast icon near the clock and select **Open WiredCast**. You can also double-click the icon or search for **WiredCast** in Start.
3. Change **Start WiredCast at sign-in** to enable or disable automatic launch. WiredCast stays listed in Task Manager under **Startup apps**. Reopen the tray menu to see changes made there.
4. All devices share one WiredCast icon. Choose **Stop all KVM input** to release control without ending video. Select **KVM settings** for the current device. Open **Help** for the user guide or logs.
5. Close the main menu to hide it. **Restart WiredCast** ends active sessions and starts the app again. **Exit WiredCast** stops the receivers and releases sharing.

![Notification menu with sign-in, settings, restart and exit controls](docs/images/tray.png)

Setup installs the app and guide in `%ProgramFiles%\WiredCast\1.0.0`. The `docs` folder includes screenshots, troubleshooting and source references. Preferences stay in your Windows profile.

## Watch in a window or use the main menu preview

1. Connect in Screen Mirroring. Each device opens in its own window when the first picture arrives. An open main menu stays open. When the menu is hidden, only the device window appears. The yellow Alt+Enter hint fades away.
2. Press **Alt+Enter** to fill the monitor. Press **Esc** or **Alt+Enter** to restore the window. Rotation keeps the picture in proportion.
3. Close the window to return to the preview in the main menu. KVM follows the picture automatically in **Mirrored picture** mode. Black bars stay outside device control.
4. Select **Open in another window** to move the picture out again. If you open the main menu while the window is still open, select **Show preview here** to bring it back.

![Window with the receiver name and connection instructions](docs/images/preview.png)

![The temporary Alt+Enter hint at the bottom left of the window](docs/images/preview-hint.png)

## Switch between devices

1. Select **Add device**. A ribbon appears above the preview. Each tab has its own AirPlay name, such as **WiredCast-2**.
2. Open **Screen Mirroring** on the next device and choose the name shown on its tab.
3. Open **KVM settings…** for that tab. Choose the matching trusted device code and select **Start control** once to save it. AirPlay names and device codes are separate. Check this assignment again before reusing a tab for another device.
4. Keep device windows open side by side. Close KVM settings and other settings dialogs before switching tabs. Selecting a tab changes the main menu without closing any device window. Closing KVM settings keeps control available in the background. Choose **Stop** first to end input.
5. Select **Remove device** to stop an extra receiver. Its saved settings remain available for that number.

Device 1 owns the USB adapter and the PC's internet sharing configuration. Extra tabs use LAN video to avoid interrupting that connection. KVM can still use a USB cable with a LAN preview.

![Second receiver showing the distinct WiredCast-2 destination and its own KVM button](docs/images/additional.png)

![Device 1 with its window open and Show preview here available in the main menu](docs/images/window-open.png)

WiredCast provides up to eight receiver slots. Available bandwidth and decoding capacity determine how many streams run smoothly. Separate listeners and window routing have been tested. Simultaneous video and input with several physical iPads still need [hardware verification](docs/Test-results.md).

## Set up keyboard and mouse control

### Diagnostics and first use

1. Open **KVM settings…** and select **Diagnostics**.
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

Choose **Start control** to save and connect. The **Start control when mirroring connects** checkbox is on by default. When enabled, KVM loads silently with the receiver for a saved device. Input and clipboard sharing wait for a picture on that tab. Verify the selected device before sharing because the AirPlay name alone cannot confirm identity. Clear it for manual activation. If clipboard sharing was saved, it resumes with control. Choose **Stop** to edit settings. **Ctrl+Alt+Shift+Esc** releases captured input. **Swap Ctrl and Command** lets Windows Ctrl shortcuts act as Command shortcuts on iPadOS.

![Connection settings for preview control, device selection, scrolling and emergency release](docs/images/connection.png)

### Clipboard and file transfers

**Universal Clipboard** is optional. Only one iPad can share the Windows clipboard at a time. New copies can replace clipboard contents even when another window is active. Stop sharing before copying sensitive material.

- **To the device** — Click **Send files…** to choose files, drag them onto the picture or button, or copy them in Explorer. Choose **Find apps** to also save dropped documents in the selected app’s **WiredCast** folder under **On My iPad**.
- **Messages** — Turn on **Documents, including PDFs and Word files** to request Paste after a document drop. Focus the message field first. For mixed drops, enable both paste options. Verify the draft before sending. If Messages ignores a document, paste it into Files and share it from there. [Transfer details](kvm/README.md#drag-files-between-windows-and-ipad)
- **To Windows** — Copy in Files or Photos, then drag **Drag file from device** into Explorer. Hover for the filename. A name such as `Device-1.docx` means the source app supplied Word document data without a usable filename. It is the first staged item in that copy.
- **Limits** — Up to 32 files and 32 MiB per transfer. Zip folders first. Save incoming files outside the temporary cache to keep them.

![Clipboard options for saving files and pasting documents or media](docs/images/clipboard.png)

### Physical edge layout

1. On the first receiver, choose **Physical device edge** to work directly on the iPad without a preview.
2. Drag the teal device next to a monitor. **Start** and **Length** place the shared edge on that monitor.
3. Choose **Start control** and push the pointer through the shared edge. Cross back to return. Increase resistance if the pointer crosses accidentally.

![Layout panel placing the physical iPad to the left of the Windows monitors](docs/images/layout.png)

## Tune video and recovery

### Video and audio

Open **KVM settings…**, select **Clipboard**, and click **Test link…**. The test uses temporary data to measure transfers in both directions over the selected input link. You can run it during control with clipboard sharing off. Results appear beside the test. If a different video setting is suggested, choose **Review video…** to see the change and decide whether to restart AirPlay. AirPlay may use a different route, and the iPad chooses its bitrate.

1. Open **Receiver settings…** and select **Video and audio**.
2. Enter **Width** and **Height** in pixels. Use even numbers up to 1920 on the longer side and 1080 on the shorter side. For example, try 1600 × 900. The preview follows the incoming picture when you rotate the iPad, so you can leave the fields unchanged.
3. Check **Keep aspect ratio** to link the current dimensions. Changing either dimension updates the other. For example, starting at 1920 × 1080 and entering 1280 for width sets height to 720. Linked sizes round to even pixels and stay within the receiver limits. Clear the checkbox to edit independently.
4. Set the frame rate up to 60 fps, adjust volume or try GPU decoding. **Apply** saves the link setting and restarts the receiver. Reconnect from Screen Mirroring if needed. The iPad chooses the final video dimensions.

The bundled host decodes H.264. Larger AirPlay requests have caused the iPad to send an incompatible stream and disconnect within seconds. A lower frame rate cannot fix that format mismatch. Full screen scales the picture to your monitor independently of this limit.

![AirPlay resolution, frame rate, audio synchronization, volume and decoder settings](docs/images/video.png)

![Linked dimensions at 1600 by 900 with Keep aspect ratio selected](docs/images/video-linked.png)

### Connection and recovery

Set the AirPlay name, internet uplink, USB behavior and retry policy here. Choose **Verbose** when investigating a problem. Logs are under `%LOCALAPPDATA%\WiredCast\Logs`. Numbered receivers use separate log files. Return to **Connection changes** for everyday use.

![Connection and recovery options with a description of the selected receiver name](docs/images/recovery.png)

### Can one iPad use a second desktop?

Open **Receiver settings…**, choose **iPad displays** and run **External Display Diagnostics** to inspect active modes on one USB-connected iPad. This check leaves the primary preview running. The attached M3 iPad Air produced two simultaneous video streams, but the temporary window mirrored the same apps. **Create iPad Extended Display** stays disabled.

![WiredCast display diagnostics with desktop creation disabled](docs/images/displays.png)

[Physical test results](FEASIBILITY.md) · [Build and run the probe](docs/Display-probe.md) · [Protocol research](EXTERNAL_DISPLAY_RESEARCH.md)

## Help and development

The screenshots show actual Windows forms with example settings and idle previews. Device names, monitor arrangements and connection details vary.

- [Input setup, file formats and troubleshooting](kvm/README.md)
- [Network and driver troubleshooting](docs/Troubleshooting.md)
- [Build instructions and repository layout](docs/Build.md)
- [Architecture](docs/Architecture.md) · [Test results](docs/Test-results.md) · [Sources and notices](docs/Dependencies.md)

### Uninstall

1. Select **Exit WiredCast** in the notification area and exit any standalone KVM sessions.
2. Open **Windows Settings** and select **Apps**.
3. Open **Installed apps**, find **WiredCast** and choose **Uninstall**.

Uninstalling does not revoke iPad trust or remove pairing records.
