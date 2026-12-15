# OrgaLanceur v1.3.0 + VideoAVI — Par RENIER Gabriel (SetyX_)

Application native **Windows 10/11 (.NET 8 WPF)** qui réunit en une seule fenêtre :

| Onglet | Contenu (ex-application) |
|---|---|
| 🚀 Lanceur & Debloat | Catalogue d'outils/scripts, WinUtil (Chris Titus), console en direct — *OrgaLanceur* |
| 📁 Organisateur de fichiers | Tri par catégories + détection des doublons SHA-256 — *OrgaLanceur* |
| 🎬 VideoAVI | Téléchargement yt-dlp, conversion AVI Xvid/MP3 via FFmpeg, file d'attente — *VideoAVI* |
| 🧩 Scripts & Configuration | Ajout d'outils, dossier `scripts_perso` — *OrgaLanceur* |
| 🎨 Thèmes & Mises à jour | Palettes, Acrylic/Mica/Opaque, winget — *OrgaLanceur* |

Le thème (couleur d'accent) et l'effet de transparence choisis s'appliquent à toute l'application, VideoAVI compris.

## Lancer l'application
1. Décompresse le dépôt ou l'archive (de préférence hors d'un dossier protégé, par exemple `C:\OrgaLanceur`).
2. Double-clique sur **`LANCER_ORGALANCEUR.bat`**.
   - Au **premier lancement** : compilation automatique (1 à 3 minutes, le SDK .NET 8 est installé via winget s'il manque), puis l'application s'ouvre.
   - Aux lancements suivants : l'application s'ouvre directement (`release\OrgaLanceur-Portable\OrgaLanceur.exe`).
3. Au premier clic sur l'onglet **VideoAVI**, yt-dlp, FFmpeg et FFprobe sont téléchargés automatiquement dans `%LOCALAPPDATA%\VideoAVI\Tools` (dossier déjà utilisé par VideoAVI : les outils existants sont réutilisés).

## Créer l'installateur Windows (optionnel)
Double-clique sur **`CREER_INSTALLATEUR.bat`** : produit la version portable **et** `release\OrgaLanceur-Setup-1.3.0.exe` (Inno Setup 6, installé via winget si nécessaire).

## Notes
- Glisser-déposer : sur l'onglet VideoAVI, les vidéos déposées vont dans la file de conversion ; sur les autres onglets, un dossier ouvre l'Organisateur et des `.ps1`/`.bat` sont importés dans `scripts_perso`.
- À la fermeture, un téléchargement ou une conversion en cours demande confirmation.
- La barre d'état du bas est remplacée par celle du module sur l'onglet VideoAVI (progression, conversion, annulation).

## Historique
### v1.3.0
- **Fusion d'OrgaLanceur et de VideoAVI** : une seule application, VideoAVI devient un onglet.
- Nouveau `LANCER_ORGALANCEUR.bat` (compile au premier lancement puis démarre l'application).
- `Build-Release.ps1` : options `-PortableOnly` et `-Launch`.
- Les outils yt-dlp/FFmpeg ne sont téléchargés qu'à la première ouverture de l'onglet VideoAVI.
- Reprend le correctif Inno Setup (`EndUpdateResource failed (110)`) : compilation de l'installateur dans un dossier temporaire local, 3 tentatives dont une sans icône personnalisée, icône `.ico` réencodée.

## Auteur & Licence
- **Auteur :** RENIER Gabriel (`SetyX_`)
- **Licence :** MIT — voir le fichier [LICENSE](LICENSE).
