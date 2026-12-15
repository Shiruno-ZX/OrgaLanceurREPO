@echo off
setlocal EnableDelayedExpansion
chcp 65001 >nul
title OrgaLanceur - Synchronisation GitHub & Build Release

echo ========================================================
echo   OrgaLanceur - Synchronisation GitHub ^& Build Release
echo ========================================================
echo.

set "REPO_DIR=F:\OrgaLanceur-GitHub-Repo\OrgaLanceur-Repo"
set "SRC_DIR=%~dp0"
if "%SRC_DIR:~-1%"=="\" set "SRC_DIR=%SRC_DIR:~0,-1%"

if not exist "%REPO_DIR%" (
    echo [ERREUR] Le dossier du depot Git est introuvable : "%REPO_DIR%"
    pause
    exit /b 1
)

echo [1/4] Copie des fichiers sources manquants vers le depot Git...
if /I not "%SRC_DIR%"=="%REPO_DIR%" (
    robocopy "%SRC_DIR%" "%REPO_DIR%" /E /XO /XD ".git" "bin" "obj" "publish" "release" /XF "README.md" "LICENSE" ".gitignore" "%~nx0" >nul
    echo       Fichiers synchronises depuis "%SRC_DIR%".
) else (
    echo       Le script est deja dans le depot Git.
)

cd /d "%REPO_DIR%"

echo.
echo [2/4] Envoi des modifications sur GitHub...
git config --global --add safe.directory "%REPO_DIR%" >nul 2>&1
git add .
git diff --cached --quiet
if %errorlevel% equ 0 (
    echo       Aucune nouvelle modification a envoyer sur GitHub.
) else (
    set /p "COMMIT_MSG=Message du commit (Entree pour defaut) : "
    if "!COMMIT_MSG!"=="" set "COMMIT_MSG=Update project files and build release"
    git commit -m "!COMMIT_MSG!"
    if errorlevel 1 (
        echo [ERREUR] Echec du commit Git.
        pause
        exit /b 1
    )
    git push
    if errorlevel 1 (
        echo [ERREUR] Echec du push vers GitHub.
        pause
        exit /b 1
    )
    echo       Code source pousse sur GitHub avec succes.
)

echo.
echo [3/4] Compilation de l'executable et de l'installateur...
if exist "%REPO_DIR%\Build-Release.ps1" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%REPO_DIR%\Build-Release.ps1"
    if errorlevel 1 (
        echo [AVERTISSEMENT] La compilation a rencontre un probleme.
    )
) else (
    echo [ERREUR] Build-Release.ps1 introuvable dans "%REPO_DIR%".
    pause
    exit /b 1
)

echo.
echo [4/4] Preparation de l'archive portable pour GitHub Releases...
set "RELEASE_DIR=%REPO_DIR%\release"
set "PORTABLE_DIR=%RELEASE_DIR%\OrgaLanceur-Portable"
set "ZIP_OUT=%RELEASE_DIR%\OrgaLanceur-Portable-v1.3.1.zip"

if exist "%PORTABLE_DIR%" (
    if exist "%ZIP_OUT%" del /f /q "%ZIP_OUT%"
    powershell -NoProfile -Command "Compress-Archive -Path '%PORTABLE_DIR%\*' -DestinationPath '%ZIP_OUT%' -Force"
    echo       Archive portable creee : "%ZIP_OUT%"
)

echo.
echo ========================================================
echo   TERMINE !
echo ========================================================
if exist "%RELEASE_DIR%" (
    echo Fichiers prets a glisser-deposer dans GitHub Releases :
    dir /b "%RELEASE_DIR%\*.exe" "%RELEASE_DIR%\*.zip" 2>nul
    start "" "%RELEASE_DIR%"
)
echo.
echo Ouverture de la page GitHub Releases...
start "" "https://github.com/Shiruno-ZX/OrgaLanceurREPO/releases/new"
pause