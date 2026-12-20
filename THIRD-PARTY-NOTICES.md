# 第三方许可

本安装包包含或调用以下第三方软件。

## fort-tunnel

- 项目：https://github.com/wevsty/fort-tunnel
- 许可：MIT
- 安装包内许可文件：`LICENSE.fort-tunnel.txt`

## .NET 10 Desktop Runtime (Windows x64)

- 项目：https://github.com/dotnet/runtime
- 许可：MIT
- 安装包内文件：`windowsdesktop-runtime-10.0.16-win-x64.exe`
- 说明：安装器在缺少 .NET 10 Desktop Runtime 时静默安装官方离线安装包。

## Vanara.PInvoke.FwpUClnt / Vanara.Core / Vanara.PInvoke.Rpc / Vanara.PInvoke.Ws2_32

- 项目：https://github.com/dahall/Vanara
- 版本：5.0.8
- 许可：MIT
- 用途：Windows Filtering Platform 与 Win32 P/Invoke 声明。

## YamlDotNet

- 项目：https://github.com/aaubry/YamlDotNet
- 版本：18.1.1
- 许可：MIT
- 用途：解析 `services/guard.yaml` 配置文件。

## Serilog / Serilog.Sinks.File

- 项目：https://github.com/serilog/serilog
- 项目：https://github.com/serilog/serilog-sinks-file
- 版本：Serilog 4.4.2 / Serilog.Sinks.File 8.0.0
- 许可：Apache-2.0
- 用途：guard 服务日志记录与文件轮转。

## Microsoft.Extensions.Hosting / WindowsServices / ServiceProcess.ServiceController

- 项目：https://github.com/dotnet/runtime
- 版本：10.0.16
- 许可：MIT
- 用途：Windows 服务宿主、托管生命周期与服务控制。

## Inno Setup 中文翻译

- 项目：https://github.com/jrsoftware/issrc
- 文件：`installer/languages/ChineseSimplified.isl`
- 维护者：Zhenghan Yang
- 许可：随 Inno Setup 分发；仅用于安装界面本地化。
