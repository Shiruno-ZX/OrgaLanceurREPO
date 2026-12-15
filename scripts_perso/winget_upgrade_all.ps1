Write-Output "=== Mise à jour complète via winget (--all --include-unknown) ==="
winget source update
winget upgrade --all --include-unknown --silent --accept-package-agreements --accept-source-agreements
Write-Output "=== Terminé (code : $LASTEXITCODE) ==="
