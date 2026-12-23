# DX Rotator Control

**Rotator Control, DX Spots and Station Control for Amateur Radio**

DX Rotator Control is a Windows application that combines antenna rotator control with live DX spot monitoring on a world map. A compact status bar adds transceiver control, a CW keyer, a voice keyer and PTT switching, so the most important station functions are available without switching between programs.

The map shows the current day and night side of the earth, the home station, the short and long path bearings to a selected DX station and the actual rotor heading. Spots from a telnet DX cluster and from SpotCollector are placed on the map, and a double click or a right click turns the antenna to the station.

## Features

### World Map and DX Spots

- World map with a real-time day/night terminator, calculated from the current UTC time and the exact solar position (including the equation of time, accurate to well below one minute). The Windows time zone and the local time do not affect the map; the locator only centres the map.
- Home locator (6, 8 or 10 characters) with short path and long path bearings.
- Great-circle lines to the selected spot and to the current rotor heading.
- DX cluster spots shown as markers with the call sign.
- Hovering over a marker shows the complete spot. Several spots in the same DXCC entity are listed one below the other.
- Double click or right click on a marker turns the rotor, optionally only sets the transceiver frequency.
- Call signs are evaluated with a DXCC list. Large countries such as the USA, Canada, Australia and Brazil are split into their call areas, and Japanese stations are placed in the correct district.

### Rotator Control

- Rotor presets for common controllers, stored in `rotator.ini`: Yaesu GS-232, AlphaSpid, HyGain/ARCO DCU-1, ARSwin, Heathkit, Rotor-EZ, LP-Rotor, RC2800PX, Prosistel, Radant APU1-A, SARtek, TIC and TrackBox.
- Selecting a preset fills in the command templates, which can still be edited manually.
- COM port selection only offers ports that are actually present on the system.
- The current heading is polled periodically and drawn on the map.

### DX Cluster and SpotCollector

- Telnet DX cluster connection with configurable host, port and login.
- Optional SpotCollector web interface. When both sources are active, the spots are merged and sorted by time.
- Configurable number of spots.
- Spot filters: all spots, the current band, the band and its neighbours, or a custom list of bands.

### Status Bar

- Transceiver frequency and mode display through N1MM+ (UDP), DXLab Commander (TCP) or a Hamlib rigctl server. The CAT source is selected in the configuration dialog.
- CW keyer through a WinKeyer, with function keys, adjustable speed and a direct CW entry line.
- Voice keyer that plays wave files through the selected sound card.
- PTT control through VOX, a COM port line (RTS or DTR), the Hamlib rigctl server or DXLab Commander. The PTT is released when the program is closed.
- Interface languages: German, English and Spanish.

## System Requirements

- Windows operating system (64 bit).
- Microsoft .NET Framework 4.8.1.
- A serial port for the rotator (a USB-to-serial adapter is sufficient).
- A sound card for the voice keyer.
- A WinKeyer for CW transmission (optional).
- A Hamlib rigctl server or DXLab Commander for PTT and CAT control (optional).

## Building from Source

DX Rotator Control is written entirely in **C#** and targets **.NET Framework 4.8.1**.

The project is distributed as source code only. No precompiled binaries or ready-to-use executable packages are provided.

The application can be built with the free **Visual Studio Community Edition**. No paid development tools are required.

1. Clone or download this repository to your computer.
2. Open the solution file (`DXRotator.sln`) in Visual Studio.
3. Make sure the **.NET Framework 4.8.1 Developer Pack** is installed.
4. Allow Visual Studio to restore the NuGet packages (NAudio).
5. Select the desired build configuration (`Debug` or `Release`).
6. Build the solution using **Build → Build Solution**.
7. The executable is created in the `bin\Debug` or `bin\Release` folder. Copy the executable together with all required DLL files to the directory where the program should run.

## Configuration

All files are stored in the directory of the executable:

- `config.ini` – all settings, shared by the main window and the status bar.
- `rotator.ini` – command templates for the supported rotator types.
- `Entidades DXCC.CSV` – DXCC entity list used for call sign evaluation.
- `day.jpg`, `night.jpg` – map images for the day and night side.

The configuration dialog is opened from the main window. It contains the station data, the paths, the rotor settings, the DX cluster and SpotCollector connection, the status bar, the CAT control, the PTT control and the language.

`PcClockMode` in the `[General]` section defines how the true UTC time is derived from the PC clock:

- `auto` (default) – normal Windows setup: the clock and the Windows time zone match (clock on local time, or clock on UTC with the Windows time zone set to UTC). UTC is taken from Windows.
- `utc` – only needed when the PC clock was set to UTC manually while the Windows time zone was left at local time. The displayed clock value is then used as UTC directly. The same choice is available as "PC clock" in the configuration dialog.

## Documentation

The user documentation is available as PDF in German, English and Spanish:

| Language | File |
|---|---|
| Deutsch | [docs/Hilfe_DXRotatorControl.pdf](docs/Hilfe_DXRotatorControl.pdf) |
| English | [docs/Help_DXRotatorControl.pdf](docs/Help_DXRotatorControl.pdf) |
| Español | [docs/Ayuda_DXRotatorControl.pdf](docs/Ayuda_DXRotatorControl.pdf) |

## License

DX Rotator Control is licensed under the **GNU General Public License v3.0 (GPL-3.0)**.

You are free to use, study, modify and redistribute the software under the terms of the GPL-3.0 license.

See the [LICENSE](LICENSE) file for the complete license text.

Third-party components and their licenses are listed in [THIRD-PARTY-LICENSES.md](THIRD-PARTY-LICENSES.md).

## Disclaimer

Rotator control and PTT switching act on real hardware. Make sure that the configured COM port, the command templates and the PTT line match your station before using the program. The author accepts no liability for damage to antennas, rotors, transceivers or other equipment.

## Copyright

Copyright © 2026 Jürgen Häfele (DL4SDW).

All rights reserved except as expressly permitted under the terms of the accompanying open-source license.
