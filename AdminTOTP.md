# Déployer la double authentification des administrateurs

À partir de MemCheck.WebUI 0.194.17, le rôle `Admin` exige une clé TOTP et la double authentification activée. Une ancienne session ouverte avec le mot de passe seul est refusée. Les comptes ordinaires n’ont aucune démarche à effectuer. Le schéma Identity existant suffit.

## Avant la bascule

**Avant de fusionner la PR**, préparer la console et réserver le créneau de maintenance. Le workflow `.github/workflows/master_memcheckfr.yml` déploie directement sur le créneau de production Azure après validation de `master`. Appliquer les restrictions de trafic avant la fusion et les maintenir jusqu’à la fin des vérifications. Préparer les binaires de la console depuis la branche de la PR avec `dotnet publish MemCheck.WebUI -c Release -o Published` puis lancer la commande depuis `Published` sur un poste de confiance configuré pour la base cible.

1. Prévoir une fenêtre de maintenance avec les administrateurs. L’ancienne version ne contient pas la page de saisie du code. Activer la double authentification trop tôt empêcherait une nouvelle connexion sur cette version.
2. Préparer la nouvelle version et un accès opérateur indépendant du site à sa console et à la base SQL. Vérifier la configuration de l’environnement. En production, la commande utilise `ConnectionStrings:AzureDbConnection` et les mêmes paramètres que WebUI. Tester d’abord sur une base de préproduction isolée.
3. Recenser les administrateurs avec la requête en lecture seule ci-dessous. Confirmer les adresses manquantes via le parcours habituel, vérifier que les titulaires connaissent leur mot de passe et disposent d’une application TOTP avec l’heure automatique. Prévoir si possible deux administrateurs distincts.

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

## Inscrire les comptes

1. Retirer les anciennes instances du trafic. Démarrer la nouvelle version avec accès restreint pour les essais. Garder la console opérateur disponible pendant toute la bascule.
2. Si les trois indicateurs valent déjà 1 et que le titulaire possède sa clé, tester directement sa connexion. Sinon, vérifier son identité hors du site. Dans le répertoire publié, sur une console privée interactive sans enregistrement, exécuter la commande suivante pour chaque compte concerné.

   ```sh
   dotnet MemCheck.WebUI.dll --enroll-admin "Nom du compte"
   ```

3. Saisir la clé affichée dans l’application du titulaire en mode temporel (SHA-1, six chiffres, 30 secondes). Entrer immédiatement le code demandé dans la console. Garder la clé confidentielle et effacer l’historique d’affichage de la console. La commande maintient une transaction ouverte pendant cette opération. En cas d’interruption ou de code incorrect, SQL annule le changement. Une validation réussie remplace la clé précédente et invalide les anciennes sessions administrateur.
4. Relancer la requête. Chaque administrateur doit avoir les trois indicateurs à 1. Ne jamais activer uniquement le champ `TwoFactorEnabled` en SQL. Vérifier en navigation privée que le mot de passe mène au formulaire de code, que l’accès à `/Admin` reste impossible avant validation et que le code valide ouvre la session. Vérifier aussi un compte ordinaire. Ne rouvrir le trafic qu’après validation des comptes concernés.

## Perte du téléphone, promotion et retour arrière

- En cas de perte, faire vérifier l’identité du titulaire par l’opérateur habilité puis répéter l’inscription. Cette procédure ne requiert aucune session Web. Il n’y a pas de code de secours par courriel. Un verrouillage temporaire en cours reste applicable.
- Pour une promotion, coordonner l’attribution du rôle et l’inscription dans la même intervention. Une session antérieure à la promotion ne suffit pas.
- Si une vérification échoue, garder le site en maintenance et corriger l’inscription avec la nouvelle console. Ne pas redéployer une version dépourvue de la page TOTP sur des comptes déjà inscrits. En cas de retour arrière applicatif, conserver la prise en charge du second facteur et les clés existantes.
