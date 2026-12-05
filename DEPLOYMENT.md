# 🚀 Guide de déploiement — Keyce Pressing (LAN)

> Ce guide explique comment installer et lancer l'application sur un réseau local (LAN).  
> L'architecture est **client-serveur** : un seul PC fait tourner l'API + la base de données, les autres PC se connectent via le réseau.

---

## 🏗️ Architecture de l'application

```
┌─────────────────────────────┐        réseau local Wi-Fi / câble
│     PC SERVEUR              │◄──────────────────────────────────┐
│                             │                                   │
│  ┌─────────────────────┐   │                        ┌──────────┴──────────┐
│  │  Pressing.Lan.Api   │   │                        │  PC CLIENT 1, 2…   │
│  │  (ASP.NET Core)     │   │                        │                     │
│  │  port 5071          │   │                        │  Pressing.Lan.      │
│  └────────┬────────────┘   │                        │  Desktop.exe        │
│           │                │                        └─────────────────────┘
│  ┌────────▼────────────┐   │
│  │  MariaDB (XAMPP)    │   │
│  │  port 3306          │   │
│  └─────────────────────┘   │
└─────────────────────────────┘
```

---

## ⚙️ 1. Préparer le PC SERVEUR

### Prérequis
| Logiciel | Version | Téléchargement |
|---|---|---|
| **XAMPP** (MariaDB) | 8.x | [apachefriends.org](https://www.apachefriends.org) |
| **.NET Runtime** | 10.0 | [dotnet.microsoft.com](https://dotnet.microsoft.com/download) |

### Étape 1 — Démarrer MariaDB
1. Lance **XAMPP Control Panel**
2. Clique **Start** à côté de **MySQL**
3. Vérifie que le port **3306** est affiché ✅

### Étape 2 — Créer la base de données
Ouvre **phpMyAdmin** (`http://localhost/phpmyadmin`) et exécute les scripts SQL dans l'ordre :

```
Pressing.Lan.Api/Database/
  ├── 001_create_database.sql
  ├── 002_installation_state.sql
  ├── 003_clients.sql
  ├── 004_tickets.sql
  ├── 005_employees.sql
  ├── 006_settings.sql
  ├── 007_...sql
  └── 008_security_sessions.sql   ← sessions sécurisées
```

> 💡 **Astuce** : dans phpMyAdmin, sélectionne la base `pressing_lan`, clique **Importer** et importe les fichiers un par un.

### Étape 3 — Publier l'API

Ouvre PowerShell dans le dossier du projet et exécute :

```powershell
cd "c:\Users\AZIMUT INFOS\Desktop\C#\AppPressing"
dotnet publish Pressing.Lan.Api -c Release -o C:\PressingServer
```

Cela crée un dossier `C:\PressingServer` prêt à l'emploi.

### Étape 4 — Lancer l'API

```powershell
cd C:\PressingServer
.\Pressing.Lan.Api.exe
```

Tu dois voir dans la console :
```
info: Pressing.Lan.Api listening on http://0.0.0.0:5071
```

> 🔁 **Pour que l'API démarre automatiquement avec Windows** : crée un raccourci de `Pressing.Lan.Api.exe` et place-le dans :
> `C:\Users\TON_NOM\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup`

### Étape 5 — Ouvrir le pare-feu Windows

Dans PowerShell **en administrateur** :

```powershell
New-NetFirewallRule -DisplayName "Keyce Pressing API" `
  -Direction Inbound -Protocol TCP -LocalPort 5071,5443 -Action Allow
```

> 🔒 **HTTPS sur le réseau local (port 5443)** : l'API génère automatiquement un certificat SSL local (`CN=KeycePressingLAN`) et écoute en **HTTP (`5071`)** et **HTTPS (`5443`)**. L'application Desktop accepte ce certificat de manière sécurisée (empreinte mémorisée dès la première connexion) ; depuis un navigateur mobile, tu peux aussi télécharger le certificat public sur `http://<IP_SERVEUR>:5071/api/public/certificate`.

### Étape 6 — Trouver l'adresse IP du serveur

```powershell
ipconfig | Select-String "IPv4"
```

Note l'adresse, par exemple : **`192.168.1.25`**

### Étape 7 — Vérifier que tout fonctionne

Ouvre un navigateur sur le serveur et tape :
```
http://127.0.0.1:5071/api/health
```

Réponse attendue :
```json
{"status":"ok","database":"connected"}
```

---

## 💻 2. Préparer les PC CLIENTS

### Prérequis
Aucune installation requise si tu utilises la version **self-contained** (voir ci-dessous).

### Étape 1 — Publier le Desktop (self-contained)

Sur le PC serveur, exécute :

```powershell
cd "c:\Users\AZIMUT INFOS\Desktop\C#\AppPressing"
dotnet publish Pressing.Lan.Desktop -c Release -r win-x64 --self-contained true -o C:\PressingClient
```

> `--self-contained true` : le .NET Runtime est **inclus dans l'exe**, aucune installation sur les PC clients n'est nécessaire.

### Étape 2 — Distribuer le dossier aux clients

Copie tout le dossier `C:\PressingClient\` sur chaque PC client via :
- Clé USB
- Dossier partagé réseau
- Google Drive / OneDrive

### Étape 3 — Premier lancement sur un PC client

1. Lance `Pressing.Lan.Desktop.exe`
2. Clique sur **"Paramètres du serveur"** (en bas de la fenêtre de connexion)
3. Saisis l'adresse du serveur : `http://192.168.1.25:5071`
4. Clique **Enregistrer**

L'adresse est mémorisée automatiquement pour les prochains lancements.

---

## 🌐 3 bis. Portail Web Client (Commande & Ramassage)

Le serveur `Pressing.Lan.Api` héberge directement une **page web client** accessible depuis n'importe quel navigateur ou smartphone sur le réseau local :

```
http://192.168.1.25:5071/
```

Les clients peuvent :
1. **Commander un ramassage à domicile** (choix des articles, traitements, adresse, créneau souhaité) → génère un code `WEB-...`.
2. **Suivre leur commande en temps réel** (avec leur code `WEB-...` ou `TK-...` et leur téléphone) à travers les 7 étapes jusqu'à la disponibilité en boutique.
3. **Recevoir une alerte automatique** (par e-mail si configuré dans *Paramètres*, ou via WhatsApp depuis l'application Desktop) dès que tous les vêtements sont prêts.

---

## 👤 3. Première utilisation

### Créer le compte administrateur

1. Lance l'application Desktop
2. Clique **"Créer un compte employé"**
3. Remplis le formulaire et crée ton compte
4. Clique ensuite **"⚙ Accès Administrateur"** → **"Se connecter"**
5. L'application te propose de **demander le rôle administrateur** _(disponible une seule fois)_
6. Confirme — tu es maintenant administrateur

> 🔒 Une fois l'admin désigné, le bouton **"Créer un compte employé"** est masqué sur les PC clients. Seul l'administrateur peut créer de nouveaux comptes depuis le menu **Employés**.

---

## 🔐 4. Sécurité

| Fonctionnalité | Description |
|---|---|
| **Sessions persistantes** | Les sessions survivent au redémarrage du serveur (stockées en base) |
| **Blocage brute-force** | 5 tentatives de connexion échouées → blocage 5 minutes par IP |
| **Inscriptions fermées** | Une fois l'admin créé, les inscriptions publiques sont désactivées |
| **Déconnexion réelle** | Le bouton déconnexion révoque la session côté serveur |
| **Reset mot de passe** | L'admin peut réinitialiser le mot de passe d'un employé et révoquer ses sessions actives |
| **Changement de mot de passe** | Chaque utilisateur peut changer son mot de passe depuis les Paramètres |

---

## 🛠️ 5. Dépannage

| Problème | Cause probable | Solution |
|---|---|---|
| `Serveur/base indisponible` | MariaDB pas démarré | Ouvrir XAMPP et démarrer MySQL |
| `Connexion refusée` | Pare-feu bloque le port 5071 | Exécuter la commande `New-NetFirewallRule` en admin |
| `L'adresse IP a changé` | DHCP a réattribué une nouvelle IP au serveur | Régler une IP fixe dans les paramètres réseau du serveur |
| L'API ne démarre pas | Port déjà utilisé | Vérifier avec `netstat -ano \| findstr 5071` |

### Régler une IP fixe sur le serveur (recommandé)

Dans Windows : **Paramètres → Réseau → Modifier les options de l'adaptateur → Propriétés → IPv4** :
- Adresse IP : `192.168.1.10` (ou toute IP de ton réseau)
- Masque : `255.255.255.0`
- Passerelle : `192.168.1.1`

---

## 📂 Structure du projet

```
AppPressing/
├── Pressing.Lan.Api/          ← API ASP.NET Core (serveur)
│   ├── Database/              ← Scripts SQL de création des tables
│   ├── Services/              ← SessionService, DatabaseConnectionFactory
│   ├── Program.cs             ← Tous les endpoints HTTP
│   └── appsettings.json       ← Configuration (connexion DB, URLs)
│
├── Pressing.Lan.Desktop/      ← Application WPF (client)
│   ├── Services/
│   │   └── PressingApiClient.cs  ← Communication avec l'API
│   ├── MainWindow.xaml(.cs)   ← Fenêtre principale
│   ├── LoginWindow.xaml(.cs)  ← Connexion / inscription
│   ├── NewOperationWindow.xaml(.cs) ← Créer un ticket
│   ├── ClientEditWindow.xaml(.cs)   ← Créer/modifier un client
│   └── EmployeesWindow.xaml(.cs)    ← Gérer les employés
│
├── DEPLOYMENT.md              ← Ce fichier
└── CODE_EXPLIQUE.md           ← Explication du code métier
```
