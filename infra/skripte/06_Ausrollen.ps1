<#
=====================================================================
 MatApp / Holzbau Rheingau – Skript "Ausrollen" (B3.8, Wahl; US12)
---------------------------------------------------------------------
 Spielt eine neue Fassung der MatApp ein und sichert vorher.
 Nur im Wartungsfenster nach 18:00 Uhr (sonst -Sofort angeben).

 Lieferpaket der FIAE (Ü3), ZIP mit:
   app\        veröffentlichte API inkl. Büro-/Handy-/Tablet-Oberfläche
   sql\*.sql   Änderungsskripte, werden in Namensreihenfolge ausgeführt
               (müssen mehrfach ausführbar sein, z. B. ADD COLUMN IF NOT EXISTS)
   VERSION     Versionsnummer, z. B. 1.2.0

 Ablauf:
   1. Paket prüfen (app\MatApp.Api.exe vorhanden)
   2. Sicherung: 03_Sicherung_erstellen.ps1 (DB + Fotos)
   3. Dienst "MatApp" stoppen, aktuelle Fassung nach
      C:\MatApp\versionen\<Version>_<Zeit> kopieren
   4. SQL-Änderungsskripte ausführen
   5. neue Dateien nach C:\MatApp\app kopieren
      (lokale Konfiguration appsettings.Production.json bleibt erhalten)
   6. Dienst starten, /api/v1/health abfragen (60 s)
   7. Schlägt 6. fehl: alte Dateien zurück, Dienst neu starten, Meldung
      (die Datenbank stellt man bei Bedarf aus der Sicherung aus Schritt 2 her)

 Aufruf:
   .\06_Ausrollen.ps1 -Paket C:\Uebergabe\matapp_1.1.0.zip
   .\06_Ausrollen.ps1 -Paket ... -Sofort      (außerhalb des Wartungsfensters)
=====================================================================
#>
param(
    [Parameter(Mandatory)][string]$Paket,
    [string]$Dienst = 'MatApp',
    [string]$HealthUrl = 'http://localhost:5080/api/v1/health',
    [switch]$Sofort
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\_gemeinsam.ps1"

if (-not $Sofort -and (Get-Date).Hour -lt 18 -and (Get-Date).Hour -ge 6) {
    throw 'Betriebszeit 06–18 Uhr: Ausrollen nur im Wartungsfenster (oder mit -Sofort).'
}

$appDir  = Join-Path $MatAppRoot 'app'
$verDir  = Join-Path $MatAppRoot 'versionen'
$bin     = (Get-ChildItem 'C:\Program Files' -Directory -Filter 'MariaDB*' | Sort-Object Name -Descending | Select-Object -First 1).FullName + '\bin'
$tmp     = Join-Path $env:TEMP ('matapp_paket_{0:yyyyMMddHHmmss}' -f (Get-Date))

function Test-Health {
    for ($i = 0; $i -lt 12; $i++) {
        Start-Sleep -Seconds 5
        try {
            $r = Invoke-RestMethod -Uri $HealthUrl -TimeoutSec 5
            if ($r.status -eq 'ok') { return $true }
        } catch { }
    }
    return $false
}

# 1. Paket prüfen
Expand-Archive -Path $Paket -DestinationPath $tmp -Force
if (-not (Test-Path "$tmp\app\MatApp.Api.exe")) { throw 'Paket ungültig: app\MatApp.Api.exe fehlt' }
$version = if (Test-Path "$tmp\VERSION") { (Get-Content "$tmp\VERSION" -TotalCount 1).Trim() } else { 'unbekannt' }
Write-Protokoll "Ausrollen Version $version aus $Paket"

# 2. Sicherung
& "$PSScriptRoot\03_Sicherung_erstellen.ps1"
if ($LASTEXITCODE -ne 0) { throw 'Sicherung fehlgeschlagen – Ausrollen abgebrochen' }

# 3. Dienst stoppen, alte Fassung aufheben
$svc = Get-Service $Dienst -ErrorAction SilentlyContinue
if ($svc -and $svc.Status -ne 'Stopped') { Stop-Service $Dienst; $svc.WaitForStatus('Stopped', '00:00:30') }
$alt = $null
if (Test-Path $appDir) {
    $alt = Join-Path $verDir ('{0}_{1:yyyy-MM-dd_HHmm}' -f (Get-Content "$appDir\VERSION" -ErrorAction SilentlyContinue | Select-Object -First 1), (Get-Date))
    New-Item -ItemType Directory -Force -Path $alt | Out-Null
    robocopy $appDir $alt /MIR /NP /NFL /NDL /NJH /NJS | Out-Null
    Write-Protokoll "Bisherige Fassung aufgehoben: $alt"
}

try {
    # 4. SQL-Änderungen
    Get-ChildItem "$tmp\sql" -Filter *.sql -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object {
        Write-Protokoll "SQL: $($_.Name)"
        Get-Content $_.FullName -Raw -Encoding UTF8 | & "$bin\mariadb.exe" -u root --default-character-set=utf8mb4 matapp
        if ($LASTEXITCODE -ne 0) { throw "SQL-Skript $($_.Name) fehlgeschlagen" }
    }

    # 5. Dateien einspielen (lokale Konfiguration und Logs bleiben)
    New-Item -ItemType Directory -Force -Path $appDir | Out-Null
    robocopy "$tmp\app" $appDir /MIR /XF appsettings.Production.json /XD logs /NP /NFL /NDL /NJH /NJS | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy endete mit Code $LASTEXITCODE" }
    Set-Content "$appDir\VERSION" $version

    # 6. Starten und prüfen
    if (-not $svc) { throw "Dienst $Dienst existiert nicht – erst 00_MatApp_einrichten.ps1 ausführen" }
    Start-Service $Dienst
    if (-not (Test-Health)) { throw "Health-Check $HealthUrl nach 60 s nicht ok" }

    Write-Protokoll "Version $version läuft, Health-Check ok" OK
    Send-Meldung "MatApp Version $version ausgerollt" -Typ Information -EventId 1006
}
catch {
    Write-Protokoll "Ausrollen fehlgeschlagen: $($_.Exception.Message) – stelle alte Fassung wieder her" FEHLER
    if ($alt) {
        Stop-Service $Dienst -ErrorAction SilentlyContinue
        robocopy $alt $appDir /MIR /XF appsettings.Production.json /XD logs /NP /NFL /NDL /NJH /NJS | Out-Null
        Start-Service $Dienst -ErrorAction SilentlyContinue
        Write-Protokoll "Alte Fassung zurückgespielt: $alt" WARNUNG
    }
    Send-Meldung "MatApp-Ausrollen Version $version fehlgeschlagen: $($_.Exception.Message)" -Typ Error -EventId 3006
    exit 1
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
