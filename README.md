# fort-tunnel-setup

English | [简体中文](docs/README_zh_cn.md)

Windows installer for [fort-tunnel](https://github.com/wevsty/fort-tunnel), intended to make `fort-tunnel` easier for administrators and users.

## Features

- [x] Installation wizard for `fort-tunnel`.
- [x] Registers `fort-tunnel` as a Windows service that starts automatically.
- [x] Quick launch for configuration files.

## Service management

Windows service:

- The service is hosted by `fort-tunnel-guard.exe` using the Windows Service Control Manager and WFP.
- Starts with **C:\Program Files\fort-tunnel\services\service.yaml** by default.
- Starts automatically, restarts core on failure, writes logs to `services\logs` under the installation directory, and applies dynamic WFP blocks using the rules in `services\guard.yaml`.

After the service is installed, `services\services_manager.bat` provides an interactive menu for the service.

## Script tools

After installation, the `tools\` directory contains:

```text
set_execution_policy.bat            Sets the PowerShell execution policy to RemoteSigned (requires administrator rights)
RDPTool.ps1                         Interactive RDP configuration tool
WindowsFirewall-SafetyChanges.ps1   Confirmation and rollback for Windows Firewall changes
```

Run `set_execution_policy.bat` first; otherwise Windows may refuse to run the ps1 scripts.

## Build

### Requirements

- Windows 10 / Server 2016 or later (build machine)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Inno Setup 6.7+](https://jrsoftware.org/isinfo.php)
- PowerShell 5.1+
- [fort-tunnel](https://github.com/wevsty/fort-tunnel)

This project is built automatically with GitHub Actions. Download binaries from the [Releases](https://github.com/wevsty/fort-tunnel-setup/releases) page.

### Version and release

The repository default project version is stored in the root `VERSION` file (`1.0.0`) and is used for local builds. For a release, push a tag such as `v1.1.1`; the Release workflow extracts the version from that tag, overwrites the workspace `VERSION` file with it, and then builds and publishes the matching installer.

## License

This project is licensed under the MIT License. See [`LICENSE`](LICENSE).
