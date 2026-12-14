<#
=====================================================================
 MatApp / Holzbau Rheingau – Skript "Sicherung prüfen" (B3.8, Wahl)
---------------------------------------------------------------------
 Prüft, ob die letzte Sicherung erfolgreich und nicht älter als
 -MaxAlterStunden (Standard 24) ist. Sonst: Meldung ins Ereignis-
 protokoll (Quelle MatApp-Skripte, ID 3004) und Rückgabecode 1,
 optional zusätzlich eine Mail.

 Geprüft wird:
   1. status.json der letzten Sicherung: erfolgreich = true
   2. neueste Datei in C:\MatApp\sicherung\db nicht älter als 24 h
   3. Datei größer als -MinGroesseKB und als ZIP lesbar,
      enthält matapp.sql mit Endmarke "Dump completed"

 Aufruf:
   .\04_Sicherung_pruefen.ps1
   .\04_Sicherung_pruefen.ps1 -MaxAlterStunden 2 -MailAn it@holzbau.internal -SmtpServer mail.holzbau.internal
=====================================================================
#>
param(
    [int]$MaxAlterStunden = 24,
    [int]$MinGroesseKB = 5,
    [string]$MailAn,
    [string]$SmtpServer
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\_gemeinsam.ps1"
Add-Type -AssemblyName System.IO.Compression.FileSystem

$ziel   = Join-Path $MatAppRoot 'sicherung'
$probleme = New-Object System.Collections.Generic.List[string]

# 1. Status der letzten Sicherung
$statusDat = Join-Path $ziel 'status.json'
if (Test-Path $statusDat) {
    $s = Get-Content $statusDat -Raw | ConvertFrom-Json
    if (-not $s.erfolgreich) { $probleme.Add("Letzter Sicherungslauf ($($s.zeit)) fehlgeschlagen: $($s.meldung)") }
} else {
    $probleme.Add('status.json fehlt – lief die Sicherung je?')
}

# 2./3. Neueste Datei
$neueste = Get-ChildItem (Join-Path $ziel 'db') -Filter 'matapp_*.zip' -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $neueste) {
    $probleme.Add('Keine Datenbanksicherung gefunden')
} else {
    $alter = (Get-Date) - $neueste.LastWriteTime
    Write-Protokoll ("Neueste Sicherung: {0}, {1:N1} h alt, {2:N0} KB" -f $neueste.Name, $alter.TotalHours, ($neueste.Length/1KB))
    if ($alter.TotalHours -gt $MaxAlterStunden) {
        $probleme.Add(("Neueste Sicherung ist {0:N1} Stunden alt (erlaubt: {1})" -f $alter.TotalHours, $MaxAlterStunden))
    }
    if ($neueste.Length -lt $MinGroesseKB * 1KB) {
        $probleme.Add("Sicherung $($neueste.Name) ist verdächtig klein ($($neueste.Length) Bytes)")
    }
    try {
        $zip = [IO.Compression.ZipFile]::OpenRead($neueste.FullName)
        $eintrag = $zip.Entries | Where-Object Name -eq 'matapp.sql'
        if (-not $eintrag) { throw 'matapp.sql fehlt im Archiv' }
        $leser = New-Object IO.StreamReader($eintrag.Open())
        $text = $leser.ReadToEnd(); $leser.Close(); $zip.Dispose()
        if ($text -notmatch 'Dump completed') { throw 'Endmarke "Dump completed" fehlt' }
    } catch {
        $probleme.Add("Archiv $($neueste.Name) nicht in Ordnung: $($_.Exception.Message)")
    }
}

if ($probleme.Count -eq 0) {
    Write-Protokoll 'Sicherung in Ordnung' OK
    exit 0
}

$text = "MatApp-Sicherung NICHT in Ordnung:`n - " + ($probleme -join "`n - ")
foreach ($p in $probleme) { Write-Protokoll $p FEHLER }
Send-Meldung $text -Typ Error -EventId 3004
if ($MailAn -and $SmtpServer) {
    try {
        Send-MailMessage -To $MailAn -From "matapp@$((Get-CimInstance Win32_ComputerSystem).Domain)" `
            -Subject "[MatApp] Sicherung prüfen: Problem auf $env:COMPUTERNAME" -Body $text -SmtpServer $SmtpServer -Encoding UTF8
        Write-Protokoll "Mail an $MailAn gesendet"
    } catch { Write-Protokoll "Mail nicht gesendet: $($_.Exception.Message)" WARNUNG }
}
exit 1
