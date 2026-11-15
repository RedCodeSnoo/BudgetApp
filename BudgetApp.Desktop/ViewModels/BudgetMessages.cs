using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Budgets;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Textes en français de la page Budgets. Les règles sont dans <c>Core</c> et le dépôt ; ici, seulement le texte.</summary>
internal static class BudgetMessages
{
    public const string AmountNegative = "Un budget est positif ou nul.";

    public static string For(BudgetSaveStatus status) => status switch
    {
        BudgetSaveStatus.CategoryMissing => "Cette catégorie n'existe plus. La liste a été actualisée.",
        BudgetSaveStatus.NotExpenseCategory => "Seules les catégories de dépense ont un budget.",
        BudgetSaveStatus.CategoryInactive => "Cette catégorie est inactive : réactivez-la pour lui donner un budget.",
        _ => "Le budget n'a pas pu être enregistré.",
    };

    public static string ChangeConfirmation(Money oldAmount, Money newAmount, Money spent) =>
        $"Le budget passe de {MoneyFormatter.Format(oldAmount)} à {MoneyFormatter.Format(newAmount)} dès la période en cours, qui compte déjà "
        + $"{MoneyFormatter.Format(spent)} de dépenses : le reste passe de {MoneyFormatter.Format(BudgetRules.Evaluate(oldAmount, spent).Remaining)} "
        + $"à {MoneyFormatter.Format(BudgetRules.Evaluate(newAmount, spent).Remaining)}. Les dépenses ne sont pas modifiées et les périodes passées gardent leur budget.";

    public static string RemoveConfirmation(string categoryName, string kindText) =>
        $"Le budget {kindText} de « {categoryName} » ne s'appliquera plus à partir de la période en cours. Les périodes passées gardent leur budget dans l'historique.";
}
