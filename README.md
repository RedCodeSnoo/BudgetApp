# BudgetApp

<img src="BudgetApp.Desktop/Assets/budgetapp.png" alt="Logo de BudgetApp" width="96" />

**BudgetApp** est une application de gestion de budget personnel pour Windows, en français et en euros. Elle fonctionne entièrement sur votre
ordinateur : pas de compte en ligne, pas d'abonnement, pas de publicité, et vos données ne quittent jamais votre PC.

## ⬇️ Installer la dernière version

👉 **[Télécharger BudgetApp (dernière version)](https://github.com/RedCodeSnoo/BudgetApp/releases/latest)**

1. Sur la page de la dernière version, téléchargez **`BudgetApp.exe`**.
2. Lancez-le : rien d'autre à installer (pas besoin de .NET).
3. Windows peut afficher un avertissement « Windows a protégé votre ordinateur », car l'application n'est pas signée : cliquez sur
   **Informations complémentaires**, puis **Exécuter quand même**.

Toutes les versions et leurs nouveautés sont sur la page [Releases](https://github.com/RedCodeSnoo/BudgetApp/releases).

## 🔄 Mises à jour

BudgetApp vérifie au démarrage s'il existe une nouvelle version. Si c'est le cas, un bandeau l'annonce : dans **Paramètres → Mises à jour**,
**Installer maintenant** télécharge la nouvelle version, vérifie qu'elle est intacte, puis relance l'application à jour. Vos données sont
conservées. C'est la seule connexion à Internet de l'application, et aucune de vos données n'est envoyée.

## ✨ Ce que fait BudgetApp

- **Comptes** : compte courant, livrets, espèces… avec le solde de chacun et votre patrimoine total.
- **Opérations** : dépenses, revenus et virements entre vos comptes, classés par catégorie, avec recherche et filtres. Une dépense peut être
  découpée en plusieurs catégories.
- **Import de relevés bancaires** (CSV, OFX, QIF) : les opérations de votre banque sont ajoutées en quelques clics, sans doublons.
- **Opérations récurrentes** : loyer, salaire, abonnements… créées automatiquement à leur date, avec le coût total de vos abonnements.
- **Calendrier** : jour par jour, ce qui est sorti, entré et viré, et le solde en fin de journée.
- **Budgets** par semaine ou par mois et par catégorie, avec report possible du reste sur le mois suivant.
- **Économies budgétaires** : ce que vous avez réellement économisé par rapport à vos budgets, et l'évolution de chaque catégorie.
- **Épargne et projets** : mettez de l'argent de côté sur un livret pour un projet (vacances, voiture…), suivez votre objectif et le montant à
  mettre de côté chaque mois.
- **Prévisions et cash flow** : votre solde dans les mois à venir, d'après vos opérations prévues, récurrentes et vos habitudes.
- **Statistiques** : où va votre argent, d'où il vient, et son évolution.
- **Sauvegarde et restauration** de toutes vos données dans un seul fichier, **export** CSV et JSON.
- Thème clair ou sombre.

## 🔒 Vos données

- Elles sont enregistrées sur votre ordinateur, dans `%LOCALAPPDATA%\BudgetApp`.
- Une copie de sécurité est faite automatiquement avant chaque mise à jour de la base.
- Désinstaller ou mettre à jour l'application ne les supprime jamais.

## 🛠️ Pour les développeurs

Application C# / .NET 10, interface Avalonia, base SQLite.

```powershell
dotnet build BudgetApp.sln
dotnet test BudgetApp.sln
dotnet run --project BudgetApp.Desktop
```

`scripts\publish.ps1` produit `BudgetApp.exe` (un seul fichier autonome) ; `scripts\release.ps1` publie une nouvelle version sur GitHub.
Les composants tiers et leurs licences sont listés dans [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt).
