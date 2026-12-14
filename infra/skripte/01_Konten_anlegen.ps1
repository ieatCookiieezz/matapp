<#
=====================================================================
 MatApp / Holzbau Rheingau – Skript "Konten anlegen" (B3.8, Pflicht)
---------------------------------------------------------------------
 Legt neue Mitarbeitende aus einer CSV-Datei im AD an, weist die
 Abteilungs- und MatApp-Rollengruppen zu, vergibt ein zufälliges
 Startkennwort und protokolliert das Ergebnis.

 CSV (Trennzeichen ;, UTF-8):
   Vorname;Nachname;Login;Abteilung;MatAppRollen;Befristet_bis
   - Login         leer = wird aus vorname.nachname gebildet (Umlaute ersetzt)
   - Abteilung     Montage | Buero | Lager | Planung | Geschaeftsfuehrung
   - MatAppRollen  leer oder Liste mit Komma: Monteur,Buero,Lager,GF,Admin
   - Befristet_bis leer oder Datum (TT.MM.JJJJ) für Saisonkräfte;
                   das Konto läuft dann automatisch ab
 Ausgabe:
   - Protokoll   C:\MatApp\logs\skripte\01_Konten_anlegen_<Datum>.log
   - Kennwörter  C:\MatApp\geheim\startkennwoerter_<Zeit>.csv
                 (nur Administratoren lesbar; nach Übergabe löschen!)

 Aufruf (PowerShell als Domänen-Admin):
   .\01_Konten_anlegen.ps1 -Csv .\konten_neu.csv
   .\01_Konten_anlegen.ps1 -Csv .\konten_neu.csv -WhatIf        # nur anzeigen
   .\01_Konten_anlegen.ps1 -Csv .\konten_neu.csv -OhneKennwortwechsel
       (nur für Testkonten: kein Kennwortwechsel bei der ersten Anmeldung,
        damit die App-Anmeldung per LDAP sofort klappt)
 Mehrfach ausführbar: vorhandene Konten werden nicht verändert,
 nur fehlende Gruppenmitgliedschaften ergänzt.
=====================================================================
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$Csv,
    [switch]$OhneKennwortwechsel
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\_gemeinsam.ps1"
Import-Module ActiveDirectory

$domaene = Get-ADDomain
$dn      = $domaene.DistinguishedName
$upnSfx  = $domaene.DNSRoot

# --- Struktur sicherstellen ----------------------------------------------
function New-OuWennFehlt([string]$Name, [string]$Pfad) {
    if (-not (Get-ADOrganizationalUnit -Filter "Name -eq '$Name'" -SearchBase $Pfad -SearchScope OneLevel)) {
        if ($PSCmdlet.ShouldProcess("$Name in $Pfad", 'OU anlegen')) {
            New-ADOrganizationalUnit -Name $Name -Path $Pfad -ProtectedFromAccidentalDeletion $true
            Write-Protokoll "OU angelegt: $Name ($Pfad)" OK
        }
    }
}
New-OuWennFehlt 'Benutzer'     $dn
New-OuWennFehlt 'Gruppen'      $dn
New-OuWennFehlt 'Dienstkonten' $dn
New-OuWennFehlt 'Ausgeschieden' $dn
$ouBenutzer = "OU=Benutzer,$dn"
$ouGruppen  = "OU=Gruppen,$dn"

