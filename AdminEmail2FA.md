# Double authentification facultative par courriel

Cette variante de MemCheck.WebUI 0.194.17 part de la même version 0.194.16 que la variante TOTP. Choisir une seule des deux avant de déployer. Elles utilisent le même indicateur Identity `TwoFactorEnabled`. Ne pas passer de l’une à l’autre sur des comptes inscrits sans migration explicite.

## Déploiement

Aucun compte n’est activé automatiquement. Les tables Identity existantes suffisent. Les codes d’activation et de connexion suivent le circuit habituel de `IMemCheckMailSender`. Le titulaire reçoit le message à son adresse confirmée et la boîte configurée par `RecipientToAddInBccOfAllMails` en reçoit une copie intégrale en CCI.

**Cette boîte reçoit à la fois les codes valides et les liens de réinitialisation de mot de passe.** Sa compromission peut donner accès aux comptes administrateurs. Restreindre les accès et les délégations, contrôler les règles de transfert et protéger cette boîte avec un facteur indépendant.

En préproduction, configurer deux boîtes de test distinctes. Pour l’activation puis pour la connexion, vérifier que les deux reçoivent le même message, que le destinataire en CCI reste invisible et que le code ne peut être utilisé qu’une seule fois.

La fusion sur `master` déclenche le déploiement Azure. Attendre la mise à jour de toutes les instances avant toute activation. Les instances doivent partager la base et les clés ASP.NET Core Data Protection. Ne pas revenir à une version dépourvue du formulaire de code après les premières inscriptions.

## Essai avec un administrateur

1. Vérifier l’adresse confirmée du compte et la possibilité de récupérer cette boîte. Utiliser une adresse individuelle, en particulier si plusieurs comptes partagent actuellement une adresse.
2. Sur `/Admin`, saisir le mot de passe du compte connecté et choisir **Set up two-factor authentication**.
3. Saisir le code à six chiffres reçu par courriel et choisir **Enable two-factor authentication**. Un abandon ou un code invalide laisse la double authentification désactivée. La validation ferme la session.
4. Se reconnecter avec le mot de passe. Un nouveau code est envoyé pour cette connexion. Saisir ce code puis vérifier la mention **Enabled** dans `/Admin`.

Un code est valable au maximum cinq minutes et pour un seul usage. Un nouvel envoi remplace le précédent pour la même opération. En cas de retard, vérifier les indésirables, puis recommencer après au moins 30 secondes. Recharger la page du code ne déclenche aucun envoi. Le délai entre envois s’applique par compte, par opération et par instance. Les contrôles par adresse IP et le verrouillage après cinq échecs restent actifs.

## Comparaison et récupération

Cette variante évite l’installation d’une application. Elle dépend du délai de livraison, de la disponibilité du service et de la sécurité de la boîte qui reçoit aussi les liens de réinitialisation du mot de passe. Une application TOTP permet de garder ces deux accès séparés.

En cas d’indisponibilité du service, rétablir l’envoi puis reprendre la connexion. En cas de perte d’accès à la boîte, utiliser la procédure de récupération de la messagerie. Prévoir un autre administrateur opérationnel avant le premier essai. Aucun contournement du second facteur ni changement d’adresse par un tiers n’est prévu sur cette page.
