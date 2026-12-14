<#
=====================================================================
 MatApp / Holzbau Rheingau – Skript "Speicherplatz" (B3.8, Wahl)
---------------------------------------------------------------------
 Prüft den freien Platz aller Laufwerke, auf denen Ablagen liegen
 (Abteilungsfreigaben, Fotoablage, Sicherung), und warnt ab einem
 Schwellwert. Zeigt zusätzlich die Größe jeder Ablage (für den Trend).

   Warnung (Ereignis 2005), wenn frei < -WarnProzent  (Standard 20 %)
   Fehler  (Ereignis 3005), wenn frei < -KritischProzent (Standard 10 %)
   Rückgabecode: 0 = ok, 1 = Warnung, 2 = kritisch

 Aufruf:
   .\05_Speicherplatz_pruefen.ps1
   .\05_Speicherplatz_pruefen.ps1 -WarnProzent 25 -KritischProzent 10
=====================================================================
#>
param(
    [int]$WarnProzent = 20,
    [int]$KritischProzent = 10,
    [string[]]$ZusatzPfade = @('C:\MatApp\fotos', 'C:\MatApp\sicherung')
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\_gemeinsam.ps1"

# Ablagen = alle normalen SMB-Freigaben (ohne C$, ADMIN$, IPC$ ...) + MatApp-Ordner
$ablagen = @(Get-SmbShare | Where-Object { -not $_.Special -and $_.Path -and $_.Name -notin 'NETLOGON','SYSVOL' } |
    ForEach-Object { [pscustomobject]@{ Name = $_.Name; Pfad = $_.Path } })
foreach ($p in $ZusatzPfade) { if (Test-Path $p) { $ablagen += [pscustomobject]@{ Name = Split-Path $p -Leaf; Pfad = $p } } }

Write-Protokoll 'Größe der Ablagen:'
foreach ($a in $ablagen) {
    $bytes = (Get-ChildItem $a.Pfad -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    Write-Protokoll ('  {0,-22} {1,10:N1} MB  {2}' -f $a.Name, ($bytes / 1MB), $a.Pfad)
}

$laufwerke = $ablagen | ForEach-Object { (Split-Path $_.Pfad -Qualifier).TrimEnd(':') } | Sort-Object -Unique
$schlimmste = 0
foreach ($lw in $laufwerke) {
    $v = Get-Volume -DriveLetter $lw
    $proz = if ($v.Size) { [math]::Round($v.SizeRemaining / $v.Size * 100, 1) } else { 0 }
    $txt = '{0}: {1:N1} GB von {2:N1} GB frei ({3} %)' -f $lw, ($v.SizeRemaining/1GB), ($v.Size/1GB), $proz
    if ($proz -lt $KritischProzent) {
        Write-Protokoll "KRITISCH $txt" FEHLER
        Send-Meldung "Speicherplatz kritisch auf ${env:COMPUTERNAME}: $txt (Schwelle $KritischProzent %)" -Typ Error -EventId 3005
        $schlimmste = 2
    } elseif ($proz -lt $WarnProzent) {
        Write-Protokoll "Wenig Platz: $txt" WARNUNG
        Send-Meldung "Speicherplatz knapp auf ${env:COMPUTERNAME}: $txt (Schwelle $WarnProzent %)" -Typ Warning -EventId 2005
        $schlimmste = [math]::Max($schlimmste, 1)
    } else {
        Write-Protokoll $txt OK
    }
}
exit $schlimmste
