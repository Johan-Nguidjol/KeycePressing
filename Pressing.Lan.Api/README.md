# Pressing Pro LAN — base MariaDB/XAMPP

Application de pressing en C# WPF avec une API ASP.NET Core sur le poste hôte et MariaDB fourni par XAMPP. Les postes du réseau ne se connectent jamais directement au port 3306.

## Base sur le poste hôte

1. Démarrer **MySQL** dans XAMPP (Apache n’est pas nécessaire).
2. Dans phpMyAdmin, exécuter `Pressing.Lan.Api/Database/001_schema.sql`. Remplacer `CHANGE_THIS_PASSWORD` par un mot de passe MariaDB réservé à l’utilisateur `pressing_app`.
3. Sur une base déjà installée avant le flux de commandes, exécuter aussi `Pressing.Lan.Api/Database/003_ticket_workflow.sql` pour ajouter le supplément express et les tarifs initiaux.
4. Pour la mise à jour du tableau de bord et de la caisse, exécuter `Pressing.Lan.Api/Database/004_dashboard_ux.sql` (ajout des observations de ticket et du registre des dépenses).
5. Pour enregistrer les articles identiques sous une seule ligne avec une quantité, exécuter `Pressing.Lan.Api/Database/005_item_quantities.sql`.
   Cette migration ajoute la quantité avec la valeur 1 aux anciennes lignes. L’écran des articles regroupe à l’affichage les anciennes lignes d’un même ticket si catégorie, description, prix, date de retrait, statut et photo sont identiques. Leur historique en base est conservé.

## Lancer l’API

Dans PowerShell ouvert à la racine du projet, définir la connexion avec exactement le mot de passe choisi pour `pressing_app`, puis démarrer l’API :

```powershell
$env:ConnectionStrings__PressingDatabase = "Server=127.0.0.1;Port=3306;Database=pressing_lan;User ID=pressing_app;Password=VOTRE_MOT_DE_PASSE_MARIADB;SslMode=None"
dotnet run --project .\Pressing.Lan.Api
```

La vérification locale est `http://127.0.0.1:5071/api/health`. Le résultat attendu contient `status=ok` et `database=connected`.

## Lancer le desktop et créer les comptes

Dans une seconde fenêtre PowerShell :

```powershell
dotnet run --project .\Pressing.Lan.Desktop
```

Chaque poste peut créer un compte employé depuis **Créer un compte employé**. Tant qu’aucun administrateur n’existe, un compte connecté peut choisir **Désigner ce compte admin**. Cette attribution est verrouillée dès le premier admin; les inscriptions suivantes créent uniquement des employés. La sélection du premier admin est disponible sur le réseau local, donc démarre l’API seulement sur le réseau de confiance du pressing.

Les postes clients saisissent dans le champ serveur `http://IP_DU_POSTE_HOTE:5071`. L’adresse est mémorisée dans `%LOCALAPPDATA%\PressingProLan\server.json`. Les deux postes doivent être sur le même réseau et le pare-feu Windows doit autoriser le port TCP 5071 sur le réseau privé. N’ouvrez pas le port 3306 aux postes clients.

Le desktop utilise l’identité visuelle Keyce Pressing sur l’écran de connexion et dans le tableau de bord responsive. Le logo est embarqué dans l’application et apparaît sur les reçus PDF et Word. La navigation donne accès aux clients, dépôts, commandes, suivi des vêtements, paiements, caisse, tarifs, employés, statistiques, notifications, historique, paramètres et à propos. Le CRUD clients, la création et la modification des coordonnées des employés, ainsi que la désactivation de comptes sont disponibles selon le rôle. La création d’un dépôt accepte des quantités groupées, observations, tarifs, dates et option express, avec acompte et contrôle des anciennes dettes. La mise à jour des statuts peut préparer une notification WhatsApp lorsque tous les articles d’un ticket sont prêts. La recherche photo compare une empreinte visuelle de 64 bits : elle retrouve surtout une photo identique ou prise dans des conditions proches. La caisse distingue les paiements et les dépenses et affiche le solde théorique journalier et les impayés. À chaque nouveau ticket, un reçu PDF et Word est sauvegardé dans `Documents\PressingPro\Tickets`; les anciens tickets peuvent être exportés depuis Commandes et retraits. Les sauvegardes et les données Supabase ne sont pas disponibles dans la version MariaDB locale.
