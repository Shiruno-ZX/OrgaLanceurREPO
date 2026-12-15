Write-Output "Lancement de DISM /RestoreHealth..."
DISM.exe /Online /Cleanup-image /Restorehealth
Write-Output "Lancement de SFC /scannow..."
sfc.exe /scannow
