# Confidentialité et sécurité

Le code d’accès existant reste dans le `.env` Linux. L’application Windows ne reçoit que l’IP, le dossier de destination et un indicateur de présence du code. Un nouveau code saisi dans l’écran Paramètres transite temporairement en mémoire Windows puis sur l’entrée standard de WSL. Il n’est inscrit ni dans les arguments des processus, ni dans AppData, ni dans les logs.

Le `.env` reste un fichier lisible par les comptes autorisés dans WSL. Lors d’une application explicite des paramètres, il est enregistré avec les permissions `0600`. Les sauvegardes de configuration sont dans `.btm-backups`, répertoire privé `0700` du projet Compose ; leurs fichiers sont également en `0600`. Elles peuvent contenir d’anciens codes d’accès et doivent rester privées.

L’application utilise FTPS avec le certificat auto-signé de l’imprimante et désactive actuellement la validation du certificat. Le trafic est chiffré, mais l’identité du serveur n’est pas authentifiée. Utiliser un réseau local de confiance. La validation d’une empreinte de certificat est une amélioration envisagée.

Le changement de connexion ne doit être appliqué qu’avec `DRY_RUN=true`, `KEEP_REMOTE=true` et le montage du nettoyage en lecture seule. L’application refuse un override Compose personnalisé afin de ne pas l’écraser. Une panne pendant la reconfiguration peut nécessiter une restauration manuelle depuis `.btm-backups` ; vérifier l’état de Docker après une interruption système.

## Avant de publier

- Examiner la liste des fichiers Git, le contenu des changements et l’historique.
- Ne jamais ajouter `.env`, paramètres privés, diagnostics, logs, sauvegardes ou clés, même avec `git add --force`.
- Vérifier que les exemples utilisent des valeurs fictives.
- Choisir une adresse GitHub `noreply` pour les commits si l’adresse personnelle doit rester privée.
- Les exécutables sont distribués séparément des sources ; vérifier aussi leur contenu et les métadonnées de compilation avant une publication.
- `.gitignore` n’exclut pas rétroactivement un fichier déjà committé. En cas de fuite d’un code, le remplacer avant de nettoyer l’historique.

Pour signaler une vulnérabilité, utiliser le signalement privé GitHub si le dépôt l’active. Ne pas ouvrir une issue publique contenant des secrets ou des diagnostics personnels.
