namespace BudgetApp.Core.Monetary;

/// <summary>
/// Résultat de l'analyse d'un texte saisi : soit un montant, soit une erreur typée. Immuable.
/// Seul <see cref="MoneyParser"/> crée des résultats, ce qui exclut toute valeur « par défaut » qui pourrait passer pour un succès.
/// </summary>
public sealed class MoneyParseResult
{
    private readonly Money _value;
    private readonly MoneyParseError? _error;

    private MoneyParseResult(Money value, MoneyParseError? error)
    {
        _value = value;
        _error = error;
    }

    /// <summary>Vrai si le texte a été converti en montant.</summary>
    public bool IsSuccess => _error is null;

    /// <summary>
    /// Montant obtenu. Lève une <see cref="InvalidOperationException"/> si l'analyse a échoué :
    /// c'est un mauvais usage du code (il fallait tester <see cref="IsSuccess"/>), pas une erreur de saisie.
    /// </summary>
    public Money Value => _error is null
        ? _value
        : throw new InvalidOperationException("L'analyse a échoué : aucun montant n'est disponible. Vérifier IsSuccess avant de lire Value.");

    /// <summary>Raison de l'échec, ou <c>null</c> si l'analyse a réussi.</summary>
    public MoneyParseError? Error => _error;

    internal static MoneyParseResult Success(Money value) => new(value, null);

    internal static MoneyParseResult Failure(MoneyParseError error) => new(default, error);
}
