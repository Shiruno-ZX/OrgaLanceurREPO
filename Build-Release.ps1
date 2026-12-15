[CmdletBinding()]
param(
    [switch]$PortableOnly,  # ne construit que la version portable, sans installateur Inno Setup
    [switch]$Launch         # lance OrgaLanceur.exe une fois la version portable prête
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

function Refresh-SessionPath {
    $machinePath = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    $combined = @($machinePath, $userPath) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    $env:Path = ($combined -join ';')
}

function Find-DotNet {
    Refresh-SessionPath
    $cmd = Get-Command 'dotnet.exe' -ErrorAction SilentlyContinue
    if (-not $cmd) { $cmd = Get-Command 'dotnet' -ErrorAction SilentlyContinue }
    if ($cmd -and $cmd.Source -and (Test-Path -LiteralPath $cmd.Source -PathType Leaf)) {
        return $cmd.Source
    }

    $programFilesX86 = ${env:ProgramFiles(x86)}
    $candidates = @(
        (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'),
        (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'),
        (Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'),
        (Join-Path $programFilesX86 'dotnet\dotnet.exe')
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }

    $regKeys = @(
        'HKLM:\SOFTWARE\dotnet\Setup\InstalledVersions\x64',
        'HKLM:\SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64'
    )
    foreach ($key in $regKeys) {
        if (Test-Path $key) {
            $loc = (Get-ItemProperty -Path $key -ErrorAction SilentlyContinue).InstallLocation
            if ($loc) {
                $exe = Join-Path $loc 'dotnet.exe'
                if (Test-Path -LiteralPath $exe -PathType Leaf) {
                    return $exe
                }
            }
        }
    }
    return $null
}

function Test-DotNet8Sdk([string]$dotnetExe) {
    if (-not $dotnetExe -or -not (Test-Path -LiteralPath $dotnetExe -PathType Leaf)) {
        return $false
    }
    try {
        $sdks = & $dotnetExe --list-sdks 2>$null | Out-String
        return ($sdks -match '(?m)^8\.0\.')
    }
    catch {
        return $false
    }
}

function Find-ISCC {
    Refresh-SessionPath
    $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($command -and $command.Source -and (Test-Path -LiteralPath $command.Source -PathType Leaf)) {
        return $command.Source
    }

    $programFilesX86 = ${env:ProgramFiles(x86)}
    $candidates = @(
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path $programFilesX86 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Inno Setup 6\ISCC.exe')
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }

    $registryKeys = @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1'
    )
    foreach ($key in $registryKeys) {
        if (Test-Path $key) {
            $installLocation = (Get-ItemProperty -Path $key -ErrorAction SilentlyContinue).InstallLocation
            if ($installLocation) {
                $isccPath = Join-Path $installLocation 'ISCC.exe'
                if (Test-Path -LiteralPath $isccPath -PathType Leaf) {
                    return $isccPath
                }
            }
        }
    }
    return $null
}

$dotnetExe = Find-DotNet
if (-not (Test-DotNet8Sdk $dotnetExe)) {
    Write-Host "Le SDK .NET 8 est requis. Installation automatique via winget…" -ForegroundColor Yellow
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        winget install --id Microsoft.DotNet.SDK.8 --exact --silent --accept-package-agreements --accept-source-agreements
        for ($attempt = 0; $attempt -lt 8; $attempt++) {
            Start-Sleep -Seconds 2
            $dotnetExe = Find-DotNet
            if (Test-DotNet8Sdk $dotnetExe) { break }
        }
    }
    if (-not (Test-DotNet8Sdk $dotnetExe)) {
        throw "Impossible de trouver le SDK .NET 8 (dotnet.exe). Installe-le depuis https://dotnet.microsoft.com/download/dotnet/8.0 puis relance CREER_INSTALLATEUR.bat."
    }
}

$dotnetDir = Split-Path -Parent $dotnetExe
if ($env:Path -notlike "*$dotnetDir*") {
    $env:Path = "$dotnetDir;$env:Path"
}
Write-Host ".NET 8 SDK détecté : $dotnetExe" -ForegroundColor Green

$sources = & $dotnetExe nuget list source 2>&1 | Out-String
if ($sources -notmatch 'api\.nuget\.org') {
    Write-Host "Ajout automatique de la source NuGet officielle (nuget.org)…" -ForegroundColor Cyan
    & $dotnetExe nuget add source "https://api.nuget.org/v3/index.json" -n "nuget.org" | Out-Null
}

$publish = Join-Path $root 'publish'
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
New-Item -ItemType Directory -Path $publish | Out-Null

$releaseDir = Join-Path $root 'release'
if (-not (Test-Path $releaseDir)) { New-Item -ItemType Directory -Path $releaseDir | Out-Null }

Write-Host "Compilation de OrgaLanceur v1.3.0 + VideoAVI (.NET 8 WPF autonome)…" -ForegroundColor Cyan
& $dotnetExe publish (Join-Path $root 'OrgaLanceur.csproj') -c Release -r win-x64 --self-contained true -o $publish /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true
if ($LASTEXITCODE -ne 0) { throw "La compilation .NET a échoué (code $LASTEXITCODE)." }

Copy-Item -Path (Join-Path $root 'config.json') -Destination (Join-Path $publish 'config.json') -Force
Copy-Item -Path (Join-Path $root 'scripts_perso') -Destination (Join-Path $publish 'scripts_perso') -Recurse -Force

$portableDir = Join-Path $releaseDir 'OrgaLanceur-Portable'
if (Test-Path $portableDir) { Remove-Item $portableDir -Recurse -Force }
Copy-Item -Path $publish -Destination $portableDir -Recurse -Force
Write-Host "Version portable prête : $portableDir\OrgaLanceur.exe" -ForegroundColor Green

if ($PortableOnly) {
    if ($Launch) {
        Write-Host "Lancement de OrgaLanceur…" -ForegroundColor Cyan
        Start-Process -FilePath (Join-Path $portableDir 'OrgaLanceur.exe') -WorkingDirectory $portableDir
    }
    exit 0
}

$iscc = Find-ISCC
if (-not $iscc) {
    Write-Host "Inno Setup 6 est requis pour produire l'installateur .exe. Installation via winget…" -ForegroundColor Yellow
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        winget install --id JRSoftware.InnoSetup --exact --silent --accept-package-agreements --accept-source-agreements
        for ($attempt = 0; $attempt -lt 8 -and -not $iscc; $attempt++) {
            Start-Sleep -Seconds 2
            $iscc = Find-ISCC
        }
    }
}

if ($iscc) {
    $issFile = Join-Path $root 'Installer\OrgaLanceur.iss'
    $setupName = 'OrgaLanceur-Setup-1.3.0.exe'
    $finalSetup = Join-Path $releaseDir $setupName
    if (Test-Path -LiteralPath $finalSetup) { Remove-Item -LiteralPath $finalSetup -Force -ErrorAction SilentlyContinue }
    Write-Host "Génération de l'installateur Windows…" -ForegroundColor Cyan

    # L'installateur est compilé dans un dossier temporaire local (hors du projet, hors antivirus/disque amovible),
    # puis copié dans release. En cas d'échec (verrou antivirus, erreur 110), on réessaie, puis on retente sans icône personnalisée.
    $attempts = @(
        @{ Label = 'avec icône';                Defines = @() },
        @{ Label = 'avec icône (2e essai)';     Defines = @() },
        @{ Label = 'sans icône personnalisée';  Defines = @('/DNoSetupIcon=1') }
    )
    $built = $false
    foreach ($attempt in $attempts) {
        $tempOut = Join-Path ([System.IO.Path]::GetTempPath()) ('OrgaLanceur-Setup-' + [Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $tempOut -Force | Out-Null
        Write-Host "Compilation de l'installateur ($($attempt.Label))…" -ForegroundColor Cyan
        $isccArgs = @("/O$tempOut") + $attempt.Defines + @($issFile)
        & $iscc @isccArgs
        $code = $LASTEXITCODE
        $tempSetup = Join-Path $tempOut $setupName
        if ($code -eq 0 -and (Test-Path -LiteralPath $tempSetup -PathType Leaf)) {
            Copy-Item -LiteralPath $tempSetup -Destination $finalSetup -Force
            $built = $true
        }
        Remove-Item -LiteralPath $tempOut -Recurse -Force -ErrorAction SilentlyContinue
        if ($built) { break }
        Write-Warning "Échec de la compilation de l'installateur ($($attempt.Label), code $code). Nouvelle tentative…"
        Start-Sleep -Seconds 3
    }

    if ($built) {
        Write-Host "Installateur créé avec succès : $finalSetup" -ForegroundColor Green
        if ($Launch) { Start-Process -FilePath (Join-Path $portableDir 'OrgaLanceur.exe') -WorkingDirectory $portableDir }
    } else {
        Write-Warning "L'installateur n'a pas pu être créé (probablement un antivirus qui bloque l'écriture de Setup.exe). La version portable reste utilisable : $portableDir\OrgaLanceur.exe"
        Write-Warning "Astuce : ajoute une exclusion de ton antivirus pour le dossier temporaire ($([System.IO.Path]::GetTempPath())) puis relance CREER_INSTALLATEUR.bat."
        exit 3
    }
} else {
    Write-Warning "Inno Setup 6 n'a pas pu être installé automatiquement, mais la version portable prête à l'emploi est disponible dans : $portableDir"
}
