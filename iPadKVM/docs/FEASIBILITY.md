# Feasibility on the tested Windows PC and iPad

## Observed

- Windows 11 Home x64 10.0.26300. AppleMobileDeviceProcess listened on TCP 27015. Apple's composite and MI_01 mobile-device drivers reported 538.0.0.0. USB VID 05AC, PID 12AB. MI_00 exposed WPD. MI_02 used UsbNcm 10.0.26100.10248. A second NCM function MI_04 reported Code 10. No driver, sharing, network adapter or radio changes were made by iPadKVM.
- The PC exposed a UCM-UCSI controller. We found no Windows USB function controller presenting a programmable peripheral interface. Type-C alone is insufficient evidence of that capability. USBMux and CoreDevice worked without reconfiguring the port.
- A trusted iPad15,3 (J607AP), iPadOS 27.2.1 (24B156) advertised 61 RSD services before Developer Mode. The Windows reveal action exposed the switch. The owner enabled it, restarted and confirmed. The device then exposed 63 services, still without HID. The authorized signed developer image setup raised the count to 84 and exposed UniversalHID, Indigo, display and device-info services. These counts are observations, not compatibility checks.
- The iPad reported native dimensions 1640 × 2360 at rot270, giving a 2360 × 1640 landscape canvas. Apple’s default 0x501 trackpad reported pointer suppression. A conventional relative mouse descriptor and report ID 2 registered but produced no visible motion, including with a temporary CoreDevice media stream. No claim about every possible relative report follows.
- A separately registered mouse using UniversalHID absolute report 19 produced a visible circle. After closing the experimental media processes, a fresh session without CoreDevice media moved the pointer left to right on the physical iPad as observed by its owner. The owner also confirmed an uppercase A in Notes with Shift and the A usage. The regular input path never requests video. An independent WiredCast receiver was running. The test forced USBMux USB, without disabling system radios or independently testing the iPad with all mirroring off.
- The owner confirmed pointing, clicking, dragging, scrolling and typing through the USB-C AirPlay preview. The initial scroll distance was inconsistent. The revised encodings and measured outcomes appear in [protocol research](USB_PROTOCOL_RESEARCH.md). Smoothness across apps remains subjective. No measurements of glass-to-glass input delay were made.
- After a Windows secure desktop transition the trial was observed stopped with Windows ownership. A subsequent probe saw the iPad unlocked with the same 84 services. The Windows desktop had changed from two displays to three including a negative-X 1080p panel and a 3440 × 1440 panel.

## Remaining limits

The physical monitor edge algorithm has simulated coverage. The user has not confirmed a complete physical out-and-back crossing. Native hover shapes, right and middle clicks, long-held repetition, two-axis scrolling, system-wide behavior, portrait rotation under load, sleep, unplug and crash recovery still need individual hardware checks. Absolute coordinates are commands. The iPad does not return observed pointer positions. A touch can move the real pointer until the next absolute update.

Direct capture and LAN AirPlay expose the same preview interface. Direct capture may remove USBMux during a configuration change. The first LAN probes missed the advertisement. With the iPad connected separately by Ethernet and USB disconnected, the Windows Bonjour daemon resolved the paired device. The authenticated Ethernet session exposed UniversalHID. The tray reported LAN ready at 2360 × 1640 during 1554 × 1080 LAN AirPlay reception. The connection used the PC's Ethernet 4 interface. Visibility in Screen Mirroring alone does not establish an input channel. The owner confirmed pointer movement over Ethernet. Keyboard, buttons and scrolling on LAN still need separate confirmation.

The optional serial bridge and firmware are experimental. Default USB needs no custom hardware. The iPadKVM build contains no Bluetooth transport. The owner explicitly excluded it after the initial hardware inventory.

## Latency

A 1,169-event USB preview trial displayed p50/p95/p99 of 2.83/5.79/7.12 ms for queue residence and 1.39/4.25/10.63 ms for sending. The sample predates a further motion coalescing change. These two distributions cannot be summed percentile by percentile. Send includes local IPC, serialization and submission to the user-space tunnel. It excludes device execution and AirPlay delay. These measurements do not demonstrate a sub-5 ms tail or isolate the physical USB transfer time.
