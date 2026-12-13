# =====================================================================
# MatApp – Schritt 02: SRV-MATAPP zum Domänencontroller hochstufen
# Ausführen: PowerShell als Administrator, NACH dem Neustart (neuer Name)
#            und NACH Schritt 01 (feste IP).
# Fragt nach dem DSRM-Kennwort (Wiederherstellungsmodus) – gut notieren!
# Der Server startet am Ende automatisch neu.
# Danach anmelden als: HOLZBAU\Administrator (bisheriges Kennwort)
#
# Hinweis Domänenname: Die Architektur nennt matapp.holzbau.local.
# Android löst ".local" über mDNS auf, nicht über den DNS-Server –
# deshalb hier holzbau.internal (".internal" ist für private Netze reserviert).
# In der Doku (Systemarchitektur 1.4, Ü2) entsprechend anpassen.
# =====================================================================
param(
    [string]$Domaene = 'holzbau.internal',
    [string]$NetBios = 'HOLZBAU'
)

$ErrorActionPreference = 'Stop'

if ($env:COMPUTERNAME -ne 'SRV-MATAPP') {
    throw "Der Computername ist noch '$env:COMPUTERNAME'. Erst neu starten, damit SRV-MATAPP gilt."
}
if (Get-NetIPInterface -AddressFamily IPv4 | Where-Object { $_.ConnectionState -eq 'Connected' -and $_.Dhcp -eq 'Enabled' -and $_.InterfaceAlias -notlike 'Loopback*' }) {
    throw "Die Netzwerkkarte bezieht die IP noch per DHCP. Erst 01_feste_ip.ps1 ausführen."
}

Import-Module ADDSDeployment

$dsrm = Read-Host -AsSecureString 'DSRM-Kennwort (Wiederherstellungsmodus) festlegen'

Install-ADDSForest `
    -DomainName $Domaene `
    -DomainNetbiosName $NetBios `
    -ForestMode WinThreshold `
    -DomainMode WinThreshold `
    -InstallDns `
    -SafeModeAdministratorPassword $dsrm `
    -NoRebootOnCompletion:$false `
    -Force
