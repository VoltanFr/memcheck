# Activation facultative de TOTP pour les administrateurs

MemCheck.WebUI 0.194.17 laisse les comptes existants en l’état. Le mot de passe seul reste suffisant tant que le titulaire n’a pas activé la double authentification. Aucun changement de schéma ni traitement de masse ne sont nécessaires.

## Déploiement

1. Vérifier en préproduction le parcours complet avec un administrateur de test. Vérifier aussi qu’un utilisateur ordinaire ne peut pas accéder à `/Admin`.
2. Préparer un accès opérateur à la console de récupération et à la base cible, indépendant des connexions au site. La fusion sur `master` déclenche le déploiement Azure.
3. Attendre que toutes les instances exécutent cette version avant d’inviter les administrateurs à s’inscrire. Une ancienne version ne sait pas afficher la demande de code. Après la première inscription, conserver cette fonctionnalité en cas de retour arrière.

## Activer la protection de son propre compte

1. Se connecter puis ouvrir `/Admin`. Vérifier le nom du compte affiché dans la section **Two-factor authentication**.
2. Saisir son mot de passe actuel et cliquer sur **Set up two-factor authentication**. Un mot de passe erroné compte dans le seuil de verrouillage.
3. Dans son application d’authentification, ajouter manuellement un compte temporel (TOTP, SHA-1, six chiffres, 30 secondes) avec la clé affichée. Ne jamais transmettre cette clé à un service externe de génération de QR code.
4. Saisir le code et cliquer sur **Enable two-factor authentication** dans les dix minutes. Un abandon, une expiration ou un code incorrect laisse la double authentification désactivée. En cas d’expiration, recommencer avec une nouvelle clé.
5. Le site ferme la session après validation. Se reconnecter avec le mot de passe et le code de l’application. Vérifier la mention **Enabled** dans `/Admin`. La clé n’est plus affichée. Il est impossible de remplacer la clé d’un compte inscrit depuis cette page.

## Préparer une obligation ultérieure

La requête suivante est en lecture seule et ne divulgue aucune clé. Vérifier les comptes dont les trois indicateurs ne valent pas tous 1. Avant de rendre TOTP obligatoire dans une version ultérieure, confirmer avec chaque administrateur qu’il a réussi à se reconnecter.

```sql
SELECT u.UserName, u.EmailConfirmed, u.TwoFactorEnabled, u.LockoutEnd,
       CASE WHEN EXISTS (
           SELECT 1 FROM AspNetUserTokens t
           WHERE t.UserId = u.Id AND t.LoginProvider = '[AspNetUserStore]'
             AND t.Name = 'AuthenticatorKey' AND LEN(t.Value) > 0
       ) THEN 1 ELSE 0 END AS HasAuthenticatorKey
FROM AspNetUsers u
JOIN AspNetUserRoles ur ON ur.UserId = u.Id
JOIN AspNetRoles r ON r.Id = ur.RoleId
WHERE r.NormalizedName = 'ADMIN';
```

## Perte du téléphone

Après vérification indépendante de l’identité du titulaire, un opérateur habilité peut remplacer la clé d’un administrateur déjà inscrit. Depuis le répertoire publié, sur une console privée interactive sans enregistrement, vérifier la base configurée pour WebUI (`ConnectionStrings:AzureDbConnection` en production), puis lancer la commande suivante.

```sh
dotnet MemCheck.WebUI.dll --recover-admin "Nom du compte"
```

Saisir la nouvelle clé dans l’application du titulaire et entrer immédiatement le premier code dans la console. L’opération maintient une transaction SQL ouverte. Un échec ou une interruption conserve la clé précédente. Une réussite invalide les anciennes sessions et remplace la clé sans désactiver le second facteur. Effacer l’affichage de la console et contrôler la connexion. Un verrouillage temporaire en cours reste applicable.
