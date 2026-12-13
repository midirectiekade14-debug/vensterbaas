# Bouwt, test en publiceert Vensterbaas (win-x64, self-contained, single-file) naar artifacts\publish.
# Bouwt daarna de installer als Inno Setup aanwezig is. Installeert niets en start geen tray-app.
$ErrorActionPreference = 'Stop'
$wortel = Split-Path $PSScriptRoot -Parent
Set-Location $wortel
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { $env:PATH += ";$env:ProgramFiles\dotnet" }

function Stap($tekst, [scriptblock]$wat) {
    Write-Host "== $tekst"
    & $wat
    if ($LASTEXITCODE -ne 0) { throw "$tekst mislukt (exitcode $LASTEXITCODE)" }
}

$uit = Join-Path $wortel 'artifacts\publish'
if (Test-Path $uit) { Remove-Item $uit -Recurse -Force }
Stap 'Bouwen' { dotnet build -c Release }
Stap 'Testen' { dotnet test -c Release --no-build }
Stap 'Publiceren' { dotnet publish src\Vensterbaas.App -p:PublishProfile=win-x64 -c Release }

$exe = Join-Path $uit 'Vensterbaas.exe'
if (-not (Test-Path $exe)) { throw "Geen exe op $exe" }

# Controle zonder tray: --versie en --zelftest sluiten direct af; gegevens in een wegwerpmap.
$oudeMap = $env:VENSTERBAAS_MAP
$env:VENSTERBAAS_MAP = Join-Path ([IO.Path]::GetTempPath()) "vensterbaas-publiceer-$PID"
try {
    Stap 'Versie opvragen' { $script:versie = (& $exe --versie | Out-String).Trim() }
    Stap 'Zelftest scripts' { & $exe --zelftest | Out-Host }
}
finally {
    if (Test-Path $env:VENSTERBAAS_MAP) { Remove-Item $env:VENSTERBAAS_MAP -Recurse -Force }
    $env:VENSTERBAAS_MAP = $oudeMap
}

$info = (Get-Item $exe).VersionInfo
Write-Host ("Exe     : {0}" -f $exe)
Write-Host ("Grootte : {0:N1} MB" -f ((Get-Item $exe).Length / 1MB))
Write-Host ("Versie  : {0} (bestandsversie {1})" -f $versie, $info.FileVersion)

$iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
if (-not $iscc) {
    $iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $iscc) {
    Write-Host 'Installer OVERGESLAGEN: Inno Setup 6 (ISCC.exe) niet gevonden. Installeer het zelf en draai dit script opnieuw.'
    exit 0
}
Stap 'Installer bouwen' { & $iscc "/DVersie=$($info.FileVersion)" installer\Vensterbaas.iss }
