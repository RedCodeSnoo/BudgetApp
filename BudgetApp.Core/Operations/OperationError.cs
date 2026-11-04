namespace BudgetApp.Core.Operations;

/// <summary>Une raison pour laquelle la saisie d'une opération est refusée.</summary>
public enum OperationError
{
    DescriptionInvalidText,
    DescriptionHasControlCharacter,
    DescriptionEmpty,
    DescriptionTooLong,

    NoteInvalidText,
    NoteHasForbiddenCharacter,
    NoteTooLong,

    /// <summary>Le type n'est ni dépense, ni revenu, ni virement, ni ajustement.</summary>
    TypeInvalid,

    /// <summary>Le montant d'une dépense, d'un revenu ou d'un virement n'est pas strictement positif (§28, point 22).</summary>
    AmountNotPositive,

    /// <summary>L'écart d'un ajustement est nul : il n'y a rien à corriger.</summary>
    AdjustmentAmountZero,

    /// <summary>Le compte concerné n'existe pas.</summary>
    AccountMissing,

    /// <summary>Le compte concerné est archivé : aucune nouvelle opération ne peut le concerner (§7.4).</summary>
    AccountArchived,

    /// <summary>Un virement n'a pas de compte destinataire.</summary>
    DestinationRequired,

    /// <summary>Le compte destinataire n'existe pas.</summary>
    DestinationMissing,

    /// <summary>Le compte destinataire est archivé.</summary>
    DestinationArchived,

    /// <summary>Un virement relie un compte à lui-même.</summary>
    SameAccount,

    /// <summary>Un compte destinataire est renseigné pour une opération qui n'est pas un virement.</summary>
    DestinationNotAllowed,

    /// <summary>Un virement ou un ajustement n'a pas de catégorie (point 25 du §28).</summary>
    CategoryNotAllowed,

    /// <summary>La catégorie n'existe pas.</summary>
    CategoryMissing,

    /// <summary>Une dépense n'accepte que des catégories de dépense et un revenu que des catégories de revenu (point 25 du §28).</summary>
    CategoryKindMismatch,

    /// <summary>Le solde constaté d'un ajustement est absent.</summary>
    ObservedBalanceRequired,

    /// <summary>Un solde constaté est renseigné pour une opération qui n'est pas un ajustement.</summary>
    ObservedBalanceNotAllowed,

    /// <summary>Un motif est renseigné pour une opération qui n'est pas un ajustement.</summary>
    ReasonNotAllowed,

    ReasonInvalidText,
    ReasonHasControlCharacter,
    ReasonTooLong,

    /// <summary>La date d'un ajustement est postérieure à la date du jour : un ajustement n'est jamais planifié (point 32 du §28, version 2.9).</summary>
    AdjustmentDateInFuture,
}
