# Builds the fort-tunnel Windows installer.
[CmdletBinding()]
param(
    [string]$FortTunnelVersion = 'latest',
    [string]$IsccPath,
    [string]$Destination,
    [switch]$SkipDownload,
    [switch]$SkipTests,
    [switch]$NoInstaller
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $Destination) {
    $Destination = Join-Path $root 'build'
}
$build = [System.IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Force $build | Out-Null

$versionFile = Join-Path $root 'VERSION'
if (-not (Test-Path -LiteralPath $versionFile)) {
    throw "找不到版本文件：$versionFile"
}
$AppVersion = (Get-Content -LiteralPath $versionFile -Raw).Trim()
if (-not $AppVersion) { throw 'VERSION 文件为空，无法确定安装包版本号' }

Push-Location $root
try {
    if (-not $SkipDownload) {
        Write-Host '==> Downloading latest fort-tunnel release'
        $upstreamVersion = & (Join-Path $PSScriptRoot 'fetch-fort-tunnel.ps1') `
            -Version $FortTunnelVersion `
            -Destination $build
        $upstreamVersion = ($upstreamVersion | Select-Object -Last 1).ToString().Trim()
    }
    else {
        $versionFile = Join-Path $build 'upstream-version.txt'
        if (-not (Test-Path $versionFile)) {
            throw "找不到 $versionFile；请先运行 scripts\fetch-fort-tunnel.ps1"
        }
        $upstreamVersion = (Get-Content $versionFile -Raw).Trim()
    }
    if (-not $upstreamVersion) { throw '无法确定 fort-tunnel 上游版本' }

    if (-not (Test-Path (Join-Path $build 'fort-tunnel.exe'))) {
        throw 'build\fort-tunnel.exe 不存在'
    }
    if (-not (Test-Path (Join-Path $build 'LICENSE.fort-tunnel.txt'))) {
        throw 'build\LICENSE.fort-tunnel.txt 不存在'
    }

    Write-Host "==> fort-tunnel upstream version: $upstreamVersion"
    Write-Host "==> setup version: $AppVersion"

    if (-not (Get-Command 'dotnet' -ErrorAction SilentlyContinue)) {
        throw '找不到 dotnet 命令，请先安装 .NET 10 SDK。'
    }

    if (-not $SkipTests) {
        Write-Host '==> Running .NET tests'
        & dotnet test (Join-Path $root 'FortTunnel.sln') -c Release | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'dotnet test failed' }
    }

    Write-Host '==> Publishing ftyaml-launcher.exe'
    & dotnet publish (Join-Path $root 'src\FortTunnel.Launcher\FortTunnel.Launcher.csproj') `
        -c Release -r win-x64 --self-contained false `
        -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
        "-p:Version=$AppVersion" `
        -o $build | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'launcher publish failed' }

    Write-Host '==> Publishing fort-tunnel-guard.exe'
    & dotnet publish (Join-Path $root 'src\FortTunnel.Guard\FortTunnel.Guard.csproj') `
        -c Release -r win-x64 --self-contained false `
        -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
        "-p:Version=$AppVersion" `
        -o $build | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'guard publish failed' }

    Write-Host '==> Downloading .NET Desktop Runtime'
    & (Join-Path $PSScriptRoot 'fetch-dotnet-runtime.ps1') `
        -Destination $build | Out-Null

    if ($NoInstaller) {
        Write-Host "Staging complete: $build"
        return
    }

    if (-not $IsccPath) {
        $candidates = @()
        foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles, (Join-Path $env:LOCALAPPDATA 'Programs'))) {
            if ($base) {
                $candidates += Get-ChildItem -Path (Join-Path $base 'Inno Setup*\ISCC.exe') -ErrorAction SilentlyContinue |
                    ForEach-Object { $_.FullName }
            }
        }

        $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
        $candidates = @($command.Source) + $candidates
        $IsccPath = $candidates | Where-Object { $_ } | Select-Object -First 1
    }
    if (-not $IsccPath) {
        throw '找不到 Inno Setup 的 ISCC.exe。请安装 Inno Setup 6.3+，或使用 -IsccPath 指定。'
    }

    $dist = Join-Path $root 'dist'
    New-Item -ItemType Directory -Force $dist | Out-Null
    Write-Host "==> Compiling installer with $IsccPath"
    & $IsccPath `
        "/DAppVersion=$AppVersion" `
        "/DSourceDir=$build" `
        (Join-Path $root 'installer\fort-tunnel.iss') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed' }

    $installer = Join-Path $dist "fort-tunnel-setup-$AppVersion-windows-amd64.exe"
    if (-not (Test-Path $installer)) {
        throw "安装包未生成：$installer"
    }
    Write-Host ''
    Write-Host "Installer: $installer"
    Write-Output $installer
}
finally {
    Pop-Location
}
