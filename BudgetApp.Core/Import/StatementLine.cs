using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Import;

/// <summary>
/// Une ligne lue dans un relevé bancaire : date, libellé, montant signé du point de vue du compte (négatif = sortie d'argent, positif = entrée)
/// et numéro de ligne dans le fichier (pour les messages).
/// </summary>
public sealed record StatementLine(int LineNumber, DateOnly Date, string Description, Money Amount);

/// <summary>Une ligne du fichier qui n'a pas pu être lue, avec la raison en français.</summary>
public sealed record StatementError(int LineNumber, string Message);

/// <summary>Résultat de la lecture d'un relevé : les lignes lues et les lignes refusées (aucune n'est ignorée en silence).</summary>
public sealed record StatementReadResult(IReadOnlyList<StatementLine> Lines, IReadOnlyList<StatementError> Errors);
