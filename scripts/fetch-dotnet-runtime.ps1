# Downloads the .NET 10 Desktop Runtime x64 installer used offline by the setup.
# To update the runtime, change $Version or pass -Url. The downloaded file is
# validated by its Microsoft Authenticode signature and Microsoft signer details.
[CmdletBinding()]
param(
    [string]$Version = '10.0.16',
    [string]$Url,
    [string]$Destination
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

if (-not $Destination) {
    $Destination = Join-Path $PSScriptRoot '..\build'
}
$destDir = [System.IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Force $destDir | Out-Null

# Keep the staged filename version-independent so updating Version or Url alone
# is enough to refresh the runtime bundled by the installer.
$downloadName = "windowsdesktop-runtime-$Version-win-x64.exe"
$stagedName = 'windowsdesktop-runtime-win-x64.exe'
$outFile = Join-Path $destDir $stagedName
if (-not $Url) {
    $Url = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/$Version/$downloadName"
}

function Get-RuntimeSignatureError {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        return 'file does not exist'
    }
    try {
        $signature = Get-AuthenticodeSignature -FilePath $Path -ErrorAction Stop
    }
    catch {
        return "cannot read Authenticode signature: $($_.Exception.Message)"
    }
    if ($null -eq $signature -or $signature.Status -ne 'Valid') {
        $status = if ($signature) { $signature.Status } else { 'Unknown' }
        $message = if ($signature) { $signature.StatusMessage } else { '' }
        return "invalid Authenticode signature (status=$status, message=$message)"
    }
    $certificate = $signature.SignerCertificate
    if ($null -eq $certificate) {
        return 'Authenticode signature has no signer certificate'
    }
    if ($certificate.Subject -notmatch '(?i)(^|,\s*)O=Microsoft Corporation(,|$)') {
        return "unexpected signer organization: $($certificate.Subject)"
    }
    if ($certificate.Subject -notmatch '(?i)(^|,\s*)CN=\.NET(,|$)') {
        return "unexpected signer common name: $($certificate.Subject)"
    }
    $versionInfo = (Get-Item -LiteralPath $Path).VersionInfo
    if ($versionInfo.CompanyName -ne 'Microsoft Corporation') {
        return "unexpected company name: $($versionInfo.CompanyName)"
    }
    if ($versionInfo.ProductName -notlike 'Microsoft Windows Desktop Runtime*') {
        return "unexpected product name: $($versionInfo.ProductName)"
    }
    return ''
}

$cacheError = Get-RuntimeSignatureError $outFile
if ($cacheError -eq '') {
    Write-Host ".NET Desktop Runtime already cached and verified: $outFile"
    Write-Output $outFile
    exit 0
}

Write-Host "Downloading .NET Desktop Runtime from $Url"
$tempFile = $outFile + '.download'
Remove-Item $tempFile -Force -ErrorAction SilentlyContinue
try {
    Invoke-WebRequest -Uri $Url -OutFile $tempFile -UseBasicParsing
    $signatureError = Get-RuntimeSignatureError $tempFile
    if ($signatureError -ne '') {
        throw ".NET Desktop Runtime verification failed: $signatureError"
    }
    Move-Item $tempFile $outFile -Force
}
finally {
    Remove-Item $tempFile -Force -ErrorAction SilentlyContinue
}

Write-Host ".NET Desktop Runtime downloaded and verified: $outFile"
Write-Output $outFile
