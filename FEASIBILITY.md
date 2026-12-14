# Can WiredCast extend an iPad desktop over USB-C?

**No independent desktop was demonstrated.** On the connected 11-inch M3 iPad Air, iPadOS created an extra video output and Windows decoded it in a separate window. Both developer video requests showed the same apps as the iPad. Windowed Apps offered no way to move one app into the test window. The release gate remains closed.

This is a result for this device, build and configuration. It does not establish a platform-wide impossibility. [Apple lists native external window support](https://support.apple.com/en-ie/105075) for this hardware. The missing capability is an interactive workspace on this particular output.

## Evidence from the physical device

Tested on December 12, 2026 with iPad15,3, iPadOS 27.2.1 (24B156), a trusted USB connection, Developer Mode and 84 RSD services. The PC was the USB host through a dock. The original WiredCast receiver and KVM were left running. No display driver, SpringBoard preference, pairing, security or sharing configuration was changed. The test retained counts and dimensions only.

| Required result | Observation | Decision |
| --- | --- | --- |
| iPadOS recognizes another display | A previously idle wireless slot acquired a 1280 × 800 mode at 60 Hz. It disappeared from the active set after teardown. | Video output confirmed |
| Independent content | The first window decoded 2,088 HEVC frames and the second decoded 1,355. Neither reported a decode error. Both showed the primary content. | Failed |
| Move a native application | The user found no move command and could not move a window onto either output. | Failed |
| Different native apps simultaneously | With two apps open in Windowed Apps, the second test showed both on both screens. The app names were not recorded. | Failed |
| Keyboard and pointer on an independent display | No interactive target appeared. HID service IDs stayed 257, 512, 1026, 1280 and 1281. No input was sent by the probe. | Unverified |
| Primary preview survives | The existing USB AirPlay connections stayed on ports 7000 and 7100. Display 3 remained 1920 × 1080 after testing. No continuous frame audit was performed. | Connection preserved |
| Two streams on one USB cable | A shared USB CoreDevice tunnel carried display 1 and a virtual output. In one common two-second interval they delivered 496 and 143 video packets. The media server reported two sessions during the run and zero afterward. | Transport confirmed |
| Stock iPadOS | Existing trusted developer services sufficed for the experiment. No system modifications were made. | Confirmed for tests |

A separate request for the existing AirPlay ID 3 returned a valid negotiation response but **zero video RTP packets** in a two-second sample. This does not settle whether a real HDMI or DisplayPort screen can be captured. Wired display ID 2 was inactive. Windows enumerated integrated cameras only.

## What ships in this source change

1. A [USB diagnostic executable and verification procedure](docs/Display-probe.md) with a read-only default and explicitly requested temporary media tests.
2. A separate resizable, view-only diagnostic window. It is never registered as an KVM target. The normal primary preview still detaches independently.
3. A **Settings** tab named **iPad displays** in a new source build. It checks a single connected USB iPad and explains the disabled **Create iPad Extended Display** action. The test window is command-line only. The previously published installer predates the tab.
4. A [protocol and source review](EXTERNAL_DISPLAY_RESEARCH.md) with the remaining evidence gaps and an optional hardware route.

Do not ship an enabled creation control until a fresh test passes all eight rows, including a real app move, correct input, independent resizing and app recovery on disconnect. A new ID, an extra decoder, different frame dimensions and an app-specific presentation are each insufficient.

## Most useful next hardware check

Use a USB-C display adapter attached to the **iPad as the video source** and a monitor or a capture input with a valid EDID. Confirm independent app placement on that output first. On the current dock the PC owns the monitor connections. A USB peripheral port on that dock has exposed no wired screen to the iPad. A UVC capture card could bring that HDMI picture into a separate Windows window, but keeping the present USB device connection simultaneously is unverified. This would require additional hardware.
