# Keyce Pressing

Application complète de gestion de pressing en réseau local (LAN) construite avec **.NET 10 / WPF**, **ASP.NET Core Minimal API** et **MariaDB / XAMPP**.

## Structure de la solution (`Pressing.Lan.slnx`)

- `Pressing.Lan.Api` : API HTTP (`:5071`) et HTTPS LAN (`:5443`), portail web client & commandes de ramassage (`wwwroot/`), Agent IA OpenRouter, sauvegardes automatiques MariaDB, notifications SMTP iCloud et vérification des licences.
- `Pressing.Lan.Desktop` : Application Windows WPF pour le personnel (dépôts, reçus PDF/Word, suivi avec photos, paiements, caisse, fidélité/avoirs, ramassages web, statistiques, Agent IA avec historique).
- `Pressing.LicenseGenerator` : Outil éditeur pour générer et signer des clés de licence ECDSA P-256 (`KP1-...` / `.lic`).
- `Pressing.Lan.Tests` : Tests unitaires xUnit.

## Récupérer le projet

```
git clone https://github.com/Johan-Nguidjol/KeycePressing.git
cd KeycePressing
```
## Prérequis

- Windows (nécessaire pour l'application WPF)
- SDK .NET 10
- MariaDB (par exemple via XAMPP)

## Démarrage rapide

1. Démarrer **MariaDB** (ex. XAMPP).
2. Lancer [Demarrer-PressingPro.bat](Demarrer-PressingPro.bat) (démarre l'API locale puis l'application Desktop).
3. Consulter [DEPLOYMENT.md](DEPLOYMENT.md) pour la configuration réseau/HTTPS et [CODE_EXPLIQUE.md](CODE_EXPLIQUE.md) pour la documentation technique.

## Lancer les tests

Depuis la racine du projet :

```
dotnet test Pressing.Lan.Tests
```