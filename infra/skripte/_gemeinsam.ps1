# =====================================================================
# MatApp – gemeinsame Hilfsfunktionen für die Admin-Skripte (B3.8)
# Wird von den anderen Skripten per Dot-Sourcing geladen:
#   . "$PSScriptRoot\_gemeinsam.ps1"
# Protokolle: C:\MatApp\logs\skripte\<Skript>_<Datum>.log
# Warnungen landen zusätzlich im Ereignisprotokoll "Application",
# Quelle "MatApp-Skripte" – dort kann die Überwachung sie abholen.
# =====================================================================

$script:MatAppRoot = 'C:\MatApp'
$script:LogDir     = Join-Path $MatAppRoot 'logs\skripte'
$script:EventQuelle = 'MatApp-Skripte'

New-Item -ItemType Directory -Force -Path $LogDir -WhatIf:$false | Out-Null

if (-not [System.Diagnostics.EventLog]::SourceExists($EventQuelle)) {
    New-EventLog -LogName Application -Source $EventQuelle
}

$script:LogDatei = Join-Path $LogDir ('{0}_{1:yyyy-MM-dd}.log' -f
    [IO.Path]::GetFileNameWithoutExtension($MyInvocation.PSCommandPath), (Get-Date))

function Write-Protokoll {
    param(
        [Parameter(Mandatory)][string]$Text,
        [ValidateSet('INFO','OK','WARNUNG','FEHLER')][string]$Stufe = 'INFO'
    )
    $zeile = '{0:yyyy-MM-dd HH:mm:ss} [{1,-7}] {2}' -f (Get-Date), $Stufe, $Text
    Add-Content -Path $script:LogDatei -Value $zeile -Encoding utf8 -WhatIf:$false   # auch im Probelauf protokollieren
    $farbe = @{ INFO='Gray'; OK='Green'; WARNUNG='Yellow'; FEHLER='Red' }[$Stufe]
    Write-Host $zeile -ForegroundColor $farbe
}

# Meldung ins Ereignisprotokoll (IDs: 1000 Info, 2000 Warnung, 3000 Fehler)
function Send-Meldung {
    param(
        [Parameter(Mandatory)][string]$Text,
        [ValidateSet('Information','Warning','Error')][string]$Typ = 'Warning',
        [int]$EventId = 2000
    )
    Write-EventLog -LogName Application -Source $script:EventQuelle -EntryType $Typ -EventId $EventId -Message $Text
}

# Zufälliges Kennwort, erfüllt die Komplexitätsregel des AD
function New-Zufallskennwort {
    param([int]$Laenge = 16)
    $gross  = 'ABCDEFGHJKLMNPQRSTUVWXYZ'
    $klein  = 'abcdefghijkmnpqrstuvwxyz'
    $ziffer = '23456789'
    $sonder = '!$%&*+-=?#'
    $alle   = $gross + $klein + $ziffer + $sonder
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $bytes = New-Object byte[] $Laenge
    $rng.GetBytes($bytes)
    $zeichen = for ($i = 0; $i -lt $Laenge; $i++) { $alle[$bytes[$i] % $alle.Length] }
    # Je eine Zeichenart sicherstellen
    $zeichen[0] = $gross[$bytes[0] % $gross.Length]
    $zeichen[1] = $klein[$bytes[1] % $klein.Length]
    $zeichen[2] = $ziffer[$bytes[2] % $ziffer.Length]
    $zeichen[3] = $sonder[$bytes[3] % $sonder.Length]
    -join ($zeichen | Sort-Object { Get-Random })
}

# Ordner nur für Administratoren und SYSTEM lesbar machen (Kennwortlisten, Zugangsdateien)
function Set-NurAdmins {
    param([Parameter(Mandatory)][string]$Pfad)
    $acl = New-Object System.Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($sid in 'S-1-5-32-544','S-1-5-18') {   # Administratoren, SYSTEM
        $konto = (New-Object System.Security.Principal.SecurityIdentifier $sid)
        $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule(
            $konto, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')))
    }
    Set-Acl -Path $Pfad -AclObject $acl
}
