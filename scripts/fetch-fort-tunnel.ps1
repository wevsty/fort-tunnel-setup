# Downloads the fort-tunnel Windows amd64 binary from GitHub Releases.
# Default: latest stable release (the "stable" release alias + latest.json).
# Explicit: -Version 1.0.2 downloads that tagged release and verifies checksums.txt.
[CmdletBinding()]
param(
    [string]$Version = 'latest',
    [string]$Destination,
    [string]$Repo = 'wevsty/fort-tunnel'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if (-not $Destination) {
    $Destination = Join-Path $PSScriptRoot '..\build'
}
$assetName = 'fort-tunnel_windows_amd64.zip'
$dest = [System.IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Force $dest | Out-Null

function Invoke-GitHubRequest {
    param([string]$Uri)
    return Invoke-WebRequest -Uri $Uri -UseBasicParsing -Headers @{
        'User-Agent' = 'fort-tunnel-setup'
        'Accept'     = 'application/vnd.github+json'
    }
}

function Invoke-GitHubText {
    param([string]$Uri)
    $response = Invoke-GitHubRequest $Uri
    if ($response.Content -is [byte[]]) {
        return [System.Text.Encoding]::UTF8.GetString($response.Content)
    }
    return [string]$response.Content
}

if ($Version -eq 'latest') {
    $meta = Invoke-GitHubText 'https://github.com/wevsty/fort-tunnel/releases/download/stable/latest.json' | ConvertFrom-Json
    $version = $meta.version
    $tag = $meta.tag
    $entry = $meta.assets.windows_amd64
    if ($null -eq $entry) {
        throw 'latest.json 中没有 windows_amd64 资产'
    }
    $assetName = $entry.name
    $expected = $entry.sha256.ToLower()
    $downloadUrl = "https://github.com/$Repo/releases/download/stable/$assetName"
}
else {
    $version = $Version.TrimStart('v')
    $tag = "v$version"
    $assetName = "fort-tunnel_${version}_windows_amd64.zip"
    $downloadUrl = "https://github.com/$Repo/releases/download/$tag/$assetName"

    $checksums = Invoke-GitHubText "https://github.com/$Repo/releases/download/$tag/checksums.txt"
    $line = ($checksums -split "`r?`n") |
        Where-Object { $_ -match [regex]::Escape($assetName) } |
        Select-Object -First 1
    if (-not $line) {
        throw "checksums.txt 中找不到 $assetName"
    }
    $expected = ($line -split '\s+')[0].ToLower()
}

Write-Host "fort-tunnel version: $version ($tag)"
Write-Host "Downloading $downloadUrl"

$zip = Join-Path $dest 'fort-tunnel-upstream.zip'
$extract = Join-Path $dest 'fort-tunnel-upstream'
Invoke-WebRequest -Uri $downloadUrl -OutFile $zip -UseBasicParsing

$actual = (Get-FileHash -Path $zip -Algorithm SHA256).Hash.ToLower()
if ($actual -ne $expected) {
    Remove-Item $zip -Force -ErrorAction SilentlyContinue
    throw "SHA256 校验失败：expected=$expected actual=$actual"
}
Write-Host "SHA256 verified: $actual"

Remove-Item $extract -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive -Path $zip -DestinationPath $extract -Force
$binary = Get-ChildItem -Path $extract -Recurse -Filter 'fort-tunnel.exe' -File | Select-Object -First 1
if (-not $binary) {
    throw '压缩包中找不到 fort-tunnel.exe'
}
Copy-Item $binary.FullName (Join-Path $dest 'fort-tunnel.exe') -Force

$license = Get-ChildItem -Path $extract -Recurse -Filter 'LICENSE*' -File | Select-Object -First 1
if ($license) {
    Copy-Item $license.FullName (Join-Path $dest 'LICENSE.fort-tunnel.txt') -Force
}
else {
    throw '压缩包中找不到 fort-tunnel LICENSE'
}

Set-Content -Path (Join-Path $dest 'upstream-version.txt') -Value $version -Encoding ASCII
Set-Content -Path (Join-Path $dest 'upstream-tag.txt') -Value $tag -Encoding ASCII
Remove-Item $zip, $extract -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "fort-tunnel $version staged at $dest"
Write-Output $version
