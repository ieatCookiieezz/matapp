<#
=====================================================================
 MatApp / Holzbau Rheingau – AD-Struktur auf eine andere Instanz übertragen
---------------------------------------------------------------------
 Überträgt alles, was MatApp und die Abteilungslaufwerke im AD brauchen:
   - OUs           Benutzer, Gruppen, Dienstkonten, Ausgeschieden
   - Gruppen       GG_MatApp_* (Rollen der App), GG_<Abteilung> und
                   DL_* (AGDLP, Rechte auf den Freigaben) mit Verschachtelung
   - Benutzer      Testkonten mit Abteilung und Gruppen, Dienstkonto svc_matapp
   - Sonderfälle   eingebaute Konten in MatApp-Gruppen (z. B. Administrator
                   in GG_MatApp_Admin)
 Kennwörter, SIDs und Domänennamen werden NICHT übertragen: Die Zieldomäne
 wird automatisch erkannt, Benutzer bekommen neue Zufallskennwörter.

 1) Auf der Quelle (hier DC01, holzbauer.local) exportieren:
      .\07_AD_uebertragen.ps1 -Export
    → schreibt ad_struktur.json neben das Skript (liegt auch im Repository)

 2) Auf dem Ziel-DC (PowerShell als Domänen-Admin) einspielen:
      .\07_AD_uebertragen.ps1 -Import -WhatIf                # nur anzeigen
      .\07_AD_uebertragen.ps1 -Import -OhneKennwortwechsel   # Testinstanz
      .\07_AD_uebertragen.ps1 -Import -NurGruppen            # ohne Benutzer
    Startkennwörter: C:\MatApp\geheim\startkennwoerter_<Zeit>.csv
    (nur Administratoren lesbar; nach Übergabe löschen!)

 Mehrfach ausführbar: Vorhandenes wird nicht verändert, nur Fehlendes
 ergänzt (OUs, Gruppen, Beschreibungen, Mitgliedschaften).
 Danach auf dem Ziel: 00_MatApp_einrichten.ps1 (Dienst, DB, Zertifikat),
 in der App unter »Einstellungen« die Server-Adresse des Ziels eintragen.
