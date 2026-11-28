# Verifies that Inno Setup's ISCC.exe is available.
# GitHub-hosted Windows runners already ship Inno Setup, but the image contents
# can change, so CI calls this script to fail fast with a clear message.
# The script never installs anything.
[CmdletBinding()]
param(
    [string]$IsccPath
)

$ErrorActionPreference = 'Stop'

function Find-Iscc {
    param([string]$Explicit)

    if ($Explicit) {
        if (Test-Path $Explicit) {
            return (Resolve-Path $Explicit).Path
        }
        throw "指定的 ISCC.exe 不存在：$Explicit"
    }

    $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    $roots = @(
        ${env:ProgramFiles(x86)},
        $env:ProgramFiles,
        (Join-Path $env:LOCALAPPDATA 'Programs')
    ) | Where-Object { $_ }

    foreach ($root in $roots) {
        $found = Get-ChildItem -Path (Join-Path $root 'Inno Setup*\ISCC.exe') -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($found) {
            return $found.FullName
        }
    }

    return $null
}

$iscc = Find-Iscc -Explicit $IsccPath
if (-not $iscc) {
    throw '找不到 Inno Setup 的 ISCC.exe。请安装 Inno Setup 6.3+，或使用 -IsccPath 指定。'
}

Write-Host "Inno Setup found: $iscc"
Write-Output $iscc
