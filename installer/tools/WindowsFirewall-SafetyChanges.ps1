<#
.SYNOPSIS
    Firewall safety net: back up the firewall, make changes, auto-restore unless confirmed.

.DESCRIPTION
    Run as Administrator. Menu:

        1) Start: backup -> change firewall -> confirm
        2) Clean up backups
        3) Exit

    Option 1 asks only for the wait time in seconds. Press Enter to accept the
    default shown in brackets. Backup starts immediately afterwards.

    During the countdown:
        C          keep the current configuration (cancel the restore)
        R / Esc    restore right away
        nothing    the timer runs out and the backup is restored

    A restore does three things:
        1. Deletes the rule key and imports the backed-up FirewallRules.reg,
           so rules added after the backup are removed.
        2. Runs netsh advfirewall import with the backed-up policy.wfw so the
           firewall service reloads the whole policy.
        3. Forces all three firewall profiles to stay enabled.

    An RDP disconnect does not stop the script: the session just goes to
    Disconnected and the process keeps running, so the timer still fires.
    Closing the window, Ctrl+C, logoff or reboot does stop it.

.PARAMETER TimeoutSeconds
    Default confirmation window in seconds. Default is 120.

.PARAMETER BackupRoot
    Root folder for backups. Default is C:\ProgramData\FirewallBackups.

.EXAMPLE
    .\WindowsFirewall-SafetyChanges.ps1

.EXAMPLE
    .\WindowsFirewall-SafetyChanges.ps1 -TimeoutSeconds 300
#>

#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateRange(10, 3600)]
    [int]$TimeoutSeconds = 120,

    [string]$BackupRoot
)

$ErrorActionPreference = 'Continue'

# 本地防火墙规则的注册表位置（规则原文，含地址/端口/程序等全部条件）
$RulesKey = 'HKLM\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules'

if (-not $BackupRoot) { $BackupRoot = Join-Path $env:ProgramData 'FirewallBackups' }

# ---------------------------------------------------------------- 小工具

function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Format-Size {
    param([long]$Bytes)
    if ($Bytes -ge 1GB) { return ('{0:N1} GB' -f ($Bytes / 1GB)) }
    if ($Bytes -ge 1MB) { return ('{0:N1} MB' -f ($Bytes / 1MB)) }
    if ($Bytes -ge 1KB) { return ('{0:N0} KB' -f ($Bytes / 1KB)) }
    return "$Bytes B"
}

function Read-Key {
    # 没有真实控制台时返回 $null，此时只能靠倒计时收尾
    try {
        if ([Console]::IsInputRedirected) { return $null }
        if ([Console]::KeyAvailable) { return [Console]::ReadKey($true) }
    } catch { }
    return $null
}

function Get-RuleCount {
    return @(Get-NetFirewallRule -PolicyStore ActiveStore -ErrorAction SilentlyContinue).Count
}

function Get-ProfileSummary {
    return (Get-NetFirewallProfile -ErrorAction SilentlyContinue |
        ForEach-Object { "$($_.Name)=$(if ($_.Enabled) { 'On' } else { 'Off' })" }) -join '  '
}

# ---------------------------------------------------------------- 备份 / 恢复

function Invoke-Backup {
    param([Parameter(Mandatory)][string]$Directory)

    New-Item -ItemType Directory -Path $Directory -Force | Out-Null

    # 1) 规则原文
    $rulesFile = Join-Path $Directory 'FirewallRules.reg'
    $out = & reg.exe export $RulesKey "$rulesFile" /y 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $rulesFile)) {
        throw "Failed to export firewall rules from the registry: $out"
    }

    # 2) 整套策略（含全局设置），恢复时用它让防火墙服务重新加载
    $policyFile = Join-Path $Directory 'policy.wfw'
    $out = & netsh advfirewall export "$policyFile" 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $policyFile)) {
        throw "Failed to export the firewall policy: $out"
    }

    @(
        "Backup time: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
        "Rules: $(Get-RuleCount)"
        "Profiles: $(Get-ProfileSummary)"
    ) | Set-Content -LiteralPath (Join-Path $Directory 'info.txt') -Encoding UTF8
}

function Restore-Backup {
    param([Parameter(Mandatory)][string]$Directory)

    $rulesFile = Join-Path $Directory 'FirewallRules.reg'
    $policyFile = Join-Path $Directory 'policy.wfw'
    foreach ($f in @($rulesFile, $policyFile)) {
        if (-not (Test-Path -LiteralPath $f)) {
            Write-Host "Backup files missing: $f" -ForegroundColor Red
            return $false
        }
    }

    $ok = $true

    # 1) 规则：先删键再导入，才能把"新加的规则"也清掉
    $null = & reg.exe delete $RulesKey /f 2>&1
    $out = & reg.exe import "$rulesFile" 2>&1
    if ($LASTEXITCODE -ne 0) {
        Write-Host "  Registry rule restore failed ($LASTEXITCODE): $out" -ForegroundColor Red
        $ok = $false
    } else {
        Write-Host '  Rules restored' -ForegroundColor Green
    }

    # 2) 策略：让防火墙服务重新加载
    $out = & netsh advfirewall import "$policyFile" 2>&1
    if ($LASTEXITCODE -ne 0) {
        Write-Host "  Policy import failed ($LASTEXITCODE): $out" -ForegroundColor Red
        $ok = $false
    } else {
        Write-Host '  Policy reloaded' -ForegroundColor Green
    }

    # 3) 无论如何保证防火墙是开着的
    try {
        Set-NetFirewallProfile -Profile Domain, Private, Public -Enabled True -ErrorAction Stop
    } catch {
        Write-Host "  Failed to force firewall profiles on: $($_.Exception.Message)" -ForegroundColor Red
    }

    Write-Host ("  Now: {0} rules; {1}" -f (Get-RuleCount), (Get-ProfileSummary)) -ForegroundColor DarkGray
    return $ok
}

