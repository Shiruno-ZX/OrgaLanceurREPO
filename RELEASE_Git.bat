@echo off
setlocal EnableDelayedExpansion
chcp 65001 >nul
title OrgaLanceur - Sync GitHub ^& Build Release

set "SRC_DIR=F:\OrgaLanceurAVI-v1_3_1-WPF\OrgaLanceur"
set "REPO_DIR=F:\OrgaLanceur-GitHub-Repo\OrgaLanceur-Repo"
set "RELEASE_OUT_DIR=%SRC_DIR%\release"
set "PORTABLE_DIR=%RELEASE_OUT_DIR%\OrgaLanceur-Portable"
set "ZIP_OUT=%RELEASE_OUT_DIR%\OrgaLanceur-Portable-v1.3.1.zip"

echo ========================================================
echo   OrgaLanceur - Sync GitHub ^& Build Release
echo ========================================================
echo Source : "%SRC_DIR%"
echo Repo   : "%REPO_DIR%"
echo.

if not exist "%SRC_DIR%\OrgaLanceur.csproj" (
    echo [ERREUR] OrgaLanceur.csproj introuvable dans "%SRC_DIR%".
    pause
    exit /b 1
)

if not exist "%REPO_DIR%" (
    echo [ERREUR] Le dossier du depot Git est introuvable : "%REPO_DIR%".
    pause
    exit /b 1
)

echo [1/4] Synchronisation des fichiers sources vers le depot Git...
robocopy "%SRC_DIR%" "%REPO_DIR%" /E /XD ".git" "bin" "obj" "publish" "release" /XF "README.md" "LICENSE" ".gitignore" "PUBLIER_ET_COMPILER.bat" "RELEASE_Git.bat" >nul
if %errorlevel% geq 8 (
    echo [ERREUR] Echec de la copie des fichiers (code robocopy %errorlevel%).
    pause
    exit /b 1
)
echo       Fichiers synchronises avec succes.

echo.
echo [2/4] Commit et push sur GitHub...
git config --global --add safe.directory "%REPO_DIR%" >nul 2>&1
pushd "%REPO_DIR%"
git add .
git diff --cached --quiet
if %errorlevel% equ 0 (
    echo       Aucune nouvelle modification a envoyer sur GitHub.
) else (
    set /p "COMMIT_MSG=Message du commit (Entree pour defaut) : "
    if "!COMMIT_MSG!"=="" set "COMMIT_MSG=Add full WPF sources and release build script"
    git commit -m "!COMMIT_MSG!"
    if errorlevel 1 (
        popd
        echo [ERREUR] Echec du commit Git.
        pause
        exit /b 1
    )
    git push
    if errorlevel 1 (
        popd
        echo [ERREUR] Echec du push vers GitHub.
        pause
        exit /b 1
    )
    echo       Code source pousse sur GitHub avec succes.
)
popd

echo.
echo [3/4] Compilation de l'executable et de l'installateur...
pushd "%SRC_DIR%"
powershell -NoProfile -ExecutionPolicy Bypass -File "%SRC_DIR%\Build-Release.ps1"
set "BUILD_EXIT=%errorlevel%"
popd

if not "%BUILD_EXIT%"=="0" (
    echo [AVERTISSEMENT] Build-Release.ps1 a retourne le code %BUILD_EXIT%.
)

echo.
echo [4/4] Preparation de l'archive portable pour GitHub Releases...
if exist "%PORTABLE_DIR%" (
    if exist "%ZIP_OUT%" del /f /q "%ZIP_OUT%"
    powershell -NoProfile -Command "Compress-Archive -Path '%PORTABLE_DIR%\*' -DestinationPath '%ZIP_OUT%' -Force"
    echo       Archive portable creee : "%ZIP_OUT%"
) else (
    echo [AVERTISSEMENT] Dossier portable introuvable : "%PORTABLE_DIR%".
)

echo.
echo ========================================================
echo   TERMINE !
echo ========================================================
if exist "%RELEASE_OUT_DIR%" (
    echo Fichiers prets a glisser-deposer dans GitHub Releases :
    dir /b "%RELEASE_OUT_DIR%\*.exe" "%RELEASE_OUT_DIR%\*.zip" 2>nul
    start "" "%RELEASE_OUT_DIR%"
)
echo.
echo Ouverture de la page GitHub Releases...
start "" "https://github.com/Shiruno-ZX/OrgaLanceurREPO/releases/new"
pause