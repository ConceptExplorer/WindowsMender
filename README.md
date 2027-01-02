# WindowsMender v1.1.0

[![WinGet](https://img.shields.io/badge/WinGet-ConceptExplorer.WindowsMender-0078D4?logo=windows&logoColor=white)](https://github.com/microsoft/winget-pkgs/tree/master/manifests/c/ConceptExplorer/WindowsMender)

![WindowsMender UI Preview](assets/preview.png)

A modern, lightweight WPF desktop application designed for Windows OS diagnostics, WinSxS component store repair, and update troubleshooting.

## Install

Download the standalone executable from the [Releases page](https://github.com/ConceptExplorer/WindowsMender/releases). Run it as administrator.

### Winget

WindowsMender 1.1.0 is available in the public Winget catalog. Open **PowerShell** on Windows 11 and run:
```powershell
winget install --id ConceptExplorer.WindowsMender --exact --source winget
```

If Winget cannot find the package, run `winget source update` first.

Windows Sandbox does not include Winget. Install Winget in the sandbox first, then run the same command. Windows 10 users may need to update App Installer first.

## Features
- **Guided 6-Step Flow:** Numbered buttons with down arrows show the suggested order from first checks to deep repair.
- **Admin Elevation Check:** Automatic UI prompt to restart with administrator privileges when needed.
- **Service Diagnostics:** Shows the status and startup type of core update services (`wuauserv`, `bits`, `cryptsvc`, `msiserver`) and warns when Windows Update is blocked, for example by Windows Update Blocker (WUB).
- **Event Log Reader:** Scans the System event log in the background for recent Windows Update entries.
- **Pending Reboot Check:** Reads the registry flags for pending CBS and Windows Update reboots.
- **Cache Cleaner:** Stops update services, then clears `SoftwareDistribution` and `Catroot2` with retry if a folder is locked. No restart is needed.
- **Force Update Detection:** Asks the Windows Update Agent to scan for updates now, with a UsoClient fallback.
- **Component Store Repair:** Executes DISM `RestoreHealth` with live output and clear progress feedback.
- **Safe Controls:** One task runs at a time, locked buttons fade out, long tasks show a Cancel button that restores services, and Clear Caches and DISM ask for confirmation in a dark in-window panel.
- **Dark Mode UI:** Clean, responsive WPF user interface with text-wrapped logging and interactive tooltips.

## System Requirements
- **OS:** Windows 10 or Windows 11 (64-bit) / Windows Server 2016 or newer.
- **Privileges:** Administrator access is required to manage system services and run DISM component store repairs.
- **Runtime:** Self-contained executable (.NET 10 runtime bundled).

## License
Distributed under the MIT License. See `LICENSE` for details.