# Abteilung -> Abteilungsgruppe (Rechte auf den Abteilungslaufwerken, AGDLP)
$abteilungsGruppe = @{
    'Montage'            = 'GG_Montage'
    'Buero'              = 'GG_Buero_Verwaltung'
    'Lager'              = 'GG_Werkstatt_Lager'
    'Werkstatt'          = 'GG_Werkstatt_Lager'
    'Planung'            = 'GG_Planung'
    'Geschaeftsfuehrung' = 'GG_Geschaeftsfuehrung'
}
# MatApp-Rolle -> AD-Gruppe (wie Tabelle rolle in der Datenbank)
$rollenGruppe = [ordered]@{
    'Monteur' = @('GG_MatApp_Monteur', 'MatApp: Monteure – anfordern, Foto, Status')
    'Buero'   = @('GG_MatApp_Buero',   'MatApp: Büro – Eingang, Freigabe, Übersichten')
    'Lager'   = @('GG_MatApp_Lager',   'MatApp: Lager – Packliste, gepackt/geliefert')
    'GF'      = @('GG_MatApp_GF',      'MatApp: Geschäftsführung – Auswertungen')
    'Admin'   = @('GG_MatApp_Admin',   'MatApp: Administration – Geräte, Entsperren')
}
# Abteilungsgruppen anlegen, falls sie fehlen (frische Instanz; DL_*-Gruppen
# und Freigaben überträgt 07_AD_uebertragen.ps1)
foreach ($g in ($abteilungsGruppe.Values | Sort-Object -Unique)) {
    if (-not (Get-ADGroup -Filter "Name -eq '$g'")) {
        if ($PSCmdlet.ShouldProcess($g, 'Gruppe anlegen')) {
            New-ADGroup -Name $g -GroupScope Global -GroupCategory Security -Path $ouGruppen
            Write-Protokoll "Gruppe angelegt: $g" OK
        }
    }
}
foreach ($r in $rollenGruppe.Values) {
    if (-not (Get-ADGroup -Filter "Name -eq '$($r[0])'")) {
        if ($PSCmdlet.ShouldProcess($r[0], 'Gruppe anlegen')) {
            New-ADGroup -Name $r[0] -GroupScope Global -GroupCategory Security -Path $ouGruppen -Description $r[1]
            Write-Protokoll "Gruppe angelegt: $($r[0])" OK
        }
    }
}

# --- CSV lesen und prüfen -------------------------------------------------
if (-not (Test-Path $Csv)) { throw "CSV-Datei nicht gefunden: $Csv" }
$zeilen = Import-Csv -Path $Csv -Delimiter ';' -Encoding UTF8
Write-Protokoll "Start: $($zeilen.Count) Zeilen aus $((Resolve-Path $Csv).Path)"

function ConvertTo-Login([string]$Vorname, [string]$Nachname) {
    $t = "$($Vorname.Substring(0,1)).$Nachname".ToLower()
    $t = $t -replace 'ä','ae' -replace 'ö','oe' -replace 'ü','ue' -replace 'ß','ss'
    $t = $t.Normalize([Text.NormalizationForm]::FormD) -replace '\p{Mn}',''
    ($t -replace '[^a-z0-9\.\-]','')
}

$kennwortListe = @()
$zaehler = @{ angelegt = 0; vorhanden = 0; fehler = 0 }

foreach ($z in $zeilen) {
    try {
        $vorname  = $z.Vorname.Trim()
        $nachname = $z.Nachname.Trim()
        if (-not $vorname -or -not $nachname) { throw 'Vorname oder Nachname fehlt' }
        $login = if ($z.Login) { $z.Login.Trim().ToLower() } else { ConvertTo-Login $vorname $nachname }
        if ($login.Length -gt 20) { throw "Login '$login' ist länger als 20 Zeichen" }

        $abteilung = $z.Abteilung.Trim()
        if ($abteilung -and -not $abteilungsGruppe.ContainsKey($abteilung)) {
            throw "Unbekannte Abteilung '$abteilung'"
        }
        $rollen = @($z.MatAppRollen -split '[,\s]+' | Where-Object { $_ })
        foreach ($r in $rollen) { if (-not $rollenGruppe.Contains($r)) { throw "Unbekannte MatApp-Rolle '$r'" } }

        $ablauf = $null
        if ($z.Befristet_bis) {
            $ablauf = [datetime]::ParseExact($z.Befristet_bis.Trim(), 'dd.MM.yyyy', $null).AddDays(1)
        }

        $gruppen = @()
        if ($abteilung) { $gruppen += $abteilungsGruppe[$abteilung] }
        $gruppen += $rollen | ForEach-Object { $rollenGruppe[$_][0] }

        $vorhanden = Get-ADUser -Filter "SamAccountName -eq '$login'"
        if ($vorhanden) {
            Write-Protokoll "$login existiert bereits – nur Gruppen werden geprüft" WARNUNG
            $zaehler.vorhanden++
        }
        elseif ($PSCmdlet.ShouldProcess($login, 'Benutzer anlegen')) {
            $kennwort = New-Zufallskennwort
            $param = @{
                SamAccountName        = $login
                UserPrincipalName     = "$login@$upnSfx"
                Name                  = "$vorname $nachname"
                DisplayName           = "$vorname $nachname"
                GivenName             = $vorname
                Surname               = $nachname
                Department            = $abteilung
                Company               = 'Holzbau Rheingau GmbH'
                Path                  = $ouBenutzer
                AccountPassword       = (ConvertTo-SecureString $kennwort -AsPlainText -Force)
                ChangePasswordAtLogon = (-not $OhneKennwortwechsel)
                Enabled               = $true
            }
            if ($ablauf) { $param.AccountExpirationDate = $ablauf; $param.Description = "Saisonkraft bis $($z.Befristet_bis)" }
            New-ADUser @param
            $kennwortListe += [pscustomobject]@{ Login = $login; Name = "$vorname $nachname"; Startkennwort = $kennwort }
            Write-Protokoll "Benutzer angelegt: $login ($vorname $nachname, $abteilung)" OK
            $zaehler.angelegt++
        }

        foreach ($g in $gruppen) {
            $istMitglied = Get-ADGroupMember -Identity $g | Where-Object SamAccountName -eq $login
            if (-not $istMitglied -and $PSCmdlet.ShouldProcess("$login -> $g", 'Gruppe zuweisen')) {
                Add-ADGroupMember -Identity $g -Members $login
                Write-Protokoll "  $login -> $g" OK
            }
        }
    }
    catch {
        $zaehler.fehler++
        Write-Protokoll "Zeile '$($z.Vorname) $($z.Nachname)': $($_.Exception.Message)" FEHLER
    }
}

