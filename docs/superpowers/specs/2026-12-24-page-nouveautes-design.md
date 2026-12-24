# Page « Nouveautés » : conception et plan

Validé par Alexandre le 2026-12-24 (maquette cliquable, puis « Appli et GitHub »).

## Pourquoi

Un utilisateur doit comprendre en quelques secondes ce qu'une mise à jour lui apporte. Aujourd'hui les releases GitHub ne montrent que des empreintes, et l'application rien du tout.

## Ce que voit l'utilisateur

- **Page « Nouveautés »** : mégaphone en bas du volet, au-dessus de « Idée ou bug ». Versions à gauche (numéro, titre, pastille « Installée » / « Disponible »), détail à droite, lien « Voir sur GitHub ».
- **Après une mise à jour** : point sur le mégaphone jusqu'à l'ouverture de la page. Rien ne s'ouvre tout seul. Pas de point à la première installation.
- **Mise à jour disponible** : le bandeau gagne « Voir les nouveautés », qui ouvre la page sur la nouvelle version. Si ses notes n'ont pas pu être lues, le lien ouvre la page de la release dans le navigateur.

## D'où viennent les notes

`CHANGELOG.md`, à la racine du dépôt, écrit une seule fois :

    ## 1.2.7 · Vos fichiers mieux protégés
    *23 décembre 2026*
    Texte libre.
    ### Nouveautés | Améliorations | Corrections | Sécurité
    - **Sujet.** Explication, `code` possible.
    > Remarque.

- **Embarqué** dans `Quai.Core.dll` : lisible hors ligne, toujours conforme à la version installée.
- **GitHub**, seulement si « Rechercher les mises à jour » est activé et qu'une version plus récente existe : le même fichier, lu à l'étiquette de cette version par l'API déjà utilisée (`api.github.com`). Seules les versions plus récentes que l'installée en sont reprises.

## Règles

- Aucun WebView2 : Markdig lit le Markdown, l'affichage est en contrôles WinUI.
- Texte venu du réseau : jamais de lien, d'image ni de HTML repris (texte seul), taille limitée ; les adresses sont construites par l'application.
- Hors ligne, GitHub indisponible ou fichier inattendu : la page garde les notes embarquées, une ligne dans le journal.
- Un numéro de version préparé sans section dans `CHANGELOG.md` fait échouer les tests, donc la release.

## Approches écartées

- **Notes embarquées seulement** : impossible de lire avant d'installer.
- **GitHub seulement** : page vide hors ligne.
- **`MarkdownTextBlock` du Community Toolkit** : préversion « Labs » uniquement.

## Hors périmètre

Recopie des notes dans les releases GitHub, images dans les notes, recherche.

## Plan

Chaque étape : test d'abord, puis code, puis commit.

1. **Lecture du fichier** (`Quai.Core/ReleaseNotes/`) : `ReleaseNotesParser.Parse(string) : IReadOnlyList<ReleaseNote>` ; `CHANGELOG.md` embarqué, `EmbeddedReleaseNotes.Read()`. Tests : format complet, Markdown imprévu, vrai fichier, version préparée présente.
2. **Lecture sur GitHub** : `IReleaseNotesSource.GetAsync(tag)`, implémentée par `GitHubReleaseSource`. Tests : adresse, en-têtes, 404, taille excessive.
3. **`NewsViewModel`** : liste, sélection, pastilles, point « non lu » (`AppSettings.LastSeenNotes`), `LoadAvailableAsync(AvailableUpdate)`, `Show(version)`. Tests : première installation, mise à jour, deux versions sautées, hors ligne, version du CI.
4. **Interface** : `NewsPage`, volet, bandeau, textes, test de fumée avec captures.
5. **Documentation** : guide, README, `DECISIONS.md`, `CLAUDE.md`, déclencheurs du CI. CI vert, captures relues.
