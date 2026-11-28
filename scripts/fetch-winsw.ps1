# Downloads the WinSW service wrapper from GitHub Releases.
#
# 手动升级 WinSW：修改下面的默认 $Version 和 $Sha256，然后重新构建。
# 也可以直接调用：
#   .\scripts\fetch-winsw.ps1 -Version v2.14.0 -Sha256 <hash>
[CmdletBinding()]
param(
    [string]$Version = 'v2.14.0',
    [string]$Url,
    [string]$Sha256 = '',
    [string]$Destination,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# 已知版本的 SHA256。升级 WinSW 时建议在这里补一条。
$KnownSha256 = @{
    'v2.14.0' = '4ebd9dc3e817f80b2bd8c18f5bfe0d550241c1d08b57bd9694777a6e56a7b24f'
}

if (-not $Destination) {
    $Destination = Join-Path $PSScriptRoot '..\build\fort-tunnel-service.exe'
}
if (-not $Version.StartsWith('v')) {
    $Version = "v$Version"
}
if (-not $Sha256 -and $KnownSha256.ContainsKey($Version)) {
    $Sha256 = $KnownSha256[$Version]
}
if (-not $Url) {
    $Url = "https://github.com/winsw/winsw/releases/download/$Version/WinSW-x64.exe"
}

$Destination = [System.IO.Path]::GetFullPath($Destination)
$destDir = Split-Path -Parent $Destination
New-Item -ItemType Directory -Force $destDir | Out-Null
$versionFile = Join-Path $destDir 'winsw-version.txt'
$expected = if ($Sha256) { $Sha256.Trim().ToLower() } else { '' }

if (-not $Force -and (Test-Path $Destination)) {
    $actual = (Get-FileHash -Path $Destination -Algorithm SHA256).Hash.ToLower()
    $cachedVersion = if (Test-Path $versionFile) { (Get-Content $versionFile -Raw).Trim() } else { '' }
    if ($expected -and ($actual -eq $expected) -and ($cachedVersion -eq $Version)) {
        Write-Host "WinSW $Version already cached: $Destination"
        return
    }
}

Write-Host "Downloading WinSW $Version from $Url"
$temp = "$Destination.download"
try {
    Invoke-WebRequest -Uri $Url -OutFile $temp -UseBasicParsing
    $actual = (Get-FileHash -Path $temp -Algorithm SHA256).Hash.ToLower()
    if ($expected -and $actual -ne $expected) {
        throw "WinSW SHA256 校验失败：expected=$expected actual=$actual"
    }
    if (-not $expected) {
        Write-Warning "未提供 WinSW SHA256；本次下载哈希为 $actual"
    }
    Move-Item -Path $temp -Destination $Destination -Force
    Set-Content -Path $versionFile -Value $Version -Encoding ASCII
    Write-Host "WinSW staged: $Destination"
}
finally {
    Remove-Item $temp -Force -ErrorAction SilentlyContinue
}
