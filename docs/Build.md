# Building WiredCast

For ordinary Windows installations, use the [packaged installer](https://github.com/wadud-abbasi/WiredCast/releases/tag/v1.0.2). It contains the compiled application, host and patched receiver. The following steps are for development.

## Repository map

| Folder | Contents |
| --- | --- |
| `src/` | WinForms receiver, capture, Bonjour, network state, recovery and installer |
| `kvm/` | Input controller, per-screen preferences, Apple transport, clipboard and optional serial firmware |
| `scripts/` | Host and UxPlay builds, USB mode switching, network helpers and uninstaller |
| `probe/` | USB display diagnostics, embedded Python transport and offline tests |
| `Tests/` | Receiver regressions, panel captures and hardware checks |
| `docs/` | Screenshots, design notes, dependency sources and validation records |

For a source install, use Install.ps1 with -EnableUsbService to register automatic USB sharing for the Windows account approving the installation. Pass -DisableUsbService to remove it. Without either option, a source upgrade preserves the previous choice. The graphical installer asks before installation.

## Native dependencies

Use Windows x64, Windows PowerShell, .NET Framework 4.8, Git, curl, tar and Visual Studio C++ Build Tools with C++20. The build uses the Framework x64 compiler. Build from the repository root as a standard user. The first build downloads verified runtime archives. Allow at least 500 MB for the runtime downloads and additional space for tooling.

The rotation test uses the same GStreamer header probe as the receiver. Run Tests/Test-AirPlayDecoder.py with the AirPlay runtime directory and --rotate using Python 3.12, FFmpeg and the UCRT64 build toolchain. It checks 48 frames per decoder across four consecutive sizes in one stream.

The source build applies [UxPlay-usb.patch](../scripts/UxPlay-usb.patch) to UxPlay commit `aec205d49302df8d4eb291b9e927ed428b2d0166`. [Build-UxPlay.ps1](../scripts/Build-UxPlay.ps1) uses an MSYS2 UCRT64 prefix containing GCC, CMake, Ninja, pkgconf, libplist and gst-plugins-base, plus OpenSSL 3 headers and import libraries. The default prefixes below `%LOCALAPPDATA%\WiredCast\Packages\toolchain` are `msys64\ucrt64` and `openssl3\ucrt64`. Source builds require those build dependencies. The packaged runtime uses its verified receiver binary and source ZIP.

```powershell
.\Build.ps1
.\Tests\Test-Regression.ps1
.\Tests\Test-SignIn.ps1
.\Tests\Capture-Panels.ps1
.\kvm\Setup-Transport.ps1
.\kvm\Build.ps1 -Test
```

The default receiver output is %LOCALAPPDATA%\WiredCast\Build\1.0.2. The local build does not automatically switch USB sharing. A packaged installation supports the elevated helper.

The panel test renders WinForms using example settings and checks that screen-specific input follows detachment and return. Use an ordinary interactive Windows desktop. The receiver and input regressions use temporary state and simulated events. See [hardware checks](../kvm/docs/PHYSICAL_TESTS.md) and [troubleshooting](Troubleshooting.md) for device tests.

## Packaging

Run .\Package.ps1 in a clean checkout with the same native tools. It includes tracked sources, the verified host, the matching UxPlay source archive, the applications and their checksums. It creates a separate output directory, compiles the installer and runs its embedded payload verification. The host digest in scripts\Host.sha256 is specific to the reviewed native build. A compiler or source change can require a new binary review.

Use .clang-format with clang-format 23.1.5 for the C# sources. Keep per-device records, input environments, generated binaries and captures of private content outside the checkout.
