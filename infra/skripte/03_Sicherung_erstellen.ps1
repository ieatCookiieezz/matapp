<#
=====================================================================
 MatApp / Holzbau Rheingau – Sicherung der MatApp (B3.6)
---------------------------------------------------------------------
 Grundlage für das Skript "Sicherung prüfen". Läuft stündlich als
 geplante Aufgabe (06–18 Uhr, siehe 00_Aufgaben_einrichten.ps1).

   1. mariadb-dump der Datenbank matapp (konsistent, --single-transaction)
      -> C:\MatApp\sicherung\db\matapp_<Zeit>.zip
   2. Fotoablage C:\MatApp\fotos spiegeln (robocopy, nur Änderungen)
      -> C:\MatApp\sicherung\fotos
   3. optional Kopie außer Haus: -Extern \\nas\matapp  (Freigabe/NAS)
   4. alte Datenbanksicherungen nach -TageAufbewahren Tagen löschen
   5. Ergebnis in C:\MatApp\sicherung\status.json (liest 04_Sicherung_pruefen)

 Zugangsdaten: C:\MatApp\geheim\backup.cnf (nur Administratoren lesbar),
 Konto matapp_backup mit reinen Leserechten. Kein Kennwort im Skript.

 Wiederherstellen (Test laut B3.6):
   Expand-Archive matapp_<Zeit>.zip -DestinationPath C:\Temp\rest
   mariadb -u root -e "CREATE DATABASE matapp_test"
   Get-Content C:\Temp\rest\matapp.sql -Raw | mariadb -u root matapp_test
   (siehe auch Parameter -WiederherstellenTest)
=====================================================================
#>
param(
    [string]$Extern,
    [int]$TageAufbewahren = 14,
    [switch]$WiederherstellenTest
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\_gemeinsam.ps1"

$bin       = (Get-ChildItem 'C:\Program Files' -Directory -Filter 'MariaDB*' | Sort-Object Name -Descending | Select-Object -First 1).FullName + '\bin'
$cnf       = Join-Path $MatAppRoot 'geheim\backup.cnf'
$ziel      = Join-Path $MatAppRoot 'sicherung'
$zielDb    = Join-Path $ziel 'db'
$zielFotos = Join-Path $ziel 'fotos'
$statusDat = Join-Path $ziel 'status.json'
New-Item -ItemType Directory -Force -Path $zielDb, $zielFotos | Out-Null

$status = [ordered]@{ zeit = (Get-Date).ToString('s'); erfolgreich = $false; datei = $null; groesse_bytes = 0; fotos = $null; extern = $null; meldung = $null }
$start = Get-Date
try {
    if (-not (Test-Path $cnf)) { throw "Zugangsdatei fehlt: $cnf" }
    $stempel = '{0:yyyy-MM-dd_HHmm}' -f (Get-Date)
    $tmp     = Join-Path $env:TEMP "matapp_$stempel"
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    $sql = Join-Path $tmp 'matapp.sql'

    # 1. Datenbank
    & "$bin\mariadb-dump.exe" "--defaults-extra-file=$cnf" --single-transaction --routines --triggers --events `
        --databases matapp "--result-file=$sql"
    if ($LASTEXITCODE -ne 0) { throw "mariadb-dump endete mit Code $LASTEXITCODE" }
    $ende = Get-Content $sql -Tail 1
    if ($ende -notmatch 'Dump completed') { throw 'Sicherungsdatei unvollständig (Endmarke fehlt)' }

    $zip = Join-Path $zielDb "matapp_$stempel.zip"
    Compress-Archive -Path $sql -DestinationPath $zip -Force
    Remove-Item $tmp -Recurse -Force
    $status.datei = $zip
    $status.groesse_bytes = (Get-Item $zip).Length
    Write-Protokoll "Datenbank gesichert: $zip ($([math]::Round($status.groesse_bytes/1KB)) KB)" OK

    # 2. Fotos (robocopy-Code < 8 = Erfolg)
    $fotos = Join-Path $MatAppRoot 'fotos'
    if (Test-Path $fotos) {
        robocopy $fotos $zielFotos /MIR /R:2 /W:5 /NP /NFL /NDL /NJH /NJS | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy Fotos endete mit Code $LASTEXITCODE" }
        $status.fotos = 'ok'
        Write-Protokoll 'Fotoablage gespiegelt' OK
    }

    # 3. Kopie außer Haus
    if ($Extern) {
        if (-not (Test-Path $Extern)) { throw "Externes Ziel nicht erreichbar: $Extern" }
        robocopy $ziel $Extern /MIR /R:2 /W:5 /NP /NFL /NDL /NJH /NJS /XF status.json | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy extern endete mit Code $LASTEXITCODE" }
        $status.extern = $Extern
        Write-Protokoll "Kopie außer Haus: $Extern" OK
    }

    # 4. Aufräumen
    Get-ChildItem $zielDb -Filter 'matapp_*.zip' |
        Where-Object LastWriteTime -lt (Get-Date).AddDays(-$TageAufbewahren) |
        ForEach-Object { Remove-Item $_.FullName; Write-Protokoll "Alte Sicherung gelöscht: $($_.Name)" }

    # optional: Wiederherstellung in eine Testdatenbank
    if ($WiederherstellenTest) {
        $rest = Join-Path $env:TEMP 'matapp_restore'
        Expand-Archive $zip -DestinationPath $rest -Force
        $inhalt = (Get-Content (Join-Path $rest 'matapp.sql') -Raw -Encoding UTF8) -replace '(?m)^CREATE DATABASE.*$','' -replace '(?m)^USE `matapp`;',''
        $inhalt = "DROP DATABASE IF EXISTS matapp_restoretest; CREATE DATABASE matapp_restoretest; USE matapp_restoretest;`n" + $inhalt
        $inhalt | & "$bin\mariadb.exe" -u root
        $anz = & "$bin\mariadb.exe" -u root -N -e "SELECT COUNT(*) FROM matapp_restoretest.anforderung"
        Write-Protokoll "Wiederherstellungstest: matapp_restoretest enthält $anz Anforderungen" OK
        Remove-Item $rest -Recurse -Force
    }

    $status.erfolgreich = $true
    $status.meldung = 'OK'
}
catch {
    $status.meldung = $_.Exception.Message
    Write-Protokoll "Sicherung fehlgeschlagen: $($_.Exception.Message)" FEHLER
    Send-Meldung "MatApp-Sicherung fehlgeschlagen: $($_.Exception.Message)" -Typ Error -EventId 3003
}
finally {
    $status.dauer_s = [int]((Get-Date) - $start).TotalSeconds
    $status | ConvertTo-Json | Set-Content -Path $statusDat -Encoding UTF8
}
if (-not $status.erfolgreich) { exit 1 }
exit 0   # robocopy hinterlässt sonst Code 1 (= "Dateien kopiert")
