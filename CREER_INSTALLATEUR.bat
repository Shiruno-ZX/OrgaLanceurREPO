@echo off
chcp 65001 >nul
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Release.ps1"
if errorlevel 1 (
  echo.
  echo La compilation ou la creation de l'installateur a rencontre un probleme. Lis le message ci-dessus.
  echo La version portable se trouve dans release\OrgaLanceur-Portable si elle a ete generee.
) else (
  echo.
  echo Compilation et installateur OrgaLanceur v1.3.0 termines dans le dossier release.
)
echo.
pause
