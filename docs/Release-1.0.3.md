## USB sharing after a dock change

WiredCast now follows the active Windows IPv4 route when **Share internet from** is set to **Automatic**. It waits for a gateway when Ethernet reconnects and retries temporary setup failures without requiring a USB reconnect.

1. When the previous dock still has a Windows sharing assignment, WiredCast preserves it and can use WinNAT for the replacement connection.
2. The service can temporarily suspend the exact USB gateway recorded in its own sharing history. Other manual addresses and unrelated NAT configurations remain protected.
3. Reading the network log during setup no longer interrupts the connection.

### Upgrading

Choose **Exit WiredCast** in the tray. Download the x64 installer, verify its hash against `SHA256SUMS.txt` and enable the USB sharing service during setup. The installer is unsigned. See the [installation guide](https://github.com/wadud-abbasi/WiredCast/wiki/Installation).

### Verification and limits

An iPad recovered USB internet access and AirPlay on a replacement Ethernet adapter while Windows retained the old adapter's public sharing role. Safari and mirroring both worked. Automated checks covered route changes and retries. An uninterrupted physical dock swap during a live stream remains unverified. You may need to select WiredCast again in Screen Mirroring.
