using BudgetApp.Core.Operations;

namespace BudgetApp.Infrastructure.Operations;

public enum OperationSaveStatus
{
    /// <summary>L'opération est enregistrée.</summary>
    Saved,

    /// <summary>La saisie est refusée par les règles de <c>Core</c> (voir <see cref="OperationSaveResult.Errors"/>) ; rien n'est écrit.</summary>
    Invalid,

    /// <summary>L'opération à modifier n'existe pas.</summary>
    NotFound,

    /// <summary>L'opération concerne un compte archivé : elle ne peut être ni modifiée ni supprimée tant qu'il est archivé (§7.4) ; rien n'est écrit.</summary>
    AccountArchived,

    /// <summary>Le changement de type est refusé (vers ou depuis un virement ou un ajustement, point 34 du §28) ; rien n'est écrit.</summary>
    TypeChangeRefused,

    /// <summary>
    /// Le virement a perdu l'un de ses deux comptes (suppression d'un compte) : <c>UpdateOperation</c> le refuse, car ses comptes ne peuvent pas changer.
    /// Sa date, son montant, sa description et sa note se modifient avec <c>UpdateKeptTransfer</c> (décision de la version 2.10).
    /// </summary>
    CounterpartAccountDeleted,

    /// <summary>Un solde ou l'écart d'un ajustement dépasse la capacité de l'entier 64 bits : rien n'est écrit.</summary>
    BalanceOverflow,

    /// <summary>L'opération n'est pas un virement conservé (un compte supprimé) : <c>UpdateKeptTransfer</c> ne s'applique pas ; rien n'est écrit.</summary>
    NotAKeptTransfer,

    /// <summary>L'enveloppe choisie n'existe plus (phase 12) : rien n'est écrit.</summary>
    EnvelopeMissing,

    /// <summary>Les sous-opérations sont refusées (voir <see cref="OperationSaveResult.SplitErrors"/>) : rien n'est écrit.</summary>
    SplitInvalid,
}

/// <summary>
/// Choix d'enveloppe à enregistrer avec une opération (§7.5) : <see cref="EnvelopeId"/> <c>null</c> retire l'affectation. Passer <c>null</c> à la
/// place d'un <see cref="EnvelopeChoice"/> laisse l'affectation existante telle quelle. Seule une dépense peut être affectée (décision D12.4) :
/// une opération d'un autre type perd toujours son affectation.
/// </summary>
public sealed record EnvelopeChoice(long? EnvelopeId);

/// <summary>Résultat de la création ou de la modification d'une opération.</summary>
/// <param name="Status">Issue de l'opération.</param>
/// <param name="Operation">L'opération enregistrée (textes normalisés) si l'opération a réussi, sinon <c>null</c>.</param>
/// <param name="Errors">Les erreurs de saisie si <paramref name="Status"/> vaut <see cref="OperationSaveStatus.Invalid"/> ; sinon vide.</param>
public sealed record OperationSaveResult(
    OperationSaveStatus Status,
    Operation? Operation,
    IReadOnlyList<OperationError> Errors)
{
    public bool IsSaved => Status == OperationSaveStatus.Saved;

    /// <summary>Les refus des sous-opérations quand <see cref="Status"/> vaut <see cref="OperationSaveStatus.SplitInvalid"/> ; sinon vide.</summary>
    public IReadOnlyList<SplitError> SplitErrors { get; init; } = [];

    internal static OperationSaveResult Saved(Operation operation) => new(OperationSaveStatus.Saved, operation, []);

    internal static OperationSaveResult Failed(OperationSaveStatus status) => new(status, null, []);

    internal static OperationSaveResult Invalid(IReadOnlyList<OperationError> errors) => new(OperationSaveStatus.Invalid, null, errors);
}

/// <summary>Issue du calcul d'un ajustement avant son enregistrement.</summary>
public enum AdjustmentPreviewStatus
{
    /// <summary>Le calcul est fait (voir <see cref="AdjustmentPreview.Plan"/>).</summary>
    Ready,

    /// <summary>Le compte n'existe pas.</summary>
    AccountMissing,

    /// <summary>L'ajustement modifié n'existe pas ou n'est pas un ajustement.</summary>
    NotFound,

    /// <summary>Un solde ou l'écart dépasse la capacité de l'entier 64 bits.</summary>
    Overflow,
}

/// <summary>Ce qu'un ajustement ferait au compte, calculé sans rien écrire (aperçu et confirmation de solde négatif).</summary>
public sealed record AdjustmentPreview(AdjustmentPreviewStatus Status, AdjustmentPlan? Plan);

public enum OperationDeleteStatus
{
    /// <summary>L'opération est supprimée.</summary>
    Deleted,

    /// <summary>L'opération n'existe pas.</summary>
    NotFound,

    /// <summary>L'opération concerne un compte archivé : elle ne peut pas être supprimée tant qu'il est archivé (§7.4) ; rien n'est supprimé.</summary>
    AccountArchived,
}

/// <summary>Résultat de la suppression d'une opération.</summary>
public sealed record OperationDeleteResult(OperationDeleteStatus Status)
{
    public bool IsDeleted => Status == OperationDeleteStatus.Deleted;
}
