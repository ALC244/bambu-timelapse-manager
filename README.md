# Bambu Timelapse Manager

Application Windows 11 x64 en C# / .NET 10 LTS, WPF et MVVM pour superviser les deux services Docker Compose existants de synchronisation des timelapses Bambu Lab. Aucun serveur web ni privilège administrateur n’est nécessaire.

## Utiliser l’application

Lancer `publish\BambuTimelapseManager.exe`. Le runtime .NET est inclus dans cet exécutable autonome. Les bibliothèques natives sont extraites par .NET dans le cache temporaire de l’utilisateur au premier lancement.

Le premier lancement utilise les valeurs suivantes :

| Paramètre | Valeur |
| --- | --- |
| Distribution / utilisateur WSL | `Debian` / utilisateur par défaut de la distribution |
| Projet Compose | Détection de `~/docker/bambu-timelapse-sync`, sinon à renseigner |
| Dossier des sauvegardes | Lu dans le montage réel `/data` des services Docker |
| Services | `bambu-timelapse-sync`, `bambu-storage-cleanup` |
| Actualisation des états | 5 secondes |
| Actualisation du stockage | 60 secondes, ou bouton Actualiser |
| Quota / objectif affichés | 30 Go / 10 Go |

L’adresse de l’imprimante et le mode de nettoyage sont lus dans la configuration existante. Les quotas affichés correspondent aux constantes actuelles du script de nettoyage, vérifiées lors de la création du projet. Si ces constantes changent, adapter également `AppSettings.QuotaBytes` et `TargetBytes` et les libellés WPF.

