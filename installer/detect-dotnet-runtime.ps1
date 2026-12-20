# Detects whether the requested Microsoft.WindowsDesktop.App major runtime is installed.
# Exit code 0: compatible Desktop Runtime found; 1: not found or detection failed.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateRange(1, 2147483647)]
    [int]$MajorVersion
)

$ErrorActionPreference = 'Stop'

$dotnetCandidates = @()
if ($env:ProgramW6432) {
    $dotnetCandidates += Join-Path $env:ProgramW6432 'dotnet\dotnet.exe'
}
if ($env:ProgramFiles) {
    $dotnetCandidates += Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
}
$dotnet = $dotnetCandidates |
    Select-Object -Unique |
    Where-Object { Test-Path -LiteralPath $_ } |
    Select-Object -First 1

if (-not $dotnet) {
    Write-Output 'dotnet host not found'
    exit 1
}

try {
    $runtimes = & $dotnet --list-runtimes 2>$null
    $exitCode = $LASTEXITCODE
}
catch {
    Write-Output "failed to query dotnet runtimes: $($_.Exception.Message)"
    exit 1
}

if ($exitCode -ne 0) {
    Write-Output "dotnet --list-runtimes exited with code $exitCode"
    exit 1
}

foreach ($line in $runtimes) {
    if ($line -match '^\s*Microsoft\.WindowsDesktop\.App\s+(?<major>\d+)\.(?<minor>\d+)\.(?<patch>\d+)') {
        if ([int]$Matches['major'] -eq $MajorVersion) {
            Write-Output ("found compatible Desktop Runtime: " + $line.Trim())
            exit 0
        }
    }
}

Write-Output "Microsoft.WindowsDesktop.App $MajorVersion.x runtime not found"
exit 1
