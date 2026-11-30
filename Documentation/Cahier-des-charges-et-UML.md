# Cahier des charges de Pressing Pro

## 1. Présentation

Pressing Pro est une application de gestion pour un pressing. Le personnel enregistre les clients et leurs dépôts, suit le traitement des vêtements, encaisse les paiements et remet des tickets. Les postes du pressing consultent les mêmes informations en se connectant au serveur local du réseau.

Le projet actif comprend une application desktop C# et une API locale connectée à MariaDB/XAMPP. Une variante Microsoft Access est envisagée séparément; elle nécessitera un fournisseur de données adapté et une migration contrôlée. Le portail client web initialement envisagé (connexion, historique, solde et reçus) reste une évolution distincte.

## 2. Objectifs

- Centraliser les fiches clients, commandes, vêtements et paiements dans une base partagée.
- Accélérer l’enregistrement d’un dépôt et retrouver une commande par référence, client ou photo.
- Suivre chaque article jusqu’à son retrait et prévenir le client lorsqu’une commande est prête.
- Contrôler les impayés et la caisse selon les droits de l’utilisateur.
- Produire des tickets PDF et Word identifiables par un numéro unique et un QR code.

## 3. Utilisateurs et droits

| Acteur | Accès principal |
|---|---|
| Administrateur | Toutes les fonctions; création et désactivation des employés; paramètres, caisse, statistiques, sauvegardes et configuration du courriel |
| Employé | Clients, dépôts, commandes, suivi des articles, recherche photo, paiements, tickets et notifications |
| Client (portail futur) | Connexion, consultation de son historique, de son solde et de l’état de ses vêtements; téléchargement du reçu |

L’administrateur est le seul rôle qui gère les comptes employés et accède aux fonctions comptables et statistiques. Le client n’est pas un compte desktop du personnel.

## 4. Fonctions attendues

### 4.1 Clients

Créer, consulter, rechercher, modifier et supprimer une fiche client avec nom, prénom, téléphone, WhatsApp et adresse e-mail facultative. L’application affiche le solde et l’historique financier du client.

### 4.2 Dépôts et articles

Créer une commande associée à un client, générer une référence de ticket unique, saisir plusieurs articles avec catégorie, quantité, prix unitaire, photo facultative et date de retrait. Sélectionner les opérations à effectuer sur chaque ligne (lavage, rinçage, essorage, séchage, repassage, détachage, nettoyage à sec, pliage ou amidonnage). Le lavage express ajoute le supplément configuré.

Les lignes ne sont regroupées que si leurs caractéristiques et leurs traitements sont identiques. Chaque article suit les états « Déposé », « En traitement », « Prêt » et « Retiré ».

### 4.3 Commandes, paiements et caisse

Rechercher par numéro de ticket, nom, téléphone, dates et statut. Enregistrer les acomptes et paiements ultérieurs en limitant le montant au solde restant. Afficher les impayés et permettre à l’administrateur de consulter recettes, dépenses, caisse et statistiques.

### 4.4 Notifications et documents

Lorsque tous les articles d’une commande sont prêts, préparer un message WhatsApp ou envoyer un e-mail via le service configuré. Indiquer dans le message le solde restant à régler au retrait, ou que la commande est réglée. Générer un ticket/reçu PDF et Word avec le logo, la référence et le QR code.

### 4.5 Recherche photo et assistant de gestion

Associer une photo à un article et retrouver des articles visuellement proches pour consulter leur statut. L’assistant local met en évidence les articles en retard, les commandes prêtes, les sommes à encaisser au retrait et les catégories les plus demandées. Il fournit des indicateurs calculés à partir des données du pressing; il ne remplace pas une IA générative.

### 4.6 Comptes et administration

Authentifier les membres du personnel et appliquer les rôles administrateur/employé. Réserver à l’administrateur la gestion des comptes, des paramètres du pressing, du courriel d’envoi, des sauvegardes, de la caisse et des statistiques.

## 5. Contraintes et règles métier

- Interface desktop réalisée en C# et utilisable sur des écrans de dimensions différentes.
- Les postes du personnel doivent joindre le poste hôte sur le même réseau local; l’API hôte est nécessaire au partage des données.
- Les accès sont contrôlés par session et par rôle.
- Une commande possède un ticket unique, un client et une ou plusieurs lignes d’articles.
- Le solde d’une commande est égal à son total moins les paiements enregistrés; le paiement ne peut pas dépasser le solde.
- La notification « commande prête » est déclenchée seulement lorsque tous les articles du ticket sont prêts.
- Les opérations, paiements, changements d’état et créations de tickets doivent être retraçables dans l’historique.
- Une variante Access devra conserver la même API métier, utiliser le fichier Access sur le poste hôte et éviter tout accès direct des postes clients au fichier partagé.

## 6. Éléments hors périmètre actuel

Le portail web client (inscription/connexion client, historique à distance et téléchargement du reçu), l’envoi SMS, la synchronisation hors réseau et l’analytique prédictive ne font pas partie du desktop LAN décrit ici. Ils pourront être réalisés dans une phase ultérieure.

