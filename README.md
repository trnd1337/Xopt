<p align="center">
  <img src="assets/xopt-logo.png" width="390" alt="Xopt logo with a Ruby Star X and white opt lettering">
</p>

# Xopt

Xopt is a **vibe-coded** Windows maintenance and hardware utility. It combines cleanup, Windows tuning, service status, restore points, and hardware support in an AMOLED-style desktop app.

## Features

- **Maintenance** — scan and clean selected Windows, browser, and graphics cache categories. Disk Cleanup can run with all available categories after confirmation. Session details show results and skipped items.
- **Optimization** — inspect, apply, and restore individual settings, including MMCSS, foreground scheduling, hardware-accelerated GPU scheduling, and power plans.
- **Services and recovery** — see service startup mode separately from its current state. Xopt checks System Restore in the background when started as administrator.
- **Hardware** — see installed graphics driver versions and check applicable driver and firmware updates through Windows Update. Includes AMD chipset installation on detected supported boards.
- **Third-party tools** — Xopt can prepare or launch supported utilities such as MSI Afterburner, DDU, NVCleanstall, Ryzen Master, and ZenTimings. HWiNFO provides CPU temperature and voltage when Shared Memory Support is active.

## Build and test

On **64-bit Windows 10 or 11** with .NET Framework 4.8, run from the repository folder:

```powershell
.\build.ps1
.\build.ps1 -Test
```

The build writes `bin/Xopt.exe`. It uses the Windows .NET Framework compiler and WPF. The test command checks the English interface, navigation, read-only scanning, service inventory, and cleanup against synthetic files. It leaves actual driver, service, registry tuning, and firmware changes untouched.

## Integration limits

- Windows Update reports packages offered to the PC. Vendor release references include a verification date and may be older than the newest vendor release. BIOS flashing is performed separately in UEFI.
- Some installers require UAC or vendor interaction. Third-party tools use their own windows. Automated OC Scanner and NVCleanstall selection depend on the controls exposed by the installed version. Automatic undervolting has yet to be implemented.
- Xopt displays sensor values only when HWiNFO publishes them. Driver installation, GPU tuning, restore point creation, and real Disk Cleanup require separate tests on a compatible PC.

Third-party executables are obtained separately by Xopt or from the respective publisher.
