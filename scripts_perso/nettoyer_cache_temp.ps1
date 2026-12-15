$tempPath = [System.IO.Path]::GetTempPath()
Write-Output "Analyse du dossier temporaire : $tempPath"
$limite = (Get-Date).AddDays(-7)
$compteur = 0

Get-ChildItem -Path $tempPath -Recurse -Force -ErrorAction SilentlyContinue |
    Where-Object { -not $_.PSIsContainer -and $_.LastWriteTime -lt $limite } |
    ForEach-Object {
        try {
            Remove-Item $_.FullName -Force -ErrorAction Stop
            $compteur++
        } catch {
        }
    }

Write-Output "Nettoyage termine : $compteur fichier(s) supprime(s)."
