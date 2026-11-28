# Bambu Timelapse Manager — instructions pour les évolutions

## Projet

Application Windows 11 x64, C# / .NET 10 LTS, WPF et MVVM. Interface et documentation en français. Conserver la séparation Core / App / Tests. Lire README.md avant de modifier les services d’infrastructure.

## Contraintes permanentes

- Ne jamais lire ou afficher le contenu brut du `.env` dans les outils Windows, le chat, les logs, les paramètres ou les rapports. Le code existant reste dans WSL. Un nouveau code peut être saisi dans le champ masqué puis transmis sur stdin sans persistance Windows ; utiliser des valeurs fictives dans les tests.
- Ne pas modifier le projet Docker Compose existant pendant une inspection ni créer de système parallèle. À la demande explicite de l’utilisateur, l’écran Paramètres peut modifier le `.env` et son override géré après confirmation et sauvegarde ; conserver le Compose de base intact.
- Ne jamais désactiver `DRY_RUN`, modifier les quotas réels ou supprimer des vidéos sans demande explicite de l’utilisateur.
- Les inspections de l’environnement réel doivent rester en lecture seule. Ne pas tester les boutons d’arrêt/redémarrage sur les services réels pendant un téléchargement.
- Transmettre les arguments de processus avec `ProcessStartInfo.ArgumentList`, sans concaténer des commandes shell. Conserver annulation, délais et traitement de stdout/stderr.
- Tout accès réseau/disque long est asynchrone ; ne pas bloquer le thread WPF.
- Les échecs donnent des mesures inconnues, jamais un zéro de substitution. Distinguer volume des vidéos, quota et estimation de l’occupation totale.
- Conserver le masquage des secrets avant la frontière WSL et la seconde protection côté C#.
- Les actions susceptibles d’interrompre la synchronisation demandent confirmation dans l’interface. Les actions Docker sont exclusives.
- Sur WPF, déclarer `Mode=OneWay` lorsqu’un contrôle modifiable (par exemple `ProgressBar.Value`) reçoit une propriété calculée en lecture seule.

## Validation et livrable

- Exécuter `./build.ps1` pour restaurer, compiler, tester et publier.
- Le SDK local est dans `.tools/dotnet/dotnet.exe`. Les projets utilisent `NuGet.Config` et le cache local `.tools/nuget`.
- Tester le parsing et les comportements d’erreur lors des changements d’infrastructure. Les tests Python isolés se trouvent dans `tests/bridge_tests.py`.
- Pour une évolution WPF, lancer l’exécutable avec `--demo --settings artifacts/demo-settings.json` et vérifier visuellement l’interface. Une compilation réussie ne vérifie pas les liaisons WPF à l’exécution.
- Le livrable est `publish/BambuTimelapseManager.exe`, autonome et single-file. Ne pas committer `.tools`, `bin`, `obj`, `publish`, `artifacts`, des secrets ou des logs réels.
- Mettre à jour CHANGELOG.md pour toute évolution fonctionnelle et README.md si les commandes ou les réglages changent.
