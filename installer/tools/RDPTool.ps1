$ErrorActionPreference = 'Stop'

$tsPath = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
$rdpPath = Join-Path $tsPath 'WinStations\RDP-Tcp'
$firewallName = 'SYSTEM-RDP-SERVICES'
$firewallDisplayName = 'SYSTEM-RDP-SERVICES'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
$isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

function Test-AdminOrElevate {
    if ($isAdmin) { return $true }

    Write-Host 'Administrator privileges are required for this action.' -ForegroundColor Yellow
    $answer = Read-Host 'Open an elevated copy of this tool? [y/N]'
    if ($answer -match '^(y|yes)$') {
        $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $PSCommandPath))
        try {
            Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $arguments
            exit
        }
        catch {
            Write-Warning "Failed to start an elevated PowerShell: $($_.Exception.Message)"
        }
    }
    return $false
}

function Get-RDPState {
    $service = Get-Service -Name TermService -ErrorAction SilentlyContinue
    $deny = (Get-ItemProperty -Path $tsPath -Name fDenyTSConnections -ErrorAction SilentlyContinue).fDenyTSConnections
    $port = (Get-ItemProperty -Path $rdpPath -Name PortNumber -ErrorAction SilentlyContinue).PortNumber
    if (-not $port) { $port = 3389 }
    $userAuth = (Get-ItemProperty -Path $rdpPath -Name UserAuthentication -ErrorAction SilentlyContinue).UserAuthentication
    $securityLayer = (Get-ItemProperty -Path $rdpPath -Name SecurityLayer -ErrorAction SilentlyContinue).SecurityLayer

    $rule = Get-NetFirewallRule -Name $firewallName -ErrorAction SilentlyContinue
    $rulePort = ''
    if ($rule) {
        $rulePort = (@($rule | Get-NetFirewallPortFilter).LocalPort -join ',')
    }

    [pscustomobject]@{
        Service = $service
        Deny    = $deny
        Port    = [int]$port
        Enabled = [bool]($service -and $service.Status -eq 'Running' -and $deny -eq 0)
        Rule    = $rule
        RulePort = $rulePort
        UserAuth = $userAuth
        SecurityLayer = $securityLayer
    }
}

function Show-RDPStatus {
    $state = Get-RDPState
    $serviceState = if ($state.Service) { $state.Service.Status } else { 'Not found' }
    $startType = if ($state.Service) { $state.Service.StartType } else { 'Unknown' }
    $tcpListening = @(Get-NetTCPConnection -State Listen -LocalPort $state.Port -ErrorAction SilentlyContinue).Count -gt 0
    if (-not $tcpListening) {
        $tcpListening = Test-TCPPort -Port $state.Port
    }
    $udpListening = @(Get-NetUDPEndpoint -LocalPort $state.Port -ErrorAction SilentlyContinue).Count -gt 0

    Write-Host ''
    Write-Host 'RDP status'
    Write-Host '----------'
    Write-Host ("TermService status : {0}" -f $serviceState)
    Write-Host ("TermService startup: {0}" -f $startType)
    Write-Host ("fDenyTSConnections : {0}" -f $state.Deny)
    Write-Host ("RDP enabled        : {0}" -f $state.Enabled)
    Write-Host ("RDP port           : {0}" -f $state.Port)
    Write-Host ("UserAuthentication : {0} (required 1)" -f $(if ($null -ne $state.UserAuth) { $state.UserAuth } else { 'not set' }))
    Write-Host ("SecurityLayer      : {0} (required 2)" -f $(if ($null -ne $state.SecurityLayer) { $state.SecurityLayer } else { 'not set' }))
    Write-Host ("TCP listening      : {0}" -f $tcpListening)
    Write-Host ("UDP endpoints      : {0}" -f $udpListening)
    Write-Host ("Firewall rule      : {0} ({1})" -f $firewallDisplayName, $(if ($state.RulePort) { $state.RulePort } else { 'not found' }))

    if (-not $tcpListening -and $udpListening) {
        Write-Warning 'Only UDP is bound on the RDP port. The TCP listener may still be starting or may have failed to start.'
    }
}