## 7. Diagrammes UML 2

Les sources PlantUML détaillées et modifiables sont jointes dans les fichiers `UML-Cas-Utilisation.puml` et `UML-Diagramme-de-Classes.puml` du même dossier.

### 7.1 Cas d’utilisation

Acteurs principaux : administrateur et employé. La spécialisation indique les droits communs; les cas comptables et de gestion du personnel restent réservés à l’administrateur. Le client du portail est indiqué en évolution future.

```mermaid
flowchart LR
  Personnel[Personnel]
  Employe[Employé]
  Admin[Administrateur]
  Client[Client - portail futur]
  Employe --> Personnel
  Admin --> Personnel
  subgraph Desktop[Pressing Pro - Desktop LAN]
    Auth([S'authentifier])
    Clients([Gérer les clients])
    Depot([Créer un dépôt])
    Traitements([Choisir les traitements])
    Ticket([Générer le ticket unique])
    Recherche([Rechercher commande ou vêtement par photo])
    Statut([Mettre à jour le statut])
    Paiement([Enregistrer un paiement])
    Alerte([Notifier lorsque la commande est prête])
    Assistant([Consulter l'assistant local])
    Comptabilite([Caisse et statistiques])
    Employes([Gérer les employés])
    Backup([Sauvegarder les données])
  end
  Personnel --> Auth
  Employe --> Clients
  Employe --> Depot
  Employe --> Recherche
  Employe --> Statut
  Employe --> Paiement
  Employe --> Alerte
  Employe --> Assistant
  Admin --> Comptabilite
  Admin --> Employes
  Admin --> Backup
  Depot -. "include" .-> Traitements
  Depot -. "include" .-> Ticket
  Client --> Portal([Historique, solde et reçu - futur])
```

### 7.2 Classes métier

Le diagramme décrit les relations entre clients, tickets, articles, opérations de pressing, paiements, utilisateurs, historique et paramètres. Les soldes, totaux et indicateurs sont dérivés des lignes de commande et des paiements plutôt que maintenus comme valeurs indépendantes.

```mermaid
classDiagram
  class Client {
    +UUID id
    +String nom
    +String prenom
    +String telephone
    +String whatsapp
    +String email
  }
  class Ticket {
    +UUID id
    +String reference unique
    +DateTime dateDepot
    +Boolean lavageExpress
    +Decimal supplementExpress
    +Decimal calculerTotal()
    +Decimal calculerSolde()
    +Boolean estEntierementPret()
  }
  class ArticleTicket {
    +UUID id
    +String categorie
    +Integer quantite
    +Decimal prixUnitaire
    +Date dateRetraitPrevue
    +StatutArticle statut
    +String photoHash
  }
  class OperationPressing {
    +UUID id
    +TypeOperation nom
  }
  class Paiement {
    +UUID id
    +Decimal montant
    +ModePaiement mode
    +DateTime datePaiement
  }
  class Utilisateur {
    +UUID id
    +String nomComplet
    +String email
    +RoleUtilisateur role
    +Boolean actif
  }
  class EntreeHistorique {
    +Long id
    +String typeOperation
    +DateTime dateHeure
  }
  class CategorieTarifaire {
    +UUID id
    +String nom
    +Decimal prix
  }
  class ParametresPressing {
    +String nomEntreprise
    +String devise
    +Decimal supplementExpress
  }
  Client "1" --> "0..*" Ticket : passe
  Utilisateur "1" --> "0..*" Ticket : enregistre
  Ticket "1" *-- "1..*" ArticleTicket : contient
  ArticleTicket "0..*" -- "0..*" OperationPressing : reçoit
  Ticket "1" *-- "0..*" Paiement : comporte
  Utilisateur "1" --> "0..*" Paiement : encaisse
  Utilisateur "1" --> "0..*" EntreeHistorique : effectue
  Ticket "0..1" --> "0..*" EntreeHistorique : concerne
  ArticleTicket "0..1" --> "0..*" EntreeHistorique : concerne
  CategorieTarifaire ..> ArticleTicket : tarif suggéré
```

## 8. Critères de réception

1. Un employé peut créer ou retrouver un client et enregistrer un dépôt avec plusieurs articles, quantités, traitements et dates.
2. Chaque ticket reçoit une référence unique; les articles identiques sont regroupés sans fusionner ceux qui ont des traitements différents.
3. Le statut et le paiement d’une commande sont visibles depuis le suivi; les soldes sont exacts et un paiement excessif est refusé.
4. La recherche photo retourne les articles correspondants avec leur ticket et leur état.
5. Les notifications ne sont proposées qu’une fois la commande entièrement prête et incluent le solde à payer.
6. Le ticket PDF/Word contient la référence, le QR code, les lignes, les dates et le récapitulatif financier.
7. Un employé ne peut pas accéder aux fonctions réservées à l’administrateur.
8. L’API crée et restaure une sauvegarde exploitable; le poste hôte sert les autres postes du réseau.
9. Une éventuelle variante Access reprend les mêmes critères métier et fait l’objet d’une migration vérifiée sans suppression de la base source.