# ---------------------------------------------------------------- 流程 1：备份 -> 修改 -> 确认

function Invoke-ArmFlow {
    # 只问一个等待时间，回车用默认值；不再做额外确认
    $wait = $TimeoutSeconds
    $answer = Read-Host "Wait time in seconds [$TimeoutSeconds]"
    if (-not [string]::IsNullOrWhiteSpace($answer)) {
        $parsed = 0
        if ([int]::TryParse($answer.Trim(), [ref]$parsed) -and $parsed -ge 10 -and $parsed -le 3600) {
            $wait = $parsed
        } else {
            Write-Host "Invalid value, using $TimeoutSeconds seconds." -ForegroundColor Yellow
        }
    }

    $dir = Join-Path $BackupRoot (Get-Date -Format 'yyyyMMdd-HHmmss')
    Write-Host ''
    Write-Host "Backing up to: $dir"
    try {
        Invoke-Backup -Directory $dir
    } catch {
        Write-Host "Backup failed, nothing was changed: $($_.Exception.Message)" -ForegroundColor Red
        return
    }

    Write-Host 'Backup complete. Go ahead and change the firewall.' -ForegroundColor Green
    Write-Host ("Restores automatically in $wait seconds unless confirmed.") -ForegroundColor Yellow
    Write-Host '  [C] keep changes    [R] or Esc restore now' -ForegroundColor DarkGray
    Write-Host ''

    $deadline = (Get-Date).AddSeconds($wait)
    $decision = $null

    while (-not $decision) {
        $key = Read-Key
        if ($key) {
            if ($key.Key -eq 'C') { $decision = 'confirm' }
            elseif ($key.Key -eq 'R' -or $key.Key -eq 'Escape') { $decision = 'restore' }
        }
        $now = Get-Date
        if ($now -ge $deadline) { $decision = 'timeout'; break }
        $remain = [int][math]::Ceiling(($deadline - $now).TotalSeconds)
        Write-Host -NoNewline ("`r  Remaining {0,4}s    " -f $remain)
        Start-Sleep -Milliseconds 200
    }
    Write-Host ''

    if ($decision -eq 'confirm') {
        Set-Content -LiteralPath (Join-Path $dir 'result.txt') -Value 'kept' -Encoding UTF8
        Write-Host 'Kept. Backup stays on disk; clean it up later from menu 2.' -ForegroundColor Green
        return
    }

    if ($decision -eq 'timeout') {
        Write-Host 'No confirmation, restoring...' -ForegroundColor Yellow
    } else {
        Write-Host 'Restoring now...' -ForegroundColor Yellow
    }

    if (Restore-Backup -Directory $dir) {
        Set-Content -LiteralPath (Join-Path $dir 'result.txt') -Value 'restored' -Encoding UTF8
        Write-Host 'Restore complete.' -ForegroundColor Green
    } else {
        Set-Content -LiteralPath (Join-Path $dir 'result.txt') -Value 'restore failed, manual action needed' -Encoding UTF8
        Write-Host 'Restore did not fully succeed. Run these manually:' -ForegroundColor Red
        Write-Host ("  reg import `"{0}`"" -f (Join-Path $dir 'FirewallRules.reg')) -ForegroundColor Yellow
        Write-Host ("  netsh advfirewall import `"{0}`"" -f (Join-Path $dir 'policy.wfw')) -ForegroundColor Yellow
    }
}

# ---------------------------------------------------------------- 流程 2：清理备份

function Get-Backups {
    if (-not (Test-Path -LiteralPath $BackupRoot)) { return @() }

    $list = @()
    foreach ($d in (Get-ChildItem -LiteralPath $BackupRoot -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending)) {
        $bytes = 0
        try {
            $sum = Get-ChildItem -LiteralPath $d.FullName -Recurse -File -ErrorAction SilentlyContinue |
                Measure-Object -Property Length -Sum
            if ($sum.Sum) { $bytes = [long]$sum.Sum }
        } catch { }

        $result = 'incomplete'
        $resultFile = Join-Path $d.FullName 'result.txt'
        if (Test-Path -LiteralPath $resultFile) {
            $result = (Get-Content -LiteralPath $resultFile -Raw).Trim()
        }

        $list += [pscustomobject]@{
            Path     = $d.FullName
            Name     = $d.Name
            Time     = $d.CreationTime
            Bytes    = $bytes
            SizeText = Format-Size -Bytes $bytes
            Result   = $result
        }
    }
    return $list
}

function Resolve-Selection {
    param(
        [string]$Text,
        [array]$Items
    )

    if ($Text -match '^(all|\*)$') { return @($Items) }

    $chosen = @()
    foreach ($part in ($Text -split '[,;\s]+' | Where-Object { $_ })) {
        if ($part -match '^(\d+)-(\d+)$') {
            $from = [int]$Matches[1]
            $to = [int]$Matches[2]
            if ($from -gt $to) { $tmp = $from; $from = $to; $to = $tmp }
            for ($i = $from; $i -le $to; $i++) {
                if ($i -ge 1 -and $i -le $Items.Count) { $chosen += $Items[$i - 1] }
            }
            continue
        }
        if ($part -match '^\d+$') {
            $i = [int]$part
            if ($i -ge 1 -and $i -le $Items.Count) { $chosen += $Items[$i - 1] }
        }
    }
    return @($chosen | Sort-Object -Property Path -Unique)
}

function Invoke-CleanFlow {
    while ($true) {
        $backups = @(Get-Backups)

        Write-Host ''
        Write-Host '=========== Clean up backups ===========' -ForegroundColor Cyan
        if ($backups.Count -eq 0) {
            Write-Host "No backups in $BackupRoot." -ForegroundColor Yellow
            return
        }

        for ($i = 0; $i -lt $backups.Count; $i++) {
            $b = $backups[$i]
            Write-Host (" {0,2}) {1}  {2,9}  {3}" -f ($i + 1), $b.Time.ToString('yyyy-MM-dd HH:mm'), $b.SizeText, $b.Result)
        }
        $total = [long](($backups | Measure-Object -Property Bytes -Sum).Sum)
        Write-Host ("     {0} backup(s), {1} total    root: {2}" -f $backups.Count, (Format-Size -Bytes $total), $BackupRoot) -ForegroundColor DarkGray

        $selection = Read-Host 'Numbers to delete (e.g. 1,3-5 / all, Enter to go back)'
        if ([string]::IsNullOrWhiteSpace($selection)) { return }

        $targets = @(Resolve-Selection -Text $selection -Items $backups)
        if ($targets.Count -eq 0) {
            Write-Host 'Nothing matched, try again.' -ForegroundColor Yellow
            continue
        }

        $bytes = [long](($targets | Measure-Object -Property Bytes -Sum).Sum)
        Write-Host 'Will delete:' -ForegroundColor Yellow
        foreach ($t in $targets) { Write-Host ("  - {0}  {1}  {2}" -f $t.Name, $t.SizeText, $t.Result) }
        Write-Host ("{0} backup(s), frees {1}" -f $targets.Count, (Format-Size -Bytes $bytes))

        $yes = Read-Host 'Delete? (y/N)'
        if ($yes -notmatch '^(y|yes)$') {
            Write-Host 'Cancelled.' -ForegroundColor DarkGray
            continue
        }

        foreach ($t in $targets) {
            try {
                Remove-Item -LiteralPath $t.Path -Recurse -Force -ErrorAction Stop
                Write-Host "  Deleted $($t.Name)" -ForegroundColor Green
            } catch {
                Write-Host "  Failed to delete $($t.Name): $($_.Exception.Message)" -ForegroundColor Red
            }
        }
    }
}

# ---------------------------------------------------------------- 主流程

if (-not (Test-IsAdmin)) {
    Write-Host 'Administrator privileges required. Re-run from an elevated PowerShell.' -ForegroundColor Red
    exit 1
}

while ($true) {
    Write-Host ''
    Write-Host '========== Firewall Safety Changes ==========' -ForegroundColor Cyan
    Write-Host ("  Rules {0}    Profiles {1}" -f (Get-RuleCount), (Get-ProfileSummary)) -ForegroundColor DarkGray
    Write-Host ("  Backup root: {0}" -f $BackupRoot) -ForegroundColor DarkGray
    Write-Host '----------------------------------------------'
    Write-Host '  1) Start: backup -> change firewall rules -> confirm or rollback'
    Write-Host '  2) Clean up backups'
    Write-Host '  3) Exit'
    Write-Host ''

    $raw = Read-Host 'Select'
    $choice = if ($null -eq $raw) { '' } else { ([string]$raw).Trim() }

    if ($choice -eq '') {
        if ([Console]::IsInputRedirected) {
            Write-Host 'No interactive console detected, exiting. Run this script directly in a PowerShell window.' -ForegroundColor Red
            exit 1
        }
        continue
    }

    switch ($choice) {
        '1' { Invoke-ArmFlow }
        '2' { Invoke-CleanFlow }
        '3' { exit 0 }
        default { Write-Host 'Enter 1, 2 or 3.' -ForegroundColor Yellow }
    }
}
