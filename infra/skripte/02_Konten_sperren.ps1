<#
=====================================================================
 MatApp / Holzbau Rheingau – Skript "Konten sperren" (B3.8, Wahl)
---------------------------------------------------------------------
 Sperrt ausgeschiedene Mitarbeitende bzw. Saisonkräfte und verschiebt
 sie in die OU "Ausgeschieden". Die Konten werden NICHT gelöscht
 (Historie in der MatApp verweist weiter auf den Namen).

 Was passiert je Konto:
   1. Konto deaktivieren
   2. Beschreibung "Gesperrt am <Datum> durch <Admin>: <Grund>"
   3. aus allen Gruppen außer "Domänen-Benutzer" entfernen
      (die entfernten Gruppen stehen im Protokoll – für eine Rückkehr)
   4. in OU=Ausgeschieden verschieben
 Die MatApp merkt die Sperre selbst: Bei jeder Anmeldung bzw.
 PIN-Sitzung prüft die API, ob das AD-Konto aktiv ist (A2 Kap. 4.2).

 Aufruf:
   .\02_Konten_sperren.ps1 -Login m.brenner -Grund 'Austritt 31.12.'
   .\02_Konten_sperren.ps1 -Csv .\austritte.csv        (Spalten: Login;Grund)
   .\02_Konten_sperren.ps1 -Abgelaufene               (alle Saisonkräfte,
        deren Ablaufdatum erreicht ist – geeignet als geplante Aufgabe)
   jeweils mit -WhatIf zum Probelauf
=====================================================================
#>
[CmdletBinding(SupportsShouldProcess, DefaultParameterSetName = 'Login')]
param(
    [Parameter(ParameterSetName = 'Login', Mandatory)][string[]]$Login,
    [Parameter(ParameterSetName = 'Login')][string]$Grund = 'Ausgeschieden',
    [Parameter(ParameterSetName = 'Csv', Mandatory)][string]$Csv,
    [Parameter(ParameterSetName = 'Abgelaufen', Mandatory)][switch]$Abgelaufene
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\_gemeinsam.ps1"
Import-Module ActiveDirectory

$dn = (Get-ADDomain).DistinguishedName
$ouZiel = "OU=Ausgeschieden,$dn"
if (-not (Get-ADOrganizationalUnit -Filter "Name -eq 'Ausgeschieden'" -SearchBase $dn -SearchScope OneLevel)) {
    New-ADOrganizationalUnit -Name 'Ausgeschieden' -Path $dn -ProtectedFromAccidentalDeletion $true
    Write-Protokoll "OU angelegt: Ausgeschieden" OK
}

# Liste der zu sperrenden Konten bilden
$auftraege = switch ($PSCmdlet.ParameterSetName) {
    'Login'      { $Login | ForEach-Object { [pscustomobject]@{ Login = $_; Grund = $Grund } } }
    'Csv'        { Import-Csv -Path $Csv -Delimiter ';' -Encoding UTF8 }
    'Abgelaufen' {
        Search-ADAccount -AccountExpired -UsersOnly |
            Where-Object { $_.DistinguishedName -notlike "*$ouZiel" } |
            ForEach-Object { [pscustomobject]@{ Login = $_.SamAccountName; Grund = 'Befristung abgelaufen (Saisonkraft)' } }
    }
}
$auftraege = @($auftraege)
Write-Protokoll "Start: $($auftraege.Count) Konto/Konten zu sperren"

# Diese Konten darf das Skript nie anfassen
$geschuetzt = @('Administrator', 'krbtgt', 'svc_matapp', $env:USERNAME)
$ok = 0; $fehler = 0

foreach ($a in $auftraege) {
    try {
        $login = $a.Login.Trim()
        if ($geschuetzt -contains $login) { throw "Konto '$login' ist geschützt" }
        $u = Get-ADUser -Identity $login -Properties MemberOf, Description, Enabled
        $grundText = if ($a.Grund) { $a.Grund } else { 'Ausgeschieden' }

        if ($PSCmdlet.ShouldProcess($login, 'Konto sperren und verschieben')) {
            Disable-ADAccount -Identity $u
            Set-ADUser -Identity $u -Description ('Gesperrt am {0:dd.MM.yyyy} durch {1}: {2}' -f (Get-Date), $env:USERNAME, $grundText)

            $gruppenNamen = @()
            foreach ($g in $u.MemberOf) {
                Remove-ADGroupMember -Identity $g -Members $u -Confirm:$false
                $gruppenNamen += (Get-ADGroup $g).Name
            }
            if ($u.DistinguishedName -notlike "*,$ouZiel") {
                Move-ADObject -Identity $u.DistinguishedName -TargetPath $ouZiel
            }
            Write-Protokoll "$login gesperrt, verschoben nach Ausgeschieden; entfernte Gruppen: $($gruppenNamen -join ', ')" OK
            $ok++
        }
    }
    catch {
        $fehler++
        Write-Protokoll "$($a.Login): $($_.Exception.Message)" FEHLER
    }
}

$text = "Konten sperren fertig: $ok gesperrt, $fehler Fehler"
Write-Protokoll $text $(if ($fehler) { 'WARNUNG' } else { 'OK' })
if ($ok -or $fehler) {
    Send-Meldung $text -Typ $(if ($fehler) { 'Warning' } else { 'Information' }) -EventId $(if ($fehler) { 2002 } else { 1002 })
}
if ($fehler) { exit 1 }
