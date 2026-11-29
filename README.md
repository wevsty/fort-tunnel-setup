# fort-tunnel-setup

为 [fort-tunnel](https://github.com/wevsty/fort-tunnel) 提供 Windows 安装包，目标用户是不熟悉命令行的 Windows 管理员。

## 功能

- 一键安装 `fort-tunnel.exe` 到 `Program Files`。
- 可选注册 Windows 系统服务：
  - 使用 [WinSW](https://github.com/winsw/winsw) 包装上游 `fort-tunnel.exe`；
  - 默认启动 **C:\Program Files\fort-tunnel\services\service.yaml**：`0.0.0.0:5589 -> 127.0.0.1:3389`；
  - 自动启动、失败重启、日志写入程序目录的 `services\logs`。
- 注册 `.ftyaml` 文件关联：
  - 双击配置文件即可运行 `fort-tunnel run --config <文件>`；
  - 运行模式由上游 `fort-tunnel` 读取配置中的 `listen.mode` 决定。
- 安装向导可配置监听端口、本机后端地址、用户名和 PSK。
- 安装界面默认 **English**，可选简体中文；开始菜单快捷方式随语言切换。
- 自动生成 64 字符高熵 PSK。
- 可选添加入站防火墙规则。
- 卸载时清理服务、防火墙规则、文件关联、配置和日志。
- 重复安装/升级时保留已有的 `service.yaml`，不会改变端口、后端、用户名和 PSK，避免客户端失效。

## RDP 工具

安装目录的 `tools\` 下提供：

```text
set_execution_policy.bat   将 PowerShell 执行策略设为 RemoteSigned（需管理员权限）
RDPTool.ps1                交互式 RDP 配置工具
```

首次使用先运行 `set_execution_policy.bat`，之后直接运行 `RDPTool.ps1`。

## 构建

### 依赖

- Windows 10 / Server 2016 或更高版本（构建机）
- Go 1.27+
- [Inno Setup 6.7+](https://jrsoftware.org/isinfo.php)
- PowerShell 5.1+
- 网络访问 GitHub Releases


## 安全说明

- `asp` 只做认证、不做加密；RDP 自身有 TLS，适合该组合。
- 服务默认以 `LocalSystem` 运行。
- `service.yaml` 含 PSK，位于 `Program Files\fort-tunnel\services`，继承管理员可写、普通用户只读的权限。
- 安装包未签名，SmartScreen 可能提示未知发布者。

## 许可证

本项目使用 MIT 许可证，见 [`LICENSE`](LICENSE)。
