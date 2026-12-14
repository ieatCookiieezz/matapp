# =====================================================================
# VERALTET – nicht mehr verwenden. Ersetzt durch
#   infra/skripte/01_Konten_anlegen.ps1   (Konten aus CSV)
#   infra/skripte/07_AD_uebertragen.ps1   (komplette AD-Struktur übertragen)
# Dieses Skript legt eine abweichende OU-Struktur (OU=MatApp) an.
# =====================================================================
# MatApp – Schritt 03: OUs, Rollengruppen und Testbenutzer im AD
# Ausführen: PowerShell als HOLZBAU\Administrator, NACH Schritt 02.
# Mehrfach ausführbar: Vorhandenes wird übersprungen.
# Gruppen und Logins passen zu den Tabellen rolle/benutzer im
# Skript MatApp_Schema_MariaDB.sql (alle Personen fiktiv).
# =====================================================================
$ErrorActionPreference = 'Stop'
Import-Module ActiveDirectory

$dn     = (Get-ADDomain).DistinguishedName
$upnSfx = (Get-ADDomain).DNSRoot

# --- OUs ---------------------------------------------------------------
function New-OuWennFehlt($name, $pfad) {
    if (-not (Get-ADOrganizationalUnit -Filter "Name -eq '$name'" -SearchBase $pfad -SearchScope OneLevel)) {
        New-ADOrganizationalUnit -Name $name -Path $pfad -ProtectedFromAccidentalDeletion $true
        Write-Host "OU angelegt: $name"
    }
}
New-OuWennFehlt 'MatApp' $dn
$ouApp = "OU=MatApp,$dn"
New-OuWennFehlt 'Gruppen'     $ouApp
New-OuWennFehlt 'Benutzer'    $ouApp
New-OuWennFehlt 'Dienstkonten' $ouApp

# --- Rollengruppen (wie Tabelle rolle) ----------------------------------
$gruppen = @{
    'GG_MatApp_Monteur' = 'MatApp: Monteure – anfordern, Foto, Status'
    'GG_MatApp_Buero'   = 'MatApp: Büro – Eingang, Freigabe, Übersichten'
    'GG_MatApp_Lager'   = 'MatApp: Lager – Packliste, gepackt/geliefert'
    'GG_MatApp_GF'      = 'MatApp: Geschäftsführung – Auswertungen'
    'GG_MatApp_Admin'   = 'MatApp: Administration – Geräte, Entsperren'
}
foreach ($g in $gruppen.Keys) {
    if (-not (Get-ADGroup -Filter "Name -eq '$g'")) {
        New-ADGroup -Name $g -GroupScope Global -GroupCategory Security `
            -Path "OU=Gruppen,$ouApp" -Description $gruppen[$g]
        Write-Host "Gruppe angelegt: $g"
    }
}

# --- Testbenutzer (wie Tabelle benutzer / benutzer_rolle) ---------------
$benutzer = @(
    @{ Login='m.brenner';  Vorname='Markus'; Nachname='Brenner';  Gruppen=@('GG_MatApp_Monteur') }
    @{ Login='s.kraus';    Vorname='Sabine'; Nachname='Kraus';    Gruppen=@('GG_MatApp_Buero') }
    @{ Login='j.weber';    Vorname='Jonas';  Nachname='Weber';    Gruppen=@('GG_MatApp_Lager') }
    @{ Login='t.albrecht'; Vorname='Thomas'; Nachname='Albrecht'; Gruppen=@('GG_MatApp_GF','GG_MatApp_Buero') }
)

$startKennwort = Read-Host -AsSecureString 'Startkennwort für die Testbenutzer (muss beim ersten Anmelden geändert werden)'

foreach ($b in $benutzer) {
    if (-not (Get-ADUser -Filter "SamAccountName -eq '$($b.Login)'")) {
        New-ADUser -SamAccountName $b.Login `
            -UserPrincipalName "$($b.Login)@$upnSfx" `
            -Name "$($b.Vorname) $($b.Nachname)" -DisplayName "$($b.Vorname) $($b.Nachname)" `
            -GivenName $b.Vorname -Surname $b.Nachname `
            -Path "OU=Benutzer,$ouApp" `
            -AccountPassword $startKennwort -ChangePasswordAtLogon $true -Enabled $true
        Write-Host "Benutzer angelegt: $($b.Login)"
    }
    foreach ($g in $b.Gruppen) { Add-ADGroupMember -Identity $g -Members $b.Login }
}

# --- Dienstkonto für die REST-API (LDAP-Abfragen der Gruppen) ----------
if (-not (Get-ADUser -Filter "SamAccountName -eq 'svc_matapp'")) {
    $svcKennwort = Read-Host -AsSecureString 'Kennwort für das Dienstkonto svc_matapp (lang, zufällig, nicht ins Repository!)'
    New-ADUser -SamAccountName 'svc_matapp' -UserPrincipalName "svc_matapp@$upnSfx" `
        -Name 'svc_matapp' -Description 'MatApp REST-API: liest Benutzer und Gruppen per LDAPS' `
        -Path "OU=Dienstkonten,$ouApp" `
        -AccountPassword $svcKennwort -PasswordNeverExpires $true -CannotChangePassword $true -Enabled $true
    Write-Host "Dienstkonto angelegt: svc_matapp"
}

# --- Kontrolle ----------------------------------------------------------
foreach ($g in ($gruppen.Keys | Sort-Object)) {
    $m = (Get-ADGroupMember $g | ForEach-Object SamAccountName) -join ', '
    '{0,-20} {1}' -f $g, $m
}
