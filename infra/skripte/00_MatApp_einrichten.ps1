<#
=====================================================================
 MatApp – einmalige Einrichtung des Betriebs auf dem Server (B3.4/B3.5)
---------------------------------------------------------------------
 Mehrfach ausführbar. Vorher: MariaDB installiert, Datenbank mit
 db\MatApp_Schema_MariaDB.sql angelegt.

   1. Ordner C:\MatApp\{app,fotos,logs,sicherung,versionen,geheim,zertifikat}
   2. MariaDB: nur lokal (bind-address=127.0.0.1); zufällige Kennwörter
      für matapp_api / matapp_report, Sicherungskonto matapp_backup
   3. Dienst "MatApp" mit Umgebungsvariablen (MATAPP_DB, MATAPP_JWT_KEY)
   4. HTTPS-Zertifikat (selbst signiert) für matapp.<domäne>,
      Stammzertifikat zum Verteilen nach C:\MatApp\zertifikat
   5. DNS-Eintrag matapp.<domäne> und Firewall-Regel TCP 443
   6. Geplante Aufgaben: Sicherung stündlich, Sicherung prüfen,
      Speicherplatz, abgelaufene Saisonkonten sperren

 Kennwörter stehen nur in C:\MatApp\geheim (Administratoren) und in
 der Dienstkonfiguration in der Registry – nie im Repository.
 Aufruf: .\00_MatApp_einrichten.ps1  [-NeueKennwoerter]
=====================================================================
#>
param(
    [string]$HostName,
    [switch]$NeueKennwoerter
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\_gemeinsam.ps1"

$domaene = (Get-CimInstance Win32_ComputerSystem).Domain
if (-not $HostName) { $HostName = "matapp.$domaene" }
$ip = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.InterfaceAlias -notlike 'Loopback*' -and $_.PrefixOrigin -ne 'WellKnown' } | Select-Object -First 1).IPAddress
$mariaDir = (Get-ChildItem 'C:\Program Files' -Directory -Filter 'MariaDB*' | Sort-Object Name -Descending | Select-Object -First 1).FullName
$mariadb = "$mariaDir\bin\mariadb.exe"
function Invoke-Sql([string]$sql) {
    $sql | & $mariadb -u root --default-character-set=utf8mb4
    if ($LASTEXITCODE -ne 0) { throw "SQL fehlgeschlagen: $sql" }
}
function New-HexGeheimnis([int]$Bytes = 24) {
    $b = New-Object byte[] $Bytes
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
    -join ($b | ForEach-Object { $_.ToString('x2') })
}

# --- 1. Ordner ------------------------------------------------------------
foreach ($o in 'app','fotos','logs','sicherung','versionen','geheim','zertifikat') {
    New-Item -ItemType Directory -Force -Path (Join-Path $MatAppRoot $o) | Out-Null
}
$geheim = Join-Path $MatAppRoot 'geheim'
Set-NurAdmins $geheim
Write-Protokoll "Ordner unter $MatAppRoot bereit" OK

# --- 2. MariaDB -----------------------------------------------------------
$ini = "$mariaDir\data\my.ini"
$iniText = Get-Content $ini -Raw
if ($iniText -notmatch '(?m)^bind-address') {
    $iniText = $iniText -replace '(?m)^\[mysqld\]\s*$', "[mysqld]`r`nbind-address=127.0.0.1"
    Set-Content -Path $ini -Value $iniText -Encoding ASCII
    $mdbDienst = Get-Service | Where-Object { $_.Name -match '^(MariaDB|MySQL)' } | Select-Object -First 1
    Restart-Service $mdbDienst.Name
    Start-Sleep -Seconds 3
    Write-Protokoll 'MariaDB lauscht nur noch auf 127.0.0.1 (Port 3306 von außen zu)' OK
}

