# How WiredCast receives an iPad screen

The independent [iPadKVM process](../iPadKVM/docs/ARCHITECTURE.md) can use a live preview as a control surface or operate without mirroring. The receiver publishes only mode, dimensions and frame count on the active preview window. The companion owns Apple input sessions. It does not use the video capture mutex, change network sharing, or send keyboard events to the receiver.

WiredCast.exe owns the window, settings and two rendering surfaces. A single worker thread owns the native sessions and the USB capture mutex. The USB-C tab displays either AirPlay over USB Ethernet or direct USB capture. The LAN AirPlay tab displays mirroring through the existing network. UxPlay runs as a background child and sends decoded video and audio through its host. Opening WiredCast twice uses the existing receiver.

| Connection | Data path | Internet sharing |
| --- | --- | --- |
| USB-C or Thunderbolt carrying USB networking | UxPlay receives Screen Mirroring on the Apple USB Ethernet interface and displays it on the USB-C tab | Windows shares the selected upstream interface with the iPad |
| USB-C or Thunderbolt carrying direct capture | The native session draws the USB capture stream in the preview | Direct capture uses the USB device in capture mode |
| LAN, Wi-Fi or a hotspot without a USB cable | UxPlay receives Screen Mirroring on the local network and displays it on the LAN tab | The iPad keeps its existing internet connection |

## Independent receivers

The main window owns USB mode changes and local internet sharing. Each additional iPad starts a separate receiver process with a stable numbered AirPlay name and hardware address. This isolates the native receiver, which supports one stream per process. Additional receivers listen on the LAN. Screen N uses TCP ports 18000 + 10N through 18002 + 10N and UDP ports 18003 + 10N through 18005 + 10N. The primary keeps the original port set.

Opening a preview window moves the existing tab control into a second form. The same child window remains attached to the decoder. Closing the separate window returns it to the original form. Each controller checks the receiver number, executable path, foreground window and actual panel at the pointer before sending input. The operator assigns the trusted device for each receiver because AirPlay and the control tunnel use different identities.

Device reservations prevent two controllers from arming the same iPad. The Windows clipboard is shared by one controller at a time. Secondary receivers have independent settings, clipboard markers, drop pipes and log files. The primary process owns the lifetime of the additional receivers.

## Connection decisions

The installed app checks USB parents, interface state, gateway addresses and routing every five seconds. A supported cable attachment with a usable uplink requests the sharing helper once per attachment. In USB network mode the manager releases direct capture and starts the receiver on the USB-C preview. Direct capture requires an explicit selection. The iPad user initiates the AirPlay session. With direct capture selected, identical device IDs are collapsed and a single available iPad is selected automatically. Each new physical attachment gets its own retry budget.

Session recovery allows three retries after the initial attempt. A minute without new frames triggers the stall check. The host has a separate restart budget. A successful sustained connection, a material network change or an explicit retry can reopen the relevant budget. A Windows job object covers receiver child processes if the application exits unexpectedly. Diagnostics use a stable receiver identifier across launches.

## Discovery

For USB-C, the patched UxPlay binds its transport sockets to the USB IPv4 and scoped IPv6 addresses and selects the USB multicast interface for discovery. Failure to bind ends that receiver attempt. The manager waits for a usable address before launching the receiver. WiredCast queries Bonjour on the USB interface when present, or the upstream interface otherwise. It checks the advertised device ID. When the local receiver is discoverable elsewhere, WiredCast can register its matching AirPlay and RAOP service records on the target interface. It preserves the native port and TXT records and uses Bonjour's no-auto-rename flag. Registrations are released on receiver replacement and shutdown. A local DNS-SD response establishes host-side discovery. An advancing frame count establishes reception.

## USB configuration and Windows sharing

Mode changes use an elevated helper and the same exclusive USB mutex as direct capture. The helper targets a single present composite parent with the tested product ID. It saves typed driver values before changing configuration. An interrupted operation retains a recovery snapshot. A failed operation restores the pre-attempt values and asks Windows to restart the device. If Windows vetoes a software restart, the helper checks the parent hub, port and live driver key before requesting an individual port cycle.

The sharing helper selects an active physical upstream with a default IPv4 route and a single Apple CDC-NCM downstream. Windows ICS supplies IPv4 routing and DHCP. A saved interface pair can survive a disconnect while its DHCP socket disappears. The helper verifies that SharedAccess owns UDP port 67 on the USB gateway, reuses a healthy pair and repairs a missing binding on the selected pair. It checks HomeNet private flags before changing a stale assignment and limits cleanup to an identified absent Apple adapter. The helper checks the public and private roles after applying them, including when a Windows event subscriber reports failure, and rolls back roles it acquired on error. The network header distinguishes saved configuration, observed host addresses and inferred iPad neighbor addresses. End-to-end iPad internet access requires a device-side check.

The optional WinNAT trial chooses an unused private /24 after checking routes and HNS subnets. Its DHCP helper accepts requests on the specified adapter and uses Windows packet information to select the outgoing interface. It offers a single iPad address with the host as gateway and DNS servers from the uplink. A watcher releases the trial configuration when the owning app exits or the USB adapter disappears. Setup removes its private address, NAT object and interface-specific firewall rule on failure. The rollback journal lives under %ProgramData%\\WiredCast-Network with administrator write access.

## Storage

| Location | Contents |
| --- | --- |
| `%ProgramFiles%\WiredCast\0.4.0` | Application, native runtimes, USB helper, GStreamer plugins, uninstaller and notices |
| `%LocalAppData%\WiredCast` | Build downloads, GStreamer cache, connection history and capture logs |
| `%ProgramData%\WiredCast\sharing.json` | IDs of the interfaces selected by WiredCast for sharing |
| `HKCU\Software\WiredCast` | Per-user video, sound, receiver and connection preferences |
| `HKLM\Software\WiredCast\UsbMode` | Original and pending driver snapshots for the supported physical iPad |

The privileged ICS transaction is stored in `HKLM\SOFTWARE\WiredCast\Sharing`. The JSON file under ProgramData supplies status for the application.

The native ABI, host source and runtime dependencies are version-pinned. Build-Host.ps1 applies the host changes to verified upstream source. The setup archive includes the corresponding host source alongside the compiled host.
