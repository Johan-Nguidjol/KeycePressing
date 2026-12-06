# Comment connecter les autres PC de votre réseau à votre application

Dans votre cas, **votre PC actuel est la machine serveur** : il héberge déjà la base MariaDB (XAMPP), la licence activée et l’API `Pressing.Lan.Api`.

Les autres PC (et téléphones/tablettes) du même réseau local **n’ont besoin ni de XAMPP, ni de MariaDB, ni d’entrer une nouvelle clé de licence**.

---

## Étape 1 — Vérifier que votre PC serveur est prêt et allumé

1. Démarrez **MySQL** dans **XAMPP Control Panel** (ou vérifiez qu’il est déjà vert).
2. Démarrez votre application avec **`Demarrer-PressingPro.bat`** à la racine du projet (ce script démarre automatiquement `Pressing.Lan.Api` puis ouvre l’application Desktop sur votre PC).
   - *Astuce* : vous pouvez aussi démarrer uniquement l’API serveur avec :
     ```powershell
     powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Pressing.Lan.Api\Start-PressingApi.ps1"
     ```

---

## Étape 2 — Trouver l’adresse IP locale de votre PC

Ouvrez PowerShell ou Invite de commandes (`cmd`) sur **votre PC serveur** et tapez :

```powershell
ipconfig
```

Repérez la ligne **Adresse IPv4** de votre carte active (**Wi-Fi** ou **Ethernet**), par exemple :
`192.168.1.25` *(c’est cette adresse que les autres PC vont utiliser).*

*(Conseil pratique : dans les réglages de votre routeur/box Wi-Fi, attribuez une **IP fixe / bail DHCP statique** à votre PC serveur pour éviter que son adresse `192.168.x.x` change après un redémarrage.)*

---

## Étape 3 — Autoriser les connexions dans le Pare-feu Windows de votre PC

Sur **votre PC serveur** uniquement :
1. Vérifiez que votre réseau Wi-Fi/Ethernet Windows est en mode **Réseau privé** (Paramètres Windows → Réseau et Internet → Propriétés de la connexion → **Privé**).
2. Ouvrez **PowerShell en tant qu’Administrateur** et exécutez une seule fois :

```powershell
New-NetFirewallRule -DisplayName "Keyce Pressing API HTTP 5071" -Direction Inbound -Protocol TCP -LocalPort 5071 -Action Allow -Profile Private
New-NetFirewallRule -DisplayName "Keyce Pressing API HTTPS 5443" -Direction Inbound -Protocol TCP -LocalPort 5443 -Action Allow -Profile Private
```

> ⚠️ **Important sécurité** : n’ouvrez **pas** le port `3306` (MariaDB) dans le pare-feu. Les autres PC passent exclusivement par votre API (`5071` / `5443`).

---

## Étape 4 — Installer et connecter les autres PC du réseau

Sur **chaque autre PC** connecté au même Wi-Fi ou câble réseau :

1. Installez l’application avec **`KeycePressing-Setup.exe`** (ou copiez le fichier `Pressing.Lan.Desktop\dist-admin-email-settings\Pressing.Lan.Desktop.exe`).
2. Lancez **Keyce Pressing**.
3. Sur l’écran de connexion, cliquez en bas sur **`Configuration du serveur réseau`**.
4. Dans le champ **Adresse du serveur**, saisissez l’adresse de **votre PC serveur** (en remplaçant `192.168.1.25` par l’IP trouvée à l’étape 2) :
   - **En HTTP (le plus simple sur réseau privé)** : `http://192.168.1.25:5071`
   - **En HTTPS chiffré** : `https://192.168.1.25:5443`
5. Cliquez sur **`Enregistrer`**.
6. Vérifiez que le message passe à **`Serveur joignable`** et que le bandeau licence devient vert (`✓ Licence Pro ...`).
7. L’employé peut alors se connecter avec son compte (ou cliquer sur **Créer un compte employé** si les inscriptions publiques sont ouvertes, sinon l’administrateur crée son compte depuis **Employés**).

---

## Test rapide depuis un autre PC (facultatif)

Sur un autre PC (ou téléphone), ouvrez le navigateur et allez sur :
`http://IP_DE_VOTRE_PC:5071/api/health`

- Si vous voyez `{"status":"ok","database":"connected"}`, le réseau et le pare-feu sont 100 % opérationnels.
- Le **portail client Web** (suivi de commande & demande de ramassage) est également accessible à l’adresse `http://IP_DE_VOTRE_PC:5071`.
