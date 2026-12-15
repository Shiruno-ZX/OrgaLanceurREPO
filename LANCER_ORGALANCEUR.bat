@echo off
chcp 65001 >nul
cd /d "%~dp0"
set "EXE=%~dp0release\OrgaLanceur-Portable\OrgaLanceur.exe"

if exist "%EXE%" (
  start "" "%EXE%"
  exit /b 0
)

echo ============================================================
echo  OrgaLanceur v1.3.0 + VideoAVI - premier lancement
echo  Compilation de l'application (1 a 3 minutes, une seule fois)
echo ============================================================
echo.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Release.ps1" -PortableOnly -Launch
if errorlevel 1 (
  echo.
  echo La compilation a echoue. Lis le message ci-dessus.
  echo.
  pause
  exit /b 1
)
exit /b 0