Les paramètres sont accessibles avec le bouton en haut à droite. Ils sont conservés dans `%APPDATA%\BambuTimelapseManager\settings.json`, sans code d’accès. Les thèmes clair et sombre sont disponibles. Le démarrage automatique est désactivé par défaut ; son activation ajoute uniquement une entrée au registre de l’utilisateur courant (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`). Garder l’exécutable au même emplacement après activation.

Le bouton Réduire masque la fenêtre dans la zone de notification si cette option est activée. Double-cliquer sur l’icône pour la restaurer. Fermer la fenêtre ou choisir **Quitter** arrête uniquement l’application ; les conteneurs continuent de fonctionner.

## Configuration commune

Dans **Paramètres**, renseigner la connexion WSL et le chemin du projet Compose, puis cliquer sur **Charger la configuration Docker**. L’application lit l’IP et le dossier effectifs sans recevoir le code d’accès existant. Modifier les valeurs souhaitées ; un champ de code vide conserve le code présent dans WSL. Le dossier Windows choisi doit déjà exister et être accessible sous `/mnt/` dans WSL.

**Enregistrer** demande confirmation avant de reconfigurer les services. Les prochains téléchargements utilisent alors ce dossier ; les vidéos existantes gardent leur emplacement. Les préférences visuelles seules ne redémarrent aucun service.

Les valeurs privées `PRINTER_HOST`, `ACCESS_CODE` et `BTM_VIDEO_DIRECTORY_WSL` sont conservées dans le `.env` WSL. L’application crée un `compose.override.yaml` marqué comme géré pour remplacer le montage `/data` des deux services ; le montage du nettoyage reste en lecture seule. Le fichier Compose de base et le script de nettoyage restent intacts. Les paramètres Windows contiennent les préférences et un cache du dossier, sans IP ni code d’accès.

La modification guidée exige un `compose.yaml` ou `compose.yml` standard, `DRY_RUN=true`, `KEEP_REMOTE=true`, les images déjà disponibles et aucun override personnalisé ni `COMPOSE_FILE`. Une configuration modifiée depuis son chargement est refusée. Les fichiers précédents sont sauvegardés en privé dans `.btm-backups`, puis les valeurs effectives sont validées avec Docker avant `up -d --no-build --no-deps --pull never` sur les deux services. En cas d’échec, les fichiers précédents sont restaurés et, si nécessaire, réappliqués aux services. Après une interruption système brutale, vérifier Docker et restaurer manuellement la sauvegarde si besoin.

## Nouvelle installation technique

Windows 11, WSL 2, Docker Compose v2, Python 3 et curl sont des prérequis administrés séparément. L’application ne les installe pas.

Pour une **nouvelle** installation, copier `examples/docker` dans un projet WSL à vous, copier `.env.example` en `.env`, renseigner les trois valeurs privées et créer le dossier Windows correspondant. Protéger le fichier avec `chmod 600 .env`, puis construire et lancer ces services manuellement avec `docker compose up -d --build`. Renseigner ensuite le chemin de ce projet dans l’application. Ne pas remplacer automatiquement une installation existante par cet exemple.

Le nettoyage d’exemple est limité à la simulation : il vérifie les copies par SHA-256 et annonce les suppressions possibles, sans aucune commande de suppression. Il peut différer de votre service existant. Le synchroniseur est un projet tiers : vérifier ses options avant de le lancer. Pour une installation reproductible, remplacer son tag `latest` par une version ou un digest vérifié.

## Actions et logs

- **Synchroniser** redémarre uniquement `bambu-timelapse-sync`. Une confirmation précède toute interruption possible d’un téléchargement.
- **Contrôler le stockage** redémarre uniquement `bambu-storage-cleanup`, avec son mode actuel. Si le mode est actif ou inconnu, une confirmation signale les suppressions possibles du service existant.
- **Démarrer / Arrêter / Redémarrer** utilisent `docker compose start/stop/restart` sur les conteneurs existants. Aucun conteneur parallèle n’est créé. Les actions sont exclusives et annulables ; annuler n’annule pas un ordre déjà reçu par Docker.
- Les logs utilisent `docker compose logs --follow --tail=100 --timestamps --no-color`, avec reconnexion automatique (2 à 30 s), recherche, filtre par service, défilement désactivable, copie et export des lignes affichées. Au maximum 2 000 lignes sont conservées ; les doublons exacts de reconnexion sont éliminés.
- Les heures sont affichées dans le fuseau local Windows. Les dernières synchronisations et vérifications sont déduites des messages reconnus dans les logs disponibles. « Non observée » signifie qu’aucun message correspondant n’a encore été reçu, et non qu’aucune opération n’a eu lieu.
- **Estimer la clé** parcourt uniquement les fichiers accessibles en FTPS, sans suivre les liens. L’estimation exclut les fichiers inaccessibles et l’espace système. Un résultat partiel est signalé ; ce n’est pas une mesure de l’espace libre. Le parcours est borné en temps et en nombre de fichiers/dossiers.

Les tailles utilisent des Go décimaux (1 Go = 1 000 000 000 octets). Les timelapses distants et les sauvegardes locales comptent les extensions vidéo `.mp4`, `.avi`, `.mov`, `.mkv` et `.webm`. Une erreur ou un listing incompréhensible donne **Inconnu**, jamais un faux zéro. Un listing vide obtenu avec succès donne zéro. La commande FTP `AVBL` n’est pas utilisée.

## Sécurité et dépendances de connexion

- WSL et Docker doivent déjà fonctionner. Debian doit disposer de `python3`, `curl` et de Docker Compose v2. Le projet Compose et ses conteneurs doivent exister.
- La passerelle Python est intégrée à l’exécutable et exécutée en mémoire via `wsl.exe --distribution … --user … --cd … --exec python3`. La lecture des états ne dépose aucun fichier. Les changements de configuration sont appliqués uniquement après confirmation explicite.
- Le code d’accès existant est lu uniquement dans le `.env` Linux. Un nouveau code saisi transite temporairement en mémoire Windows puis sur l’entrée standard WSL. Il est transmis à `curl` sur son entrée standard, jamais dans ses arguments. Les sorties sont masquées dans WSL, puis filtrées à nouveau côté C# ; ni export des logs ni paramètres Windows ne contiennent le secret.
- Le lecteur `.env` accepte `CLE=valeur`, les valeurs simples entre guillemets, le préfixe `export` et les commentaires. Il n’exécute jamais le fichier et n’évalue pas les substitutions shell.
- Les requêtes FTPS sont des listings en lecture seule, via TLS implicite sur le port 990. `curl --insecure` accepte le certificat auto-signé : le trafic est chiffré mais l’identité de l’imprimante n’est pas authentifiée. Voir SECURITY.md. Le code est envoyé uniquement à l’hôte `PRINTER_HOST` configuré.
- L’application ne change jamais `DRY_RUN` et ne contient aucune commande de suppression de vidéo. L’application explicite des paramètres modifie uniquement les valeurs privées de connexion et le montage de destination, avec sauvegarde et confirmation. Le nettoyage préexistant conserve son script.
- Les processus sont asynchrones, les arguments sont transmis séparément sans shell et les chemins contenant des espaces sont conservés. L’arrêt du flux ferme aussi le client de logs Linux.

## Démonstration

```powershell
.\publish\BambuTimelapseManager.exe --demo
```

Données simulées et actions simulées : aucun accès WSL, Docker ou FTPS. La démonstration utilise les mêmes paramètres visuels que le mode réel. Pour isoler les paramètres d’un essai :

```powershell
.\publish\BambuTimelapseManager.exe --demo --settings artifacts\demo-settings.json
```

## Compiler et tester

```powershell
.\build.ps1
```

Le script utilise le SDK .NET 10 disponible ou télécharge le SDK officiel Microsoft dans `.tools\dotnet`, sans installation système. Il restaure les dépendances, compile, exécute les tests .NET et publie l’exécutable autonome dans `publish`. Internet est nécessaire à la première restauration. Les dépendances et le SDK local sont exclus de Git. `-SkipTests` est disponible pour une reconstruction rapide.

Les tests de la passerelle s’exécutent séparément avec Python 3 sous Linux/WSL. Ils utilisent des identifiants fictifs et simulent les commandes réseau et Docker :

```powershell
.\test-wsl.ps1 -Distribution Debian
```

Le script convertit automatiquement le chemin du dépôt ; `-User` est facultatif. Les tests .NET couvrent le parsing, les erreurs réseau/authentification, les processus, les paramètres et les secrets sur stdin. Les tests Python simulent Docker et vérifient aussi les permissions, conflits, sauvegardes et restaurations de configuration.

Un diagnostic explicite, local et en lecture seule est également disponible. Il écrit l’état des services, les tailles et jusqu’à 5 secondes de logs déjà masqués dans le fichier demandé :

```powershell
.\publish\BambuTimelapseManager.exe --diagnostics artifacts\diagnostic.json
```

Créer le dossier de sortie au préalable. Aucun diagnostic n’est envoyé à un service externe.

## Organisation

```text
src/
  BambuTimelapseManager.Core/
    Models/          Paramètres, états et événements
    Parsing/         Docker, FTPS, logs et masquage
    Services/        Processus, WSL, Docker, stockage, logs, paramètres, démo
    Scripts/         Passerelle Python intégrée
  BambuTimelapseManager.App/
    Infrastructure/  Commandes MVVM, thème et démarrage Windows
    ViewModels/      Tableau de bord et paramètres
    Views/           Fenêtres WPF
tests/               Tests .NET et tests Python isolés
build.ps1            Compilation, tests et publication
```

Le mode de démonstration suffit pour les évolutions visuelles. Les opérations réelles d’arrêt et de redémarrage doivent être essayées uniquement lorsque les téléchargements peuvent être interrompus.

## Publication et licence

Projet sous licence MIT, indépendant de Bambu Lab. Voir LICENSE, SECURITY.md et THIRD_PARTY_NOTICES.md. Publier uniquement les sources, exemples fictifs et documentation. Paramètres réels, `.env`, sauvegardes, logs et diagnostics restent locaux et sont exclus de Git. L’exécutable peut être distribué séparément dans une Release après validation.
