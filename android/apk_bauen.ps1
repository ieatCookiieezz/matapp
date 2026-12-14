<#
 MatApp – signierte .apk bauen (Ü2: "App als signierte .apk")
 Voraussetzung: .NET SDK mit Workload maui-android, JDK, Android SDK
   dotnet workload install maui-android
   dotnet build MatApp.App -t:InstallAndroidDependencies -f net11.0-android `
       -p:AndroidSdkDirectory=C:\Tools\android-sdk -p:JavaSdkDirectory=<JDK> -p:AcceptAndroidSDKLicenses=True
 Der Signaturschlüssel liegt NICHT im Repository, sondern in C:\MatApp\geheim
 (wird beim ersten Lauf erzeugt). Ohne denselben Schlüssel lassen sich spätere
 Fassungen nicht als Update installieren – also mit sichern!
 Ergebnis: dist\matapp_<Version>.apk und Kopie nach C:\MatApp\download\matapp.apk
#>
param(
    [string]$AndroidSdk = 'C:\Tools\android-sdk',
    [string]$Jdk = (Get-ChildItem C:\Tools\jdk -Directory -ErrorAction SilentlyContinue | Select-Object -First 1).FullName,
    [string]$Geheim = 'C:\MatApp\geheim'
)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$proj = Join-Path $PSScriptRoot 'MatApp.App\MatApp.App.csproj'
$keystore = Join-Path $Geheim 'matapp-android.keystore'
$kwDatei  = Join-Path $Geheim 'matapp-android-keystore.txt'

# Zertifikat des Servers in die App übernehmen (network_security_config)
if (Test-Path 'C:\MatApp\zertifikat\matapp.cer') {
    Copy-Item 'C:\MatApp\zertifikat\matapp.cer' (Join-Path $PSScriptRoot 'MatApp.App\Platforms\Android\Resources\raw\matapp.cer') -Force
}

if (-not (Test-Path $keystore)) {
    $b = New-Object byte[] 24; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
    $kw = -join ($b | ForEach-Object { $_.ToString('x2') })
    $ErrorActionPreference = 'Continue'   # keytool meldet auf stderr
    & "$Jdk\bin\keytool.exe" -genkeypair -keystore $keystore -alias matapp -keyalg RSA -keysize 3072 -validity 10000 `
        -storepass $kw -keypass $kw -dname 'CN=MatApp, O=Holzbau Rheingau GmbH, C=DE' 2>$null | Out-Null
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -ne 0) { throw 'keytool fehlgeschlagen' }
    Set-Content $kwDatei $kw -Encoding ASCII
    Write-Host "Signaturschlüssel erzeugt: $keystore" -ForegroundColor Yellow
}
$env:MATAPP_KS_PASS = (Get-Content $kwDatei -TotalCount 1).Trim()

$version = ([xml](Get-Content $proj)).Project.PropertyGroup.ApplicationDisplayVersion | Where-Object { $_ } | Select-Object -First 1
$aus = Join-Path $env:TEMP 'matapp_apk'
Remove-Item $aus -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $proj -f net11.0-android -c Release -o $aus -nologo `
    "-p:AndroidSdkDirectory=$AndroidSdk" "-p:JavaSdkDirectory=$Jdk" `
    -p:AndroidKeyStore=true "-p:AndroidSigningKeyStore=$keystore" -p:AndroidSigningKeyAlias=matapp `
    -p:AndroidSigningStorePass=env:MATAPP_KS_PASS -p:AndroidSigningKeyPass=env:MATAPP_KS_PASS
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish fehlgeschlagen' }
Remove-Item Env:\MATAPP_KS_PASS

$apk = Get-ChildItem $aus -Filter '*-Signed.apk' | Select-Object -First 1
if (-not $apk) { throw 'Keine signierte .apk gefunden' }
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$ziel = Join-Path $dist "matapp_$version.apk"
Copy-Item $apk.FullName $ziel -Force
New-Item -ItemType Directory -Force 'C:\MatApp\download' | Out-Null
Copy-Item $apk.FullName 'C:\MatApp\download\matapp.apk' -Force
Write-Host ("APK: {0} ({1:N1} MB) – Download: https://<server>/download/matapp.apk" -f $ziel, ((Get-Item $ziel).Length / 1MB)) -ForegroundColor Green
