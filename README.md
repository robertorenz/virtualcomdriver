# Virtual COM Manager

A Windows desktop app for creating and managing virtual serial (COM) ports, similar in scope to commercial
virtual serial port tools. Applications see the virtual ports as ordinary COM ports.

**Download:** the latest installer is on the [Releases page](https://github.com/robertorenz/virtualcomdriver/releases/latest).

## Features

| Route | What it does |
|---|---|
| **Port pair** | Two linked virtual ports (e.g. `COM10 ⇄ COM11`), like a null-modem cable. Optional baud-rate emulation. Optionally routed through the app so traffic can be monitored and logged, with RTS/CTS and DTR/DSR mirrored. |
| **Split port** | Shares one real port (e.g. `COM1`) between several applications. Each application opens its own virtual port; incoming data goes to all of them, and their writes are merged to the real port. |
| **Join ports** | Combines several ports into one virtual port. Data from every source arrives on it, and writes go to all sources. |
| **Printer port** | A virtual COM port that prints, to one of three targets. **USB printer port (direct)**: raw bytes go straight to a USB printer (USB001...) through the usbprint interface, with no driver or queue. This is the right choice for ESC/POS receipt printers (e.g. Posline IT1260), with an optional feed-and-cut after each job and a test-receipt button. **Serial / USB-serial COM port**: immediate two-way passthrough to a printer on a COM port. **Windows printer**: data becomes a print job on any installed printer, when the port has been idle for a set time. **Text** mode renders plain text on any printer (strips common ESC/P codes, handles form feeds, OEM code pages). **Raw** mode passes bytes to the spooler unchanged, for ESC/P, ESC/POS, PCL or ZPL printers. |
| **Traffic monitor** | Live hex/ASCII view of all routed traffic, with route filter, pause, export and per-route daily log files. |

**COM ports** (button on the Ports & Routes page and in the route editor) lists every COM number: available, busy, reserved by
Windows for a device that is not connected, or not working, plus the free numbers a new port can use.

The app also has a tray icon, so routes keep running when the window is closed, plus auto-start of routes, single-instance behaviour, and modal dialogs throughout.

## Architecture

```
┌──────────────────────── VComDriver.App (WPF, .NET 9) ─────────────────────────┐
│  Routes · Monitor · Driver pages, route editor, modal dialogs, tray icon      │
└───────────────────────────────────┬───────────────────────────────────────────┘
┌──────────────────────── VComDriver.Core ──────────────────────────────────────┐
│ RouteManager ── provisions pairs, persists config, owns runtimes              │
│ HubRuntime (split / join / monitored pair)   PrinterRuntime (text / raw)      │
│ PortEndpoint (event reads, queued writes)    TrafficHub → monitor / logger    │
│ IVirtualPortDriver  ◄── Com0comDriver (setupc.exe)   ◄── future KMDF driver   │
└───────────────────────────────────────────────────────────────────────────────┘
```

Every virtual port is one end of a driver pair. Applications open the visible end (`COM20`) and the engine opens
the hidden end (`CNCB3`). Plain port pairs are linked inside the driver and keep working when the app is closed.
All other routes need the app running.

The driver sits behind `IVirtualPortDriver`. Today it is implemented with the free, signed
[com0com](https://sourceforge.net/projects/com0com/) driver; see [driver/README.md](driver/README.md) for the plan
to replace it with a native KMDF driver.

## Requirements

- Windows 10/11 x64, .NET 9 Desktop Runtime
- com0com driver, **version 2.2.2.0** (`com0com-2.2.2.0-x64-fre-signed.zip`). The Driver page links to it and checks the installation.
  Do not use 3.0.0.0: with Secure Boot on, Windows can reject its signature (Device Manager code 52) and no port works.
- Creating or removing ports shows one administrator (UAC) prompt per operation. The app itself runs unelevated.

## Build & run

```powershell
dotnet build VirtualComDriver.slnx
dotnet test
dotnet run --project src/VComDriver.App
```

## Installer

```powershell
pwsh installer\build-installer.ps1            # version taken from VComDriver.App.csproj
pwsh installer\build-installer.ps1 -Version 0.2.7
```

This publishes a self-contained win-x64 build (no .NET install needed on target machines) and compiles
`installer\VComDriver.iss` with Inno Setup 6 into `run\VirtualComManager-Setup-<version>.exe`. The setup:

- installs to `Program Files\Virtual COM Manager` with a Start-menu shortcut and an optional desktop shortcut
- can start the app with Windows (`--minimized`, tray only), so routes are always active
- closes a running copy first (after asking), and offers the com0com download page if the driver is missing
- on uninstall, asks whether to remove saved routes, settings and logs

`installer\make-icon.ps1` regenerates `src\VComDriver.App\Assets\app.ico`.

The configuration is stored in `%ProgramData%\VComDriver\config.json`. Traffic logs are written to `%ProgramData%\VComDriver\logs`.

## Known limitations

- com0com 2.2.2.0 is signed with an older certificate. On some Windows 11 systems with Secure Boot or HVCI the driver
  may not load. The [Windows driver policy](https://support.microsoft.com/en-us/windows/hardware/drivers/the-windows-driver-policy)
  introduced in 2026 also stops trusting older cross-signed drivers once a PC moves from evaluation to enforcement.
  The app detects a blocked driver and says so before creating ports.
- Ports created by com0com appear under "com0com - serial port emulators" in Device Manager, not under "Ports".
  A few legacy applications only list ports from the Ports class.
- com0com ports that no route uses are reused: create a printer, split or join port with that name and the app takes over the
  existing pair. Unused pairs can also be removed on the Driver page.
- com0com 2.2.2.0 keeps the settings of a removed pair in the registry. The app ignores those leftovers and deletes them when it
  removes or creates ports, so a removed port's number can be used again straight away.
- Split routes open the real port with fixed settings (configured in the route). Line-setting changes made by client
  applications are not forwarded to the device.
- Text-mode printing removes common ESC/P commands on a best-effort basis. Use Raw mode for exact printer-language output.
- Some v4 (XPS-only) printer drivers reject RAW jobs. Use Text mode, or a printer with a v3 driver, for raw output.

## Project layout

```
src/VComDriver.Core     engine, driver abstraction, printing, config
src/VComDriver.App      WPF user interface
tests/VComDriver.Core.Tests  unit tests (parser, port names, text formatting)
driver/                 native KMDF driver plan
installer/              Inno Setup script, build script, icon generator
run/                    installer output
```
