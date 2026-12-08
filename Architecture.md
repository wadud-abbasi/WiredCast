# How WiredCast receives an iPad screen

WiredCast.exe owns the window, settings and two rendering surfaces. A single worker thread owns the native sessions and the USB capture mutex. The USB tab attaches the capture engine to a WinForms window handle. The AirPlay tab attaches the wireless session to a second handle. UxPlay runs as a background child and sends decoded video and audio through its host. Opening WiredCast twice uses the existing receiver.

| Connection | Data path | Internet sharing |
| --- | --- | --- |
| USB-C or Thunderbolt carrying USB networking | iPad Screen Mirroring → Apple USB Ethernet interface → UxPlay → AirPlay preview | Windows shares the selected upstream interface with the iPad |
| USB-C or Thunderbolt carrying direct capture | Apple USB capture interface → native session → USB preview | Direct capture uses the USB device in capture mode |
| LAN, Wi-Fi or a hotspot without a USB cable | iPad Screen Mirroring → existing LAN → UxPlay → AirPlay preview | The iPad keeps its existing internet connection |

## Connection decisions

The installed app checks USB parents, interface state, gateway addresses and routing every five seconds. A supported cable attachment with a usable uplink requests the sharing helper once per attachment. In USB network mode the manager pauses direct capture and selects the AirPlay preview. The iPad user initiates the AirPlay session. With direct capture selected, identical device IDs are collapsed and a single available iPad is selected automatically. Each new physical attachment gets its own retry budget.

Session recovery allows three retries after the initial attempt. A minute without new frames triggers the stall check. The host has a separate restart budget. A successful sustained connection, a material network change or an explicit retry can reopen the relevant budget. A Windows job object covers receiver child processes if the application exits unexpectedly. Diagnostics use a stable receiver identifier across launches.

## Discovery

The bundled UxPlay responder may advertise on a virtual adapter while the iPad uses another interface. WiredCast queries Bonjour on the USB interface when present, or the upstream interface otherwise. It checks the advertised device ID. When the local receiver is discoverable elsewhere, WiredCast can register its matching AirPlay and RAOP service records on the target interface. It preserves the native port and TXT records and uses Bonjour's no-auto-rename flag. Registrations are released on receiver replacement and shutdown. A local DNS-SD response establishes host-side discovery. An advancing frame count establishes reception.

## USB configuration and Windows sharing

Mode changes use an elevated helper and the same exclusive USB mutex as direct capture. The helper targets a single present composite parent with the tested product ID. It saves typed driver values before changing configuration. An interrupted operation retains a recovery snapshot. A failed operation restores the pre-attempt values and asks Windows to restart the device. If Windows vetoes a software restart, the helper checks the parent hub, port and live driver key before requesting an individual port cycle.

The sharing helper selects an active physical upstream with a default IPv4 route and a single Apple CDC-NCM downstream. Windows ICS supplies IPv4 routing and DHCP. The helper checks the public and private roles after applying them, including when a Windows event subscriber reports failure, and rolls back roles it acquired on error. The network header distinguishes saved configuration, observed host addresses and inferred iPad neighbor addresses. End-to-end iPad internet access requires a device-side check.

The optional WinNAT trial chooses an unused private /24 after checking routes and HNS subnets. Its DHCP helper accepts requests on the specified adapter and uses Windows packet information to select the outgoing interface. It offers a single iPad address with the host as gateway and DNS servers from the uplink. A watcher releases the trial configuration when the owning app exits or the USB adapter disappears. Setup removes its private address, NAT object and interface-specific firewall rule on failure. The rollback journal lives under %ProgramData%\\WiredCast-Network with administrator write access.

## Storage

| Location | Contents |
| --- | --- |
| `%ProgramFiles%\WiredCast\0.3.0` | Application, native runtimes, USB helper, GStreamer plugins, uninstaller and notices |
| `%LocalAppData%\WiredCast` | Build downloads, GStreamer cache, connection history and capture logs |
| `%ProgramData%\WiredCast\sharing.json` | IDs of the interfaces selected by WiredCast for sharing |
| `HKCU\Software\WiredCast` | Per-user video, sound, receiver and connection preferences |
| `HKLM\Software\WiredCast\UsbMode` | Original and pending driver snapshots for the supported physical iPad |

The native ABI, host source and runtime dependencies are version-pinned. Build-Host.ps1 applies the host changes to verified upstream source. The setup archive includes the corresponding host source alongside the compiled host.
