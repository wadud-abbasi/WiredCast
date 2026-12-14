# WiredCast 1.0 for Windows x64

Mirror an iPhone or iPad on Windows. Keep one device on USB-C, open additional devices over the local network and use your PC keyboard and mouse on the active picture.

## Install or upgrade

1. Download `WiredCast-Setup-1.0.0-x64.exe`. The ZIP contains the same setup files for manual installation with `Install.cmd`. Use the named Windows ZIP, since GitHub's source archives require a build.
2. Check the download against `SHA256SUMS.txt` using `Get-FileHash`. The installer is unsigned. Exit WiredCast and any standalone KVM sessions before upgrading.
3. Run setup on Windows x64 with .NET Framework 4.8 and internet access. Allow about 500 MB for downloads. Install Apple Devices for USB trust and control.
4. Choose whether to install the on-demand USB sharing service. It lets the installing account start routine sharing without another administrator prompt. Driver and mode changes can still require approval.

## Changes since the 0.4 release candidate

### Keep several windows open

Device tabs now share one main menu. Switch tabs without recreating windows. Each device opens in its own window on the first picture. Opening another window leaves the main menu open. Close settings dialogs before switching. Use Show preview here to return one picture to the main menu.

![Device tabs and Show preview here](images/window-open.png)

Press Alt+Enter to fill the current monitor and Esc to return. The shortcut appears briefly when the window opens.

![Separate window with a fading shortcut reminder](images/preview-hint.png)

### Start quietly and control the right device

WiredCast starts in the notification area by default. All devices share a single tray icon. Stop all KVM input releases control while video continues. An unelevated sign-in task checks Windows Startup apps before launching. The usual Windows startup entry remains available as a fallback. Open the main menu, settings, guide or logs from the tray. Restart and Exit end active sessions.

![Tray menu with sign-in and restart options](images/tray.png)

KVM remembers a trusted input destination per tab and can load silently before mirroring. Input and clipboard sharing wait for the picture. Choose it once and start control. Automatic control on connection is enabled by default for saved destinations. USB and paired LAN input work independently of the video route.

![KVM input link and automatic control](images/connection.png)

### Transfer files and measure the link

Test link is in KVM settings under Clipboard. It measures the input path in both directions. Review a suggested change before restarting video. Send files opens a picker. Dropping a document can request a paste in the focused app.

![Clipboard controls and link test](images/clipboard.png)

### Adjust the picture

Enter width and height separately or link them with Keep aspect ratio. The picture and KVM mapping follow rotation. Video settings also include frame rate, audio timing and GPU decoding.

![Linked resolution settings](images/video-linked.png)

## Known limitations

1. Only Device 1 supports USB video. Other tabs use LAN video. Eight receiver slots are available. Separate listeners and window routing were tested, but several physical devices streaming and accepting input at once remain unverified.
2. USB internet sharing is experimental and targets Apple product ID 12AB. Direct USB capture does not share internet. Physical validation focused on an M3 iPad Air. iPhone models and Windows configurations can differ.
3. AirPlay requests are limited to 1920 by 1080 in either orientation at up to 60 fps. Higher requests caused disconnects on the test device. The sender chooses the stream. Full screen scales the picture.
4. Apple input requires trust, Developer Mode and sometimes a signed developer image. Only one device can share the Windows clipboard at once. Each transfer supports up to 32 files and 32 MiB total. Some apps, including Messages, may reject a pasted document. Try Files and use Share.
5. The experimental display probe mirrored the same apps on both outputs. It cannot create an independent iPad desktop.

[Illustrated guide](https://github.com/wadud-abbasi/WiredCast/wiki) · [Validation record](Test-results.md) · [Sources and credits](Dependencies.md) · [Troubleshooting](Troubleshooting.md)