$kennwortDatei = Join-Path $geheim 'datenbank.json'
if ((Test-Path $kennwortDatei) -and -not $NeueKennwoerter) {
    $kw = Get-Content $kennwortDatei -Raw | ConvertFrom-Json
} else {
    $kw = [pscustomobject]@{ api = New-HexGeheimnis; report = New-HexGeheimnis; backup = New-HexGeheimnis; jwt = New-HexGeheimnis 32 }
    $kw | ConvertTo-Json | Set-Content $kennwortDatei -Encoding UTF8
}
Invoke-Sql @"
CREATE USER IF NOT EXISTS 'matapp_api'@'localhost';
CREATE USER IF NOT EXISTS 'matapp_report'@'localhost';
CREATE USER IF NOT EXISTS 'matapp_backup'@'localhost';
ALTER USER 'matapp_api'@'localhost'    IDENTIFIED BY '$($kw.api)';
ALTER USER 'matapp_report'@'localhost' IDENTIFIED BY '$($kw.report)';
ALTER USER 'matapp_backup'@'localhost' IDENTIFIED BY '$($kw.backup)';
GRANT SELECT, INSERT, UPDATE ON matapp.* TO 'matapp_api'@'localhost';
-- Ausnahmen vom "kein DELETE": Rollen-Spiegel aus dem AD und Positionen
-- einer noch nicht freigegebenen Anforderung ersetzen (A2 Kap. 4.1, US14)
GRANT DELETE ON matapp.benutzer_rolle        TO 'matapp_api'@'localhost';
GRANT DELETE ON matapp.anforderung_position  TO 'matapp_api'@'localhost';
GRANT SELECT ON matapp.* TO 'matapp_report'@'localhost';
GRANT SELECT, LOCK TABLES, SHOW VIEW, EVENT, TRIGGER ON matapp.* TO 'matapp_backup'@'localhost';
FLUSH PRIVILEGES;
"@
@"
[client]
user=matapp_backup
password=$($kw.backup)
host=127.0.0.1
default-character-set=utf8mb4
"@ | Set-Content (Join-Path $geheim 'backup.cnf') -Encoding ASCII
Write-Protokoll 'Datenbankkonten matapp_api, matapp_report, matapp_backup mit zufälligen Kennwörtern' OK

# --- 3. Dienst ------------------------------------------------------------
$exe = Join-Path $MatAppRoot 'app\MatApp.Api.exe'
if (-not (Get-Service MatApp -ErrorAction SilentlyContinue)) {
    New-Service -Name MatApp -DisplayName 'MatApp – Materialanforderung (REST-API)' -BinaryPathName "`"$exe`"" `
        -StartupType Automatic -Description 'REST-API und Büro-Oberfläche der MatApp; Health: http://localhost:5080/api/v1/health' | Out-Null
    sc.exe failure MatApp reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
    Write-Protokoll 'Dienst MatApp angelegt (startet automatisch, Neustart bei Absturz)' OK
}
$verbindung = "Server=127.0.0.1;Port=3306;Database=matapp;User ID=matapp_api;Password=$($kw.api);GuidFormat=Char36;CharSet=utf8mb4"
Set-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Services\MatApp' -Name Environment -Type MultiString -Value @(
    "MATAPP_DB=$verbindung",
    "MATAPP_JWT_KEY=$($kw.jwt)",
    'ASPNETCORE_ENVIRONMENT=Production'
)
Write-Protokoll 'Umgebungsvariablen des Dienstes gesetzt' OK

# --- 4. Zertifikat --------------------------------------------------------
$zert = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -eq "CN=$HostName" -and $_.NotAfter -gt (Get-Date).AddDays(30) } | Select-Object -First 1
if (-not $zert) {
    $zert = New-SelfSignedCertificate -Subject "CN=$HostName" -TextExtension @("2.5.29.17={text}DNS=$HostName&DNS=$env:COMPUTERNAME&DNS=$env:COMPUTERNAME.$domaene&DNS=localhost&IPAddress=$ip") `
        -CertStoreLocation Cert:\LocalMachine\My -NotAfter (Get-Date).AddYears(3) -KeyExportPolicy Exportable `
        -KeyUsage DigitalSignature, KeyEncipherment -FriendlyName 'MatApp HTTPS'
    Write-Protokoll "Zertifikat CN=$HostName erstellt (gültig bis $($zert.NotAfter.ToString('dd.MM.yyyy')))" OK
}
Export-Certificate -Cert $zert -FilePath (Join-Path $MatAppRoot "zertifikat\matapp.cer") -Force | Out-Null
# Server selbst vertraut dem Zertifikat (für Tests und Überwachung per HTTPS)
if (-not (Get-ChildItem Cert:\LocalMachine\Root | Where-Object Thumbprint -eq $zert.Thumbprint)) {
    Import-Certificate -FilePath (Join-Path $MatAppRoot 'zertifikat\matapp.cer') -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
}

