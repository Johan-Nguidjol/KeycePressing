# Variante Microsoft Access (plan d’implémentation)

## État

La version active utilise MariaDB/XAMPP et une API HTTP locale. La variante Access n’est pas encore implémentée. Ce document fixe la cible pour qu’elle puisse être ajoutée comme variante distincte sans modifier ni effacer les données MariaDB.

## Architecture visée

- Garder l’application desktop et les contrats API existants.
- Ajouter un fournisseur de données Access côté API, sur le poste hôte uniquement.
- Héberger un fichier `PressingPro.accdb` dans un dossier local du poste hôte; les postes clients ne l’ouvrent jamais directement sur le partage réseau.
- Tous les postes continuent à se connecter à l’API hôte. L’API sérialise les écritures pour éviter les conflits du moteur fichier.
- Ajouter un outil de migration qui copie clients, utilisateurs, tarifs, commandes, articles, paiements, historique et paramètres depuis MariaDB vers Access, avec comptages et rapport; ne jamais faire de suppression automatique de la source.

## Prérequis à vérifier sur le poste serveur

- Microsoft Access Database Engine (ACE) installé avec la même architecture 64 bits que le serveur API.
- Accès en écriture au dossier local des données et aux sauvegardes.
- Test de charge multi-poste représentatif. Le fichier `.accdb` est une base partagée par fichier et n’offre pas la robustesse d’un serveur SGBD pour plusieurs postes simultanés; conserver MariaDB comme choix recommandé si le professeur l’accepte.

## Adaptations nécessaires avant de livrer une variante fonctionnelle

Le code API actuel dépend de `MySqlConnection`, `MySqlCommand`, des paramètres nommés MariaDB, `ENUM`, `JSON_OBJECT`, `GROUP_CONCAT`, `DATE_ADD`, `CURDATE`, `IF` et de la comparaison null-safe `<=>`. Il faudra remplacer ces requêtes par SQL Access (`OleDbConnection`/ACE, paramètres positionnels `?`, `IIF`, `Date()`, tables de correspondance pour les états et sérialisation JSON côté C#), puis convertir les colonnes GUID, booléennes, dates et montants. Un simple `.accdb` vide ou un fournisseur OLE DB branché sans réécrire ces requêtes ne ferait pas fonctionner les écrans.

## Décision de déploiement

La prochaine étape Access doit créer un projet/provider séparé et permettre de choisir MariaDB ou Access au démarrage de l’API. Les deux variantes doivent passer les mêmes parcours métier avant de proposer l’EXE Access aux utilisateurs.
