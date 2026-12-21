# Pile

La pile « Téléchargements » du Dock macOS, pour Windows 11 : un clic sur l'icône épinglée dans la barre des tâches
ouvre un panneau avec les derniers fichiers téléchargés, du plus récent au plus ancien.

- **Clic** : ouvre le fichier. **Glisser** : l'envoie dans une autre application ou un autre dossier.
- **Espace** : aperçu (images, texte, et PDF, Office, vidéo via les modules d'aperçu de l'Explorateur).
- **Clic ailleurs** ou **Échap** : ferme le panneau.
- **Deux modes** : *pile* (colonne, le plus récent en bas) et *grille*. Boutons en haut à droite, ou `Ctrl+1` / `Ctrl+2`.
- **Style Windows 11** : suit le thème clair/sombre, la couleur d'accentuation, les effets de transparence (acrylique),
  les animations et le contraste élevé.

## Ce que l'application fait, et ne fait pas

- Aucun accès réseau, aucune mise à jour automatique.
- Aucun hook clavier global : la touche Espace n'est lue que dans le panneau.
- Aucun démarrage automatique, aucune écriture dans le registre (il est seulement lu pour suivre les réglages).
- Seul fichier écrit : `%APPDATA%\Pile\mode.txt`, qui retient le dernier mode choisi.
- Un seul fichier exécutable d'environ 40 Ko, compilé avec le compilateur C# fourni avec Windows.

## Compiler

Aucune installation nécessaire : `csc.exe` (.NET Framework 4) est livré avec Windows.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Cela produit `Pile.exe`. Épingle-le à la barre des tâches (clic droit, « Afficher d'autres options »,
« Épingler à la barre des tâches »). Le premier lancement démarre un processus qui reste en arrière-plan ;
« Quitter Pile » (clic droit dans le panneau) l'arrête.

L'exécutable n'est pas signé : Windows ou un antivirus peuvent le signaler. Compile-le toi-même et relis le code,
il tient en trois fichiers (`Pile.cs`, `Panel.cs`, `Theme.cs`).

## Options en ligne de commande

`--folder <dossier>` pour afficher un autre dossier que Téléchargements.

## Limites connues

- Le glisser-déposer vers l'Explorateur déplace le fichier (comme sur macOS) au lieu de le copier.
- Pas d'éventail courbe comme sur macOS : le mode pile est un panneau vertical.
- L'aperçu PDF et vidéo dépend des logiciels installés ; à défaut, une grande miniature s'affiche.

## Licence

MIT.