# --- Dienstkonto für die REST-API (liest Benutzer und Gruppen per LDAP) ---
if (-not (Get-ADUser -Filter "SamAccountName -eq 'svc_matapp'")) {
    if ($PSCmdlet.ShouldProcess('svc_matapp', 'Dienstkonto anlegen')) {
        $svcKennwort = New-Zufallskennwort -Laenge 32
        New-ADUser -SamAccountName 'svc_matapp' -UserPrincipalName "svc_matapp@$upnSfx" `
            -Name 'svc_matapp' -Description 'MatApp REST-API: liest Benutzer und Gruppen per LDAP' `
            -Path "OU=Dienstkonten,$dn" -AccountPassword (ConvertTo-SecureString $svcKennwort -AsPlainText -Force) `
            -PasswordNeverExpires $true -CannotChangePassword $true -Enabled $true
        $kennwortListe += [pscustomobject]@{ Login = 'svc_matapp'; Name = 'Dienstkonto MatApp'; Startkennwort = $svcKennwort }
        Write-Protokoll 'Dienstkonto angelegt: svc_matapp' OK
    }
}

# --- Kennwortliste geschützt ablegen --------------------------------------
if ($kennwortListe.Count -gt 0) {
    $geheim = Join-Path $MatAppRoot 'geheim'
    New-Item -ItemType Directory -Force -Path $geheim | Out-Null
    Set-NurAdmins $geheim
    $datei = Join-Path $geheim ('startkennwoerter_{0:yyyy-MM-dd_HHmmss}.csv' -f (Get-Date))
    $kennwortListe | Export-Csv -Path $datei -Delimiter ';' -NoTypeInformation -Encoding UTF8
    Write-Protokoll "Startkennwörter abgelegt: $datei (nach Übergabe löschen)" INFO
}

$text = "Konten anlegen fertig: $($zaehler.angelegt) angelegt, $($zaehler.vorhanden) vorhanden, $($zaehler.fehler) Fehler"
Write-Protokoll $text $(if ($zaehler.fehler) { 'WARNUNG' } else { 'OK' })
Send-Meldung $text -Typ $(if ($zaehler.fehler) { 'Warning' } else { 'Information' }) -EventId $(if ($zaehler.fehler) { 2001 } else { 1001 })

# --- Kontrolle ------------------------------------------------------------
foreach ($r in $rollenGruppe.Values) {
    $m = (Get-ADGroupMember $r[0] | ForEach-Object SamAccountName) -join ', '
    '{0,-20} {1}' -f $r[0], $m
}
if ($zaehler.fehler) { exit 1 }
