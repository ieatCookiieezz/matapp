<#
 MatApp – Lieferpaket für die FISI bauen (Ü3)
 Ergebnis: dist\matapp_<Version>.zip mit app\, sql\, VERSION
 Einspielen beim Kunden: infra\skripte\06_Ausrollen.ps1 -Paket <zip>
 Aufruf:  .\paket_bauen.ps1 [-SqlDateien ..\db\aenderungen\2026-12-20_xyz.sql]
#>
param([string[]]$SqlDateien = @())
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$proj = Join-Path $PSScriptRoot 'MatApp.Api\MatApp.Api.csproj'
$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$tmp = Join-Path $env:TEMP "matapp_build_$version"
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $proj -c Release -r win-x64 --self-contained false -o "$tmp\app" -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish fehlgeschlagen' }
Remove-Item "$tmp\app\appsettings.Development.json" -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$tmp\sql" | Out-Null
foreach ($s in $SqlDateien) { Copy-Item $s "$tmp\sql\" }
Set-Content "$tmp\VERSION" $version
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$zip = Join-Path $dist "matapp_$version.zip"
Compress-Archive -Path "$tmp\*" -DestinationPath $zip -Force
Remove-Item $tmp -Recurse -Force
Write-Host "Paket: $zip" -ForegroundColor Green
