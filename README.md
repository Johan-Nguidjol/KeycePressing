# Pressing

Application de gestion de pressing en C#/.NET, avec une base PostgreSQL partagée hébergée sur Supabase.

## Projets

- `Pressing.Desktop` : application Windows WPF destinée au personnel.
- `Pressing.Api` : API ASP.NET Core conservée pour les services web/développement; l'application desktop n'en dépend pas pour créer des comptes.
- `Pressing.Web` : portail Razor Pages pour la connexion client, ses tickets et reçus PDF.
- `Pressing.Core` : modèles et règles métier partagés.
- `database/001_initial_schema.sql` : première version du schéma PostgreSQL à appliquer dans Supabase.
- `database/002_app_users_and_roles.sql` : profils d'accès (`admin`, `employee`) et règles RLS.
- `database/003_dashboard_features.sql` : tarifs, paramètre express, journal d'opérations, comptes portail et règles d'accès associées.
- `database/004_dashboard_functions.sql` : soldes agrégés par client, synthèse admin et enregistrement contrôlé des paiements.
- `database/005_ticket_receipts.sql` : données détaillées du ticket nécessaires à la génération du reçu PDF desktop.
- `database/006_pressing_configuration.sql` : coordonnées partagées et options opérationnelles du pressing.

## Architecture des données

Supabase Auth conserve les comptes techniques dans son schéma privé `auth.users`. La table publique `app_users` créée par le script 002 associe chaque compte à son profil et à son rôle. Un compte Auth sans profil actif n'entre pas dans l'application.

Les employés peuvent gérer les clients, tickets et articles. Les paiements sont enregistrables au comptoir, mais leur lecture, les statistiques globales et la comptabilité sont réservées au rôle `admin` par RLS. La création d'employés passe par l'API, qui vérifie le JWT et le rôle administrateur avant d'utiliser la clé privilégiée.

La clé `sb_publishable_...` est utilisée par le desktop. La clé privilégiée `sb_secret_...` doit rester côté Supabase et ne doit jamais être copiée dans le projet desktop, le site web ou Git. La fonction `supabase/functions/admin-create-account` crée les comptes employés et portail, et permet à l’administrateur de lister, modifier, désactiver et supprimer les employés après vérification de la session et de son rôle. Aucun serveur/API ne doit tourner sur le PC du pressing pour ces opérations.

Le desktop comprend la recherche et la gestion CRUD des fiches clients, les tickets multi-articles, le suivi des statuts et dates, les reçus PDF, la tarification, les paiements, ainsi que les vues dédiées de l’historique complet (filtres et export CSV), de la caisse, des impayés et des rapports par jour et mode de paiement. Les coordonnées et options entreprise sont partagées dans Supabase, et l’écran **À propos** les reprend. Les sauvegardes exportées depuis les paramètres sont des copies JSON locales sans restauration intégrée.

## Démarrage local

Ouvrir `Pressing.sln` dans Visual Studio et démarrer `Pressing.Desktop`. Le desktop s'authentifie directement à Supabase et partage la base avec les autres postes. Il n'est pas nécessaire de démarrer `Pressing.Api` sur le PC. Le portail client (`Pressing.Web`) reste un projet séparé à héberger pour être accessible hors du poste local.

### Déployer la fonction de gestion des comptes

Dans Supabase, ouvrir **Edge Functions → Secrets** et ajouter `PRESSING_SUPABASE_SECRET_KEY` avec une clé secrète nouvellement générée. Puis, depuis la racine du dépôt, déployer la fonction avec Supabase CLI :

```powershell
supabase login
supabase link --project-ref czubggkzxwzlnqjvnzsa
supabase functions deploy admin-create-account
```

Supabase fournit à la fonction `SUPABASE_URL`, `SUPABASE_PUBLISHABLE_KEYS` et `SUPABASE_SECRET_KEYS`; les anciennes variables `SUPABASE_ANON_KEY` et `SUPABASE_SERVICE_ROLE_KEY` restent prises en charge. La fonction exige une session valide et un profil `app_users` actif avec le rôle `admin`; elle ne permet ni inscription publique ni création de compte par un employé.

## Base de données

Les scripts 001, 002 et 003 doivent être appliqués dans l'ordre. Exécuter ensuite `database/004_dashboard_functions.sql` pour activer les soldes, synthèses et le portail; `database/005_ticket_receipts.sql` pour les reçus PDF du desktop; puis `database/006_pressing_configuration.sql` pour les paramètres entreprise. Le script 003 a été exécuté dans Supabase pendant le développement. Pour amorcer le premier administrateur, créer d'abord son compte dans **Authentication → Users**, puis renseigner son e-mail et son nom dans le bloc commenté à la fin du script 002 et exécuter cette instruction.

Désactiver ensuite les inscriptions publiques dans les paramètres Supabase Auth. Les employés sont créés depuis l'application par l'administrateur et reçoivent le rôle `employee` ; ils ne peuvent pas créer d'autres comptes ni consulter les statistiques financières. Les tarifs s'ajoutent dans la fenêtre **Tarification** réservée à l'administrateur. Pour créer un compte portail, l'admin sélectionne la fiche client puis **Accès portail**. La fonction Supabase crée le compte Auth et le lie à la fiche; la fenêtre affiche une seule fois le mot de passe temporaire.

Le portail ne permet aucune inscription publique. Un client se connecte avec les identifiants donnés par le pressing, voit uniquement ses propres informations et peut télécharger un reçu PDF par ticket. En production, héberger le portail et l'API en HTTPS et fournir les paramètres Supabase par variables `Supabase__Url` et `Supabase__PublishableKey`. Ne jamais mettre la clé secrète dans le desktop ou dans le site.
