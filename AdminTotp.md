# TOTP obligatoire pour les administrateurs

La fusion sur `master` déclenche le déploiement Azure. Préparer l’inscription avant la fusion. Un administrateur sans clé TOTP active ne peut pas se connecter, même si la double authentification par courriel était activée. Le changement de nom du cookie déconnecte tous les utilisateurs.

## Inscription et remplacement

1. Tester en préproduction. Prévoir deux administrateurs opérationnels et un opérateur habilité à accéder à la base. Vérifier l’identité de chaque titulaire en personne, y compris lors de la perte d’un appareil. Une demande par courriel ne suffit pas.
2. Pour la migration, mettre les anciennes instances hors service pendant l’inscription et jusqu’au déploiement complet. Elles acceptent encore les codes par courriel. Utiliser les binaires de cette version sur un poste de confiance avec la configuration WebUI de l’environnement cible. Vérifier la base sélectionnée. Utiliser un terminal privé sans enregistrement ni redirection.
3. Depuis le répertoire publié, exécuter `dotnet MemCheck.WebUI.dll enroll-admin "nom du compte"`. Le compte doit avoir le rôle administrateur et une adresse confirmée. Vérifier le nom et l’identifiant affichés avant de saisir `YES`.
4. Saisir directement la clé dans une application TOTP indépendante de la messagerie (SHA-1, six chiffres, 30 secondes). Garder la clé hors des courriels, journaux et captures. Entrer le code affiché dans le terminal. Un échec annule la transaction. La réussite remplace la clé et invalide les anciennes sessions du compte. Fermer le terminal et effacer son historique d’affichage.
5. Déployer toutes les instances avec les mêmes clés Data Protection. Tester chaque compte avant de rouvrir le service. Ne pas rétablir l’ancienne version qui autorise la connexion par courriel.

L’inscription utilise les tables Identity existantes. Restreindre l’accès à la base et à ses sauvegardes qui contiennent les clés. Le TOTP reste sensible au phishing.

## Vérifications en préproduction

- Tester un compte ordinaire, puis un administrateur sans clé et un ancien compte 2FA par courriel. Seul le compte ordinaire doit se connecter avec son mot de passe seul.
- Après inscription, vérifier que le mot de passe seul ne donne accès ni à /Admin ni aux API protégées. Tester un code incorrect puis un code valide. Se déconnecter et vérifier que le code est redemandé. Aucun courriel de connexion ne doit partir.
- Réinitialiser le mot de passe. Le TOTP reste requis. Vérifier également l’inscription et le changement d’adresse. Seul le titulaire reçoit le lien. La boîte commune reçoit un avis générique après succès déclaré par Azure, sans adresse, sujet original, lien ni code. Ce statut ne garantit pas la remise en boîte de réception.
- Les messages ordinaires conservent leur CCI. En cas d’échec Azure de l’avis, consulter la sortie d’erreur. Les anciennes copies restent à traiter selon les règles de conservation de la boîte.