@{
    Kestrel = @{
        Endpoints = @{
            Lokal = @{ Url = 'http://localhost:5080' }
            Https = @{ Url = 'https://*:443'; Certificate = @{ Subject = $HostName; Store = 'My'; Location = 'LocalMachine'; AllowInvalid = $true } }
        }
    }
    # AppServer: steht im QR-Code für die Wandtablets (Android löst ».local« nicht über den DC auf → IP)
    MatApp = @{ Domaene = $domaene; AppServer = "https://$ip" }
} | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $MatAppRoot 'app\appsettings.Production.json') -Encoding UTF8
Write-Protokoll "HTTPS: https://$HostName (Port 443), lokal http://localhost:5080" OK

# --- 5. DNS und Firewall --------------------------------------------------
if (Get-Command Get-DnsServerZone -ErrorAction SilentlyContinue) {
    $name = $HostName.Split('.')[0]
    if (-not (Get-DnsServerResourceRecord -ZoneName $domaene -Name $name -ErrorAction SilentlyContinue)) {
        Add-DnsServerResourceRecordA -ZoneName $domaene -Name $name -IPv4Address $ip
        Write-Protokoll "DNS: $HostName -> $ip" OK
    }
}
if (-not (Get-NetFirewallRule -DisplayName 'MatApp HTTPS' -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName 'MatApp HTTPS' -Direction Inbound -Protocol TCP -LocalPort 443 -Action Allow -Profile Domain, Private | Out-Null
    Write-Protokoll 'Firewall: TCP 443 eingehend erlaubt (Domäne/Privat)' OK
}

# --- 6. Geplante Aufgaben -------------------------------------------------
# Skripte an einen festen Ort kopieren, damit die Aufgaben nicht vom Repository-Ordner abhängen
$skriptOrdner = Join-Path $MatAppRoot 'skripte'
New-Item -ItemType Directory -Force -Path $skriptOrdner | Out-Null
Copy-Item "$PSScriptRoot\*.ps1" $skriptOrdner -Force
$ps = 'powershell.exe'
function Register-MatAppAufgabe($Name, $Skript, $Argumente, $Trigger) {
    $aktion = New-ScheduledTaskAction -Execute $ps -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$skriptOrdner\$Skript`" $Argumente"
    $prinzipal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -RunLevel Highest -LogonType ServiceAccount
    Register-ScheduledTask -TaskName $Name -TaskPath '\MatApp\' -Action $aktion -Trigger $Trigger -Principal $prinzipal `
        -Settings (New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 1)) -Force | Out-Null
    Write-Protokoll "Geplante Aufgabe: \MatApp\$Name" OK
}
# Sicherung: täglich 06:00, dann stündlich bis 19:00 (Betriebszeit 06–18 Uhr, Ü2)
$taeglichSicherung = New-ScheduledTaskTrigger -Daily -At '06:00'
$taeglichSicherung.Repetition = (New-ScheduledTaskTrigger -Once -At '06:00' -RepetitionInterval (New-TimeSpan -Hours 1) -RepetitionDuration (New-TimeSpan -Hours 13)).Repetition
Register-MatAppAufgabe 'Sicherung'          '03_Sicherung_erstellen.ps1'  '' $taeglichSicherung
Register-MatAppAufgabe 'Sicherung pruefen'  '04_Sicherung_pruefen.ps1'    '' (New-ScheduledTaskTrigger -Daily -At '07:00')
Register-MatAppAufgabe 'Speicherplatz'      '05_Speicherplatz_pruefen.ps1' '' (New-ScheduledTaskTrigger -Daily -At '07:15')
Register-MatAppAufgabe 'Saisonkonten sperren' '02_Konten_sperren.ps1'     '-Abgelaufene' (New-ScheduledTaskTrigger -Daily -At '00:30')

Write-Protokoll 'Einrichtung fertig. Nächster Schritt: Paket bauen und 06_Ausrollen.ps1 -Sofort' OK
