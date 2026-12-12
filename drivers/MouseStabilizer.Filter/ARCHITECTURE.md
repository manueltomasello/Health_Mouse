# MouseStabilizer HID Filter Architecture

## Scope

The first implementation is an upper HID filter intended for test signing in a virtual machine.

It is not a WPF/Win32 hook and does not use SendInput. Its only job is to receive HID mouse reports from the device stack, preserve button/wheel bytes, filter X/Y reports, and forward the report unchanged or modified.

## Stages

1. Pass-through: forward every read report unchanged.
2. Detection: log report length and identify X/Y byte positions from HID descriptors.
3. Test filtering: modify only X/Y fields behind an atomic enabled flag.
4. App control: expose a kernel control device and IOCTL interface.
5. Signing and distribution: test signing, EV signing, attestation, installer, and uninstall.

## Safety properties

- Failure to parse a report causes pass-through.
- Failure to allocate memory causes pass-through.
- Filter disable is immediate and lock-free.
- Device removal, surprise removal, and stack teardown are handled in EvtCleanupCallback.
- No keyboard, button, wheel, touch, or vendor report is modified.
- Test must verify that disconnecting/unloading restores the original mouse behavior.

## Suggested implementation

- KMDF upper filter or UMDF 2.0 HID filter, selected after a descriptor experiment.
- `EvtIoRead`/completion interception for HID read reports.
- HID descriptor parser from the report descriptor, not fixed offsets.
- Control device for settings and emergency disable.
- IOCTL interface for start/stop and settings updates.
- Counters and ETW/WPP tracing for report processing.

## Out of scope initially

- UI features.
- SendInput.
- Low-level hooks.
- Global injection.
- Signed production release.