=====================================================================
#>
[CmdletBinding(SupportsShouldProcess, DefaultParameterSetName = 'Import')]
param(
    [Parameter(ParameterSetName = 'Export', Mandatory)][switch]$Export,
    [Parameter(ParameterSetName = 'Import', Mandatory)][switch]$Import,
    [string]$Datei = (Join-Path $PSScriptRoot 'ad_struktur.json'),
    [Parameter(ParameterSetName = 'Import')][switch]$NurGruppen,
    [Parameter(ParameterSetName = 'Import')][switch]$OhneKennwortwechsel
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\_gemeinsam.ps1"
Import-Module ActiveDirectory

$domaene = Get-ADDomain
$dn      = $domaene.DistinguishedName
$upnSfx  = $domaene.DNSRoot

# Teil des DN ohne Domäne, z. B. "OU=Gruppen"
function Get-RelativerPfad([string]$ObjektDn) {
    $muster = [regex]::Escape(",$script:dn") + '$'
    $ObjektDn -replace $muster, ''
}

# =====================================================================
# EXPORT
# =====================================================================
if ($Export) {
    # Eigene OUs (ohne Domain Controllers), Eltern zuerst
    $ous = Get-ADOrganizationalUnit -Filter * |
        Where-Object { $_.Name -ne 'Domain Controllers' } |
        ForEach-Object { Get-RelativerPfad $_.DistinguishedName } |
        Sort-Object { ($_ -split ',').Count }

    # Gruppen in eigenen OUs (nicht Builtin/Users)
    $gruppenAd = Get-ADGroup -Filter * -Properties Description, MemberOf, Members |
        Where-Object { $_.DistinguishedName -match ',OU=' -and $_.DistinguishedName -notmatch 'CN=Builtin|CN=Users,' }
    $eigeneGruppen = @{}; $gruppenAd | ForEach-Object { $eigeneGruppen[$_.DistinguishedName] = $_.Name }

    $gruppen = foreach ($g in ($gruppenAd | Sort-Object Name)) {
        [ordered]@{
            name         = $g.Name
            ou           = (Get-RelativerPfad $g.DistinguishedName) -replace '^CN=[^,]+,', ''
            bereich      = "$($g.GroupScope)"
            kategorie    = "$($g.GroupCategory)"
            beschreibung = $g.Description
            mitgliedVon  = @($g.MemberOf | Where-Object { $eigeneGruppen.ContainsKey($_) } | ForEach-Object { $eigeneGruppen[$_] } | Sort-Object)
        }
    }

    # Benutzer in eigenen OUs
    $eigenschaften = 'GivenName','Surname','DisplayName','Department','Company','Description','MemberOf',
                     'Enabled','AccountExpirationDate','PasswordNeverExpires','CannotChangePassword'
    $benutzer = Get-ADUser -Filter * -Properties $eigenschaften |
        Where-Object { $_.DistinguishedName -match ',OU=' } | Sort-Object SamAccountName | ForEach-Object {
        [ordered]@{
            login                 = $_.SamAccountName
            name                  = $_.Name
            vorname               = $_.GivenName
            nachname              = $_.Surname
            anzeigename           = $_.DisplayName
            abteilung             = $_.Department
            firma                 = $_.Company
            beschreibung          = $_.Description
            ou                    = (Get-RelativerPfad $_.DistinguishedName) -replace '^CN=[^,]+,', ''
            aktiv                 = [bool]$_.Enabled
            ablauf                = if ($_.AccountExpirationDate) { $_.AccountExpirationDate.ToString('yyyy-MM-dd') } else { $null }
            kennwortLaeuftNieAb   = [bool]$_.PasswordNeverExpires
            kennwortNichtAenderbar = [bool]$_.CannotChangePassword
            gruppen               = @($_.MemberOf | Where-Object { $eigeneGruppen.ContainsKey($_) } | ForEach-Object { $eigeneGruppen[$_] } | Sort-Object)
        }
    }

    # Eingebaute Konten (CN=Users) in eigenen Gruppen, z. B. Administrator → GG_MatApp_Admin
    $sonder = foreach ($g in $gruppenAd) {
        foreach ($m in $g.Members) {
            if ($m -match '^CN=[^,]+,CN=Users,') {
                $o = Get-ADObject $m -Properties sAMAccountName
                if ($o.ObjectClass -eq 'user') { [ordered]@{ login = $o.sAMAccountName; gruppe = $g.Name } }
            }
        }
    }

    $daten = [ordered]@{
        hinweis  = 'MatApp AD-Struktur ohne Kennwörter/SIDs. Einspielen mit 07_AD_uebertragen.ps1 -Import'
        quelle   = $upnSfx
        erstellt = (Get-Date).ToString('yyyy-MM-dd HH:mm')
        ous      = @($ous)
        gruppen  = @($gruppen)
        benutzer = @($benutzer)
        sonderMitglieder = @($sonder)
    }
    [IO.File]::WriteAllText($Datei, ($daten | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding $true))
    Write-Protokoll ("Export: {0} OUs, {1} Gruppen, {2} Benutzer, {3} Sondermitgliedschaften → {4}" -f
        $ous.Count, @($gruppen).Count, @($benutzer).Count, @($sonder).Count, $Datei) OK
    exit 0
}

# =====================================================================
# IMPORT
# =====================================================================
if (-not (Test-Path $Datei)) { throw "Datei nicht gefunden: $Datei (erst auf der Quelle mit -Export erzeugen)" }
$daten = Get-Content $Datei -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Protokoll "Import nach $upnSfx aus $Datei (Quelle $($daten.quelle), Stand $($daten.erstellt))"
$z = @{ ou = 0; gruppe = 0; benutzer = 0; mitglied = 0; fehler = 0 }

function ConvertTo-Dn([string]$Relativ) { if ($Relativ) { "$Relativ,$dn" } else { $dn } }

# --- OUs (Eltern zuerst) ---------------------------------------------------
foreach ($rel in ($daten.ous | Sort-Object { ($_ -split ',').Count })) {
    $ouDn = ConvertTo-Dn $rel
    if (-not (Get-ADOrganizationalUnit -Filter "DistinguishedName -eq '$ouDn'" -ErrorAction SilentlyContinue)) {
        $name  = ($rel -split ',')[0] -replace '^OU='
        $eltern = ConvertTo-Dn (($rel -split ',', 2)[1])
        if ($PSCmdlet.ShouldProcess($ouDn, 'OU anlegen')) {
            New-ADOrganizationalUnit -Name $name -Path $eltern -ProtectedFromAccidentalDeletion $true
            Write-Protokoll "OU angelegt: $ouDn" OK; $z.ou++
        }
    }
}

# --- Gruppen ---------------------------------------------------------------
foreach ($g in $daten.gruppen) {
    try {
        $vorh = Get-ADGroup -Filter "Name -eq '$($g.name)'" -Properties Description
        if (-not $vorh) {
            if ($PSCmdlet.ShouldProcess($g.name, 'Gruppe anlegen')) {
                $p = @{ Name = $g.name; GroupScope = $g.bereich; GroupCategory = $g.kategorie; Path = (ConvertTo-Dn $g.ou) }
                if ($g.beschreibung) { $p.Description = $g.beschreibung }
                New-ADGroup @p
                Write-Protokoll "Gruppe angelegt: $($g.name) ($($g.bereich))" OK; $z.gruppe++
            }
        }
        elseif (-not $vorh.Description -and $g.beschreibung -and $PSCmdlet.ShouldProcess($g.name, 'Beschreibung setzen')) {
            Set-ADGroup $vorh -Description $g.beschreibung
        }
    }
    catch { $z.fehler++; Write-Protokoll "Gruppe $($g.name): $($_.Exception.Message)" FEHLER }
}

# Mitgliedschaft nur ergänzen, wenn sie fehlt
function Add-MitgliedWennFehlt([string]$Gruppe, $Objekt) {
    $gr = Get-ADGroup -Filter "Name -eq '$Gruppe'" -Properties Members
    if (-not $gr) { if (-not $WhatIfPreference) { throw "Gruppe $Gruppe fehlt" } else { return } }
    if ($gr.Members -contains $Objekt.DistinguishedName) { return }
    if ($PSCmdlet.ShouldProcess("$($Objekt.Name) → $Gruppe", 'Mitglied hinzufügen')) {
        Add-ADGroupMember -Identity $gr -Members $Objekt
        Write-Protokoll "  $($Objekt.Name) → $Gruppe" OK; $script:z.mitglied++
    }
}

# --- Verschachtelung (AGDLP: GG_* in DL_*) -----------------------------------
foreach ($g in $daten.gruppen) {
    $kind = Get-ADGroup -Filter "Name -eq '$($g.name)'"
    if (-not $kind) { continue }
    foreach ($eltern in $g.mitgliedVon) {
        try { Add-MitgliedWennFehlt $eltern $kind }
        catch { $z.fehler++; Write-Protokoll "$($g.name) → $($eltern): $($_.Exception.Message)" FEHLER }
    }
}

# --- Benutzer ----------------------------------------------------------------
$kennwortListe = @()
if (-not $NurGruppen) {
    foreach ($b in $daten.benutzer) {
        try {
            $u = Get-ADUser -Filter "SamAccountName -eq '$($b.login)'"
            if (-not $u) {
                if ($PSCmdlet.ShouldProcess($b.login, 'Benutzer anlegen')) {
                    $istDienst = [bool]$b.kennwortLaeuftNieAb
                    $kennwort = New-Zufallskennwort -Laenge $(if ($istDienst) { 32 } else { 16 })
                    $p = @{
                        SamAccountName    = $b.login
                        UserPrincipalName = "$($b.login)@$upnSfx"
                        Name              = $b.name
                        Path              = (ConvertTo-Dn $b.ou)
                        AccountPassword   = (ConvertTo-SecureString $kennwort -AsPlainText -Force)
                        Enabled           = [bool]$b.aktiv
                        PasswordNeverExpires  = $istDienst
                        CannotChangePassword  = [bool]$b.kennwortNichtAenderbar
                        ChangePasswordAtLogon = (-not $OhneKennwortwechsel -and -not $istDienst)
                    }
                    foreach ($f in @(@('GivenName','vorname'), @('Surname','nachname'), @('DisplayName','anzeigename'),
                                     @('Department','abteilung'), @('Company','firma'), @('Description','beschreibung'))) {
                        if ($b.($f[1])) { $p[$f[0]] = $b.($f[1]) }
                    }
                    if ($b.ablauf) { $p.AccountExpirationDate = [datetime]$b.ablauf }
                    New-ADUser @p
                    $kennwortListe += [pscustomobject]@{ Login = $b.login; Name = $b.name; Startkennwort = $kennwort }
                    Write-Protokoll "Benutzer angelegt: $($b.login) ($($b.name))" OK; $z.benutzer++
                }
                $u = Get-ADUser -Filter "SamAccountName -eq '$($b.login)'"
            }
            elseif ($u) { Write-Protokoll "$($b.login) existiert bereits – nur Gruppen werden geprüft" WARNUNG }
            if ($u) { foreach ($g in $b.gruppen) { Add-MitgliedWennFehlt $g $u } }
        }
        catch { $z.fehler++; Write-Protokoll "Benutzer $($b.login): $($_.Exception.Message)" FEHLER }
    }
}

# --- Eingebaute Konten (z. B. Administrator → GG_MatApp_Admin) ---------------
foreach ($s in $daten.sonderMitglieder) {
    try {
        $u = Get-ADUser -Filter "SamAccountName -eq '$($s.login)'"
        if ($u) { Add-MitgliedWennFehlt $s.gruppe $u } else { Write-Protokoll "Konto $($s.login) fehlt im Ziel – übersprungen" WARNUNG }
    }
    catch { $z.fehler++; Write-Protokoll "$($s.login) → $($s.gruppe): $($_.Exception.Message)" FEHLER }
}

# --- Kennwortliste geschützt ablegen -----------------------------------------
if ($kennwortListe.Count -gt 0) {
    $geheim = Join-Path $MatAppRoot 'geheim'
    New-Item -ItemType Directory -Force -Path $geheim | Out-Null
    Set-NurAdmins $geheim
    $dateiKw = Join-Path $geheim ('startkennwoerter_{0:yyyy-MM-dd_HHmmss}.csv' -f (Get-Date))
    $kennwortListe | Export-Csv -Path $dateiKw -Delimiter ';' -NoTypeInformation -Encoding UTF8
    Write-Protokoll "Startkennwörter abgelegt: $dateiKw (nach Übergabe löschen)" INFO
}

$text = "AD-Import fertig: {0} OUs, {1} Gruppen, {2} Benutzer, {3} Mitgliedschaften neu, {4} Fehler" -f $z.ou, $z.gruppe, $z.benutzer, $z.mitglied, $z.fehler
Write-Protokoll $text $(if ($z.fehler) { 'WARNUNG' } else { 'OK' })
if (-not $WhatIfPreference) {
    Send-Meldung $text -Typ $(if ($z.fehler) { 'Warning' } else { 'Information' }) -EventId $(if ($z.fehler) { 2007 } else { 1007 })
}

# --- Kontrolle: MatApp-Rollengruppen -----------------------------------------
foreach ($g in ($daten.gruppen | Where-Object name -like 'GG_MatApp_*')) {
    $m = if (Get-ADGroup -Filter "Name -eq '$($g.name)'") { (Get-ADGroupMember $g.name | ForEach-Object { $_.SamAccountName }) -join ', ' } else { '(fehlt)' }
    '{0,-20} {1}' -f $g.name, $m
}
if ($z.fehler) { exit 1 }
exit 0
