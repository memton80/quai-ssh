# Notes de version

Ce qui change dans Quai SSH, de la version la plus récente à la plus ancienne. Ces notes s'affichent aussi dans l'application, page « Nouveautés ».

## 1.3.0 · Les nouveautés dans l'application

*24 décembre 2026*

### Nouveautés

- **Page « Nouveautés ».** Ce qui change à chaque version, directement dans Quai SSH, même hors ligne. Ouvrez-la avec le mégaphone, en bas de la barre de gauche.
- **Un point après chaque mise à jour.** Il apparaît sur le mégaphone et disparaît quand vous ouvrez la page. Aucune fenêtre ne s'ouvre toute seule.
- **Lire avant d'installer.** Quand une nouvelle version sort, « Voir les nouveautés » dans le bandeau montre ce qu'elle apporte.

## 1.2.7 · Vos fichiers mieux protégés

*23 décembre 2026*

Six corrections, dont quatre pour des bugs qui pouvaient faire perdre des données : cette mise à jour est recommandée à tous.

### Corrections

- **Transfert raté ou annulé.** Le fichier qu'il devait remplacer n'est plus perdu : le nouveau prend sa place seulement une fois arrivé en entier.
- **Fichier apparu entre-temps.** Si un fichier du même nom est arrivé dans le dossier depuis son affichage, Quai SSH vous demande avant de l'écraser.
- **Deux fenêtres ouvertes.** Le carnet, les snippets et les réglages enregistrés dans l'une ne sont plus effacés par l'autre.
- **Droits des fichiers.** Les droits spéciaux (`setuid`, `setgid`, `sticky`) sont affichés, et conservés quand vous modifiez les autres.
- **Onglet fermé pendant un transfert.** Quai SSH demande confirmation au lieu de couper le transfert.
- **Terminal local.** Le shell choisi dans les réglages est bien enregistré.

> Remplacer un petit fichier sur le serveur prend un peu plus de temps qu'avant, à cause de cette protection. Rien ne change pour l'envoi d'un nouveau fichier.

## 1.2.6 · Quai devient Quai SSH

*20 novembre 2026*

Seul le nom affiché change. Vos connexions, vos réglages et vos mots de passe restent en place.

## 1.2.5 · Raccourcis et administrateur

*19 novembre 2026*

### Nouveautés

- **Un raccourci pour chaque snippet.** Donnez à une commande enregistrée sa propre combinaison, par exemple `Ctrl+Maj+1` : elle part directement dans le terminal.
- **PowerShell et invite de commandes en administrateur.** Dans le menu du bouton « Terminal local ». Ils s'ouvrent dans leur propre fenêtre Windows : Quai SSH, lui, n'a jamais les droits d'administrateur.

## 1.2.0 · Terminal local

*19 novembre 2026*

### Nouveautés

- **Votre PC dans un onglet.** PowerShell, l'invite de commandes, WSL ou Git Bash s'ouvrent à côté de vos serveurs. Un bouton, ou `Ctrl+Maj+T`.

## 1.1.1 · Une idée, un bug ?

*18 novembre 2026*

### Nouveautés

- **Bouton « Idée ou bug ».** En bas de la barre de gauche. Il prépare votre message et l'ouvre sur GitHub : vous relisez, vous validez. Quai SSH n'envoie rien lui-même.

## 1.1.0 · Moins de gestes répétitifs

*17 novembre 2026*

### Nouveautés

- **Connexion rapide.** Tapez `alice@serveur` en haut du carnet, puis Entrée : le terminal s'ouvre, sans fiche à remplir.
- **Reconnexion automatique.** Après une coupure, Quai SSH retente tout seul et affiche où il en est.
- **Snippets.** Vos commandes favorites, envoyées avec `Ctrl+Maj+P`.
- **Le bon dossier, tout de suite.** Un bouton du terminal ouvre l'explorateur de fichiers là où vous êtes.
- **Modifier un fichier du serveur.** Il s'ouvre dans votre éditeur habituel, et chaque enregistrement repart sur le serveur.

### Sécurité

- **VirusTotal.** Les fichiers à télécharger sont analysés à chaque version, et leurs empreintes sont publiées.

## 1.0.5 · Démarrage après mise à jour

*16 novembre 2026*

### Corrections

- **Premier démarrage.** Quai SSH ne reste plus figé au premier lancement qui suit une mise à jour.
- **Plein écran.** Le terminal suit la barre de gauche quand on la replie ou la déplie.

## 1.0.4 · Dossiers repliables

*16 novembre 2026*

### Nouveautés

- **Carnet.** Les dossiers se replient d'un clic, ou avec les flèches du clavier.

### Corrections

- **Barre de titre.** Plus d'espace vide dessous une fois le bandeau de mise à jour fermé.
- **Filtres.** « Toutes les connexions » n'est plus coupé.

## 1.0.3 · Mise à jour en un clic

*16 novembre 2026*

### Nouveautés

- **Bouton « Mettre à jour ».** Il télécharge, vérifie, installe et redémarre Quai SSH.
- **Fond du terminal.** Il s'accorde à Windows 11 (désactivable dans les réglages).

## 1.0.2 · Plus léger, plus rapide

*15 novembre 2026*

L'installateur est plus petit et l'application démarre plus vite.

## 1.0.1 · Port série

*14 novembre 2026*

### Nouveautés

- **Connexion par câble.** Routeur, switch, carte Arduino ou Raspberry Pi : choisissez le port, c'est parti.

### Corrections

- **Transferts.** Un transfert n'est annoncé terminé qu'une fois le dossier de destination à jour.

## 1.0.0 · Première version

*14 novembre 2026*

### Nouveautés

- **Carnet de connexions.** Dossiers, étiquettes et recherche.
- **Terminal SSH à onglets.** Avec le moteur de Windows Terminal.
- **Explorateur de fichiers.** Votre PC à gauche, le serveur à droite, par glisser-déposer.
- **Apparence.** Thème clair ou sombre, police et taille du terminal au choix.
- **Sécurité.** Mots de passe dans le coffre de Windows, identité des serveurs vérifiée.
