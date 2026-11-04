using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Une opération enregistrée. Ses champs sont supposés déjà validés (voir <see cref="OperationValidator"/>).
/// Un virement est une seule opération qui relie deux comptes ; si l'un des deux est supprimé, son identifiant devient vide
/// et <see cref="DeletedMark"/> l'indique explicitement.
/// </summary>
/// <param name="Id">Identifiant numérique 64 bits, généré automatiquement, jamais affiché.</param>
/// <param name="Type">Dépense, revenu, virement ou ajustement.</param>
/// <param name="Date">Date de l'opération (date calendaire locale, sans heure). Une date future rend l'opération prévue (§6.3).</param>
/// <param name="Description">Description normalisée, obligatoire (voir <see cref="OperationLimits"/>).</param>
/// <param name="Amount">Dépense, revenu et virement : strictement positif. Ajustement : signé et non nul (l'écart calculé).</param>
/// <param name="AccountId">Compte concerné ; pour un virement, le compte source. Vide pour un virement dont le compte source a été supprimé.</param>
/// <param name="DestinationAccountId">Compte destinataire d'un virement. Vide pour tout autre type, et pour un virement dont le destinataire a été supprimé.</param>
/// <param name="DeletedMark">Mention « compte supprimé » d'un virement.</param>
/// <param name="CategoryId">Catégorie facultative, seulement pour une dépense ou un revenu.</param>
/// <param name="Note">Note facultative.</param>
/// <param name="ObservedBalance">Solde constaté d'origine d'un ajustement, conservé à titre d'information ; vide pour les autres types.</param>
/// <param name="Reason">Motif facultatif d'un ajustement.</param>
/// <param name="CreatedOn">Date de création, fournie par l'appelant : <c>Core</c> ne lit aucune horloge.</param>
/// <param name="ModifiedOn">Date de dernière modification, fournie par l'appelant.</param>
public sealed record Operation(
    long Id,
    OperationType Type,
    DateOnly Date,
    string Description,
    Money Amount,
    long? AccountId,
    long? DestinationAccountId,
    DeletedAccountMark DeletedMark,
    long? CategoryId,
    string? Note,
    Money? ObservedBalance,
    string? Reason,
    DateOnly CreatedOn,
    DateOnly ModifiedOn);
