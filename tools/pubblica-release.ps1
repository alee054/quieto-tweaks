# Compila Quieto e pubblica una nuova release su GitHub.
# Prima alza <Version> in Quieto.csproj (es. 1.0.1). Serve GitHub CLI (gh) collegato al tuo account.
# Uso: powershell -NoProfile -ExecutionPolicy Bypass -File tools\pubblica-release.ps1 -Note "Cosa è cambiato"
param([string]$Note = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$gh = (Get-Command gh -ErrorAction SilentlyContinue).Source
if (-not $gh) { $gh = 'C:\Program Files\GitHub CLI\gh.exe' }

[xml]$proj = Get-Content (Join-Path $root 'Quieto.csproj')
$ver = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $ver) { throw 'Versione non trovata in Quieto.csproj' }
$tag = "v$ver"

$out = Join-Path $env:TEMP "quieto-release-$ver"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish (Join-Path $root 'Quieto.csproj') -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $out
if ($LASTEXITCODE -ne 0) { throw 'Compilazione fallita' }

$exe = Join-Path $out 'Quieto.exe'
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash
$hashFile = Join-Path $out 'Quieto.exe.sha256'
Set-Content $hashFile "$hash  Quieto.exe" -Encoding ascii -NoNewline

if (-not $Note) { $Note = "Quieto $tag" }
& $gh release create $tag $exe $hashFile --title "Quieto $tag" --notes $Note
if ($LASTEXITCODE -ne 0) { throw 'Pubblicazione su GitHub fallita' }
"Pubblicata $tag  (SHA-256 $hash)"