function Set-RDPFirewallRule {
    param([int]$RulePort)
    Get-NetFirewallRule -Name $firewallName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    New-NetFirewallRule -Name $firewallName -DisplayName $firewallDisplayName `
        -Direction Inbound -Action Allow -Protocol TCP -LocalPort $RulePort -Profile Any | Out-Null
}

function Set-RDPRegistryPort {
    param([int]$Value)
    Set-ItemProperty -Path $rdpPath -Name PortNumber -Value $Value -Type DWord
}

function Restart-RDPService {
    Restart-Service -Name TermService -Force -ErrorAction Stop
}

function Test-TCPPort {
    param([int]$Port)
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $async = $client.BeginConnect('127.0.0.1', $Port, $null, $null)
        if ($async.AsyncWaitHandle.WaitOne(500, $false)) {
            $client.EndConnect($async)
            return $true
        }
    }
    catch { }
    finally {
        $client.Close()
    }
    return $false
}

function Test-RDPListening {
    param(
        [int]$RulePort,
        [int]$TimeoutSeconds = 90
    )
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (@(Get-NetTCPConnection -State Listen -LocalPort $RulePort -ErrorAction SilentlyContinue).Count -gt 0) {
            return $true
        }
        if (Test-TCPPort -Port $RulePort) {
            return $true
        }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

function Invoke-EnableRDP {
    if (-not (Test-AdminOrElevate)) { return }

    $state = Get-RDPState
    $answer = Read-Host 'Enable RDP, enforce NLA (UserAuthentication=1) and TLS (SecurityLayer=2), set TermService to Automatic, and create the SYSTEM-RDP-SERVICES firewall rule? TermService may be restarted and active RDP sessions will disconnect. [y/N]'
    if ($answer -notmatch '^(y|yes)$') {
        Write-Host 'Cancelled.'
        return
    }

    $settingsChanged = ($state.Deny -ne 0) -or ($state.UserAuth -ne 1) -or ($state.SecurityLayer -ne 2)

    Write-Host 'Enabling RDP...'
    Set-ItemProperty -Path $tsPath -Name fDenyTSConnections -Value 0 -Type DWord
    Set-ItemProperty -Path $rdpPath -Name UserAuthentication -Value 1 -Type DWord
    Set-ItemProperty -Path $rdpPath -Name SecurityLayer -Value 2 -Type DWord

    $verify = Get-ItemProperty -Path $rdpPath -Name UserAuthentication, SecurityLayer -ErrorAction SilentlyContinue
    if ($verify.UserAuthentication -ne 1 -or $verify.SecurityLayer -ne 2) {
        throw 'Failed to enforce UserAuthentication=1 and SecurityLayer=2.'
    }

    Write-Host 'Setting TermService startup type to Automatic...'
    try {
        Set-Service -Name TermService -StartupType Automatic -ErrorAction Stop
    }
    catch {
        Write-Warning "Could not set TermService startup type: $($_.Exception.Message)"
    }

    $service = Get-Service -Name TermService -ErrorAction SilentlyContinue
    if (-not $service -or $service.Status -ne 'Running') {
        Write-Host 'Starting TermService...'
        Start-Service -Name TermService -ErrorAction Stop
    }
    elseif ($settingsChanged) {
        Write-Host 'Restarting TermService to apply the new RDP settings...'
        Restart-RDPService
    }

    Write-Host 'Creating firewall rule...'
    Set-RDPFirewallRule -RulePort $state.Port

    Write-Host 'Waiting for the RDP TCP listener (up to 90 seconds)...'
    if (Test-RDPListening -RulePort $state.Port) {
        Write-Host ("RDP is enabled on port {0} with NLA and TLS enforced. Firewall rule '{1}' created." -f $state.Port, $firewallDisplayName) -ForegroundColor Green
    }
    else {
        Write-Warning ("RDP was enabled but nothing is listening on port {0} yet." -f $state.Port)
    }
}

function Invoke-RestartRDP {
    if (-not (Test-AdminOrElevate)) { return }

    $state = Get-RDPState
    if ($state.Service -and $state.Service.Status -eq 'Running') {
        $answer = Read-Host 'Restart TermService? Active RDP sessions will disconnect. [y/N]'
        if ($answer -notmatch '^(y|yes)$') {
            Write-Host 'Cancelled.'
            return
        }
        Write-Host 'Restarting TermService...'
        Restart-RDPService
    }
    else {
        Write-Host 'TermService is not running. Starting it...'
        Start-Service -Name TermService -ErrorAction Stop
    }

    Write-Host 'Waiting for the RDP TCP listener (up to 90 seconds)...'
    if (Test-RDPListening -RulePort $state.Port) {
        Write-Host ("TermService is running and listening on port {0}." -f $state.Port) -ForegroundColor Green
    }
    else {
        Write-Warning ("TermService is running but nothing is listening on port {0}." -f $state.Port)
    }
}

function Invoke-ChangeRDPPort {
    $state = Get-RDPState
    if (-not $state.Enabled) {
        Write-Host 'RDP is not enabled. Start TermService and enable Remote Desktop first.' -ForegroundColor Yellow
        return
    }

    if (-not (Test-AdminOrElevate)) { return }

    $value = Read-Host ("Enter new RDP port (current {0}, 1-65535)" -f $state.Port)
    $newPort = 0
    if (-not [int]::TryParse($value, [ref]$newPort)) {
        Write-Host 'Invalid port.' -ForegroundColor Red
        return
    }
    if ($newPort -lt 1 -or $newPort -gt 65535) {
        Write-Host 'The RDP port must be between 1 and 65535.' -ForegroundColor Red
        return
    }
    if ($newPort -eq $state.Port) {
        Write-Host ("RDP is already using port {0}." -f $newPort)
        return
    }
    if (@(Get-NetTCPConnection -State Listen -LocalPort $newPort -ErrorAction SilentlyContinue).Count -gt 0) {
        Write-Host ("TCP port {0} is already in use." -f $newPort) -ForegroundColor Red
        return
    }

    Write-Host ''
    Write-Host ("Change RDP port from {0} to {1}?" -f $state.Port, $newPort)
    Write-Host 'This will update the firewall rule and restart TermService. Active RDP sessions will disconnect.'
    $answer = Read-Host 'Continue? [y/N]'
    if ($answer -notmatch '^(y|yes)$') {
        Write-Host 'Cancelled.'
        return
    }

    $oldPort = $state.Port
    $changed = $false
    try {
        Write-Host 'Adding firewall rule...'
        Set-RDPFirewallRule -RulePort $newPort
        $changed = $true

        Write-Host 'Updating RDP registry port...'
        Set-RDPRegistryPort -Value $newPort

        Write-Host 'Restarting TermService...'
        Restart-RDPService
        Write-Host 'Waiting for the RDP TCP listener (up to 90 seconds)...'
        if (-not (Test-RDPListening -RulePort $newPort)) {
            throw ("TermService restarted but RDP is not listening on port {0}." -f $newPort)
        }
    }
    catch {
        $failure = $_
        if ($changed) {
            Write-Warning 'RDP port change failed; rolling back.'
            try {
                Set-RDPRegistryPort -Value $oldPort
                Set-RDPFirewallRule -RulePort $oldPort
                Restart-RDPService
            }
            catch {
                Write-Warning "Rollback failed: $($_.Exception.Message)"
            }
        }
        throw $failure
    }

    Write-Host ("RDP port changed to {0}. Firewall rule '{1}' updated." -f $newPort, $firewallDisplayName) -ForegroundColor Green
}

while ($true) {
    Show-RDPStatus
    Write-Host ''
    Write-Host '1. Enable RDP'
    Write-Host '2. Restart RDP service'
    Write-Host '3. Change RDP port'
    Write-Host '4. Refresh status'
    Write-Host '5. Exit'
    $choice = Read-Host 'Select'

    switch ($choice) {
        '1' {
            try {
                Invoke-EnableRDP
            }
            catch {
                Write-Host ("Error: {0}" -f $_.Exception.Message) -ForegroundColor Red
            }
        }
        '2' {
            try {
                Invoke-RestartRDP
            }
            catch {
                Write-Host ("Error: {0}" -f $_.Exception.Message) -ForegroundColor Red
            }
        }
        '3' {
            try {
                Invoke-ChangeRDPPort
            }
            catch {
                Write-Host ("Error: {0}" -f $_.Exception.Message) -ForegroundColor Red
            }
        }
        '4' { }
        '5' { return }
        default { Write-Host 'Invalid choice.' -ForegroundColor Red }
    }
}
