# =====================================================================
# MatApp – Schritt 01: feste IP-Adresse für SRV-MATAPP
# Ausführen: PowerShell als Administrator, am besten über die
#            Proxmox-Konsole (die Netzwerkverbindung ist kurz weg).
# Vorher:    In der Fritzbox/im Router die Adresse für diese VM
#            reservieren oder eine Adresse außerhalb des DHCP-Bereichs wählen.
# =====================================================================
param(
    [string]$IpAdresse = '192.168.2.213',   # derzeitige Adresse, bleibt gleich
    [int]   $Praefix   = 24,
    [string]$Gateway   = '192.168.2.1',
    [string]$Dns       = '192.168.2.1'      # nach dem Hochstufen setzt Schritt 02 127.0.0.1
)

$ErrorActionPreference = 'Stop'
$nic = Get-NetAdapter | Where-Object Status -eq 'Up' | Select-Object -First 1
Write-Host "Netzwerkkarte: $($nic.Name)"

Set-NetIPInterface -InterfaceIndex $nic.ifIndex -Dhcp Disabled
Get-NetIPAddress -InterfaceIndex $nic.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Remove-NetIPAddress -Confirm:$false
Get-NetRoute -InterfaceIndex $nic.ifIndex -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue |
    Remove-NetRoute -Confirm:$false

New-NetIPAddress -InterfaceIndex $nic.ifIndex -IPAddress $IpAdresse -PrefixLength $Praefix -DefaultGateway $Gateway | Out-Null
Set-DnsClientServerAddress -InterfaceIndex $nic.ifIndex -ServerAddresses $Dns

Get-NetIPConfiguration -InterfaceIndex $nic.ifIndex
Write-Host "Fertig. Test (kurz warten, bis die neue Adresse aktiv ist):" -ForegroundColor Green
Start-Sleep -Seconds 5
Test-Connection $Gateway -Count 2
