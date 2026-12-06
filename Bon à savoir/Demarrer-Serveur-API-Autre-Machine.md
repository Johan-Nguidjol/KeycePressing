# Installer et démarrer le serveur API sur une autre machine

Ce guide s’applique lorsque **un autre ordinateur** joue le rôle de **machine serveur** (base MariaDB + API `Pressing.Lan.Api`).

---

## 1. Prérequis sur la machine serveur

1. **Runtime / SDK .NET 10** (`.NET 10 SDK` pour compiler, ou `ASP.NET Core Runtime 10` si vous copiez les fichiers compilés).
2. **MariaDB / MySQL** installé et démarré (par exemple via **XAMPP** → cliquer sur **Start** devant **MySQL**, port `3306`).

---

## 2. Créer la base de données `pressing_lan`

1. Ouvrez le fichier [`creation-bd-pressing_lan.sql`](creation-bd-pressing_lan.sql) situé dans ce même dossier **`Bon à savoir`**.
2. Remplacez **`CHANGE_THIS_PASSWORD`** (aux lignes 12 et 13) par un mot de passe solide choisi pour l’utilisateur `pressing_app`.
3. Exécutez le script dans MariaDB :

### Option A — Via phpMyAdmin (XAMPP)
1. Cliquez sur **Admin** devant **MySQL** dans XAMPP (ou ouvrez `http://localhost/phpmyadmin`).
2. Allez dans l’onglet **SQL** (ou **Importer**), collez/importez `creation-bd-pressing_lan.sql` puis cliquez sur **Exécuter**.

### Option B — En ligne de commande (PowerShell)
```powershell
C:\xampp\mysql\bin\mysql.exe -u root < "Bon à savoir\creation-bd-pressing_lan.sql"
```
*(Ajoutez `-p` après `-u root` si votre compte `root` MariaDB a un mot de passe.)*

---

## 3. Compiler et configurer le mot de passe sur la machine serveur

Placez-vous dans PowerShell à la racine du projet :

```powershell
# 1. Compiler l'API en Release
dotnet build Pressing.Lan.Api\Pressing.Lan.Api.csproj -c Release
```

Ensuite, enregistrez le mot de passe de `pressing_app` de façon chiffrée (DPAPI Windows, lié au compte Windows de cette machine) pour pouvoir utiliser `Start-PressingApi.ps1` :

```powershell
New-Item -ItemType Directory -Force "Pressing.Lan.Api\local" | Out-Null
$pwdSecure = Read-Host "Mot de passe de pressing_app" -AsSecureString
$pwdSecure | ConvertFrom-SecureString | Set-Content "Pressing.Lan.Api\local\pressing-db-password.secure" -Encoding UTF8
```

---

## 4. Commandes pour démarrer l’API serveur

### Méthode 1 — Script officiel (recommandé en production)
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Pressing.Lan.Api\Start-PressingApi.ps1"
```

### Méthode 2 — Lancement direct avec variable d’environnement (développement / test rapide)
```powershell
$env:ConnectionStrings__PressingDatabase = "Server=127.0.0.1;Port=3306;Database=pressing_lan;User ID=pressing_app;Password=VOTRE_MOT_DE_PASSE;SslMode=None"
dotnet run --project .\Pressing.Lan.Api\Pressing.Lan.Api.csproj -c Release
```

### Méthode 3 — Lancement direct de la DLL compilée (sans code source, après `dotnet publish`)
```powershell
$env:ConnectionStrings__PressingDatabase = "Server=127.0.0.1;Port=3306;Database=pressing_lan;User ID=pressing_app;Password=VOTRE_MOT_DE_PASSE;SslMode=None"
dotnet .\Pressing.Lan.Api.dll
```

L’API écoute par défaut sur :
- **HTTP** : `http://0.0.0.0:5071`
- **HTTPS (LAN)** : `https://0.0.0.0:5443`

---

## 5. Vérifier le serveur et activer la licence

1. Testez dans PowerShell sur la machine serveur :
   ```powershell
   Invoke-RestMethod -Uri "http://127.0.0.1:5071/api/health"
   ```
   Résultat attendu : `status : ok` et `database : connected`.

2. Ouvrez le pare-feu Windows pour autoriser les autres PC du réseau local (PowerShell **en Administrateur**) :
   ```powershell
   New-NetFirewallRule -DisplayName "Keyce Pressing API HTTP 5071" -Direction Inbound -Protocol TCP -LocalPort 5071 -Action Allow -Profile Private
   New-NetFirewallRule -DisplayName "Keyce Pressing API HTTPS 5443" -Direction Inbound -Protocol TCP -LocalPort 5443 -Action Allow -Profile Private
   ```
   *(N’ouvrez jamais le port `3306` de MariaDB vers les autres PC.)*

3. Lancez l’application Desktop sur le serveur, cliquez sur **`🔑 Licence`**, récupérez l’**ID Machine** (`KP-...`), générez une clé avec votre outil éditeur **`Pressing.LicenseGenerator.exe`**, puis activez-la.
