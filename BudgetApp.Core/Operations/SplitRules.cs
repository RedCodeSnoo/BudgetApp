using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Operations;

/// <summary>Une sous-opération (§10) : nom, montant strictement positif, catégorie ; elle a la date et le compte de l'opération parente.</summary>
public sealed record SplitPart(string Name, long? CategoryId, Money Amount);

/// <summary>Une ligne de montant détaillé rattachée à une catégorie (part d'une sous-opération, ou reste non détaillé).</summary>
public sealed record SplitLine(long? CategoryId, Money Amount);

/// <summary>Raisons de refus d'une liste de sous-opérations.</summary>
public enum SplitError
{
    /// <summary>Seules les dépenses et les revenus peuvent avoir des sous-opérations (décision D13.1).</summary>
    NotAllowedForType,
    NameEmpty,
    NameInvalid,
    NameTooLong,
    AmountNotPositive,
    CategoryMissing,
    CategoryKindMismatch,

    /// <summary>La somme des sous-opérations dépasse le montant de l'opération parente (décision D13.3, point 2 du §28).</summary>
    TotalExceedsParent,
}

/// <summary>
/// Règles des sous-opérations (§10, points 1 et 2 du §28 tranchés) :
/// une dépense ou un revenu peut être détaillé en parts ; chaque part a un nom (100 caractères visibles au plus), un montant strictement positif
/// et une catégorie du même type que l'opération ; la somme des parts ne peut pas dépasser le montant parent ; le reste non détaillé
/// (montant parent − somme des parts) reste dans la catégorie de l'opération parente (ou « sans catégorie »). Le montant parent n'est jamais
/// compté en plus de ses parts : les lignes produites totalisent exactement le montant parent.
/// </summary>
public static class SplitRules
{
    public const int NameMaxLength = OperationLimits.DescriptionMaxLength;

    /// <summary>Valide une liste de parts pour une opération ; une liste vide est toujours valide (aucun détail).</summary>
    public static IReadOnlyList<SplitError> Validate(
        OperationType type,
        Money parentAmount,
        IEnumerable<SplitPart> parts,
        IReadOnlyDictionary<long, CategoryKind> categories)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(categories);

        var list = parts.ToList();
        var errors = new List<SplitError>();
        if (list.Count == 0)
            return errors;

        if (type is not (OperationType.Expense or OperationType.Income))
        {
            errors.Add(SplitError.NotAllowedForType);
            return errors;
        }

        var expectedKind = type == OperationType.Expense ? CategoryKind.Expense : CategoryKind.Income;
        Int128 total = 0;
        foreach (var part in list)
        {
            var name = NameRules.Validate(part.Name, NameMaxLength);
            switch (name.Error)
            {
                case NameError.Empty:
                    AddOnce(errors, SplitError.NameEmpty);
                    break;
                case NameError.TooLong:
                    AddOnce(errors, SplitError.NameTooLong);
                    break;
                case NameError.InvalidText:
                case NameError.ControlCharacter:
                    AddOnce(errors, SplitError.NameInvalid);
                    break;
            }

            if (part.Amount.Sign <= 0)
                AddOnce(errors, SplitError.AmountNotPositive);
            else
                total += part.Amount.Cents;

            if (part.CategoryId is not { } categoryId || !categories.TryGetValue(categoryId, out var kind))
                AddOnce(errors, SplitError.CategoryMissing);
            else if (kind != expectedKind)
                AddOnce(errors, SplitError.CategoryKindMismatch);
        }

        if (total > parentAmount.Cents)
            errors.Add(SplitError.TotalExceedsParent);

        return errors;
    }

    /// <summary>Le nom normalisé d'une part (espaces extérieurs retirés, forme NFC).</summary>
    public static string NormalizeName(string name) => NameRules.Validate(name, NameMaxLength).Name;

    /// <summary>
    /// Lignes par catégorie d'une opération détaillée : une ligne par part, plus le reste non détaillé dans la catégorie de l'opération s'il est
    /// positif. La somme des lignes vaut exactement le montant de l'opération (les parts sont supposées validées).
    /// </summary>
    public static IReadOnlyList<SplitLine> Lines(Operation operation, IEnumerable<SplitPart> parts)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(parts);

        var lines = new List<SplitLine>();
        Int128 total = 0;
        foreach (var part in parts)
        {
            lines.Add(new SplitLine(part.CategoryId, part.Amount));
            total += part.Amount.Cents;
        }

        var remainder = operation.Amount.Cents - total;
        if (remainder > 0)
            lines.Add(new SplitLine(operation.CategoryId, Money.FromCents((long)remainder)));

        return lines;
    }

    private static void AddOnce(List<SplitError> errors, SplitError error)
    {
        if (!errors.Contains(error))
            errors.Add(error);
    }
}
