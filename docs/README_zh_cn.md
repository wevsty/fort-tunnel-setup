# fort-tunnel-setup

[English](../README.md) | 简体中文

为 [fort-tunnel](https://github.com/wevsty/fort-tunnel) 提供 Windows 安装包，目标是更方便管理员/用户使用 `fort-tunnel` 。

## 已完成功能

- [x] 为 `fort-tunnel` 提供安装向导。
- [x] 为 `fort-tunnel` 提供注册服务自动启动功能。
- [x] 为 `fort-tunnel` 提供快捷启动配置文件功能。

## 服务管理

Windows 系统服务：

- 服务由 `fort-tunnel-guard.exe` 直接通过 Windows 服务控制管理器和 WFP 托管；
- 默认启动 **C:\Program Files\fort-tunnel\services\service.yaml**
- 自动启动、core 失败重启、日志写入程序目录的 `services\logs`，并按 `services\guard.yaml` 中的规则执行动态 WFP 封禁。

安装服务后，`services\` 目录下的 `services_manager.bat` 为服务提供交互式菜单。

## 脚本工具

安装后安装目录的 `tools\` 下提供：

```text
set_execution_policy.bat            将 PowerShell 执行策略设为 RemoteSigned（需管理员权限）
RDPTool.ps1                         交互式 RDP 配置工具
WindowsFirewall-SafetyChanges.ps1   提供 Windows 防火墙修改确认和回滚功能
```

建议使用 `set_execution_policy.bat` 修改 PowerShell 执行策略，否则系统可能拒绝运行 ps1 脚本。

## 构建

### 依赖

- Windows 10 / Server 2016 或更高版本（构建机）
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Inno Setup 6.7+](https://jrsoftware.org/isinfo.php)
- PowerShell 5.1+
- [fort-tunnel](https://github.com/wevsty/fort-tunnel)

本项目使用 Github actions 自动构建，请通过 [Release](https://github.com/wevsty/fort-tunnel-setup/releases) 页面获取二进制文件

### 版本与发布

项目默认版本号保存在根目录的 `VERSION` 文件中（默认 `1.0.0`），用于本地构建。发布时只需推送标签（例如 `v1.1.1`），Release workflow 会从推送标签中提取版本号、覆盖工作区的 `VERSION` 文件，然后按该版本号构建并发布安装包。

## 许可证

本项目使用 MIT 许可证，见 [`LICENSE`](../LICENSE)。
