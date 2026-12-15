# Native driver (phase 2)

The app talks to the kernel only through `IVirtualPortDriver` (`src/VComDriver.Core/Driver`). Phase 1 uses com0com.
Phase 2 replaces it with our own KMDF virtual serial driver, without changes above that interface.

## Why

- Ports should be installed under the **Ports (COM & LPT)** class so every application lists them.
- The driver should be attestation-signed under our own name, so it loads with Secure Boot and HVCI.
- Pair management should go through a control device (IOCTLs) instead of `setupc.exe`, with no batch files and no
  extra UAC prompt for listing.
- It enables features com0com can't provide: per-port statistics, and port sharing implemented in the driver itself.

## Shape

- KMDF, root-enumerated bus driver (`ROOT\VCOMBUS`) that creates child PDOs in pairs.
- Each child is a serial function driver implementing the `IOCTL_SERIAL_*` set (baud, line control, handflow,
  wait mask, modem status, purge, timeouts) and cross-wiring its pair: RTS→CTS, DTR→DSR/DCD, TX→RX.
- Control device `\\.\VComBus` with IOCTLs: `CREATE_PAIR`, `REMOVE_PAIR`, `LIST_PAIRS`.
- COM names claimed via the COM Name Arbiter (`ComDB`) and published under `HARDWARE\DEVICEMAP\SERIALCOMM`.

## Prerequisites

- Visual Studio 2022 with the **Windows Driver Kit** (not installed on the current dev machine).
- For development: `bcdedit /set testsigning on` and a test certificate.
- For distribution: an EV code-signing certificate and a Partner Center (hardware dashboard) account for attestation signing.

## Integration

Add `NativeDriver : IVirtualPortDriver` in Core, backed by `DeviceIoControl` on `\\.\VComBus`. Then choose the driver
in `App.xaml.cs` based on which one is installed.
